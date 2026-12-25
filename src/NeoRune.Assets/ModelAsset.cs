using System.Numerics;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

namespace NeoRune.Assets;

/// <summary>One mesh part of a model asset: the faces of one bone that use one texture.</summary>
public sealed record ModelAssetMesh(int Bone, int Texture, IReadOnlyList<Vector3> Vertices, IReadOnlyList<Vector3> Normals, IReadOnlyList<Vector2> Uvs, IReadOnlyList<int> Triangles);

/// <summary>One baked animation: frames of every bone's local transform.</summary>
public sealed record ModelAssetAnimation(string Name, float Length, int Loop, IReadOnlyList<(Vector3 Location, Quaternion Rotation, Vector3 Scale)> Frames)
{
    /// <summary>Sounds (Kind 0) and markers (Kind 1) at times in the animation.</summary>
    public IReadOnlyList<(float Time, int Kind, string Value)> Events { get; init; } = Array.Empty<(float, int, string)>();
}

/// <summary>A named point on a bone.</summary>
public sealed record ModelAssetLocator(string Name, int Bone, Vector3 Location, Quaternion Rotation);

/// <summary>A collision box on a bone (centre and rotation relative to the bone, half size).</summary>
public sealed record ModelAssetBox(int Bone, Vector3 Center, Vector3 Extent, Quaternion Rotation);

/// <summary>A model placed by a layout (rotation as pitch, yaw, roll in degrees).</summary>
public sealed record ModelAssetPlacement(string Level, string Model, Vector3 Location, Vector3 PitchYawRoll, Vector3 Scale, bool Solid);

/// <summary>Everything a model asset holds.</summary>
public sealed record ModelAssetData(
    IReadOnlyList<string> BoneNames, IReadOnlyList<int> BoneParents, IReadOnlyList<Vector3> BoneLocations, IReadOnlyList<Quaternion> BoneRotations,
    IReadOnlyList<ModelAssetMesh> Meshes, IReadOnlyList<ModelAssetAnimation> Animations, int TextureCount,
    IReadOnlyList<ModelAssetBox>? Boxes = null, IReadOnlyList<Vector3>? BoneScales = null)
{
    public IReadOnlyList<ModelAssetLocator> Locators { get; init; } = Array.Empty<ModelAssetLocator>();
    /// <summary>Frames of each texture (1 for a still one) and seconds per frame.</summary>
    public IReadOnlyList<int> TextureFrames { get; init; } = Array.Empty<int>();
    public IReadOnlyList<float> TextureFrameSeconds { get; init; } = Array.Empty<float>();
    /// <summary>How each texture is drawn: 0 lit, 1 glowing, 2 cut out where clear, 3 see-through.</summary>
    public IReadOnlyList<int> TextureLooks { get; init; } = Array.Empty<int>();
}

/// <summary>
/// Writes a model as an object asset of the mod's own ModelData class (NeoRune SDK), with one ModelMesh sub-object per
/// mesh part. Plain tagged properties (arrays of vectors, quaternions, numbers): the game loads them as they are, and
/// the SDK hands the arrays straight to ProceduralMeshComponent.
/// </summary>
public static partial class ModelAsset
{
    /// <param name="modRoot">e.g. "/Game/Mods/MyMod": where the mod's ModelData and ModelMesh classes are.</param>
    /// <param name="packageName">e.g. "/Game/Mods/MyMod/Models/hat".</param>
    public static string Write(string directory, string modRoot, string packageName, ModelAssetData data)
    {
        var name = packageName[(packageName.LastIndexOf('/') + 1)..];
        var p = new PackageBuilder(packageName);
        var dataClass = $"{modRoot}/ModelData.ModelData_C";
        var meshClass = $"{modRoot}/ModelMesh.ModelMesh_C";

        var main = new NormalExport
        {
            ObjectName = p.Name(name),
            ClassIndex = p.ImportClass(dataClass),
            SuperIndex = FPackageIndex.FromRawIndex(0),
            TemplateIndex = p.ImportDefaultObject(dataClass),
            OuterIndex = FPackageIndex.FromRawIndex(0),
            ObjectFlags = EObjectFlags.RF_Public | EObjectFlags.RF_Standalone | EObjectFlags.RF_Transactional,
            Data = new(),
            Extras = System.Array.Empty<byte>(),   // nothing after the tagged properties (4 bytes here crashed the game: "Serial size mismatch")
            bIsAsset = true,
        };
        var mainIndex = p.AddExport(main);

        var meshRefs = new List<FPackageIndex>();
        for (int i = 0; i < data.Meshes.Count; i++)
        {
            var m = data.Meshes[i];
            var export = new NormalExport
            {
                ObjectName = p.Name($"Mesh_{i}"),
                ClassIndex = p.ImportClass(meshClass),
                SuperIndex = FPackageIndex.FromRawIndex(0),
                TemplateIndex = p.ImportDefaultObject(meshClass),
                OuterIndex = mainIndex,
                ObjectFlags = EObjectFlags.RF_Public | EObjectFlags.RF_Transactional,
                Data = new()
                {
                    Int(p, "Bone", m.Bone),
                    Int(p, "Texture", m.Texture),
                    Vectors(p, "Vertices", m.Vertices),
                    Vectors(p, "Normals", m.Normals),
                    Vector2s(p, "Uvs", m.Uvs),
                    Ints(p, "Triangles", m.Triangles),
                },
                Extras = System.Array.Empty<byte>(),
            };
            meshRefs.Add(p.AddExport(export));
        }

        var frameLocations = new List<Vector3>();
        var frameRotations = new List<Quaternion>();
        var frameScales = new List<Vector3>();
        var firsts = new List<int>();
        var counts = new List<int>();
        foreach (var a in data.Animations)
        {
            firsts.Add(frameLocations.Count / Math.Max(1, data.BoneNames.Count));
            counts.Add(a.Frames.Count / Math.Max(1, data.BoneNames.Count));
            foreach (var f in a.Frames) { frameLocations.Add(f.Location); frameRotations.Add(f.Rotation); frameScales.Add(f.Scale); }
        }
        var (meshPackage, meshName) = PackageBuilder.Split(meshClass);
        main.Data.AddRange(new PropertyData[]
        {
            Strings(p, "BoneNames", data.BoneNames),
            Ints(p, "BoneParents", data.BoneParents),
            Vectors(p, "BoneLocations", data.BoneLocations),
            Quats(p, "BoneRotations", data.BoneRotations),
            Vectors(p, "BoneScales", data.BoneScales ?? data.BoneNames.Select(_ => Vector3.One).ToList()),
            new ArrayPropertyData(p.Name("Meshes"))
            {
                ArrayType = p.Name("ObjectProperty"),
                Value = meshRefs.Select(r => (PropertyData)new ObjectPropertyData(p.Name("Meshes")) { Value = r }).ToArray(),
                PropertyTypeName = p.TypeName(("ArrayProperty", 1), ("ObjectProperty", 1), (meshName, 1), (meshPackage, 0)),
            },
            Int(p, "TextureCount", data.TextureCount),
            Strings(p, "AnimNames", data.Animations.Select(a => a.Name).ToList()),
            Floats(p, "AnimLengths", data.Animations.Select(a => a.Length).ToList()),
            Ints(p, "AnimLoops", data.Animations.Select(a => a.Loop).ToList()),
            Ints(p, "AnimFirstFrames", firsts),
            Ints(p, "AnimFrameCounts", counts),
            Vectors(p, "FrameLocations", frameLocations),
            Quats(p, "FrameRotations", frameRotations),
            Vectors(p, "FrameScales", frameScales),
        });
        var events = data.Animations.SelectMany((a, i) => a.Events.Select(e => (Anim: i, e.Time, e.Kind, e.Value))).ToList();
        main.Data.AddRange(new PropertyData[]
        {
            Ints(p, "TextureFrames", data.TextureFrames),
            Floats(p, "TextureFrameSeconds", data.TextureFrameSeconds),
            Ints(p, "TextureLooks", data.TextureLooks),
            Strings(p, "LocatorNames", data.Locators.Select(l => l.Name).ToList()),
            Ints(p, "LocatorBones", data.Locators.Select(l => l.Bone).ToList()),
            Vectors(p, "LocatorLocations", data.Locators.Select(l => l.Location)),
            Quats(p, "LocatorRotations", data.Locators.Select(l => l.Rotation)),
            Ints(p, "EventAnims", events.Select(e => e.Anim).ToList()),
            Floats(p, "EventTimes", events.Select(e => e.Time).ToList()),
            Ints(p, "EventKinds", events.Select(e => e.Kind).ToList()),
            Strings(p, "EventValues", events.Select(e => e.Value).ToList()),
        });
        var boxes = data.Boxes ?? Array.Empty<ModelAssetBox>();
        if (boxes.Count > 0)
            main.Data.AddRange(new PropertyData[]
            {
                Ints(p, "BoxBones", boxes.Select(b => b.Bone).ToList()),
                Vectors(p, "BoxCenters", boxes.Select(b => b.Center)),
                Vectors(p, "BoxExtents", boxes.Select(b => b.Extent)),
                Quats(p, "BoxRotations", boxes.Select(b => b.Rotation)),
            });
        return p.Write(directory, name);
    }

    /// <summary>
    /// Writes the mod's layouts (every Layouts/*.json, one entry per placed model) as one object asset of the mod's
    /// LayoutData class (NeoRune SDK).
    /// </summary>
    public static string WriteLayouts(string directory, string modRoot, string packageName, IReadOnlyList<ModelAssetPlacement> props)
    {
        var name = packageName[(packageName.LastIndexOf('/') + 1)..];
        var p = new PackageBuilder(packageName);
        var dataClass = $"{modRoot}/LayoutData.LayoutData_C";
        var main = new NormalExport
        {
            ObjectName = p.Name(name),
            ClassIndex = p.ImportClass(dataClass),
            SuperIndex = FPackageIndex.FromRawIndex(0),
            TemplateIndex = p.ImportDefaultObject(dataClass),
            OuterIndex = FPackageIndex.FromRawIndex(0),
            ObjectFlags = EObjectFlags.RF_Public | EObjectFlags.RF_Standalone | EObjectFlags.RF_Transactional,
            Data = new()
            {
                Strings(p, "Levels", props.Select(x => x.Level).ToList()),
                Strings(p, "Models", props.Select(x => x.Model).ToList()),
                Vectors(p, "Locations", props.Select(x => x.Location)),
                Vectors(p, "Rotations", props.Select(x => x.PitchYawRoll)),
                Vectors(p, "Scales", props.Select(x => x.Scale)),
                Ints(p, "Solid", props.Select(x => x.Solid ? 1 : 0).ToList()),
            },
            Extras = System.Array.Empty<byte>(),
            bIsAsset = true,
        };
        p.AddExport(main);
        return p.Write(directory, name);
    }

    static IntPropertyData Int(PackageBuilder p, string name, int value) =>
        new(p.Name(name)) { Value = value, PropertyTypeName = p.TypeName(("IntProperty", 0)) };

    static ArrayPropertyData Ints(PackageBuilder p, string name, IReadOnlyList<int> values) => new(p.Name(name))
    {
        ArrayType = p.Name("IntProperty"),
        Value = values.Select(v => (PropertyData)new IntPropertyData(p.Name(name)) { Value = v }).ToArray(),
        PropertyTypeName = p.TypeName(("ArrayProperty", 1), ("IntProperty", 0)),
    };

    static ArrayPropertyData Floats(PackageBuilder p, string name, IReadOnlyList<float> values) => new(p.Name(name))
    {
        ArrayType = p.Name("FloatProperty"),
        Value = values.Select(v => (PropertyData)new FloatPropertyData(p.Name(name)) { Value = v }).ToArray(),
        PropertyTypeName = p.TypeName(("ArrayProperty", 1), ("FloatProperty", 0)),
    };

    static ArrayPropertyData Strings(PackageBuilder p, string name, IReadOnlyList<string> values) => new(p.Name(name))
    {
        ArrayType = p.Name("StrProperty"),
        Value = values.Select(v => (PropertyData)new StrPropertyData(p.Name(name)) { Value = new FString(v) }).ToArray(),
        PropertyTypeName = p.TypeName(("ArrayProperty", 1), ("StrProperty", 0)),
    };

    static ArrayPropertyData Structs(PackageBuilder p, string name, string structName, IEnumerable<PropertyData> values)
    {
        var typeName = p.TypeName(("ArrayProperty", 1), ("StructProperty", 1), (structName, 1), (PackageBuilder.CoreUObject, 0));
        return new ArrayPropertyData(p.Name(name))
        {
            ArrayType = p.Name("StructProperty"),
            Value = values.Select(v => (PropertyData)new StructPropertyData(p.Name(name), p.Name(structName)) { Value = new() { v }, PropertyTypeName = typeName.GetParameter(0) }).ToArray(),
            DummyStruct = new StructPropertyData(p.Name(name), p.Name(structName)),
            PropertyTypeName = typeName,
        };
    }

    static ArrayPropertyData Vectors(PackageBuilder p, string name, IEnumerable<Vector3> values) =>
        Structs(p, name, "Vector", values.Select(v => (PropertyData)new VectorPropertyData(p.Name(name)) { Value = new FVector(v.X, v.Y, v.Z) }));

    static ArrayPropertyData Vector2s(PackageBuilder p, string name, IEnumerable<Vector2> values) =>
        Structs(p, name, "Vector2D", values.Select(v => (PropertyData)new Vector2DPropertyData(p.Name(name)) { Value = new FVector2D(v.X, v.Y) }));

    static ArrayPropertyData Quats(PackageBuilder p, string name, IEnumerable<Quaternion> values) =>
        Structs(p, name, "Quat", values.Select(q => (PropertyData)new QuatPropertyData(p.Name(name)) { Value = new FQuat(q.X, q.Y, q.Z, q.W) }));
}
