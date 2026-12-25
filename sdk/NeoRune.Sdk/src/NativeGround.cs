using UE.CoreUObject;
using UE.Engine;
using UE.Dungeons;
using UE.NavigationSystem;

namespace NeoRune
{
    /// <summary>Native navigation checks for authored landmarks. Does not build navigation or move any actor.</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public static class NativeGround
    {
        /// <summary>Only accept a nearby projected floor and a complete native path from the actual hero.</summary>
        public static bool Reachable(UObject context, FVector requestedFeet, out FVector feet, out string problem)
        {
            feet = requestedFeet; problem = "";
            var hero = NativeControls.LocalHero(context);
            if (hero == null || !CombatWire.InWorld(requestedFeet)) { problem = "Normal possessed hero/input or finite feet point unavailable"; return false; }
            var nav = UNavigationSystemV1.GetNavigationSystem(context);
            if (nav == null || nav.MainNavData == null || UNavigationSystemV1.IsNavigationBeingBuiltOrLocked(context))
            { problem = "Native navigation is missing or still building"; return false; }
            if (!UNavigationSystemV1.K2_ProjectPointToNavigation(context, requestedFeet, out feet, nav.MainNavData,
                Unreal.ClassOf<UNavigationQueryFilter>(), new FVector { X = 80, Y = 80, Z = 150 }) || !CombatWire.InWorld(feet) ||
                CombatWire.Distance(feet, requestedFeet) > 160)
            { problem = "No native walkable floor near the authored point"; return false; }
            var path = UNavigationSystemV1.FindPathToLocationSynchronously(context, NativeControls.Feet(hero), feet, hero, Unreal.ClassOf<UNavigationQueryFilter>());
            if (path == null || !path.IsValid() || path.IsPartial() || path.PathPoints.Count == 0)
            { problem = "No complete native path from the hero to the authored point"; return false; }
            return true;
        }
        /// <summary>Check an authored map's landmarks; a pass is not a new navmesh or native mission registration.</summary>
        public static bool CheckMap(UObject context, MapData data, FTransform origin, out string problem)
        {
            problem = "";
            if (!data.Valid || !data.NativePlayers || data.NavNodes.Count == 0)
            { problem = "A native-player map needs authored navigation landmarks for this check"; return false; }
            for (int i = 0; i < data.NavNodes.Count; i++)
                if (!Reachable(context, UKismetMathLibrary.TransformLocation(origin, data.NavNodes[i]), out _, out var error))
                { problem = "Landmark " + i + ": " + error; return false; }
            return true;
        }
    }
}
