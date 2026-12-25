using UE.CoreUObject;
using UE.Engine;
using UE.NavigationSystem;

namespace NeoRune
{
    /// <summary>Bounded native dynamic navigation for loaded, mod-owned rooms. Does not replace the hero or change global navigation settings.</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public static class NativeNavigation
    {
        public static NativeNavRegion? Open(UObject context, MapRoom room, FVector center, FVector extent)
        {
            if (!UKismetSystemLibrary.IsServer(context) || !room.IsReady || !room.Package.StartsWith("/Game/Mods/" + Unreal.ModName + "/") || !CombatWire.InWorld(center) || !CombatWire.InWorld(extent) ||
                extent.X < 100 || extent.Y < 100 || extent.Z < 100 || extent.X > 5000 || extent.Y > 5000 || extent.Z > 2000) return null;
            var nav = UNavigationSystemV1.GetNavigationSystem(context);
            if (nav == null || nav.MainNavData == null || !nav.bSupportRebuilding || nav.MainNavData.RuntimeGeneration != ERuntimeGenerationType.Dynamic)
            { Log.Write("NativeNavigation: this world has no dynamic native navigation builder"); return null; }
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<NativeNavRegion>(), out var regions);
            if (regions.Count >= 8) { Log.Write("NativeNavigation: at most eight room regions"); return null; }
            var region = World.Spawn(context, Unreal.ClassOf<NativeNavRegion>(), center) as NativeNavRegion;
            if (region == null) return null;
            if (!region.Build(room, center, extent)) { region.Close(); return null; }
            return region;
        }
    }

    /// <summary>Owns one bounds volume and invoker. Requests are asynchronous; use Path to verify actual generated navigation.</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public class NativeNavRegion : AActor
    {
        public MapRoom? Room;
        public ANavMeshBoundsVolume? Bounds;
        public bool Closed;
        public string Problem;
        public FVector Center;
        public FVector Extent;
        UNavigationSystemV1? navigation;
        bool invoked;
        public bool Build(MapRoom room, FVector center, FVector extent)
        {
            if (Room != null || Closed || !room.IsReady || !UKismetSystemLibrary.IsServer(this)) return false;
            Room = room; Center = center; Extent = extent;
            navigation = UNavigationSystemV1.GetNavigationSystem(this);
            if (navigation == null) return false;
            var identity = UKismetMathLibrary.MakeTransform(new FVector(), new FRotator(), new FVector { X = 1, Y = 1, Z = 1 });
            var transform = UKismetMathLibrary.MakeTransform(center, new FRotator(), new FVector { X = 1, Y = 1, Z = 1 });
            Bounds = UGameplayStatics.BeginDeferredActorSpawnFromClass(this, Unreal.ClassOf<ANavMeshBoundsVolume>(), transform,
                ESpawnActorCollisionHandlingMethod.AlwaysSpawn, null, ESpawnActorScaleMethod.MultiplyWithRoot) as ANavMeshBoundsVolume;
            if (Bounds == null) return false;
            Bounds.SetOwner(this);
            var box = Bounds.AddComponentByClass(Unreal.ClassOf<UBoxComponent>(), true, identity, false) as UBoxComponent;
            if (box == null) return false;
            box.bCanEverAffectNavigation = false;
            box.SetMobility(EComponentMobility.Movable);
            box.SetCollisionEnabled(ECollisionEnabled.NoCollision);
            box.SetBoxExtent(extent, true);
            Bounds.RootComponent = box;
            // An unbuilt default brush reports a point at the world origin, expanding a distant room's bounds enormously.
            var brush = Bounds.BrushComponent;
            if (brush != null) { brush.K2_DestroyComponent(Bounds); Bounds.BrushComponent = null; }
            UGameplayStatics.FinishSpawningActor(Bounds, transform, ESpawnActorScaleMethod.MultiplyWithRoot);
            if (!Bounds.K2_SetActorLocation(center, false, out _, false)) return false;
            Bounds.GetActorBounds(false, out var actual, out var size, false);
            if (CombatWire.Distance(actual, center) > 1 || CombatWire.Distance(size, extent) > 1)
            { Problem = "Native volume did not retain the requested room bounds"; return false; }
            navigation.OnNavigationBoundsUpdated(Bounds);
            float radius = (float)(extent.X > extent.Y ? extent.X : extent.Y) + 500;
            navigation.RegisterNavigationInvoker(Bounds, radius, radius + 500); invoked = true;
            Problem = "Native navigation requested; wait for complete paths before entering";
            return true;
        }
        public bool Project(FVector requested, out FVector feet)
        {
            feet = requested;
            if (Closed || Room == null || !Room.IsReady || Bounds == null || !UKismetSystemLibrary.IsValid(Bounds) || navigation == null || navigation.MainNavData == null || !Contains(requested)) return false;
            return UNavigationSystemV1.K2_ProjectPointToNavigation(this, requested, out feet, navigation.MainNavData,
                Unreal.ClassOf<UNavigationQueryFilter>(), new FVector { X = 80, Y = 80, Z = 150 }) && Contains(feet) && CombatWire.Distance(requested, feet) <= 160;
        }
        public bool Path(FVector start, FVector end, AActor? agent)
        {
            if (!Project(start, out var a) || !Project(end, out var b) || agent == null) return false;
            var path = UNavigationSystemV1.FindPathToLocationSynchronously(this, a, b, agent, Unreal.ClassOf<UNavigationQueryFilter>());
            if (path == null || !path.IsValid() || path.IsPartial() || path.PathPoints.Count < 2) return false;
            foreach (var point in path.PathPoints) if (!Contains(point)) return false;
            return CombatWire.Distance(path.PathPoints[0], a) <= 160 && CombatWire.Distance(path.PathPoints[path.PathPoints.Count - 1], b) <= 160;
        }
        bool Contains(FVector point)
        {
            if (!CombatWire.InWorld(point)) return false;
            double x = point.X - Center.X; double y = point.Y - Center.Y; double z = point.Z - Center.Z;
            return x >= -Extent.X && x <= Extent.X && y >= -Extent.Y && y <= Extent.Y && z >= -Extent.Z && z <= Extent.Z;
        }
        public override void ReceiveTick(float delta)
        {
            if (!Closed && (Room == null || Room.UnloadRequested || !Room.IsReady)) Close();
        }
        public void Close()
        {
            if (Closed) return;
            Closed = true; Release(); K2_DestroyActor();
        }
        void Release()
        {
            if (invoked && navigation != null && Bounds != null) navigation.UnregisterNavigationInvoker(Bounds);
            invoked = false;
            if (Bounds != null && UKismetSystemLibrary.IsValid(Bounds)) Bounds.K2_DestroyActor();
            Bounds = null;
        }
        protected override void ReceiveEndPlay(EEndPlayReason reason) { Closed = true; Release(); }
    }
}
