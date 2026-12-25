using NeoRune;
using UE.CoreUObject;
using UE.Engine;
using UE.UMG;
using UE.WebBrowserWidget;

namespace NeoCatWebProbe;

public class ProbeState : UObject { public bool Complete; }

public class BrowserShell : UUserWidget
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

public class ModActor : AActor
{
    BrowserShell? shell;
    ProbeState? state;
    string last;
    double start;
    double nextInject;
    int phase;

    protected override void ReceiveBeginPlay()
    {
        var instance = UGameplayStatics.GetGameInstance(this);
        if (instance == null) return;
        foreach (var kept in instance.ReferencedObjects) if (kept is ProbeState existing) state = existing;
        if (state != null && state.Complete) return;
        if (state == null)
        {
            state = UGameplayStatics.SpawnObject(Unreal.ClassOf<ProbeState>(), instance) as ProbeState;
            if (state == null) return;
            var objects = instance.ReferencedObjects; objects.Add(state); instance.ReferencedObjects = objects;
        }
        shell = UWidgetBlueprintLibrary.Create(instance, Unreal.ClassOf<BrowserShell>(), null) as BrowserShell;
        if (shell == null) return;
        shell.Build();
        shell.SetRenderOpacity(0f);
        shell.SetVisibility(ESlateVisibility.HitTestInvisible);
        shell.SetDesiredSizeInViewport(new FVector2D { X = 2, Y = 2 });
        shell.AddToViewport(-1000);
        start = World.RealTime(this);
        Log.Write("[neocat-web] Testing the built-in browser, JS bridge, WebAssembly, and the official Tailcat browser runtime. No Native Loader or helper executable.");
        Timer.Start(this, nameof(Load), 0.5f, false);
        Timer.Start(this, nameof(Poll), 0.25f, true);
    }

    void Load() => shell?.Browser?.LoadString(BasicHtml, "https://neocat.invalid/probe");
    void Poll()
    {
        if (shell == null || shell.Browser == null) return;
        var browser = shell.Browser;
        double now = World.RealTime(this);
        var title = browser.GetTitleText().ToString();
        if (title.StartsWith("NCWEB1|") && title != last)
        {
            last = title;
            Log.Write("[neocat-web] " + title);
            if (phase == 0)
            {
                if (title == "NCWEB1|ready|pass") browser.ExecuteJavascript("window.NC && NC.report('bridge','pass')");
                if (title == "NCWEB1|bridge|pass")
                {
                    phase = 1;
                    // Diagnostic only. Production would bundle pinned WebAssembly rather than load a live demo.
                    browser.LoadURL("https://tailscale.github.io/tailcat/");
                    nextInject = now + 1;
                }
                browser.ExecuteJavascript("window.NC && NC.next()");
            }
            if (title == "NCWEB1|tailcat|roundtrip-pass") { Finish(true); return; }
            if (title.Contains("|fail")) { Finish(false); return; }
        }
        if (phase == 1 && now >= nextInject)
        {
            nextInject = now + 2;
            browser.ExecuteJavascript(TailcatTest);
        }
        if (now - start > 90) { Log.Write($"[neocat-web] timeout; phase={phase}"); Finish(false); }
    }
    void Finish(bool passed)
    {
        if (state != null) state.Complete = true;
        Log.Write(passed ? "[neocat-web] PASS: real Tailcat echo in the built-in browser without Native Loader" : "[neocat-web] Not confirmed: see the preceding stage or timeout");
        GameUI.Toast(this, passed ? "NeoCat browser/Tailcat probe passed!" : "NeoCat browser probe finished; check its log.", 7f);
        Cleanup();
    }
    protected override void ReceiveEndPlay(EEndPlayReason reason) => Cleanup();
    void Cleanup()
    {
        Timer.Stop(this, nameof(Poll)); Timer.Stop(this, nameof(Load));
        if (shell != null)
        {
            if (shell.Browser != null) shell.Browser.ExecuteJavascript("window.NeoCatProbeClose && NeoCatProbeClose()");
            shell.RemoveFromParent();
            shell.Browser = null;
        }
        shell = null;
    }

    const string BasicHtml = """
        <!doctype html><html><head><meta charset="utf-8"><title>NeoCat loading</title></head><body>
        <script>
        (function(){
          window.NC={q:[],busy:false,report:function(k,v){this.q.push('NCWEB1|'+k+'|'+v);if(!this.busy)this.next();},next:function(){this.busy=this.q.length>0;if(this.busy)document.title=this.q.shift();}};
          NC.report('browser','pass');
          NC.report('features','wasm='+typeof WebAssembly+',bigint='+typeof BigInt+',crypto='+(!!(window.crypto&&crypto.getRandomValues))+',websocket='+typeof WebSocket);
          if(typeof WebAssembly!=='object'){NC.report('wasm','fail-unavailable');return;}
          WebAssembly.instantiate(new Uint8Array([0,97,115,109,1,0,0,0]),{}).then(function(){NC.report('wasm','pass');NC.report('ready','pass');},function(){NC.report('wasm','fail-instantiate');});
        })();
        </script></body></html>
        """;

    const string TailcatTest = """
        (function(){
          if(window.__neoCatProbeStarted)return;
          if(typeof tailcatListen!=='function'||typeof tailcatDial!=='function'){document.title='NCWEB1|tailcat|loading';return;}
          window.__neoCatProbeStarted=true;
          document.title='NCWEB1|tailcat|wasm-ready';
          var listener=null,client=null;
          window.NeoCatProbeClose=function(){try{if(client)client.close();if(listener)listener.close();}catch(ignore){}};
          (async function(){
            try {
              listener=await tailcatListen({derpMapURL:'https://tailcat.dev/derpmap.json',verbose:false,onConnection:async function(c){try{var data=await c.read();if(data)await c.write(data);}catch(ignore){}finally{c.close();}}});
              document.title='NCWEB1|tailcat|listener-ready';
              client=await tailcatDial({addr:listener.addr,derpMapURL:'https://tailcat.dev/derpmap.json',port:31917,verbose:false});
              var text='neocat-probe',got='';
              await client.write(new TextEncoder().encode(text));
              while(got.length<text.length){var chunk=await client.read();if(!chunk||!chunk.length)break;got+=new TextDecoder().decode(chunk);}
              document.title=got===text?'NCWEB1|tailcat|roundtrip-pass':'NCWEB1|tailcat|fail-echo';
            } catch(error) {document.title='NCWEB1|tailcat|fail-'+(error&&error.name?error.name:'Error');}
            finally {NeoCatProbeClose();}
          })();
        })();
        """;
}
