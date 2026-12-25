using System.Collections.Generic;
using UE.CoreUObject;
using UE.Engine;
using UE.Dungeons;
using UE.AIModule;

namespace NeoRune
{
    /// <summary>Normal locally owned player commands. The game's movement/ability systems retain server validation.</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public static class NativeControls
    {
        public static APlayerCharacter? LocalHero(UObject context)
        {
            var hero = World.Player(context) as APlayerCharacter;
            var controller = World.PlayerController(context) as AGameplayPlayerController;
            if (hero == null || controller == null || !controller.IsLocalController() || controller.K2_GetPawn() != hero ||
                UGameplayStatics.IsGamePaused(context) || !controller.IsPlayerInputEnabled() || controller.IsInputCapturedByUI() || controller.IsInputCapturedByTeleport()) return null;
            return hero;
        }
        /// <summary>Requests native pathfinding to a feet/world point. Acceptance is not arrival or a server acknowledgement.</summary>
        public static EPathFollowingRequestResult MoveTo(UObject context, FVector feetPoint, float radius)
        {
            if (LocalHero(context) == null || !CombatWire.InWorld(feetPoint) || !(radius >= 10 && radius <= 500)) return EPathFollowingRequestResult.Failed;
            var controller = World.PlayerController(context) as AGameplayPlayerController;
            if (controller == null) return EPathFollowingRequestResult.Failed;
            // Keep pathfinding/navigation projection enabled and reject partial paths; never force a position.
            return controller.MoveToLocation(feetPoint, radius, false, true, true, false, null!, false);
        }
        public static void Stop(UObject context)
        {
            if (LocalHero(context) == null) return;
            var controller = World.PlayerController(context) as AGameplayPlayerController;
            if (controller != null) controller.AbortPathFollowing();
        }
        public static FVector Feet(APlayerCharacter hero)
        {
            var result = hero.K2_GetActorLocation();
            if (hero.CapsuleComponent != null) result.Z -= hero.CapsuleComponent.GetScaledCapsuleHalfHeight();
            return result;
        }
        /// <summary>Activates only a currently granted handle on the actual local hero through the normal GAS API.</summary>
        public static bool RequestAbility(UObject context, int handle)
        {
            var hero = LocalHero(context);
            if (hero == null || hero.AbilitySystemComponent == null || handle <= 0) return false;
            var asc = hero.AbilitySystemComponent;
            asc.GetAllAbilities(out var handles);
            foreach (var granted in handles) if (granted.Handle == handle) return asc.TryActivateAbility(granted, true);
            return false;
        }
        /// <summary>Read-only discovery. Never guesses an ability tag or activates abilities while listing.</summary>
        public static void LogAbilities(UObject context)
        {
            var hero = World.Player(context) as APlayerCharacter;
            if (hero == null || hero.AbilitySystemComponent == null) return;
            var lines = new List<string> { "NativeControls: currently granted ability specs (listing only; no activation)" };
            int count = 0;
            foreach (var spec in hero.AbilitySystemComponent.ActivatableAbilities.Items)
            {
                if (count >= 128) { lines.Add("NativeControls: ability listing truncated at 128 specs"); break; }
                count++;
                string tags = "";
                if (spec.Ability != null) foreach (var tag in spec.Ability.AbilityTags.GameplayTags) tags += tag.TagName.ToString() + " ";
                foreach (var tag in spec.DynamicAbilityTags.GameplayTags) tags += tag.TagName.ToString() + " ";
                lines.Add($"NativeControls: handle={spec.Handle.Handle} input={spec.InputID} active={(int)spec.ActiveCount} ability={UKismetSystemLibrary.GetObjectName(spec.Ability)} tags={tags}");
            }
            Log.WriteAll(lines);
        }
    }
}
