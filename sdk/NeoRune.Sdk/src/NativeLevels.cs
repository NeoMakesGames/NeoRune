using System;
using System.Collections.Generic;
using UE.CoreUObject;
using UE.Engine;
using UE.Dungeons;

namespace NeoRune
{
    /// <summary>Experimental authored regions played by the actual game hero. No possession, teleport or input/camera replacement.</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public static class NativeLevels
    {
        public static NativeLevelSession? Open(UObject context)
        {
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<NativeLevelSession>(), out var existing);
            foreach (var actor in existing) if (actor is NativeLevelSession session) return session;
            var result = World.Spawn(context, Unreal.ClassOf<NativeLevelSession>(), new FVector()) as NativeLevelSession;
            if (result == null) return null;
            if (!result.Begin()) { result.K2_DestroyActor(); return null; }
            return result;
        }
        /// <summary>A real native pawn from the game's player roster, never a NeoCat position proxy.</summary>
        public static APlayerCharacter? Player(UObject context, string name)
        {
            var state = UGameplayStatics.GetGameState(context);
            if (state == null) return null;
            foreach (var entry in state.PlayerArray)
                if (entry != null && entry.GetPlayerName() == name) return entry.GetPawn() as APlayerCharacter;
            return null;
        }
    }
    /// <summary>An authored level region played by the real hero, with ordered proximity goals shared through NeoCat. Listen to <c>Changed</c> and read <c>Progress</c>.</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public class NativeLevelSession : AActor
    {
        public NetSession? Network;
        public ModMap? Map;
        public string Epoch;
        public string Problem;
        public int Progress;
        public event TimerEvent Changed;
        List<string> goals = new List<string>();
        List<FVector> points = new List<FVector>();
        List<float> radii = new List<float>();
        List<NativeCombatSession?> prerequisites = new List<NativeCombatSession?>();
        string loaded;
        double nextCheck;
        public int GoalCount => goals.Count;
        public bool Complete => Map != null && Progress == goals.Count && goals.Count > 0;
        public bool Ready => Network != null && Network.Me.Length > 0 && (Network.Players.Count == 0 ||
            (Network.TailcatReady && Network.Peers.Count == Network.Players.Count));
        public bool Begin()
        {
            Epoch = ""; loaded = ""; Problem = "";
            Network = Net.Start(this);
            if (Network == null) return false;
            Network.StateChanged += State; Network.Received += Message;
            return true;
        }
        /// <summary>Register the same ordered objective contract on every peer before starting. Goals use native pawn proximity.</summary>
        public bool Goal(string id, FVector localPoint, float radius)
            => GoalAfterCombat(id, localPoint, radius, null);
        /// <summary>An objective cannot advance until the named native encounter has cleared in this map's epoch.</summary>
        public bool GoalAfterCombat(string id, FVector localPoint, float radius, NativeCombatSession? combat)
        {
            if (Map != null || goals.Count >= 16 || !Maps.ContentName(id) || id.Length > 24 || goals.Contains(id) ||
                !CombatWire.InWorld(localPoint) || !(radius >= 40 && radius <= 1000)) return false;
            goals.Add(id); points.Add(localPoint); radii.Add(radius); prerequisites.Add(combat); return true;
        }
        string Contract()
        {
            var result = "native2";
            for (int i = 0; i < goals.Count; i++)
            {
                var combat = prerequisites[i];
                result += $";{goals[i]}:{points[i].X}:{points[i].Y}:{points[i].Z}:{radii[i]}:{(combat != null ? combat.Id : "")}";
            }
            return result;
        }
        public bool Start(string name, FVector origin, float yaw)
        {
            if (Network == null || !Ready || Map != null || !CombatWire.InWorld(origin) || !(yaw >= -36000 && yaw <= 36000))
            { Problem = "Waiting for the whole NeoCat roster, or a region is already active"; return false; }
            if (!Network.IsLeader) { Problem = "Ask " + Network.Leader + " to press F6 / place the shared region"; return false; }
            if (World.Player(this) is not APlayerCharacter) { Problem = "The normal game hero is not ready"; return false; }
            var data = Maps.Data(name);
            if (data == null || !data.NativePlayers || data.SpawnIds.Count != 0) { Problem = "Expected a native-player map without mod-owned enemy spawns"; return false; }
            var epoch = $"{UKismetMathLibrary.RandomInteger(2147483647)}-{UKismetMathLibrary.RandomInteger(2147483647)}";
            var descriptor = $"1|{name}|{data.Info[2]}|{epoch}|{origin.X}|{origin.Y}|{origin.Z}|{yaw}|{Contract()}";
            if (descriptor.Length > 3000) { Problem = "Objective contract is too large"; return false; }
            Network.SetState("native.active", descriptor); return true;
        }
        public void Stop()
        {
            if (Network != null)
            {
                if (Network.IsLeader) Network.SetState("native.active", "");
                else Network.Send("native.stop", Epoch);
            }
            Cleanup();
        }
        /// <summary>Request the current objective. The elected peer checks the game's own native pawn position.</summary>
        public bool Interact()
        {
            if (!PeersLoaded() || Network == null || Progress >= goals.Count) return false;
            var request = Epoch + "|" + Progress;
            if (Network.IsLeader) Advance(Network.Me, request); else Network.Send("native.interact", request);
            return true;
        }
        void Advance(string who, string request)
        {
            if (!PeersLoaded() || Network == null || !Network.IsLeader || Map == null || Progress >= goals.Count) return;
            var p = request.Split('|');
            if (p.Length != 2 || p[0] != Epoch || !CombatWire.Integer(p[1]) || int.Parse(p[1]) != Progress) return;
            var combat = prerequisites[Progress];
            if (combat != null && (!UKismetSystemLibrary.IsValid(combat) || combat.Scope != Epoch || !combat.Cleared))
            { Log.Write("NativeLevels: objective denied; its native combat encounter has not cleared in this level epoch"); return; }
            var pawn = NativeLevels.Player(this, who);
            if (pawn == null || !UKismetSystemLibrary.IsValid(pawn) || CombatWire.Distance(pawn.K2_GetActorLocation(), Map.ToWorld(points[Progress])) > radii[Progress])
            { Log.Write("NativeLevels: objective denied; native pawn is outside its interaction radius"); return; }
            Network.SetState("native.progress", Epoch + "|" + (Progress + 1));
        }
        void State(NetMessage message)
        {
            if (Network == null || message.From != Network.Leader) return;
            if (message.Key == "native.active") Activate(message.Value);
            else if (message.Key == "native.progress") RestoreProgress(message.Value);
        }
        void Message(NetMessage message)
        {
            if (Network == null || !Network.Players.Contains(message.From)) return;
            if (message.Key == "native.interact") Advance(message.From, message.Value);
            else if (message.Key == "native.stop" && Network.IsLeader && Map != null && message.Value == Epoch) Stop();
            else if (message.Key == "native.error" && Network.IsLeader && Map != null && message.Value == Epoch) { Problem = "A peer could not load matching region content"; Stop(); }
        }
        void Activate(string value)
        {
            if (value == loaded) return;
            if (value.Length == 0) { Cleanup(); loaded = ""; return; }
            // A late join can receive party state while still in the menu/loading screen.
            if (World.Player(this) is not APlayerCharacter) return;
            var p = value.Split('|');
            if (p.Length != 9 || p[0] != "1" || !Maps.ContentName(p[1]) || p[2].Length != 64 || p[3].Length == 0 || p[3].Length > 40 ||
                !CombatWire.Position(p[4], p[5], p[6]) || !CombatWire.Number(p[7]) || Math.Abs(double.Parse(p[7])) > 36000) return;
            Cleanup(); loaded = value; Epoch = p[3]; Progress = 0;
            UGameplayStatics.GetAllActorsWithTag(this, "NeoRune.ExclusiveEncounter", out var active);
            foreach (var actor in active) if (actor != this && UKismetSystemLibrary.IsValid(actor)) { Fail("Stop the separate-avatar encounter first"); return; }
            var tags = Tags; tags.Add("NeoRune.ExclusiveEncounter"); Tags = tags;
            var data = Maps.Data(p[1]);
            if (data == null || !data.NativePlayers || data.SpawnIds.Count != 0 || data.Info[2] != p[2] || p[8] != Contract())
            { Fail("Region content/objective contract mismatch"); return; }
            Map = Maps.Load(this, p[1], CombatWire.Vector(p[4], p[5], p[6]), (float)double.Parse(p[7]));
            if (Map == null) { Fail("Region geometry could not load in this world"); return; }
            if (Network != null)
            {
                Network.Share("native.ready", Epoch + "|" + data.Info[2]);
                RestoreProgress(Network.State("native.progress"));
            }
            if (Map == null) return;
            Log.Write("NativeLevels: region loaded; normal hero, native camera/input/combat retained. Server collision acceptance is unverified.");
            Changed();
        }
        void RestoreProgress(string value)
        {
            if (Map == null) return;
            var p = value.Split('|');
            if (p.Length != 2 || p[0] != Epoch || !CombatWire.Integer(p[1])) return;
            int progress = int.Parse(p[1]);
            if (progress < Progress || progress > goals.Count) return;
            if (progress != Progress) { Progress = progress; Log.Write("NativeLevels: shared objective " + Progress + "/" + goals.Count); Changed(); }
        }
        bool PeersLoaded()
        {
            if (!Ready || Network == null || Map == null || Map.Data == null) return false;
            foreach (var peer in Network.Players)
                if (Network.Shared(peer, "native.ready") != Epoch + "|" + Map.Data.Info[2]) return false;
            return true;
        }
        public override void ReceiveTick(float delta)
        {
            if (Network == null || World.RealTime(this) < nextCheck) return;
            nextCheck = World.RealTime(this) + .5;
            var descriptor = Network.State("native.active");
            if (descriptor != loaded) Activate(descriptor);
            if (Map == null) return;
            if (!UKismetSystemLibrary.IsValid(Map) || Map.Closed) { Fail("Region geometry was unloaded"); return; }
            RestoreProgress(Network.State("native.progress"));
            Problem = PeersLoaded() ? "Normal hero / native-world authority test" : "Waiting for matching content on all peers";
        }
        void Fail(string reason)
        {
            Problem = reason; Log.Write("NativeLevels: " + reason);
            if (Network != null) { if (Network.IsLeader) Network.SetState("native.active", ""); else Network.Send("native.error", Epoch); }
            Cleanup();
        }
        void Cleanup()
        {
            var tags = Tags; tags.Remove("NeoRune.ExclusiveEncounter"); Tags = tags;
            if (Map != null && UKismetSystemLibrary.IsValid(Map)) Map.Unload(); Map = null;
            if (Network != null) Network.Share("native.ready", "");
        }
        protected override void ReceiveEndPlay(EEndPlayReason reason)
        {
            if (Network != null)
            {
                if (Network.IsLeader && Map != null) Network.SetState("native.active", "");
                Network.StateChanged -= State; Network.Received -= Message;
            }
            Cleanup();
        }
    }
}
