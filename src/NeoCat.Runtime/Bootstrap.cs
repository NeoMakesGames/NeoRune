using NeoRune;

namespace NeoCat.Runtime
{
    public partial class NeoCatSession
    {
        // This HTTP sender is for connection descriptors ONLY. Never pass application queues to it.
        Http? bootstrap;
        int bootstrapRequest;
        double bootstrapAt;
        double nextBootstrap;
        string bootstrapTopic;
        bool bootstrapPublishing;
        bool bootstrapLogged;

        void BootstrapBegin()
        {
            bootstrapRequest = -2;
            bootstrap = Http.Create(this);
            if (bootstrap != null) bootstrap.Responded += BootstrapResponse;
            else Log.Write("NeoCat: address exchange unavailable; application messages stay queued");
        }

        string BootstrapHost()
        {
            var host = Me;
            long best = Hash(Me);
            foreach (var player in Players)
                if (Hash(player) < best) { host = player; best = Hash(player); }
            return host;
        }

        string BootstrapTopic()
        {
            long roster = Hash(Me);
            foreach (var player in Players) roster = (roster + Hash(player)) % 2147483629;
            return $"nr-cat2-{ModName}-{Hash(BootstrapHost())}-{roster}";
        }

        string BootstrapPayload() => "NCBOOT1\t" + ModName + "\t" + Me + "\t" + ownOffer;

        // Roster + mod + elected host must match. Public relay messages are not authenticated identities.
        bool AcceptBootstrap(string topic, string payload)
        {
            if (topic != BootstrapTopic() || payload.Length > 2500) return false;
            var parts = payload.Split('\t');
            if (parts.Length != 4 || parts[0] != "NCBOOT1" || parts[1] != ModName || parts[2] != BootstrapHost() || !Players.Contains(parts[2])) return false;
            if (!ValidOffer(parts[3])) return false;
            tailOffers[parts[2]] = parts[3];
            tailHeard[parts[2]] = clock;
            nextConnect = 0;
            return true;
        }

        static bool ValidOffer(string offer)
        {
            if (offer.Length < 60 || offer.Length > 2200 || offer.Contains("\n") || offer.Contains("\r") || offer.Contains("\t")) return false;
            var parts = offer.Split('|');
            if (parts.Length != 3 || !parts[0].StartsWith("tc") || parts[0].Length < 32 || (parts[1] != "1" && parts[1] != "28742") || parts[2].Length != 48) return false;
            for (int i = 0; i < parts[0].Length; i++) if (!"abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-".Contains(parts[0].Substring(i, 1))) return false;
            for (int i = 0; i < parts[2].Length; i++) if (!"0123456789abcdefABCDEF".Contains(parts[2].Substring(i, 1))) return false;
            return true;
        }

        void BootstrapPump(double now)
        {
            if (TailcatReady || !BrowserTransportAvailable || Players.Count == 0 || bootstrap == null) return;
            if (bootstrapRequest != -2 && now - bootstrapAt > 25) bootstrapRequest = -2;
            if (bootstrapRequest != -2 || now < nextBootstrap) return;
            if (!bootstrapLogged) { bootstrapLogged = true; Log.Write("NeoCat: exchanging connection details via ntfy; gameplay data waits for DERP"); }
            bootstrapTopic = BootstrapTopic();
            bootstrapPublishing = BootstrapHost() == Me;
            var url = "https://ntfy.sh/" + bootstrapTopic;
            bootstrapRequest = bootstrapPublishing
                ? bootstrap.Post(url, BootstrapPayload(), "text/plain")
                : bootstrap.Get(url + "/json?poll=1&since=30s");
            bootstrapAt = now;
            nextBootstrap = now + (bootstrapPublishing ? 30 : 6 * netMods.Count);
            if (bootstrapRequest < 0) bootstrapRequest = -2;
        }

        void BootstrapResponse(HttpResponse response)
        {
            if (response.Request != bootstrapRequest) return;
            bootstrapRequest = -2;
            if (response.Status != 200)
            {
                if (response.Status == 429) nextBootstrap = clock + 60;
                Log.Write($"NeoCat: connection-details request returned {response.Status}; retrying. Gameplay data still waits for DERP.");
                return;
            }
            if (bootstrapPublishing || TailcatReady || bootstrapTopic != BootstrapTopic()) return;
            foreach (var line in response.Body.Split('\n'))
                if (Json(line, "event") == "message" && AcceptBootstrap(Json(line, "topic"), Json(line, "message")))
                    Log.Write("NeoCat: received connection details; connecting through DERP");
        }
    }
}
