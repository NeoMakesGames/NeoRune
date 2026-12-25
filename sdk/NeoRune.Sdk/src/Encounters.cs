using System;
using System.Collections.Generic;
using UE.CoreUObject;
using UE.Engine;

namespace NeoRune
{
    /// <summary>Starts NeoCat-hosted encounters on an authored map (<see cref="ModEncounter"/>).</summary>
    [NeoRuneExperimental("NeoCat-hosted encounters with a separate avatar (Crystal Arena) are a prototype.")]
    public static class Encounters
    {
        /// <summary>One encounter controller per mod/level. Co-op uses the separately installed NeoCat library.</summary>
        public static ModEncounter? Open(UObject context, bool coOp)
        {
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<ModEncounter>(), out var existing);
            foreach (var actor in existing) if (actor is ModEncounter current) return current;
            var encounter = World.Spawn(context, Unreal.ClassOf<ModEncounter>(), new FVector()) as ModEncounter;
            if (encounter == null || !encounter.Begin(coOp)) { if (encounter != null) encounter.K2_DestroyActor(); return null; }
            return encounter;
        }
    }
    /// <summary>One encounter on an authored map: the host simulates enemies, health and rewards and shares them with the party through NeoCat. Read <c>Problem</c> when a call returns false, and listen to <c>Cleared</c> for completion.</summary>
    [NeoRuneExperimental("NeoCat-hosted encounters with a separate avatar (Crystal Arena) are a prototype.")]
    public partial class ModEncounter : AActor
    {
        NetSession? net;
        public ModMap? Map;
        public string Epoch;
        public string Problem;
        public string LastDefeatedEnemy;
        public bool Completed;
        public event TimerEvent Cleared;
        /// <summary>Host-only notification. Built-in configured reward claims are handled separately with receipts.</summary>
        public event TimerEvent EnemyDefeated;
        Dictionary<string, CombatBody> players = new Dictionary<string, CombatBody>();
        List<CombatBody> enemies = new List<CombatBody>();
        List<string> defeatNotifications = new List<string>();
        CombatView? view;
        string localName;
        string authority;
        string term;
        string loaded;
        int serial;
        int snapshot;
        double now;
        double nextSnapshot;
        double nextCheckpoint;
        double nextRoster;
        double nextInput;
        double nextHud;
        double nextReady;
        float stepTime;
        bool restoring;
        public string Me => net != null ? net.Me : localName;
        public bool IsHost => net == null || net.IsLeader;
        public bool Ready => net == null || (net.Me.Length > 0 && (net.Players.Count == 0 || (net.TailcatReady && net.Peers.Count == net.Players.Count)));
        public bool Begin(bool coOp)
        {
            Epoch = ""; term = ""; loaded = ""; authority = ""; Problem = "";
            localName = "local";
            var pc = World.PlayerController(this);
            if (pc != null && pc.PlayerState != null) localName = pc.PlayerState.GetPlayerName();
            if (coOp)
            {
                net = Net.Start(this);
                if (net == null) return false;
                net.Received += Message; net.StateChanged += State; net.PeersChanged += Peers;
            }
            return true;
        }
        public bool Start(string map, FVector origin, float yaw)
        {
            if (!CombatWire.InWorld(origin) || !(yaw >= -36000 && yaw <= 36000)) { Problem = "Invalid map origin or rotation"; return false; }
            if (!Ready || Me.Length == 0 || !Maps.ContentName(map)) { Problem = "Waiting for NeoCat and the whole roster"; return false; }
            if (Map != null) { Problem = "Stop the current encounter before starting another"; return false; }
            var data = Maps.Data(map);
            if (data == null) { Problem = "Map definition is missing or invalid"; return false; }
            if (data.NativePlayers) { Problem = "Native-player maps use NativeLevels, not the separate-avatar encounter controller"; return false; }
            if (!IsHost) { net?.Send("nr2.request", $"start|{map}|{origin.X}|{origin.Y}|{origin.Z}|{yaw}"); return true; }
            var epoch = $"{UKismetMathLibrary.RandomInteger(2147483647)}-{UKismetMathLibrary.RandomInteger(2147483647)}";
            var value = $"1|{map}|{data.Info[2]}|{epoch}|{origin.X}|{origin.Y}|{origin.Z}|{yaw}";
            if (net != null) net.SetState("nr2.active", value); else Activate(value);
            return true;
        }
        /// <summary>Requests a party-wide stop. Native game view/input is restored on every participating client.</summary>
        public void Stop()
        {
            if (net == null) { Cleanup(); return; }
            if (IsHost) net.SetState("nr2.active", ""); else { net.Send("nr2.request", "stop"); Cleanup(); loaded = net.State("nr2.active"); }
        }
        void Activate(string value)
        {
            now = World.RealTime(this);
            if (value == loaded) return;
            if (value.Length == 0) { Cleanup(); loaded = ""; return; }
            var p = value.Split('|');
            if (p.Length != 8 || p[0] != "1" || !Maps.ContentName(p[1]) || p[2].Length != 64 || p[3].Length == 0 || p[3].Length > 40 ||
                !CombatWire.Position(p[4], p[5], p[6]) || !CombatWire.Number(p[7]) || Math.Abs(double.Parse(p[7])) > 36000) return;
            Cleanup(); Epoch = p[3]; loaded = value;
            UGameplayStatics.GetAllActorsWithTag(this, "NeoRune.ExclusiveEncounter", out var active);
            foreach (var actor in active) if (actor != this && UKismetSystemLibrary.IsValid(actor)) { Fail("Another mod already owns the encounter view"); return; }
            var tags = Tags; tags.Add("NeoRune.ExclusiveEncounter"); Tags = tags;
            var data = Maps.Data(p[1]);
            if (data == null || data.NativePlayers || data.Info[2] != p[2]) { Fail("Map/content mismatch or incompatible player mode; all peers need identical content"); return; }
            Map = Maps.Load(this, p[1], CombatWire.Vector(p[4], p[5], p[6]), (float)double.Parse(p[7]));
            if (Map == null) { Fail("Map could not be placed in this level"); return; }
            loaded = value; authority = ""; term = ""; serial = 0; snapshot = 0; Completed = false;
            for (int i = 0; i < data.SpawnIds.Count; i++)
            {
                var definition = Maps.Enemy(data.SpawnEnemies[i]);
                if (definition == null) { Fail("Missing enemy definition"); return; }
                var body = World.Spawn(this, Unreal.ClassOf<CombatBody>(), Map.ToWorld(data.SpawnLocations[i])) as CombatBody;
                if (body == null) { Fail("Enemy actor could not be created"); return; }
                if (!body.Build(definition.ModelNames[0], Map.ToWorld(data.SpawnLocations[i]), definition.Stats[0])) { body.K2_DestroyActor(); Fail("Enemy model could not be created"); return; }
                body.Enemy = definition; body.LastSnapshot = -1; enemies.Add(body);
            }
            ReconcilePlayers();
            if (Map == null) return;
            if (net != null)
            {
                restoring = true;
                for (int i = 0; i < enemies.Count; i++) ApplyPose(net.State("nr2.e." + i));
                foreach (var pair in players) ApplyPose(net.State("nr2.p." + CombatWire.Encode(pair.Key)));
                restoring = false;
                net.Share("nr2.ready", Epoch + "|" + data.Info[2]);
                if (net.State("nr2.complete") == Epoch) MarkCleared();
            }
            Problem = "Waiting for peers to load the map";
        }
        void Fail(string problem)
        {
            Problem = problem; Log.Write("Encounters: " + problem);
            if (net != null) { if (IsHost) net.SetState("nr2.active", ""); else net.Send("nr2.error", Epoch); }
            Cleanup();
        }
        void ReconcilePlayers()
        {
            if (Map == null || Map.Data == null || Me.Length == 0) return;
            var names = new List<string> { Me };
            if (net != null) foreach (var peer in net.Players) if (!names.Contains(peer)) names.Add(peer);
            foreach (var name in names)
            {
                if (players.ContainsKey(name)) continue;
                var at = Map.EntryPoint(); at.Y += players.Count * 75;
                var body = World.Spawn(this, Unreal.ClassOf<CombatBody>(), at) as CombatBody;
                if (body == null) { Fail("Player avatar could not be created"); return; }
                if (!body.Build(Map.Data.Info[3], at, Map.Data.PlayerStats[0])) { body.K2_DestroyActor(); Fail("Player model could not be created"); return; }
                body.LastSnapshot = -1; players[name] = body;
                if (name == Me)
                {
                    view = World.Spawn(this, Unreal.ClassOf<CombatView>(), at) as CombatView;
                    if (view == null || !view.Begin(body)) { Fail("Encounter view could not be created"); return; }
                    view.ExitRequested += Stop;
                    if (!IsHost) body.Predict();
                }
            }
            var gone = new List<string>();
            foreach (var pair in players) if (!names.Contains(pair.Key)) { pair.Value.K2_DestroyActor(); gone.Add(pair.Key); }
            foreach (var name in gone) players.Remove(name);
        }
        bool PeersLoaded()
        {
            if (!Ready || Map == null || Map.Data == null) return false;
            if (net != null) foreach (var peer in net.Players) if (net.Shared(peer, "nr2.ready") != Epoch + "|" + Map.Data.Info[2]) return false;
            return true;
        }
        public override void ReceiveTick(float delta)
        {
            now = World.RealTime(this);
            if (Me.Length == 0) return;
            if (Map == null)
            {
                if (net != null && now >= nextReady) { nextReady = now + 1; var current = net.State("nr2.active"); if (current.Length > 0) Activate(current); }
                return;
            }
            if (Map.Closed || !UKismetSystemLibrary.IsValid(Map)) { Cleanup(); return; }
            if (now >= nextRoster) { nextRoster = now + 1; ReconcilePlayers(); view?.HideNativePlayers(); }
            if (Map == null) return;
            foreach (var enemy in enemies) if (!UKismetSystemLibrary.IsValid(enemy) || enemy.Visual == null || !UKismetSystemLibrary.IsValid(enemy.Visual)) { Fail("Encounter entity was removed unexpectedly"); return; }
            foreach (var pair in players) if (!UKismetSystemLibrary.IsValid(pair.Value)) { Fail("Player avatar was removed unexpectedly"); return; }
            UpdateAuthority();
            if (now >= nextHud)
            {
                nextHud = now + .25;
                int alive = 0; foreach (var enemy in enemies) if (enemy.Health > 0) alive++;
                string health = players.TryGetValue(Me, out var self) ? $"{(int)self.Health}/{(int)self.MaxHealth}" : "...";
                view?.Status($"{Map.Data!.Info[1]} {(Completed ? "CLEARED" : "")} | Encounter HP {health} | Enemies {alive}\nWASD move | Mouse attack | Space dodge | F7/Escape exit\n{Problem}");
            }
            if (!PeersLoaded())
            {
                Problem = "Waiting for NeoCat / matching map on all peers";
                foreach (var enemy in enemies) { enemy.AttackTarget = null; if (enemy.Health > 0) enemy.Phase = 0; enemy.LastAttack = now + .25; enemy.Step(0, 0, 0, 0); }
                foreach (var pair in players) { pair.Value.MoveX = 0; pair.Value.MoveY = 0; pair.Value.AttackPressed = false; pair.Value.Step(0, 0, 0, 0); }
                return;
            }
            Problem = "Host: " + authority;
            stepTime += Math.Min(delta, .1f);
            if (stepTime < .025f) return;
            float dt = Math.Min(stepTime, .1f); stepTime = 0;
            LocalInput(dt);
            if (IsHost) HostStep(dt);
        }
        void MarkCleared()
        {
            if (Completed) return;
            Completed = true;
            Log.Write("Encounters: cleared " + (Map != null ? Map.MapName : ""));
            Cleared();
        }
        void Cleanup()
        {
            defeatNotifications.Clear();
            var tags = Tags; tags.Remove("NeoRune.ExclusiveEncounter"); Tags = tags;
            if (view != null && UKismetSystemLibrary.IsValid(view)) view.K2_DestroyActor(); view = null;
            foreach (var body in enemies) if (UKismetSystemLibrary.IsValid(body)) body.K2_DestroyActor(); enemies.Clear();
            foreach (var pair in players) if (UKismetSystemLibrary.IsValid(pair.Value)) pair.Value.K2_DestroyActor(); players.Clear();
            if (Map != null && UKismetSystemLibrary.IsValid(Map)) Map.Unload(); Map = null;
            if (net != null) net.Share("nr2.ready", "");
        }
        protected override void ReceiveEndPlay(EEndPlayReason reason)
        {
            if (net != null)
            {
                if (IsHost && Map != null) net.SetState("nr2.active", "");
                net.Received -= Message; net.StateChanged -= State; net.PeersChanged -= Peers;
            }
            Cleanup();
        }
    }
}
