using System.Collections.Generic;
using UE.CoreUObject;
using UE.Engine;

namespace NeoRune
{
    /// <summary>A custom enemy definition from the mod's <c>Enemies</c> folder: its model, stats, animations and rewards.</summary>
    [NeoRuneExperimental("Authored maps and rooms haven't passed in-game testing.")]
    public class EnemyData : UObject
    {
        public List<string> ModelNames;
        public List<float> Stats;
        public List<string> Animations;
        public List<string> Rewards;
        public bool Valid => ModelNames.Count == 1 && Stats.Count == 6 && Animations.Count == 4;
    }
    /// <summary>An authored map from the mod's <c>Maps</c> folder: entry point, props, spawns, navigation and player settings.</summary>
    [NeoRuneExperimental("Authored maps and rooms haven't passed in-game testing.")]
    public class MapData : UObject
    {
        public List<string> Info;
        public List<FVector> Entry;
        public List<string> PropModels;
        public List<FVector> PropLocations;
        public List<FVector> PropRotations;
        public List<FVector> PropScales;
        public List<int> PropSolid;
        public List<float> PlayerStats;
        public List<string> SpawnIds;
        public List<string> SpawnEnemies;
        public List<FVector> SpawnLocations;
        public List<FVector> NavNodes;
        public List<int> NavEdges;
        public bool NativePlayers => Info.Count == 4 && Info[3].Length == 0 && PlayerStats.Count == 0;
        public bool Valid => Info.Count == 4 && (NativePlayers || (Info[3].Length > 0 && PlayerStats.Count == 5)) && Entry.Count == 1 && PropModels.Count <= 4096 && PropLocations.Count == PropModels.Count &&
            PropRotations.Count == PropModels.Count && PropScales.Count == PropModels.Count && PropSolid.Count == PropModels.Count &&
            SpawnIds.Count <= 32 && SpawnEnemies.Count == SpawnIds.Count && SpawnLocations.Count == SpawnIds.Count && NavNodes.Count <= 256 && NavEdges.Count % 2 == 0;
    }
    /// <summary>Authored model maps. Scoped ownership means unloading a map never clears unrelated model placements.</summary>
    [NeoRuneExperimental("Authored maps and rooms haven't passed in-game testing.")]
    public static class Maps
    {
        public static bool ContentName(string name)
        {
            if (name.Length == 0 || name.Length > 100 || name.StartsWith("/") || name.EndsWith("/") || name.Contains("//")) return false;
            for (int i = 0; i < name.Length; i++)
                if (!"abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-/".Contains(name.Substring(i, 1))) return false;
            return true;
        }
        public static MapData? Data(string name)
        {
            if (!ContentName(name)) return null;
            var leaf = name.Substring(name.LastIndexOf("/") + 1);
            var path = $"/Game/Mods/{Unreal.ModName}/Maps/{name}.{leaf}";
            var data = UKismetSystemLibrary.LoadAsset_Blocking(UKismetSystemLibrary.Conv_SoftObjPathToSoftObjRef(UKismetSystemLibrary.MakeSoftObjectPath(path))) as MapData;
            return data != null && data.Valid ? data : null;
        }
        public static EnemyData? Enemy(string name)
        {
            if (!ContentName(name)) return null;
            var leaf = name.Substring(name.LastIndexOf("/") + 1);
            var path = $"/Game/Mods/{Unreal.ModName}/Enemies/{name}.{leaf}";
            var data = UKismetSystemLibrary.LoadAsset_Blocking(UKismetSystemLibrary.Conv_SoftObjPathToSoftObjRef(UKismetSystemLibrary.MakeSoftObjectPath(path))) as EnemyData;
            return data != null && data.Valid ? data : null;
        }
        public static ModMap? Load(UObject context, string name, FVector origin, float yaw)
        {
            var data = Data(name);
            if (data == null) { Log.Write("Maps: missing or invalid map: " + name); return null; }
            var level = World.LevelName(context).ToLower();
            if (data.Info[0] != "*" && data.Info[0].ToLower() != level) { Log.Write("Maps: this map belongs in " + data.Info[0]); return null; }
            var map = World.Spawn(context, Unreal.ClassOf<ModMap>(), origin) as ModMap;
            if (map == null) return null;
            if (!map.Build(name, data, origin, yaw)) { map.Unload(); return null; }
            return map;
        }
    }
    /// <summary>A loaded authored map. It owns the props it placed, and <see cref="Unload"/> removes only those.</summary>
    [NeoRuneExperimental("Authored maps and rooms haven't passed in-game testing.")]
    public class ModMap : AActor
    {
        public string MapName;
        public MapData? Data;
        public FTransform Origin;
        public bool Closed;
        public List<AActor> Owned = new List<AActor>();
        Dictionary<string, ModPropSet> sets = new Dictionary<string, ModPropSet>();
        public bool Build(string name, MapData data, FVector origin, float yaw)
        {
            if (!CombatWire.InWorld(origin) || !(yaw >= -36000 && yaw <= 36000)) return false;
            MapName = name; Data = data;
            Origin = UKismetMathLibrary.MakeTransform(origin, new FRotator { Yaw = yaw }, new FVector { X = 1, Y = 1, Z = 1 });
            if (!CombatWire.InWorld(ToWorld(data.Entry[0]))) return false;
            for (int i = 0; i < data.SpawnLocations.Count; i++) if (!CombatWire.InWorld(ToWorld(data.SpawnLocations[i]))) return false;
            for (int i = 0; i < data.PropModels.Count; i++)
            {
                if (!CombatWire.InWorld(ToWorld(data.PropLocations[i]))) return false;
                var model = data.PropModels[i];
                if (!sets.TryGetValue(model, out var set))
                {
                    var kit = Models.Kit(this, model);
                    if (kit == null) return false;
                    set = World.Spawn(this, Unreal.ClassOf<ModPropSet>(), new FVector()) as ModPropSet;
                    if (set == null) return false;
                    set.OwnedByMap = true; set.Setup(kit); sets[model] = set; Owned.Add(set);
                }
                var r = data.PropRotations[i];
                var local = UKismetMathLibrary.MakeTransform(data.PropLocations[i], new FRotator { Pitch = r.X, Yaw = r.Y, Roll = r.Z }, data.PropScales[i]);
                if (set.Add(UKismetMathLibrary.ComposeTransforms(local, Origin), data.PropSolid[i] == 1) < 0) return false;
            }
            return true;
        }
        public FVector ToWorld(FVector point) => UKismetMathLibrary.TransformLocation(Origin, point);
        public FVector EntryPoint() => Data != null ? ToWorld(Data.Entry[0]) : Origin.Translation;
        public void Unload() { if (!Closed) { Closed = true; Cleanup(); K2_DestroyActor(); } }
        void Cleanup() { foreach (var actor in Owned) if (UKismetSystemLibrary.IsValid(actor)) actor.K2_DestroyActor(); Owned.Clear(); sets.Clear(); }
        protected override void ReceiveEndPlay(EEndPlayReason reason) { Closed = true; Cleanup(); }
    }
}
