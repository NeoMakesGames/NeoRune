using NeoRune;
using System.Collections.Generic;
using UE.CoreUObject;
using UE.Engine;

namespace NeoCat.Runtime
{
    /// <summary>The handler of the <see cref="NeoCatSession"/> events: a method taking the <see cref="NeoCatMessage"/>.</summary>
    [UDelegate("/Script/Engine.OnPrimaryAssetLoaded__DelegateSignature")]
    public delegate void NeoCatEvent(NeoCatMessage message);

    /// <summary>What arrived: who from, and the key (channel) and value.</summary>
    public class NeoCatMessage : UObject
    {
        /// <summary>The player it's from (their name in the game).</summary>
        public string From;
        /// <summary>The channel of a message, the key of a shared value or party value; "joined"/"left" for peers.</summary>
        public string Key;
        public string Value;
    }

    /// <summary>Runs the session's networking checks.</summary>
    public class NeoCatDriver : AActor
    {
        NeoCatSession? session;
        public string SessionMod;

        public void Drive(NeoCatSession s)
        {
            session = s;
            SessionMod = s.ModName;
            s.LevelStarted(this);
            SetTickableWhenPaused(true);
        }

        void Pump() => session?.Pump(this);

        public override void ReceiveTick(float DeltaSeconds) { session?.Pump(this); }
    }

    /// <summary>One mod's networking. Get it with <see cref="Net.Start"/>.</summary>
    public partial class NeoCatSession : UObject
    {
        public string ModName;
        double nextClientStatus;
        /// <summary>A message from <see cref="Send"/> arrived (Key = channel).</summary>
        public event NeoCatEvent Received;
        /// <summary>A player's shared value changed (Key, Value; Value "" when they left).</summary>
        public event NeoCatEvent SharedChanged;
        /// <summary>A party value changed (Key, Value; From = the leader).</summary>
        public event NeoCatEvent StateChanged;
        /// <summary>A player with this mod joined or left (Key = "joined" or "left").</summary>
        public event NeoCatEvent PeersChanged;

        /// <summary>Legacy source compatibility field. Ignored: NeoCat only uses Tailcat/DERP.</summary>
        public string Relay;
        /// <summary>This player's name ("" until known).</summary>
        public string Me;
        /// <summary>The other players in the session who have this mod.</summary>
        public List<string> Peers = new List<string>();
        /// <summary>The other players in the session (with or without the mod).</summary>
        public List<string> Players = new List<string>();

        Dictionary<string, string> mine = new Dictionary<string, string>();
        Dictionary<string, string> theirs = new Dictionary<string, string>();
        Dictionary<string, string> state = new Dictionary<string, string>();
        Dictionary<string, string> topics = new Dictionary<string, string>();
        List<string> outbox = new List<string>();
        List<string> seenIds = new List<string>();
        List<string> netMods = new List<string>();
        NeoCatBrowserHost? http;
        ModEventListener? modListener;
        string cursor;
        int pollRequest;
        double nextPoll;
        double nextRoster;
        double nextSend;
        double backoff;
        bool helloPending;
        int sendRequest;
        int testSend;
        int testPoll;
        int problems;

        double clock;
        double lastReal;

        public void Begin(UObject context)
        {
            NeoCatAvailable = true;
            TailcatBegin();
            // Retain the old setting without enabling an alternative transport.
            Relay = ""; // Legacy field retained for source compatibility; never used as a transport.
            http = NeoCatApi.Registry(context)?.Transport;
            if (http != null) http.Responded += OnHttp;
            else Log.Write("NeoCat: browser transport unavailable; messages remain queued");
            // -2 = no request on the way. (Polling waits for -2: left at 0 it never started, so nothing was received.)
            pollRequest = -2; sendRequest = -2; testSend = -2; testPoll = -2;
            Tick(context);
            // Discover local multiplayer mods for shared scheduling.
            modListener = ModEvents.Listen(this);
            if (modListener != null) modListener.Received += OnModEvent;
            netMods.Add(ModName);
            ModEvents.Send(context, "neorune.net.mod", ModName);
        }

        void OnModEvent(string name, string value)
        {
            if (name == "neorune.net.mod" && !netMods.Contains(value))
            {
                netMods.Add(value);
                // Tell a newcomer we're here too.
                if (http != null) ModEvents.Send(this, "neorune.net.mod", ModName);
            }
        }

        // ---------------------------------------------------------------- the API

        /// <summary>Sets one of this player's shared values; everyone with the mod sees it (and players who join later).</summary>
        public void Share(string key, string value)
        {
            if (mine.TryGetValue(key, out var old) && old == value) return;
            mine[key] = value;
            Emit("S", key, value);
        }

        /// <summary>A player's shared value ("" if they haven't shared it). Your own name gives your own values.</summary>
        public string Shared(string player, string key)
        {
            if (player == Me) return mine.TryGetValue(key, out var own) ? own : "";
            return theirs.TryGetValue(player + "\n" + key, out var value) ? value : "";
        }

        /// <summary>Sends a message to everyone else with the mod (Received on their side).</summary>
        public void Send(string channel, string value) => Emit("M", channel, value);

        /// <summary>The party leader: one player everyone agrees on (they keep the party values).</summary>
        public string Leader
        {
            get
            {
                var best = Me;
                long bestHash = Hash(Me);
                foreach (var peer in Peers)
                {
                    long h = Hash(peer);
                    if (h < bestHash) { best = peer; bestHash = h; }
                }
                return best;
            }
        }

        public bool IsLeader => Leader == Me;

        /// <summary>A party value: one value for the whole party, kept by the leader ("" if not set).</summary>
        public string State(string key) => state.TryGetValue(key, out var value) ? value : "";

        /// <summary>Sets a party value: the leader sets it and tells everyone; others ask the leader.</summary>
        public void SetState(string key, string value)
        {
            if (IsLeader) ApplyState(Me, key, value, true);
            else Emit("R", key, value);
        }

        void ApplyState(string from, string key, string value, bool broadcast)
        {
            if (state.TryGetValue(key, out var old) && old == value) return;
            state[key] = value;
            if (broadcast) Emit("T", key, value);
            var changed = Make(from, key, value);
            if (changed != null) StateChanged(changed);
            Publish("T", from, key, value);
        }

        // ---------------------------------------------------------------- application messages: Tailcat only

        /// <summary>
        /// Queues a line until the private Tailcat route is ready.
        /// </summary>
        void Emit(string kind, string key, string value)
        {
            var line = Identified(Line(kind, key, value));
            if (line.Length > 3500 || outbox.Count >= 512) { Problem("message too large or outgoing queue full; message not queued"); return; }
            outbox.Add(line);
            if (CanExchange() && sendRequest == -2 && clock >= backoff) Flush(clock);
        }

        // ---------------------------------------------------------------- the clock and levels

        /// <summary>This game's clock: seconds that never go back (the game's own restarts with each level).</summary>
        double Tick(UObject context)
        {
            double real = World.RealTime(context);
            if (real > lastReal) clock = clock + (real - lastReal);
            lastReal = real;
            return clock;
        }

        /// <summary>A new level: look for the other players again.</summary>
        public void LevelStarted(UObject context)
        {
            nextBootstrap = 0;
            // Everyone gets our values again.
            helloPending = true;
        }

        // ---------------------------------------------------------------- the loop (NeoCatDriver calls Pump)

        public void Pump(UObject context)
        {
            double now = Tick(context);
            if (now >= nextRoster) { Roster(context); nextRoster = now + 0.5; }
            TailcatPump(now);
            if (now >= nextClientStatus) { nextClientStatus = now + 0.5; ClientStatus(); }
            if (!NeoCatAvailable) return;
            if (Players.Count == 0 || Me.Length == 0 || !CanExchange()) return;
            if (helloPending)
            {
                helloPending = false;
                Emit("H", ModName, "");
                Snapshot();
            }
            if (http == null) return;
            if (outbox.Count > 0 && sendRequest == -2 && now >= nextSend && now >= backoff) Flush(now);
            if (now >= nextPoll && now >= backoff && pollRequest == -2) Poll(now);
        }

        /// <summary>The players in the session, from the game's own list; a new player gets a hello and our values.</summary>
        void Roster(UObject context)
        {
            var pc = World.PlayerController(context);
            if (pc != null && pc.PlayerState != null) Me = pc.PlayerState.GetPlayerName();
            var gameState = UGameplayStatics.GetGameState(context);
            if (gameState == null) return;
            var now = new List<string>();
            foreach (var ps in gameState.PlayerArray)
            {
                if (ps == null) continue;
                var name = ps.GetPlayerName();
                if (name.Length > 0 && name != Me && !now.Contains(name))
                    now.Add(name);
            }
            foreach (var name in now)
                if (!Players.Contains(name)) { helloPending = true; nextBootstrap = 0; }
            foreach (var name in Players)
                if (!now.Contains(name) && Peers.Contains(name)) Left(name);
            Players = now;
        }

        void Left(string player)
        {
            Peers.Remove(player);
            var gone = new List<string>();
            foreach (var pair in theirs)
                if (pair.Key.StartsWith(player + "\n")) gone.Add(pair.Key);
            foreach (var key in gone)
            {
                theirs.Remove(key);
                var m = Make(player, key.Substring(player.Length + 1), "");
                if (m != null) SharedChanged(m);
                Publish("S", player, key.Substring(player.Length + 1), "");
            }
            var left = Make(player, "left", "");
            if (left != null) PeersChanged(left);
            Publish("P", player, "left", "");
        }

        /// <summary>Everything a newcomer needs: our shared values, and the party values if we lead.</summary>
        void Snapshot()
        {
            foreach (var pair in mine) Emit("S", pair.Key, pair.Value);
            if (IsLeader) foreach (var pair in state) Emit("T", pair.Key, pair.Value);
        }

        static int Utf8Budget(string text)
        {
            // Counting each surrogate as three bytes conservatively overestimates non-BMP text.
            int bytes = 0;
            for (int i = 0; i < text.Length; i++)
            {
#if NEORUNE_TESTS
                int c = text[i];
#else
                int c = UKismetStringLibrary.GetCharacterAsNumber(text, i);
#endif
                bytes += c <= 127 ? 1 : c <= 2047 ? 2 : 3;
            }
            return bytes;
        }

        void Flush(double now)
        {
            if (http == null || !CanExchange()) return;
            // Native transport batches are bounded in UTF-8 bytes, independently of the legacy per-record limit.
            var body = "";
            int taken = 0; int bytes = 0;
            foreach (var line in outbox)
            {
                int size = Utf8Budget(line) + 1;
                if (bytes + size > 14500 && taken > 0) break;
                bytes += size;
                body = taken == 0 ? line : body + "\n" + line;
                taken++;
            }
            sendingCount = taken;
            // A last line that isn't one: the relay trims trailing whitespace, which would cut the tab off a final empty value.
            body += "\n.";
            sendRequest = http.Post($"{TransportUrl()}/{Topic(Me)}", body, "text/plain");
            if (sendRequest < 0) { sendRequest = -2; Problem("a send couldn't start"); }
            nextSend = now;
        }

        void Poll(double now)
        {
            if (http == null || !CanExchange()) return;
            var list = "";
            foreach (var player in Players)
                list = list.Length == 0 ? Topic(player) : list + "," + Topic(player);
            if (list.Length == 0) return;
            var since = cursor.Length > 0 ? cursor : "120s";
            pollingTailcat = TailcatReady;
            pollingOffer = connectedOffer;
            pollRequest = http.Get($"{TransportUrl()}/{list}/json?since={since}");
            // Poll only the private Tailcat room.
            nextPoll = now;
            if (pollRequest < 0) { pollRequest = -2; Problem("a poll couldn't start"); }
        }

        /// <summary>Logs a networking problem (the first 8 of a session, so a broken connection doesn't fill the log).</summary>
        void Problem(string text)
        {
            problems++;
            if (problems <= 8) Log.Write($"Net: {text}");
            if (problems == 8) Log.Write("Net: (no more problems logged this session)");
        }

        /// <summary>
        /// Checks the relay without anyone else: sends a message to this player's own topic and reads it back, logging
        /// what happened ("Net: self-test ..."). Works alone, in any level.
        /// </summary>
        public void SelfTest(UObject context)
        {
            if (!CanExchange()) { Log.Write("NeoCat: self-test waits for the Tailcat connection; no relay fallback"); return; }
            Roster(context);
            if (http == null) { Log.Write("Net: self-test: this game can't send web requests"); return; }
            if (Me.Length == 0) { Log.Write("Net: self-test: no player name yet (start a level)"); return; }
            testSend = http.Post($"{TransportUrl()}/{Topic(Me)}", Line("Z", "selftest", Me), "text/plain");
            Log.Write($"Net: self-test: sending to {TransportUrl()}/{Topic(Me)} (request {testSend})");
        }

        void OnHttp(HttpResponse response)
        {
            if (TailcatResponse(response)) return;
            if (response.Request == testSend)
            {
                testSend = -2;
                Log.Write($"Net: self-test: send answered {response.Status} {Clip(response.Body)}");
                if (http != null) testPoll = http.Get($"{TransportUrl()}/{Topic(Me)}/json?since=0");
                return;
            }
            if (response.Request == testPoll)
            {
                testPoll = -2;
                int found = 0;
                foreach (var raw in response.Body.Split('\n')) if (raw.Contains("selftest")) found++;
                Log.Write(found > 0 ? $"Net: self-test: read it back ({response.Status}): the Tailcat route works from this game"
                    : $"Net: self-test: read answered {response.Status} without the message: {Clip(response.Body)}");
                return;
            }
            if (response.Request == sendRequest)
            {
                sendRequest = -2;
                if (response.Status == 200)
                    for (int n = 0; n < sendingCount && outbox.Count > 0; n++) outbox.RemoveAt(0);
                if (response.Status != 200) Problem($"Tailcat refused a send: {response.Status} {Clip(response.Body)}");
                return;
            }
            if (response.Request != pollRequest) return;
            pollRequest = -2;
            if (pollingTailcat != TailcatReady) return;
            if (pollingTailcat && pollingOffer != connectedOffer) return;
            if (response.Status == 429) { backoff = nextPoll + 30; Log.Write("NeoCat: Tailcat transport asked to slow down"); return; }
            if (response.Status != 200) { Problem($"a poll failed: {response.Status} {Clip(response.Body)}"); return; }
            if (response.Body.Length == 0) return;
            foreach (var raw in response.Body.Split('\n'))
            {
                if (raw.Length == 0 || Json(raw, "event") != "message") continue;
                var id = Json(raw, "id");
                if (id.Length > 0)
                {
                    cursor = id;
                    if (seenIds.Contains(id)) continue;
                    seenIds.Add(id);
                    if (seenIds.Count > 200) seenIds.RemoveAt(0);
                }
                if (!topics.TryGetValue(Json(raw, "topic"), out var from) || from == null || from.Length == 0 || from == Me) continue;
                foreach (var line in Json(raw, "message").Split('\n')) Handle(from, line);
            }
        }

        void Handle(string from, string line)
        {
            if (line.StartsWith("X\t"))
            {
                int end = line.IndexOf("\t", 2);
                if (end < 3 || end > 100) return;
                var id = from + "\n" + line.Substring(2, end - 2);
                if (receivedRecords.Contains(id)) return;
                receivedRecords.Add(id);
                if (receivedRecords.Count > 1024) receivedRecords.RemoveAt(0);
                line = line.Substring(end + 1);
            }
            var parts = line.Split('\t');
            if (parts.Length < 2 || parts[0].Length != 1) return;
            var kind = parts[0];
            if (kind != "H" && kind != "S" && kind != "M" && kind != "T" && kind != "R") return;
            var key = Unescape(parts[1]);
            // The relay trims a message's trailing whitespace: an empty value's tab may be gone.
            var value = parts.Length > 2 ? Unescape(parts[2]) : "";
            if (!Peers.Contains(from))
            {
                Peers.Add(from);
                var joined = Make(from, "joined", "");
                if (joined != null) PeersChanged(joined);
                Publish("P", from, "joined", "");
                // A player we hadn't heard from: make sure they get our values.
                Snapshot();
            }
            if (kind == "H") return;
            if (kind == "S")
            {
                var full = from + "\n" + key;
                if (theirs.TryGetValue(full, out var old) && old == value) return;
                theirs[full] = value;
                var shared = Make(from, key, value);
                if (shared != null) SharedChanged(shared);
                Publish("S", from, key, value);
            }
            else if (kind == "M") { var message = Make(from, key, value); if (message != null) Received(message); Publish("M", from, key, value); }
            else if (kind == "T" && from == Leader) ApplyState(from, key, value, false);
            else if (kind == "R" && IsLeader) ApplyState(from, key, value, true);
        }

        NeoCatMessage? Make(string from, string key, string value)
        {
            var message = UGameplayStatics.SpawnObject(Unreal.ClassOf<NeoCatMessage>(), this) as NeoCatMessage;
            if (message == null) return null;
            message.From = from;
            message.Key = key;
            message.Value = value;
            return message;
        }

        // ---------------------------------------------------------------- encoding

        /// <summary>A player's topic for this mod: "nr1-Mod-" and a hash of their name (the relay's names allow A-Z a-z 0-9 - _).</summary>
        string Topic(string player)
        {
            var topic = $"nr1-{ModName}-{Hash(player)}";
            topics[topic] = player;
            return topic;
        }

        /// <summary>A stable number for a name (polynomial hash; the same on every player's game).</summary>
        static long Hash(string text)
        {
            long h = 7;
            for (int i = 0; i < text.Length; i++)
#if NEORUNE_TESTS
                h = (h * 131 + text[i]) % 2147483629L;
#else
                h = (h * 131 + UKismetStringLibrary.GetCharacterAsNumber(text, i)) % 2147483629L;
#endif
            return h;
        }

        static string Clip(string text) => text.Length > 160 ? text.Substring(0, 160) + "..." : text;

        static string Line(string kind, string key, string value) => kind + "\t" + Escape(key) + "\t" + Escape(value);

        static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n");

        static string Unescape(string text)
        {
            var result = "";
            for (int i = 0; i < text.Length; i++)
            {
                var c = text.Substring(i, 1);
                if (c == "\\" && i + 1 < text.Length)
                {
                    i++;
                    var next = text.Substring(i, 1);
                    result += next == "n" ? "\n" : next == "t" ? "\t" : next == "\\" ? "\\" : "\\" + next;
                }
                else result += c;
            }
            return result;
        }

        /// <summary>A string or number field of one line of the relay's JSON ("" if missing).</summary>
        static string Json(string line, string field)
        {
            var marker = "\"" + field + "\":";
            int at = line.IndexOf(marker);
            if (at < 0) return "";
            int i = at + marker.Length;
            if (i >= line.Length) return "";
            if (line.Substring(i, 1) != "\"")
            {
                int end = i;
                while (end < line.Length && line.Substring(end, 1) != "," && line.Substring(end, 1) != "}") end++;
                return line.Substring(i, end - i);
            }
            var result = "";
            i++;
            while (i < line.Length)
            {
                var c = line.Substring(i, 1);
                if (c == "\"") break;
                if (c == "\\" && i + 1 < line.Length)
                {
                    var e = line.Substring(i + 1, 1);
                    if (e == "n") result += "\n";
                    else if (e == "t") result += "\t";
                    else if (e == "r") result += "\r";
                    else if (e == "b") result += "\b";
                    else if (e == "f") result += "\f";
                    else if (e == "u" && i + 5 < line.Length)
                    {
                        var code = line.Substring(i + 2, 4);
                        result += code == "003c" ? "<" : code == "003e" ? ">" : code == "0026" ? "&" : "?";
                        i += 4;
                    }
                    else result += e;
                    i += 2;
                    continue;
                }
                result += c;
                i++;
            }
            return result;
        }
    }
}
