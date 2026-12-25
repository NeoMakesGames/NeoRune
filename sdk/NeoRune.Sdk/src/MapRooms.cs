using UE.CoreUObject;
using UE.Engine;

namespace NeoRune
{
    /// <summary>
    /// Load a cooked room by package path at a world transform, including rooms authored in Levels/*.json.
    /// Streaming does not generate navigation or establish co-op authority.
    /// Keep the returned handle and unload it when the room is no longer needed.
    /// </summary>
    [NeoRuneExperimental("Authored maps and rooms haven't passed in-game testing.")]
    public static class MapRooms
    {
        public static MapRoom? LoadMod(UObject context, string name, FVector location, FRotator rotation)
        {
            if (!Maps.ContentName(name)) return null;
            return Load(context, "/Game/Mods/" + Unreal.ModName + "/Levels/" + name, location, rotation);
        }
        /// <summary>Requests asynchronous streaming. Null means the path/request was rejected, not an async load failure.</summary>
        public static MapRoom? Load(UObject context, string package, FVector location, FRotator rotation)
        {
            if (!package.StartsWith("/Game/") || package.Length <= 6 || package.Contains("..") || package.Contains("\\") || package.Contains(".") || package.Contains(":"))
            {
                Log.Write("MapRooms: use a cooked package path such as /Game/Mods/MyMod/Maps/Room, without an extension");
                return null;
            }
            var stream = ULevelStreamingDynamic.LoadLevelInstance(context, package, location, rotation, out var accepted, "", Unreal.ClassOf<ULevelStreamingDynamic>(), false);
            if (!accepted || stream == null) { Log.Write("MapRooms: streaming request rejected: " + package); return null; }
            var room = UGameplayStatics.SpawnObject(Unreal.ClassOf<MapRoom>(), context) as MapRoom;
            if (room == null)
            {
                stream.SetShouldBeVisible(false); stream.SetShouldBeLoaded(false); stream.SetIsRequestingUnloadAndRemoval(true);
                return null;
            }
            room.Stream = stream;
            room.Package = package;
            return room;
        }
    }

    /// <summary>A caller-owned asynchronous room request. Request acceptance does not mean the room is ready.</summary>
    [NeoRuneExperimental("Authored maps and rooms haven't passed in-game testing.")]
    public class MapRoom : UObject
    {
        public string Package;
        public ULevelStreamingDynamic? Stream;
        public bool UnloadRequested;
        public bool IsLoaded => Stream != null && UKismetSystemLibrary.IsValid(Stream) && Stream.IsLevelLoaded();
        public bool IsReady => !UnloadRequested && IsLoaded && Stream != null && Stream.IsLevelVisible();
        /// <summary>True only for an actor whose native outer is this request's loaded level.</summary>
        public bool Owns(AActor actor) => IsLoaded && Stream != null && UKismetSystemLibrary.IsValid(actor) &&
            UKismetSystemLibrary.GetOuterObject(actor) == Stream.GetLoadedLevel();
        /// <summary>Requests removal of only this room. Removal is asynchronous; this does not unload other mods' rooms.</summary>
        public void Unload()
        {
            if (UnloadRequested) return;
            UnloadRequested = true;
            if (Stream == null || !UKismetSystemLibrary.IsValid(Stream)) return;
            Stream.SetShouldBeVisible(false);
            Stream.SetShouldBeLoaded(false);
            Stream.SetIsRequestingUnloadAndRemoval(true);
        }
    }
}
