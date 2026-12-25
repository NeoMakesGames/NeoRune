using NeoRune;
using UE.CoreUObject;
using UE.Engine;

namespace NeoCat.Runtime
{
    // Same internal adapter contract as the browser build; this build has no browser widget or title bridge.
    public class NeoCatBrowserDriver : AActor
    {
        NeoCatBrowserHost? host;
        public void Drive(NeoCatBrowserHost value) { host = value; SetTickableWhenPaused(true); value.BeginLevel(this); }
        public override void ReceiveTick(float delta) => host?.Tick(this);
        protected override void ReceiveEndPlay(EEndPlayReason reason) { host?.Close(); host = null; }
    }
    public class NeoCatBrowserHost : UObject
    {
        public event HttpEvent Responded;
        public bool Ready;
        Http? local;
        int statusRequest;
        double nextStatus;
        double statusAt;
        public void BeginLevel(UObject context)
        {
            NeoCatHostingApi.Ensure(context);
            statusRequest = -2; nextStatus = 0; Ready = false;
            if (local == null) { local = Http.Create(this); if (local != null) local.Responded += Response; }
            Log.Write("NeoCat: native Tailcat transport; connection details via relay only. No gameplay relay fallback.");
        }
        public void Tick(UObject context)
        {
            double now = World.RealTime(context);
            if (statusRequest != -2 && now - statusAt > 10) { statusRequest = -2; Ready = false; }
            if (local == null || statusRequest != -2 || now < nextStatus) return;
            statusRequest = local.Get("http://127.0.0.1:28741/v1/status/NeoCat");
            statusAt = now; nextStatus = now + (Ready ? 5 : 1);
            if (statusRequest < 0) statusRequest = -2;
        }
        void Response(HttpResponse response)
        {
            if (response.Request == statusRequest)
            {
                statusRequest = -2;
                bool available = response.Status == 200 && response.Body == "NeoCat/1";
                if (available && !Ready) Log.Write("NeoCat: native transport ready");
                Ready = available;
                return;
            }
            Responded(response);
        }
        public int Get(string path)
        {
            if (!Ready || local == null || !path.StartsWith("data/")) return -1;
            return local.Get("http://127.0.0.1:28741/v1/relay/" + path.Substring(5) + "&wait=1");
        }
        public int Post(string path, string body, string contentType)
        {
            if (!Ready || local == null) return -1;
            if (path.StartsWith("room/") || path.StartsWith("connect/")) return local.Post("http://127.0.0.1:28741/v1/" + path, body, contentType);
            if (path.StartsWith("data/")) return local.Post("http://127.0.0.1:28741/v1/relay/" + path.Substring(5), body, contentType);
            return -1;
        }
        public void Close() { Ready = false; }
    }
}
