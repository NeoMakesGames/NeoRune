using System.Collections.Generic;
using UE.CoreUObject;
using UE.Engine;

namespace NeoRune
{
    [UDelegate("/Script/Engine.OnPrimaryAssetLoaded__DelegateSignature")]
    public delegate void NetEvent(NetMessage message);
    public class NetMessage : UObject
    {
        public string From;
        public string Key;
        public string Value;
    }

    /// <summary>Thin client for the separately installed NeoCat library mod. NeoCat owns all networking and transport state.</summary>
    public static class Net
    {
        public static NetSession? Start(UObject context)
        {
            if (!Mods.IsInstalled("NeoCat"))
            {
                Log.Write("Net: this mod requires the NeoCat library mod to enable multiplayer.");
                GameUI.Toast(context, "This mod's multiplayer requires NeoCat.", 7f);
                return null;
            }
            var instance = UGameplayStatics.GetGameInstance(context);
            if (instance == null) return null;
            NetSession? session = null;
            foreach (var kept in instance.ReferencedObjects) if (kept is NetSession existing) session = existing;
            if (session == null)
            {
                session = UGameplayStatics.SpawnObject(Unreal.ClassOf<NetSession>(), instance) as NetSession;
                if (session == null) return null;
                var list = instance.ReferencedObjects; list.Add(session); instance.ReferencedObjects = list;
                session.UseTailcat = true;
                session.Begin();
            }
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<NetDriver>(), out var drivers);
            if (drivers.Count == 0)
            {
                var driver = World.Spawn(context, Unreal.ClassOf<NetDriver>(), new FVector()) as NetDriver;
                if (driver != null) driver.Drive(session);
            }
            return session;
        }
    }

    public class NetDriver : AActor
    {
        NetSession? session;
        public void Drive(NetSession value) { session = value; value.LevelStarted(); Timer.Start(this, nameof(Pump), 0.5f, true); }
        void Pump() => session?.Pump();
    }

    /// <summary>A local API handle and event adapter. Connections, packet queues, peer discovery and party state belong to NeoCat.</summary>
    public class NetSession : UObject
    {
        public event NetEvent Received;
        public event NetEvent SharedChanged;
        public event NetEvent StateChanged;
        public event NetEvent PeersChanged;
        public string Me;
        public string Leader;
        public string Relay;
        public string TailcatHost;
        public bool UseTailcat;
        public bool TailcatReady;
        public bool NeoCatAvailable;
        public List<string> Players = new List<string>();
        public List<string> Peers = new List<string>();
        Dictionary<string, string> shared = new Dictionary<string, string>();
        Dictionary<string, string> mine = new Dictionary<string, string>();
        Dictionary<string, string> state = new Dictionary<string, string>();
        List<string> pending = new List<string>();
        ModEventListener? listener;
        bool opened;
        string sentRelay;

        public bool IsLeader => Me.Length > 0 && Leader == Me;
        public void Begin()
        {
            Relay = ""; // Retained compatibility field; NeoCat ignores it.
            listener = ModEvents.Listen(this);
            if (listener != null) listener.Received += Reply;
            Pump();
        }
        public void Pump()
        {
            // Re-opening is idempotent and resynchronizes the handle after level travel or load-order differences.
            if (!opened || Relay != sentRelay)
            {
                sentRelay = Relay;
                ModEvents.Send(this, NeoCatWire.Requests, NeoCatWire.Frame(Unreal.ModName, "open", Relay, "1", "1"));
            }
            if (opened && pending.Count > 0)
            {
                var batch = pending;
                pending = new List<string>();
                foreach (var request in batch) ModEvents.Send(this, NeoCatWire.Requests, request);
            }
        }
        public void LevelStarted() { opened = false; Pump(); }
        void Call(string op, string key, string value)
        {
            var frame = NeoCatWire.Frame(Unreal.ModName, op, "", key, value);
            if (opened) ModEvents.Send(this, NeoCatWire.Requests, frame);
            else if (pending.Count < 512) pending.Add(frame);
            else Log.Write("Net: NeoCat client request queue is full");
        }
        public void Share(string key, string value) { mine[key] = value; Call("share", key, value); }
        public string Shared(string player, string key)
        {
            if (player == Me) return mine.TryGetValue(key, out var own) ? own : "";
            return shared.TryGetValue(player + "\n" + key, out var value) ? value : "";
        }
        public void Send(string channel, string value) => Call("send", channel, value);
        public void SetState(string key, string value) => Call("state", key, value);
        public string State(string key) => state.TryGetValue(key, out var value) ? value : "";
        public void SelfTest(UObject context) => Call("selftest", "", "");

        void Reply(string name, string frame)
        {
            if (name != NeoCatWire.Events) return;
            var parts = frame.Split('\n');
            if (parts.Length != 6 || parts[0] != "1" || NeoCatWire.Decode(parts[1]) != Unreal.ModName) return;
            var op = NeoCatWire.Decode(parts[2]);
            var from = NeoCatWire.Decode(parts[3]);
            var key = NeoCatWire.Decode(parts[4]);
            var value = NeoCatWire.Decode(parts[5]);
            if (op == "O") { opened = true; return; }
            if (op == "V")
            {
                Me = from;
                Players.Clear(); Peers.Clear();
                foreach (var player in key.Split('\t')) if (player.Length > 0) Players.Add(player);
                foreach (var player in value.Split('\t')) if (player.Length > 0) Peers.Add(player);
                return;
            }
            if (op == "C") { TailcatHost = from; TailcatReady = key == "1"; NeoCatAvailable = value == "1"; return; }
            if (op == "L") { Leader = from; return; }
            if (op == "S") { if (from == Me) mine[key] = value; else shared[from + "\n" + key] = value; }
            else if (op == "T") state[key] = value;
            else if (op == "P")
            {
                if (key == "joined" && !Peers.Contains(from)) Peers.Add(from);
                if (key == "left") Peers.Remove(from);
            }
            if (op != "S" && op != "T" && op != "M" && op != "P") return;
            var message = UGameplayStatics.SpawnObject(Unreal.ClassOf<NetMessage>(), this) as NetMessage;
            if (message == null) return;
            message.From = from; message.Key = key; message.Value = value;
            if (op == "M") Received(message);
            else if (op == "S") SharedChanged(message);
            else if (op == "T") StateChanged(message);
            else PeersChanged(message);
        }
    }
}
