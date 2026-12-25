using NeoRune;
using System.Collections.Generic;
using UE.Engine;

namespace NeoCat.Runtime
{
    public partial class NeoCatSession
    {
        /// <summary>Use the bundled browser Tailcat transport, using the relay only to bootstrap connection details.</summary>
        public bool UseTailcat;
        /// <summary>The required NeoCat shared multiplayer runtime is responding on this PC.</summary>
        public bool NeoCatAvailable;
        /// <summary>The bundled browser Tailcat transport is responding.</summary>
        public bool BrowserTransportAvailable;
        /// <summary>A checked route through Tailcat/DERP is ready. The first connection can take a while to bootstrap.</summary>
        public bool TailcatReady;
        /// <summary>The elected transport host (independent of the party-state leader).</summary>
        public string TailcatHost;

        Dictionary<string, string> tailOffers = new Dictionary<string, string>();
        Dictionary<string, double> tailHeard = new Dictionary<string, double>();
        List<string> receivedRecords = new List<string>();
        string recordEpoch;
        int recordNumber;
        int sendingCount;
        bool pollingTailcat;
        string pollingOffer;
        int roomRequest;
        int connectRequest;
        double nextRoom;
        double nextConnect;
        double roomFresh;
        string ownOffer;
        string wantedOffer;
        string connectedOffer;
        string requestedOffer;
        bool missingNeoCatLogged;

        void TailcatBegin()
        {
            roomRequest = -2; connectRequest = -2;
            recordEpoch = $"{UKismetMathLibrary.RandomInteger(2147483647)}-{UKismetMathLibrary.RandomInteger(2147483647)}";
            BootstrapBegin();
        }

        string Identified(string line)
        {
            recordNumber++;
            return $"X\t{recordEpoch}-{recordNumber}\t{line}";
        }

        string TransportUrl() => "data/" + ModName;

        public bool CanExchange() => UseTailcat && TailcatReady && BrowserTransportAvailable && http != null && http.Ready;

        void TailcatPump(double now)
        {
            if (http == null || Me.Length == 0) return;
            if (now >= nextRoom && roomRequest == -2)
            {
                roomRequest = http.Post($"room/{ModName}", Me + "\n" + string.Join("\n", Players), "text/plain");
                nextRoom = now + 5;
                if (roomRequest < 0) roomRequest = -2;
            }
            BrowserTransportAvailable = http.Ready && ownOffer.Length > 0 && now - roomFresh <= 20;
            if (!BrowserTransportAvailable)
            {
                SetTailcatReady(false);
                if (now > 15 && !missingNeoCatLogged)
                {
                    missingNeoCatLogged = true;
                    Log.Write("NeoCat: waiting for the Tailcat runtime; messages stay queued. Gameplay relay fallback disabled.");
                }
                return;
            }
            missingNeoCatLogged = false;
            BootstrapPump(now);
            if (!UseTailcat) { SetTailcatReady(false); return; }
            var host = Me;
            var offer = ownOffer;
            long best = Hash(Me);
            foreach (var player in Players)
            {
                if (!tailOffers.TryGetValue(player, out var candidate) || !tailHeard.TryGetValue(player, out var heard)) continue;
                if (now - heard > 150 && !(TailcatReady && connectedOffer == candidate)) continue;
                long hash = Hash(player);
                if (hash < best) { best = hash; host = player; offer = candidate; }
            }
            if (offer != wantedOffer)
            {
                wantedOffer = offer;
                TailcatHost = host;
                SetTailcatReady(false);
                nextConnect = 0;
            }
            if (now >= nextConnect && connectRequest == -2)
            {
                requestedOffer = wantedOffer;
                connectRequest = http.Post($"connect/{ModName}", wantedOffer, "text/plain");
                nextConnect = now + 0.5;
                if (connectRequest < 0) connectRequest = -2;
            }
        }

        bool TailcatResponse(HttpResponse response)
        {
            if (response.Request == roomRequest)
            {
                roomRequest = -2;
                if (response.Status == 200 && response.Body.StartsWith("tc") && response.Body.Length < 2200)
                {
                    roomFresh = clock;
                    BrowserTransportAvailable = true;
                    if (ownOffer != response.Body) { ownOffer = response.Body; nextBootstrap = 0; }
                }
                return true;
            }
            if (response.Request == connectRequest)
            {
                connectRequest = -2;
                if (requestedOffer != wantedOffer) { nextConnect = 0; return true; }
                if (response.Status == 200 && response.Body == "ready")
                {
                    // A route selection may have changed while the previous request was on the way.
                    if (connectedOffer != wantedOffer) { connectedOffer = wantedOffer; cursor = ""; }
                    SetTailcatReady(true);
                }
                else SetTailcatReady(false);
                return true;
            }
            return false;
        }

        void SetTailcatReady(bool ready)
        {
            if (TailcatReady == ready) return;
            TailcatReady = ready;
            cursor = "";
            seenIds.Clear();
            nextPoll = 0; nextSend = 0; backoff = 0;
            helloPending = true;
            if (!ready) { nextBootstrap = 0; bootstrapLogged = false; }
            else Log.Write("NeoCat: address relay stopped; application data uses Tailcat/DERP only");
            Log.Write(ready ? $"Net: Tailcat connected (host {TailcatHost})" : "NeoCat: Tailcat disconnected; messages stay queued while reconnecting. No relay fallback.");
        }
    }
}
