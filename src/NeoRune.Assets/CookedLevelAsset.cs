using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

namespace NeoRune.Assets;

public sealed record LevelActorDefinition(string Name, string ClassPath, Vector3 Location);

/// <summary>Original, versioned UE 5.6 streaming world with a native persistent level and placed actors.</summary>
public static class CookedLevelAsset
{
    public static string Write(string directory, string package, IReadOnlyList<LevelActorDefinition> actors)
    {
        if (!package.StartsWith("/Game/Mods/", StringComparison.Ordinal) || package.Split('/').Skip(1).Any(part => part.Length is 0 or > 100 || !part.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) || package.Split('/').Length < 5)
            throw new ArgumentException("Use a mod-owned long package path", nameof(package));
        if (actors.Count > 4096 || actors.Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != actors.Count)
            throw new ArgumentException("Actor names must be unique; at most 4096 actors", nameof(actors));
        foreach (var actor in actors)
            if (actor.Name.Length is 0 or > 100 || actor.Name.Equals("None", StringComparison.OrdinalIgnoreCase) || actor.Name.Equals("WorldSettings", StringComparison.OrdinalIgnoreCase) || actor.Name.Equals("Model", StringComparison.OrdinalIgnoreCase) || !actor.Name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ||
                !(actor.ClassPath.StartsWith("/Script/", StringComparison.Ordinal) || actor.ClassPath.StartsWith("/Game/", StringComparison.Ordinal)) || actor.ClassPath.Contains("..") || actor.ClassPath.Contains('\\') || actor.ClassPath.Count(c => c == '.') != 1 ||
                !float.IsFinite(actor.Location.X) || !float.IsFinite(actor.Location.Y) || !float.IsFinite(actor.Location.Z))
                throw new ArgumentException("Invalid actor name or non-finite location", nameof(actors));
        var p = new PackageBuilder(package);
        p.Asset.CustomVersionContainer.Add(new CustomVersion("FRenderingObjectVersion", 49) { IsSerialized = true });
        p.Asset.PackageFlags |= EPackageFlags.PKG_ContainsMap | EPackageFlags.PKG_FilterEditorOnly;
        var world = Make(p, package[(package.LastIndexOf('/') + 1)..], "/Script/Engine.World", 0);
        world.bIsAsset = true;
        world.ObjectFlags |= EObjectFlags.RF_Standalone;
        p.AddExport(world); // 1
        var level = new LevelExport
        {
            ObjectName = p.Name("PersistentLevel"), ClassIndex = p.ImportClass("/Script/Engine.Level"),
            TemplateIndex = p.ImportDefaultObject("/Script/Engine.Level"), OuterIndex = FPackageIndex.FromRawIndex(1),
            SuperIndex = FPackageIndex.FromRawIndex(0), ObjectFlags = EObjectFlags.RF_Public,
            Data = new() { Object(p, "WorldSettings", 3) }, Actors = new() { FPackageIndex.FromRawIndex(3) },
            URL = new FURL { Protocol = new FString("unreal"), Host = new FString(""), Map = new FString(package), Portal = new FString(""), Op = new(), Port = 7777, Valid = 1 },
            Model = FPackageIndex.FromRawIndex(0), ModelComponents = new(), LevelScriptActor = FPackageIndex.FromRawIndex(0),
            NavListStart = FPackageIndex.FromRawIndex(0), NavListEnd = FPackageIndex.FromRawIndex(0),
            // Empty precomputed visibility (36 bytes) and volume-distance-field (69 bytes).
            Extras = new byte[105],
        };
        p.AddExport(level); // 2
        var settings = Make(p, "WorldSettings", "/Script/Engine.WorldSettings", 2);
        settings.Extras = ActorPayload(package, "WorldSettings");
        p.AddExport(settings); // 3
        foreach (var actor in actors)
        {
            int actorIndex = p.Asset.Exports.Count + 1, rootIndex = actorIndex + 1;
            var placed = Make(p, actor.Name, actor.ClassPath, 2);
            placed.Extras = ActorPayload(package, actor.Name);
            placed.Data.Add(Object(p, "RootComponent", rootIndex));
            placed.Data.Add(new ArrayPropertyData(p.Name("InstanceComponents"))
            {
                ArrayType = p.Name("ObjectProperty"), Value = new PropertyData[] { new ObjectPropertyData(p.Name("InstanceComponents")) { Value = FPackageIndex.FromRawIndex(rootIndex) } },
                PropertyTypeName = p.TypeName(("ArrayProperty", 1), ("ObjectProperty", 0)),
            });
            p.AddExport(placed);
            var component = new SceneComponentExport
            {
                ObjectName = p.Name(actor.Name + "_Root"), ClassIndex = p.ImportClass("/Script/Engine.SceneComponent"),
                TemplateIndex = p.ImportDefaultObject("/Script/Engine.SceneComponent"), OuterIndex = FPackageIndex.FromRawIndex(actorIndex),
                SuperIndex = FPackageIndex.FromRawIndex(0), ObjectFlags = EObjectFlags.RF_Public,
                Data = new() { new StructPropertyData(p.Name("RelativeLocation"), p.Name("Vector"))
                {
                    Value = new() { new VectorPropertyData(p.Name("RelativeLocation")) { Value = new FVector(actor.Location.X, actor.Location.Y, actor.Location.Z) } },
                    PropertyTypeName = p.TypeName(("StructProperty", 1), ("Vector", 1), ("/Script/CoreUObject", 0)),
                } },
                UCSModifiedProperties = new(), Extras = Array.Empty<byte>(),
            };
            p.AddExport(component);
            level.Actors.Add(FPackageIndex.FromRawIndex(actorIndex));
        }
        // ULevel requires a model even when all geometry belongs to placed actors.
        var model = Make(p, "Model", "/Script/Engine.Model", 2);
        model.Extras = EmptyModelPayload();
        level.Model = FPackageIndex.FromRawIndex(p.Asset.Exports.Count + 1);
        p.AddExport(model);
        // UWorld serializes these references natively after its tagged properties.
        using (var bytes = new MemoryStream())
        {
            using var writer = new BinaryWriter(bytes);
            writer.Write(2); writer.Write(0); writer.Write(0); // PersistentLevel, extra references, streaming levels.
            world.Extras = bytes.ToArray();
        }
        foreach (var export in p.Asset.Exports)
        {
            export.SerializationBeforeCreateDependencies = new() { export.ClassIndex, export.TemplateIndex };
            if (export.OuterIndex.Index > 0) export.CreateBeforeCreateDependencies.Add(export.OuterIndex);
        }
        world.CreateBeforeSerializationDependencies.Add(FPackageIndex.FromRawIndex(2));
        level.CreateBeforeSerializationDependencies.AddRange(level.Actors);
        level.CreateBeforeSerializationDependencies.Add(level.Model);
        var asset = p.Write(directory, world.ObjectName.ToString());
        // ULevel's native actor/URL payload must not be included in the tagged-property range.
        using (var bytes = new MemoryStream())
        {
            var tagged = new NormalExport { Asset = p.Asset, ClassIndex = level.ClassIndex, ObjectFlags = level.ObjectFlags, Data = level.Data };
            using var writer = new AssetBinaryWriter(bytes, p.Asset);
            tagged.Write(writer);
            level.ScriptSerializationEndOffset = bytes.Position;
        }
        p.Asset.Write(asset);
        var map = Path.ChangeExtension(asset, ".umap");
        File.Move(asset, map, true);
        return map;
    }
    static NormalExport Make(PackageBuilder p, string name, string classPath, int outer) => new()
    {
        ObjectName = p.Name(name), ClassIndex = p.ImportClass(classPath), TemplateIndex = p.ImportDefaultObject(classPath),
        SuperIndex = FPackageIndex.FromRawIndex(0), OuterIndex = FPackageIndex.FromRawIndex(outer),
        ObjectFlags = EObjectFlags.RF_Public, Data = new(), Extras = Array.Empty<byte>(),
    };
    static ObjectPropertyData Object(PackageBuilder p, string name, int index) => new(p.Name(name))
    { Value = FPackageIndex.FromRawIndex(index), PropertyTypeName = p.TypeName(("ObjectProperty", 0)) };
    static byte[] ActorPayload(string package, string name)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write(1); writer.Write(0); // Cooked actor, empty label.
        // Authored level/lighting identity, independent of the game's enemy session UID allocator.
        writer.Write(SHA256.HashData(Encoding.UTF8.GetBytes(package + ":" + name)).AsSpan(0, 16));
        writer.Write(new byte[16]);
        return bytes.ToArray();
    }
    static byte[] EmptyModelPayload()
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write((byte)1); writer.Write((byte)1); // Editor data and the unused BSP vertex buffer stripped.
        writer.Write(new byte[56]); // UE5 large-world bounds: origin, extent, radius.
        // BSP vectors remain FVector3f even in a large-world-coordinate package.
        foreach (int elementSize in new[] { 12, 12, 64 }) { writer.Write(elementSize); writer.Write(0); }
        writer.Write(0); // Surfaces.
        writer.Write(24); writer.Write(0); // Empty vertex pool (FVert uses float UVs).
        writer.Write(0); // Shared sides.
        writer.Write(1); writer.Write(0); // RootOutside, Linked (archive booleans).
        writer.Write(0); // Unique vertices.
        writer.Write(new byte[16]); writer.Write(0); // Lighting GUID, lightmass settings.
        return bytes.ToArray();
    }
}
