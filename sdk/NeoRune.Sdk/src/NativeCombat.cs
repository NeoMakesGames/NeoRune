using System.Collections.Generic;
using UE.CoreUObject;
using UE.Engine;
using UE.Dungeons;

namespace NeoRune
{
    /// <summary>Ties existing, game-owned enemies to authored level progression. It never creates or damages game actors.</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public static class NativeCombat
    {
        /// <summary>Bind existing server-owned enemies to authored progression. Never creates or damages game actors.</summary>
        public static NativeCombatSession? Open(UObject context, string id)
        {
            if (!Maps.ContentName(id) || id.Length > 24) return null;
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<NativeCombatSession>(), out var actors);
            foreach (var actor in actors) if (actor is NativeCombatSession current && current.Id == id) return current;
            var session = World.Spawn(context, Unreal.ClassOf<NativeCombatSession>(), new FVector()) as NativeCombatSession;
            if (session == null) return null;
            if (!session.Begin(id)) { session.K2_DestroyActor(); return null; }
            return session;
        }
    }
    /// <summary>A group of live, game-owned enemies that counts as cleared once each one's real health is depleted and the game destroys it. Read <c>Problem</c> when a call returns false.</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public class NativeCombatSession : AActor
    {
        public string Id;
        public string Scope;
        public string Epoch;
        public string Problem;
        public string Appearance;
        public int Count;
        public int Defeated;
        public event TimerEvent Changed;
        public NetSession? Network;
        List<string> ids = new List<string>();
        List<string> deaths = new List<string>();
        Dictionary<string, NativeEnemy> observers = new Dictionary<string, NativeEnemy>();
        Dictionary<string, NativeEnemyView> views = new Dictionary<string, NativeEnemyView>();
        List<NativeEnemy> pendingObservers = new List<NativeEnemy>();
        string pendingDescriptor;
        string loaded;
        double nextTick;
        double nextResolve;
        double nextReport;
        bool notificationPending;
        public bool Cleared => Count > 0 && Defeated == Count;
        public bool Begin(string id)
        {
            Id = id; Scope = ""; Epoch = ""; loaded = ""; Appearance = ""; Problem = "";
            Network = Net.Start(this);
            if (Network == null) return false;
            Network.StateChanged += State;
            return true;
        }
        /// <summary>The elected peer selects live, game-owned hostile mobs. Scope should be the current native-level epoch.</summary>
        public bool Bind(List<AMobCharacter> mobs, string scope)
        {
            if (Network == null || !Network.IsLeader || Count != 0 || !Maps.ContentName(scope) || scope.Length > 80 || mobs.Count == 0 || mobs.Count > 8)
            { Problem = "Need an unused encounter, a valid level scope, and 1-8 enemies selected by the NeoCat leader"; return false; }
            var hero = World.Player(this) as APlayerCharacter;
            if (hero == null) return false;
            var selected = new List<string>();
            var candidates = new List<NativeEnemy>();
            bool valid = true;
            foreach (var mob in mobs)
            {
                if (!NativeEnemies.IsGameOwned(this, mob) || !mob.IsHostileTowards(hero)) { valid = false; break; }
                var observer = NativeEnemies.Watch(this, mob);
                if (observer == null) { valid = false; break; }
                candidates.Add(observer);
                if (!observer.KnownHealth || observer.Health <= 0 || selected.Contains(observer.Id)) { valid = false; break; }
                selected.Add(observer.Id);
            }
            if (!valid) { foreach (var observer in candidates) observer.K2_DestroyActor(); Problem = "Enemy lacks a live native health attribute, unique replicated ID, or hostile server-owned actor"; return false; }
            var epoch = $"{UKismetMathLibrary.RandomInteger(2147483647)}-{UKismetMathLibrary.RandomInteger(2147483647)}";
            ReleasePending(); pendingObservers = candidates;
            pendingDescriptor = "1|" + scope + "|" + epoch + "|" + string.Join(",", selected);
            Network.SetState("native.fight." + Id, pendingDescriptor);
            return true;
        }
        /// <summary>Optional shared skin; the underlying actor, health, movement, targeting and loot stay native.</summary>
        public bool SetAppearance(string model)
        {
            if (Network == null || !Network.IsLeader || Count == 0 || (model.Length > 0 && !Maps.ContentName(model))) return false;
            if (model.Length > 0 && Models.Data(model) == null) return false;
            Network.SetState("native.skin." + Id, Scope + "|" + Epoch + "|" + model); return true;
        }
        public void Stop()
        {
            if (Network != null && Network.IsLeader) Network.SetState("native.fight." + Id, "");
            Cleanup();
            ReleasePending();
        }
        void State(NetMessage message)
        {
            if (Network == null || message.From != Network.Leader) return;
            if (message.Key == "native.fight." + Id) Activate(message.Value);
            else if (message.Key == "native.skin." + Id) Skin(message.Value);
            else if (message.Key.StartsWith("native.dead." + Id + "."))
            {
                var index = message.Key.Substring(("native.dead." + Id + ".").Length);
                if (CombatWire.Integer(index)) Death(int.Parse(index), message.Value);
            }
        }
        void Activate(string value)
        {
            if (value == loaded) return;
            if (value.Length == 0) { Cleanup(); loaded = ""; return; }
            if (World.Player(this) is not APlayerCharacter) return;
            var p = value.Split('|');
            if (p.Length != 4 || p[0] != "1" || !Maps.ContentName(p[1]) || p[1].Length > 80 || !Maps.ContentName(p[2]) || p[2].Length > 40) return;
            var names = p[3].Split(',');
            if (names.Length == 0 || names.Length > 8) return;
            var unique = new List<string>();
            foreach (var name in names) { if (!NativeCombatWire.Id(name) || name == "0" || unique.Contains(name)) return; unique.Add(name); }
            Cleanup(); loaded = value; Scope = p[1]; Epoch = p[2]; ids = unique; Count = ids.Count; Defeated = 0;
            if (pendingDescriptor == value)
            {
                foreach (var observer in pendingObservers) observers[observer.Id] = observer;
                pendingObservers.Clear(); pendingDescriptor = "";
            }
            else ReleasePending();
            if (Network != null)
            {
                for (int i = 0; i < ids.Count; i++) Death(i, Network.State("native.dead." + Id + "." + i));
                Skin(Network.State("native.skin." + Id));
            }
            notificationPending = true;
            Log.Write("NativeCombat: bound " + Count + " native session IDs; normal game damage/loot retained. IDs and health still need two-PC verification.");
        }
        void Death(int index, string value)
        {
            if (index < 0 || index >= ids.Count || value != Scope + "|" + Epoch + "|" + ids[index] || deaths.Contains(ids[index])) return;
            deaths.Add(ids[index]); Defeated = deaths.Count; notificationPending = true;
            Log.Write("NativeCombat: peer-recorded native death " + Defeated + "/" + Count + " id=" + ids[index]);
        }
        void Skin(string value)
        {
            var p = value.Split('|');
            if (Count == 0 || p.Length != 3 || p[0] != Scope || p[1] != Epoch || (p[2].Length > 0 && !Maps.ContentName(p[2])) || p[2] == Appearance) return;
            foreach (var pair in views) if (UKismetSystemLibrary.IsValid(pair.Value)) pair.Value.K2_DestroyActor();
            views.Clear(); Appearance = p[2]; notificationPending = true;
        }
        public override void ReceiveTick(float delta)
        {
            if (Network == null || World.RealTime(this) < nextTick) return;
            nextTick = World.RealTime(this) + .1;
            var descriptor = Network.State("native.fight." + Id);
            if (descriptor != loaded) Activate(descriptor);
            // Also poll death certificates and the shared skin: a peer (including the leader itself)
            // may not receive a state-change event for a value it already holds. Both calls are idempotent.
            if (Count > 0)
            {
                for (int i = 0; i < ids.Count; i++) if (!deaths.Contains(ids[i])) Death(i, Network.State("native.dead." + Id + "." + i));
                Skin(Network.State("native.skin." + Id));
            }
            bool resolve = World.RealTime(this) >= nextResolve;
            if (resolve) nextResolve = World.RealTime(this) + .5;
            int missing = 0; int depleted = 0;
            for (int i = 0; i < ids.Count; i++)
            {
                var id = ids[i];
                if (deaths.Contains(id)) continue;
                observers.TryGetValue(id, out var observer);
                if ((observer == null || !UKismetSystemLibrary.IsValid(observer) || observer.Missing) && resolve)
                {
                    var mob = NativeEnemies.Find(this, id);
                    if (mob != null)
                    {
                        if (observer != null && UKismetSystemLibrary.IsValid(observer)) observer.K2_DestroyActor();
                        observer = NativeEnemies.Watch(this, mob);
                    }
                    if (observer != null) observers[id] = observer;
                }
                if (observer == null || !UKismetSystemLibrary.IsValid(observer)) { missing++; continue; }
                if (observer.Dead && Network.IsLeader)
                {
                    // Only the read-only native observer can establish this transition, not a client damage claim.
                    var certificate = Scope + "|" + Epoch + "|" + id;
                    if (Network.State("native.dead." + Id + "." + i) != certificate) Network.SetState("native.dead." + Id + "." + i, certificate);
                    Death(i, certificate);
                    continue;
                }
                if (observer.Missing || !observer.KnownHealth) { missing++; continue; }
                if (observer.Depleted) depleted++;
                if (views.TryGetValue(id, out var oldView) && (!UKismetSystemLibrary.IsValid(oldView) || oldView.Entity != observer.Entity))
                { if (UKismetSystemLibrary.IsValid(oldView)) oldView.K2_DestroyActor(); views.Remove(id); }
                if (Appearance.Length > 0 && observer.Entity != null && !views.ContainsKey(id))
                {
                    var view = NativeEnemies.AttachView(this, observer.Entity, Appearance);
                    if (view != null) views[id] = view;
                }
            }
            if (Count > 0) Problem = Cleared ? "Native encounter cleared" : missing > 0 ? "Waiting for native actors/health; absence is not death" : depleted > 0 ? "Native health depleted; waiting for native destruction confirmation" : "Native combat active; use normal equipment and abilities";
            if (Count > 0 && Network.Players.Count > 0 && Network.TailcatReady && World.RealTime(this) >= nextReport)
            {
                nextReport = World.RealTime(this) + 1;
                var summary = Scope + "|" + Epoch;
                foreach (var id in ids)
                {
                    if (observers.TryGetValue(id, out var observer) && UKismetSystemLibrary.IsValid(observer))
                        summary += $";{id}={observer.Health}/{observer.MaxHealth},known={observer.KnownHealth},dead={observer.Dead},missing={observer.Missing}";
                    else summary += ";" + id + "=unobserved";
                }
                Network.Share("native.obs." + Id, summary);
            }
            if (notificationPending) { notificationPending = false; Changed(); }
        }
        public void Report()
        {
            Log.Write("NativeCombat: " + Id + " scope=" + Scope + " fight=" + Epoch + " native deaths=" + Defeated + "/" + Count);
            foreach (var id in ids)
            {
                if (observers.TryGetValue(id, out var observer) && UKismetSystemLibrary.IsValid(observer))
                    Log.Write($"NativeCombat: id={id} health={observer.Health}/{observer.MaxHealth} known={observer.KnownHealth} seenAlive={observer.SeenAlive} dead={observer.Dead} missing={observer.Missing}");
                else Log.Write("NativeCombat: id=" + id + " not observed locally; death certificate=" + deaths.Contains(id));
            }
            if (Network != null) foreach (var peer in Network.Players) Log.Write("NativeCombat: " + peer + " observation: " + Network.Shared(peer, "native.obs." + Id));
        }
        void Cleanup()
        {
            foreach (var pair in views) if (UKismetSystemLibrary.IsValid(pair.Value)) pair.Value.K2_DestroyActor(); views.Clear();
            foreach (var pair in observers) if (UKismetSystemLibrary.IsValid(pair.Value)) pair.Value.K2_DestroyActor(); observers.Clear();
            ids.Clear(); deaths.Clear(); Count = 0; Defeated = 0; Scope = ""; Epoch = ""; Appearance = ""; notificationPending = true;
        }
        void ReleasePending()
        {
            foreach (var observer in pendingObservers) if (UKismetSystemLibrary.IsValid(observer)) observer.K2_DestroyActor();
            pendingObservers.Clear(); pendingDescriptor = "";
        }
        protected override void ReceiveEndPlay(EEndPlayReason reason)
        {
            if (Network != null) { if (Network.IsLeader && Count > 0) Network.SetState("native.fight." + Id, ""); Network.StateChanged -= State; }
            Cleanup();
            ReleasePending();
        }
    }
}
