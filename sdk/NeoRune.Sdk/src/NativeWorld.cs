using UE.CoreUObject;
using UE.Engine;
using UE.Dungeons;
using UE.GameplayTags;
using UE.SWCoreGameplay;
using UE.CrossplayOSS;
using UE.SpicewoodGAS;
using UE.SWPlayerState;

namespace NeoRune
{
    /// <summary>Checks for, and requests, native enemy spawns. Spawning works only where the game itself has authority (Offline or a listen server).</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public static class NativeWorld
    {
        /// <summary>Engine authority, not NeoCat leader election. Online dedicated-server clients do not qualify.</summary>
        public static bool CanSpawn(UObject context) => UKismetSystemLibrary.IsServer(context) && UGameplayStatics.GetGameMode(context) != null && World.Player(context) is APlayerCharacter;
        public static bool GameplayReady(UObject context)
        {
            var hero = NativeControls.LocalHero(context);
            var state = hero != null ? hero.PlayerState as ABasePlayerState : null;
            return CanSpawn(context) && !UOnlineUtil.IsOnlineGameMode() && hero != null && hero.GetLocalRole() == ENetRole.ROLE_Authority &&
                state != null && state.ActiveCharacterId.Length > 0;
        }
        /// <summary>Spawn above a checked native floor in an initialized Offline/listen world. The game's factory handles collision and AI.</summary>
        public static NativeEnemySpawn? SpawnGroundedEnemy(UObject context, string typeTag, FVector feet)
        {
            if (!GameplayReady(context)) { Log.Write("NativeWorld: load the normal Offline hero before requesting grounded combat"); return null; }
            if (!NativeGround.Reachable(context, feet, out var floor, out var problem)) { Log.Write("NativeWorld: " + problem); return null; }
            // Factory positions are actor centers, navigation positions are feet. Leave space for the native capsule and let gravity settle it.
            floor.Z += 160;
            return SpawnRegisteredEnemy(context, typeTag, floor);
        }
        /// <summary>Use the game's map-spawn marker so its ordinary registration assigns the native UID and cached type.</summary>
        public static NativeEnemySpawn? SpawnRegisteredEnemy(UObject context, string typeTag, FVector position)
        {
            if (!CanSpawn(context) || !NativeCombatWire.Tag(typeTag) || !typeTag.StartsWith("SW.Mob.") || !CombatWire.InWorld(position)) return null;
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<NativeEnemySpawn>(), out var requests);
            if (requests.Count >= 32) return null;
            var request = World.Spawn(context, Unreal.ClassOf<NativeEnemySpawn>(), position) as NativeEnemySpawn;
            if (request == null) return null;
            if (!request.BeginRegistered(typeTag, position)) { request.Cancel(); return null; }
            return request;
        }
        public static void Report(UObject context) => Log.Write("NativeWorld: server=" + UKismetSystemLibrary.IsServer(context) +
            " standalone=" + UKismetSystemLibrary.IsStandalone(context) + " gameMode=" + (UGameplayStatics.GetGameMode(context) != null) +
            " onlineMode=" + UOnlineUtil.IsOnlineGameMode() +
            "; NeoCat leadership does not confer engine authority.");
        /// <summary>Experimental native type-system spawn on a genuinely authoritative world only. Never sends a forged server request.</summary>
        public static NativeEnemySpawn? SpawnEnemy(UObject context, string typeTag, FVector position)
        {
            if (!CanSpawn(context)) { Log.Write("NativeWorld: native spawn refused; this client does not own the game's world. No dummy created."); return null; }
            if (!NativeCombatWire.Tag(typeTag) || !CombatWire.InWorld(position)) return null;
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<NativeEnemySpawn>(), out var pending);
            if (pending.Count >= 32) { Log.Write("NativeWorld: request limit reached; clear completed requests or leave this world before retrying"); return null; }
            var request = World.Spawn(context, Unreal.ClassOf<NativeEnemySpawn>(), position) as NativeEnemySpawn;
            if (request == null) return null;
            if (!request.Begin(typeTag, position)) { request.K2_DestroyActor(); return null; }
            return request;
        }
    }
    /// <summary>Asynchronous request handle. Native spawn acceptance/AI are unverified until an authoritative-world test.</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public class NativeEnemySpawn : AActor
    {
        public AMobCharacter? Entity;
        public bool Finished;
        public bool Initialized;
        public NativeEnemy? Observation;
        public bool CheckDefaultController;
        public bool Cancelled;
        public string NativeId;
        public string Problem;
        public event TimerEvent Changed;
        UActorSpawnResponseObjectDelegates? response;
        double deadline;
        string requestedType;
        bool controllerRequested;
        bool responseObserved;
        AActor? createdActor;
        double initializedAt;
        ASWMapActor? marker;
        UActorSpawnSubsystem? markerSpawner;
        bool registeredRequest;
        public bool BeginRegistered(string typeTag, FVector position)
        {
            if (!NativeWorld.CanSpawn(this)) return false;
            registeredRequest = true; requestedType = typeTag; NativeId = ""; deadline = World.RealTime(this) + 15;
            markerSpawner = USubsystemBlueprintLibrary.GetWorldSubsystem(this, Unreal.ClassOf<UActorSpawnSubsystem>()) as UActorSpawnSubsystem;
            if (markerSpawner == null) { responseObserved = true; Problem = "Native actor spawner unavailable"; return false; }
            markerSpawner.OnActorSpawned += RegisteredSpawned;
            var transform = UKismetMathLibrary.MakeTransform(position, new FRotator(), new FVector { X = 1, Y = 1, Z = 1 });
            marker = UGameplayStatics.BeginDeferredActorSpawnFromClass(this, Unreal.ClassOf<ASWMapActor>(), transform, ESpawnActorCollisionHandlingMethod.AlwaysSpawn, null, ESpawnActorScaleMethod.MultiplyWithRoot) as ASWMapActor;
            if (marker == null) { responseObserved = true; Problem = "Native map marker unavailable"; return false; }
            if (marker.RootComponent == null)
            {
                var identity = UKismetMathLibrary.MakeTransform(new FVector(), new FRotator(), new FVector { X = 1, Y = 1, Z = 1 });
                var root = marker.AddComponentByClass(Unreal.ClassOf<USceneComponent>(), false, identity, false) as USceneComponent;
                if (root == null) { responseObserved = true; Problem = "Native map marker root unavailable"; return false; }
                marker.RootComponent = root;
            }
            marker.TypeTag = new FGameplayTag { TagName = typeTag }; marker.DelaySpawn = false;
            marker.OnEndPlay += MarkerEnded;
            UGameplayStatics.FinishSpawningActor(marker, transform, ESpawnActorScaleMethod.MultiplyWithRoot);
            if (UKismetSystemLibrary.IsValid(marker)) RememberId(marker);
            return true;
        }
        void RememberId(ASWMapActor source)
        {
            var value = ((long)source.SessionUID.UID).ToString();
            if (value != "0" && NativeCombatWire.Id(value)) NativeId = value;
        }
        void MarkerEnded(AActor? actor, EEndPlayReason reason)
        {
            if (actor is ASWMapActor source && source == marker && reason == EEndPlayReason.Destroyed) RememberId(source);
        }
        void RegisteredSpawned(AActor? actor)
        {
            if (!registeredRequest || responseObserved || NativeId.Length == 0 || actor is not AMobCharacter mob ||
                NativeEnemies.Id(mob) != NativeId || USWTypeComponent.GetTypeTagFromActor(mob, true).TagName.ToString() != requestedType) return;
            Spawned(mob);
        }
        public bool Begin(string typeTag, FVector position)
        {
            if (!NativeWorld.CanSpawn(this)) return false;
            var spawner = USubsystemBlueprintLibrary.GetWorldSubsystem(this, Unreal.ClassOf<UActorSpawnSubsystem>()) as UActorSpawnSubsystem;
            if (spawner == null) { Problem = "Native actor spawner unavailable"; return false; }
            response = UGameplayStatics.SpawnObject(Unreal.ClassOf<UActorSpawnResponseObjectDelegates>(), this) as UActorSpawnResponseObjectDelegates;
            if (response == null) return false;
            requestedType = typeTag;
            // The factory resolves the class from the tag but does not set the instance's
            // type. It must be present before native component startup, not after spawning.
            response.OnPostConstruct += Prepare;
            response.OnPreSpawn += Prepare;
            response.OnPostSpawn += Spawned;
            deadline = World.RealTime(this) + 15;
            var transform = UKismetMathLibrary.MakeTransform(position, new FRotator(), new FVector { X = 1, Y = 1, Z = 1 });
            spawner.RequestSpawnActorBP(new FGameplayTag { TagName = typeTag }, transform, EActorSpawnPriority.EPriority_Normal,
                this, null, ESpawnActorCollisionHandlingMethod.AdjustIfPossibleButDontSpawnIfColliding, response, null);
            return true;
        }
        void Prepare(AActor? actor)
        {
            if (actor is not AMobCharacter || !NativeWorld.CanSpawn(this)) return;
            var type = actor.GetComponentByClass(Unreal.ClassOf<USWTypeComponent>()) as USWTypeComponent;
            if (type != null && type.TypeTag.TagName.ToString() != requestedType)
                type.SetTypeTag(new FGameplayTag { TagName = requestedType });
        }
        void Spawned(AActor? actor)
        {
            createdActor = actor;
            Entity = actor as AMobCharacter;
            responseObserved = true;
            Finished = true;
            if (Cancelled) { Cancel(); return; }
            Problem = Entity != null && NativeEnemies.IsGameOwned(this, Entity) ? "Native actor created; waiting for native type/health initialization" : "Native spawn returned an unexpected actor";
            Changed();
        }
        public override void ReceiveTick(float delta)
        {
            if (registeredRequest && !responseObserved && NativeId.Length > 0)
            {
                var found = NativeEnemies.Find(this, NativeId);
                if (found != null) RegisteredSpawned(found);
            }
            if (Cancelled) return;
            var entity = Entity;
            if (Finished && !Initialized && entity != null && UKismetSystemLibrary.IsValid(entity) && NativeEnemies.IsGameOwned(this, entity))
            {
                var type = entity.GetComponentByClass(Unreal.ClassOf<USWTypeComponent>()) as USWTypeComponent;
                var asc = entity.AbilitySystemComponent;
                var health = asc != null ? asc.GetAttributeSet(Unreal.ClassOf<UATR_Health>()) as UATR_Health : null;
                bool typeReady = registeredRequest ? entity.TypeInfo.TypeTag.TagName.ToString() == requestedType &&
                    ((long)entity.TypeInfo.SessionUID.UID).ToString() == NativeId && NativeEnemies.Id(entity) == NativeId && asc != null && asc.HasSpawned : type != null && type.bHasRanSetup;
                if (typeReady && health != null && health.HealthMax.CurrentValue > 0 && health.Health.CurrentValue > 0 && health.Health.CurrentValue <= health.HealthMax.CurrentValue)
                {
                    Initialized = true;
                    initializedAt = World.RealTime(this);
                    Observation = registeredRequest ? NativeEnemies.Watch(this, entity) : NativeEnemies.WatchLocal(this, entity);
                    Problem = "Native type and live health initialized; combat, tracking and persistence still require verification";
                    Changed();
                }
            }
            if (Initialized && CheckDefaultController && !controllerRequested && entity != null && UKismetSystemLibrary.IsValid(entity) &&
                World.RealTime(this) - initializedAt >= .5 && NativeWorld.GameplayReady(this))
            {
                controllerRequested = true;
                if (entity.GetController() == null) entity.SpawnDefaultController();
                Log.Write("NativeWorld: native default AI controller=" + UKismetSystemLibrary.GetObjectName(entity.GetController()));
                Changed();
            }
            if (!Finished && World.RealTime(this) >= deadline)
            { Finished = true; Problem = "No native spawn completion observed; not retried automatically"; Changed(); }
        }
        /// <summary>Cancellation owns only this request's actor. Keep a pending callback alive to clean up a late spawn.</summary>
        public void Cancel()
        {
            Cancelled = true;
            if (marker != null && UKismetSystemLibrary.IsValid(marker)) { RememberId(marker); marker.K2_DestroyActor(); }
            if (Observation != null && UKismetSystemLibrary.IsValid(Observation)) Observation.K2_DestroyActor();
            if (createdActor != null && UKismetSystemLibrary.IsValid(createdActor) && UKismetSystemLibrary.IsServer(this)) createdActor.K2_DestroyActor();
            if (responseObserved) K2_DestroyActor();
        }
        protected override void ReceiveEndPlay(EEndPlayReason reason)
        {
            if (markerSpawner != null) markerSpawner.OnActorSpawned -= RegisteredSpawned;
            if (marker != null && UKismetSystemLibrary.IsValid(marker)) marker.OnEndPlay -= MarkerEnded;
            if (Observation != null && UKismetSystemLibrary.IsValid(Observation)) Observation.K2_DestroyActor();
            if (response == null) return;
            response.OnPostConstruct -= Prepare; response.OnPreSpawn -= Prepare; response.OnPostSpawn -= Spawned;
        }
    }
}
