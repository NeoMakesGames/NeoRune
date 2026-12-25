using System.Collections.Generic;
using NeoRune;
using UE.CoreUObject;
using UE.Engine;
using UE.UMG;
using UE.WebBrowserWidget;

namespace NeoCat.Runtime
{
    public class NeoCatBrowserShell : UUserWidget
    {
        public UWebBrowser? Browser;
        public void Build()
        {
            var tree = UGameplayStatics.SpawnObject(Unreal.ClassOf<UWidgetTree>(), this) as UWidgetTree;
            if (tree == null) return;
            WidgetTree = tree;
            Browser = UGameplayStatics.SpawnObject(Unreal.ClassOf<UWebBrowser>(), this) as UWebBrowser;
            tree.RootWidget = Browser;
        }
    }
    public class NeoCatBrowserDriver : AActor
    {
        NeoCatBrowserHost? host;
        public void Drive(NeoCatBrowserHost value) { host = value; SetTickableWhenPaused(true); value.BeginLevel(this); }
        public override void ReceiveTick(float delta) => host?.Tick(this);
        protected override void ReceiveEndPlay(EEndPlayReason reason) { host?.Close(); host = null; }
    }
    /// <summary>One game-owned WebAssembly transport shared by all NeoCat sessions. Never sends external HTTP requests.</summary>
    public class NeoCatBrowserHost : UObject
    {
        public event HttpEvent Responded;
        public bool Ready;
        NeoCatBrowserShell? shell;
        string epoch;
        int lastSequence;
        int nextId;
        double nextInit;
        double nextRead;
        double now;
        Dictionary<int, double> pending = new Dictionary<int, double>();
        bool reported;
        double loadAt;
        string fileUrl;
        bool loaded;

        public void BeginLevel(UObject context)
        {
            Close();
            epoch = $"{UKismetMathLibrary.RandomInteger(2147483647)}-{UKismetMathLibrary.RandomInteger(2147483647)}";
            lastSequence = 0; nextInit = 0; nextRead = 0; reported = false;
            var instance = UGameplayStatics.GetGameInstance(context);
            if (instance == null) return;
            shell = UWidgetBlueprintLibrary.Create(instance, Unreal.ClassOf<NeoCatBrowserShell>(), null) as NeoCatBrowserShell;
            if (shell == null) return;
            shell.Build();
            shell.SetVisibility(ESlateVisibility.HitTestInvisible);
            shell.SetRenderOpacity(0f);
            shell.SetDesiredSizeInViewport(new FVector2D { X = 2, Y = 2 });
            shell.AddToViewport(-1000);
            // OS-visible loose files, not Unreal's virtual /Game path. The bundle includes all runtime code locally.
            var path = UKismetSystemLibrary.ConvertToAbsolutePath(UKismetSystemLibrary.GetProjectContentDirectory() + "Paks/~mods/NeoCat/Web/index.html").Replace("\\", "/");
            fileUrl = "file:///" + path;
            loaded = false; loadAt = World.RealTime(context) + 0.5;
            Log.Write("NeoCat: starting bundled browser Tailcat/DERP runtime; gameplay relay fallback disabled");
        }
        public void Tick(UObject context)
        {
            now = World.RealTime(context);
            if (shell == null || shell.Browser == null) return;
            var browser = shell.Browser;
            if (!loaded && now >= loadAt) { loaded = true; browser.LoadURL(fileUrl); }
            if (now >= nextRead)
            {
                nextRead = now + 0.015;
                var title = browser.GetTitleText().ToString();
                if (title.StartsWith("NCATFAIL|"))
                {
                    Ready = false;
                    if (!reported) { reported = true; Log.Write("NeoCat: browser runtime failed to start; messages remain queued. No relay fallback."); }
                }
                else if (title.StartsWith("NCAT1|")) Read(title);
            }
            if (!Ready && now >= nextInit)
            {
                nextInit = now + 1;
                browser.ExecuteJavascript("window.NeoCatHost && NeoCatHost.start(" + Quote(epoch) + ")");
            }
            var expired = new List<int>();
            foreach (var pair in pending) if (now - pair.Value > 25) expired.Add(pair.Key);
            foreach (var id in expired) { pending.Remove(id); Deliver(id, 503, "tailcat-timeout"); }
        }
        void Read(string frame)
        {
            // The title carries batches of private response triples. Never log its contents.
            if (frame.Length > 512000) return;
            var parts = frame.Split('|');
            if (parts.Length < 6 || parts[1] != epoch || (parts.Length - 3) % 3 != 0) return;
            int sequence = int.Parse(parts[2]);
            if (sequence == lastSequence) return;
            lastSequence = sequence;
            for (int i = 3; i + 2 < parts.Length; i = i + 3)
            {
                int id = int.Parse(parts[i]);
                int status = int.Parse(parts[i + 1]);
                var body = Decode(parts[i + 2]);
                if (id == 0)
                {
                    if (!Ready && status == 200 && body == "ready") { Ready = true; Log.Write("NeoCat: browser Tailcat runtime ready"); }
                }
                else if (pending.ContainsKey(id)) { pending.Remove(id); Deliver(id, status, body); }
            }
            if (shell != null && shell.Browser != null) shell.Browser.ExecuteJavascript("window.NeoCatHost && NeoCatHost.ack(" + Quote(epoch) + "," + sequence + ")");
        }
        public int Get(string path) => Send("GET", path, "");
        public int Post(string path, string body, string contentType) => Send("POST", path, body);
        int Send(string verb, string path, string body)
        {
            if (!Ready || shell == null || shell.Browser == null || pending.Count >= 64) return -1;
            if (!path.StartsWith("room/") && !path.StartsWith("connect/") && !path.StartsWith("data/")) return -1;
            int id = ++nextId;
            pending[id] = now;
            shell.Browser.ExecuteJavascript("window.NeoCatHost && NeoCatHost.call(" + id + "," + Quote(verb) + "," + Quote(path) + "," + Quote(body) + ")");
            return id;
        }
        void Deliver(int id, int status, string body)
        {
            var response = UGameplayStatics.SpawnObject(Unreal.ClassOf<HttpResponse>(), this) as HttpResponse;
            if (response == null) return;
            response.Request = id; response.Status = status; response.Body = body;
            Responded(response);
        }
        public void Close()
        {
            Ready = false;
            var ids = new List<int>();
            foreach (var pair in pending) ids.Add(pair.Key);
            pending.Clear();
            foreach (var id in ids) Deliver(id, 503, "level-change");
            if (shell != null)
            {
                if (shell.Browser != null) shell.Browser.ExecuteJavascript("window.NeoCatHost && NeoCatHost.close()");
                shell.RemoveFromParent(); shell.Browser = null;
            }
            shell = null;
        }
        static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t").Replace("\b", "\\b").Replace("\f", "\\f") + "\"";
        static string Decode(string text)
        {
            var result = "";
            for (int i = 0; i < text.Length; i++)
            {
                var c = text.Substring(i, 1);
                if (c == "\\" && i + 1 < text.Length)
                {
                    i++; var next = text.Substring(i, 1);
                    result += next == "n" ? "\n" : next == "r" ? "\r" : next == "t" ? "\t" : next == "f" ? "\f" : next == "s" ? " " : next == "p" ? "|" : "\\";
                }
                else result += c;
            }
            return result;
        }
    }
}
