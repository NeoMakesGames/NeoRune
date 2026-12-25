using System.Collections.Generic;
using UE.CoreUObject;
using UE.Engine;
using UE.Dungeons;

namespace NeoRune
{
    /// <summary>Scoped native-host spawning and read-only combat observations. Does not simulate damage or invent session IDs.</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public static class NativeEncounters
    {
        public static NativeEncounter? Open(UObject context)
            => NativeWorld.GameplayReady(context) ? World.Spawn(context, Unreal.ClassOf<NativeEncounter>(), new FVector()) as NativeEncounter : null;
    }
    /// <summary>A scoped encounter that spawns and observes game-native enemies on an authoritative (Offline or listen-server) world.</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public class NativeEncounter : AActor
    {
        public string Problem;
        public bool Started;
        public bool Closed;
        public int Defeated;
        public int Initialized;
        public int TargetingReady;
        public bool Blocked;
        public event TimerEvent Changed;
        public List<NativeEnemySpawn> Requests = new List<NativeEnemySpawn>();
        List<string> ids = new List<string>();
        List<string> types = new List<string>();
        List<FVector> points = new List<FVector>();
        string previous;
        double nextTick;
        public int Count => ids.Count;
        public bool Cleared => Started && !Closed && !Blocked && Count > 0 && Defeated == Count;
        public bool Add(string id, string nativeType, FVector worldFeet)
        {
            if (Started || Closed || ids.Count >= 8 || !Maps.ContentName(id) || id.Length > 32 || ids.Contains(id) ||
                !NativeCombatWire.Tag(nativeType) || !nativeType.StartsWith("SW.Mob.") || !CombatWire.InWorld(worldFeet)) return false;
            ids.Add(id); types.Add(nativeType); points.Add(worldFeet); return true;
        }
        public bool Start()
        {
            if (Started || Closed || Count == 0 || !NativeWorld.GameplayReady(this)) { Problem = "Need an unused encounter and an initialized native Offline host"; return false; }
            // Preflight every authored position before issuing even the first spawn request.
            var floors = new List<FVector>();
            for (int i = 0; i < points.Count; i++)
            {
                if (!NativeGround.Reachable(this, points[i], out var floor, out var error)) { Problem = ids[i] + ": " + error; return false; }
                floors.Add(floor);
            }
            Started = true;
            for (int i = 0; i < floors.Count; i++)
            {
                var request = NativeWorld.SpawnGroundedEnemy(this, types[i], floors[i]);
                if (request == null) { Blocked = true; Problem = "A native spawn was refused; clear this encounter before another attempt"; break; }
                Requests.Add(request);
            }
            return Requests.Count == Count;
        }
        public override void ReceiveTick(float delta)
        {
            if (!Started || Closed || World.RealTime(this) < nextTick) return;
            nextTick = World.RealTime(this) + .1;
            Initialized = 0; Defeated = 0; TargetingReady = 0;
            var hero = World.Player(this) as APlayerCharacter;
            foreach (var request in Requests)
            {
                if (request.Initialized) Initialized++;
                var observer = request.Observation;
                var mob = request.Entity;
                if (hero != null && mob != null && UKismetSystemLibrary.IsValid(mob) && mob.IsHostileTowards(hero) && hero.IsHostileTowards(mob) && mob.IsTargetable() && mob.GetController() != null) TargetingReady++;
                if (observer != null && observer.Dead) Defeated++;
                else if ((request.Finished && request.Entity == null) || (observer != null && observer.Missing))
                { Blocked = true; Problem = "Native spawn failed or disappeared without a confirmed death; no automatic retry or kill credit"; }
            }
            if (!Blocked) Problem = Cleared ? "Native encounter cleared; normal native drops are unchanged" : Initialized < Count ? "Waiting for native spawn/type/health" : TargetingReady < Count ? "Native targeting is not ready: neutral/unregistered actor or missing controller. Health setup alone is not combat readiness" : "Native targeting prerequisites present; verify real attacks, damage and death";
            var status = Initialized + "/" + Count + ":" + TargetingReady + ":" + Defeated + ":" + Blocked + ":" + Problem;
            if (status != previous) { previous = status; Changed(); }
        }
        public void Report()
        {
            Log.Write("NativeEncounter: initialized=" + Initialized + "/" + Count + " confirmed deaths=" + Defeated + " blocked=" + Blocked + " " + Problem);
            for (int i = 0; i < Requests.Count; i++)
            {
                var request = Requests[i]; var actor = request.Entity; var observer = request.Observation;
                if (actor == null || !UKismetSystemLibrary.IsValid(actor))
                { Log.Write("NativeEncounter: " + ids[i] + " missing; ended=" + (observer != null && observer.Ended) + " reason=" + (observer != null && observer.Ended ? (int)observer.EndReason : -1) + " confirmed=" + (observer != null && observer.Dead)); continue; }
                var at = actor.K2_GetActorLocation(); var velocity = actor.GetVelocity();
                var hero = World.Player(this) as APlayerCharacter;
                Log.Write("NativeEncounter: targeting=" + actor.IsTargetable() + " heroHostile=" + (hero != null && hero.IsHostileTowards(actor)) + " ascSpawned=" + (actor.AbilitySystemComponent != null && actor.AbilitySystemComponent.HasSpawned) + " instigator=" + UKismetSystemLibrary.GetObjectName(actor.GetInstigator()) + " cachedType=" + actor.TypeInfo.TypeTag.TagName.ToString());
                Log.Write($"NativeEncounter: {ids[i]} type={types[i]} uid={NativeEnemies.Id(actor)} controller={UKismetSystemLibrary.GetObjectName(actor.GetController())} hostile={actor.IsHostileTowards(World.Player(this) as APlayerCharacter)} pos={at.X},{at.Y},{at.Z} speed={CombatWire.Distance(velocity, new FVector())} health={(observer != null ? observer.Health : -1)}/{(observer != null ? observer.MaxHealth : -1)} known={(observer != null && observer.KnownHealth)} depleted={(observer != null && observer.Depleted)}");
            }
        }
        /// <summary>Only actors created by these requests are removed. This is cancellation, never death credit.</summary>
        public void Close()
        {
            if (Closed) return;
            Closed = true;
            foreach (var request in Requests)
            {
                if (UKismetSystemLibrary.IsValid(request)) request.Cancel();
            }
            Requests.Clear();
        }
        protected override void ReceiveEndPlay(EEndPlayReason reason) => Close();
    }
}
