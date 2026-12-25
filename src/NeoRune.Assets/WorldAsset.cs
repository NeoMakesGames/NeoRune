using UAssetAPI;
using System.Numerics;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.UnrealTypes;

namespace NeoRune.Assets;

// Reuse the versioned tagged-array encoding already used by models/layouts.
public static partial class ModelAsset
{
    public static string WriteEnemy(string directory, string modRoot, string package, string model, IReadOnlyList<float> stats, IReadOnlyList<string> animations, IReadOnlyList<string> rewards)
    {
        var p = new PackageBuilder(package);
        return WriteContent(p, directory, package[(package.LastIndexOf('/') + 1)..], modRoot + "/EnemyData.EnemyData_C", new()
        {
            Strings(p, "ModelNames", new[] { model }), Floats(p, "Stats", stats), Strings(p, "Animations", animations), Strings(p, "Rewards", rewards),
        });
    }
    public static string WriteMap(string directory, string modRoot, string package, IReadOnlyList<ModelAssetPlacement> props,
        string level, string title, Vector3 entry, IReadOnlyList<string> spawnIds, IReadOnlyList<string> enemies, IReadOnlyList<Vector3> spawnLocations,
        IReadOnlyList<Vector3> nodes, IReadOnlyList<int> edges, string digest, string playerModel, IReadOnlyList<float> playerStats)
    {
        var p = new PackageBuilder(package);
        return WriteContent(p, directory, package[(package.LastIndexOf('/') + 1)..], modRoot + "/MapData.MapData_C", new()
        {
            Strings(p, "Info", new[] { level, title, digest, playerModel }), Vectors(p, "Entry", new[] { entry }),
            Strings(p, "PropModels", props.Select(x => x.Model).ToList()),
            Vectors(p, "PropLocations", props.Select(x => x.Location)), Vectors(p, "PropRotations", props.Select(x => x.PitchYawRoll)),
            Vectors(p, "PropScales", props.Select(x => x.Scale)), Ints(p, "PropSolid", props.Select(x => x.Solid ? 1 : 0).ToList()),
            Floats(p, "PlayerStats", playerStats), Strings(p, "SpawnIds", spawnIds), Strings(p, "SpawnEnemies", enemies), Vectors(p, "SpawnLocations", spawnLocations),
            Vectors(p, "NavNodes", nodes), Ints(p, "NavEdges", edges),
        });
    }
    static string WriteContent(PackageBuilder p, string directory, string name, string dataClass, List<UAssetAPI.PropertyTypes.Objects.PropertyData> properties)
    {
        p.AddExport(new NormalExport
        {
            ObjectName = p.Name(name), ClassIndex = p.ImportClass(dataClass), TemplateIndex = p.ImportDefaultObject(dataClass),
            SuperIndex = FPackageIndex.FromRawIndex(0), OuterIndex = FPackageIndex.FromRawIndex(0),
            ObjectFlags = EObjectFlags.RF_Public | EObjectFlags.RF_Standalone | EObjectFlags.RF_Transactional,
            Data = properties, Extras = System.Array.Empty<byte>(), bIsAsset = true,
        });
        return p.Write(directory, name);
    }
}
