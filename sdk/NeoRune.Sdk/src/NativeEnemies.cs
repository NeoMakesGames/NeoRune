using System;
using UE.CoreUObject;
using UE.Engine;
using UE.Dungeons;
using UE.SWCoreGameplay;

namespace NeoRune
{
    /// <summary>Appearance bridge for an existing game-owned enemy. Does not fabricate a server entity or replace its loot/AI.</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public static class NativeEnemies
    {
        public static bool IsGameOwned(UObject context, AMobCharacter entity) => UKismetSystemLibrary.IsValid(entity) && entity.bReplicates &&
            (UKismetSystemLibrary.IsServer(context) || entity.GetLocalRole() == ENetRole.ROLE_SimulatedProxy);
        public static string Id(AMobCharacter entity) => ((long)USWTypeComponent.GetSessionUIDFromActor(entity).UID).ToString();
        public static AMobCharacter? Find(UObject context, string id)
        {
            if (!NativeCombatWire.Id(id) || id == "0") return null;
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<AMobCharacter>(), out var actors);
            foreach (var actor in actors)
                if (actor is AMobCharacter mob && IsGameOwned(context, mob) && Id(mob) == id) return mob;
            return null;
        }
        public static NativeEnemy? Watch(UObject context, AMobCharacter entity)
            => Observe(context, entity, false);
        /// <summary>Host-local observation can precede a native session UID. Never use its zero ID as a network identity.</summary>
        public static NativeEnemy? WatchLocal(UObject context, AMobCharacter entity)
            => UKismetSystemLibrary.IsServer(context) ? Observe(context, entity, true) : null;
        static NativeEnemy? Observe(UObject context, AMobCharacter entity, bool local)
        {
            if (!IsGameOwned(context, entity)) return null;
            // Each caller owns its observation handle and can dispose it without breaking another subscriber.
            var result = World.Spawn(context, Unreal.ClassOf<NativeEnemy>(), entity.K2_GetActorLocation()) as NativeEnemy;
            if (result == null) return null;
            if (!(local ? result.BindLocal(entity) : result.Bind(entity))) { result.K2_DestroyActor(); return null; }
            return result;
        }
        public static NativeEnemyView? AttachView(UObject context, AMobCharacter entity, string model)
        {
            if (!UKismetSystemLibrary.IsValid(entity) || !entity.bReplicates) return null;
            // A local actor can have Authority on a client. That does NOT make it server-owned.
            if (!UKismetSystemLibrary.IsServer(context) && entity.GetLocalRole() != ENetRole.ROLE_SimulatedProxy) return null;
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<NativeEnemyView>(), out var views);
            foreach (var actor in views) if (actor is NativeEnemyView existing && existing.Entity == entity) return existing;
            var view = World.Spawn(context, Unreal.ClassOf<NativeEnemyView>(), entity.K2_GetActorLocation()) as NativeEnemyView;
            if (view == null) return null;
            if (!view.Bind(entity, model)) { view.K2_DestroyActor(); return null; }
            return view;
        }
    }
    /// <summary>Shows a mod model on an existing game-owned enemy. The enemy's AI, health and loot stay the game's.</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public class NativeEnemyView : AActor
    {
        public AMobCharacter? Entity;
        ModModel? model;
        bool meshWasVisible;
        bool meshChanged;
        NativeEnemy? combat;
        string animation;
        public bool Bind(AMobCharacter entity, string name)
        {
            if (entity.RootComponent == null) return false;
            Entity = entity;
            model = Models.Spawn(this, name, entity.K2_GetActorLocation());
            if (model == null) return false;
            float feet = entity.CapsuleComponent != null ? entity.CapsuleComponent.GetScaledCapsuleHalfHeight() : 0;
            model.AttachTo(entity.RootComponent, "None", new FVector { Z = -feet });
            combat = NativeEnemies.Watch(this, entity);
            if (entity.Mesh != null) { meshWasVisible = entity.Mesh.IsVisible(); entity.Mesh.SetVisibility(false, false); meshChanged = true; }
            return true;
        }
        public override void ReceiveTick(float delta)
        {
            if (Entity == null || !UKismetSystemLibrary.IsValid(Entity)) { K2_DestroyActor(); return; }
            if (model == null || model.Data == null) return;
            var velocity = Entity.GetVelocity();
            var next = combat != null && (combat.Dead || combat.Depleted) ? "death" : Math.Abs(velocity.X) + Math.Abs(velocity.Y) > 10 ? "walk" : "idle";
            if (next != animation && model.Data.AnimNames.Contains(next)) { animation = next; model.Play(next, next != "death"); }
        }
        protected override void ReceiveEndPlay(EEndPlayReason reason)
        {
            if (model != null && UKismetSystemLibrary.IsValid(model)) model.K2_DestroyActor();
            if (combat != null && UKismetSystemLibrary.IsValid(combat)) combat.K2_DestroyActor();
            if (meshChanged && Entity != null && UKismetSystemLibrary.IsValid(Entity) && Entity.Mesh != null) Entity.Mesh.SetVisibility(meshWasVisible, false);
        }
    }
}
