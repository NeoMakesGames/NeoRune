using System.Numerics;
using NeoRune.Assets;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.UnrealTypes;
using Xunit;

namespace NeoRune.Tests;

public class CookedLevelTests
{
    [Fact]
    public void WorldOwnsNativeLevelActorsComponentsAndNativeSerializationRanges()
    {
        var directory = Path.Combine(Path.GetTempPath(), "neorune-level-tests", Guid.NewGuid().ToString("N"));
        var path = CookedLevelAsset.Write(directory, "/Game/Mods/LevelTest/Worlds/Room", new[]
        { new LevelActorDefinition("Floor", "/Game/Mods/LevelTest/RoomActor.RoomActor_C", new Vector3(100, 200, 30)) });
        Assert.EndsWith(".umap", path);
        var asset = new UAsset(path, EngineVersion.VER_UE5_6);
        Assert.True(asset.PackageFlags.HasFlag(EPackageFlags.PKG_ContainsMap));
        var world = Assert.IsType<NormalExport>(asset.Exports[0]);
        Assert.Equal(new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, world.Extras);
        var level = Assert.IsType<LevelExport>(asset.Exports[1]);
        Assert.Equal(1, level.OuterIndex.Index);
        Assert.Equal(new[] { 3, 4 }, level.Actors.Select(x => x.Index));
        Assert.Equal(105, level.Extras.Length);
        Assert.True(level.ScriptSerializationEndOffset < level.SerialSize - level.Extras.Length);
        var actor = Assert.IsType<NormalExport>(asset.Exports[3]);
        Assert.Equal(2, actor.OuterIndex.Index);
        Assert.Equal(5, Assert.IsType<ObjectPropertyData>(actor.Data.Single(x => x.Name.ToString() == "RootComponent")).Value.Index);
        Assert.Equal(4, asset.Exports[4].OuterIndex.Index);
        Assert.Equal(40, actor.Extras.Length);
        Assert.Equal(6, level.Model.Index);
        var model = Assert.IsType<NormalExport>(asset.Exports[level.Model.Index - 1]);
        Assert.Equal(2, model.OuterIndex.Index);
        using var bytes = new BinaryReader(new MemoryStream(model.Extras));
        Assert.Equal(1, bytes.ReadByte()); Assert.Equal(1, bytes.ReadByte());
        bytes.ReadBytes(56); // Native large-world bounds.
        foreach (int size in new[] { 12, 12, 64 }) { Assert.Equal(size, bytes.ReadInt32()); Assert.Equal(0, bytes.ReadInt32()); }
        Assert.Equal(0, bytes.ReadInt32()); Assert.Equal(24, bytes.ReadInt32()); Assert.Equal(0, bytes.ReadInt32());
    }
    [Theory]
    [InlineData("/Game/Spicewood/Replacement")]
    [InlineData("/Game/Mods/Test/../Replacement")]
    [InlineData("/Game/Mods/Test/Room.umap")]
    [InlineData("/Game/Mods/Test//Room")]
    [InlineData("/Game/Mods/Test/Room\\Other")]
    public void GeneratedWorldsRequireAnExtensionlessModOwnedPackage(string path) =>
        Assert.Throws<ArgumentException>(() => CookedLevelAsset.Write(Path.GetTempPath(), path, Array.Empty<LevelActorDefinition>()));

    [Fact]
    public void DuplicateAndReservedActorNamesCannotReachSerialization()
    {
        LevelActorDefinition Actor(string name) => new(name, "/Script/Engine.Actor", Vector3.Zero);
        Assert.Throws<ArgumentException>(() => CookedLevelAsset.Write(Path.GetTempPath(), "/Game/Mods/Test/Room", new[] { Actor("floor"), Actor("Floor") }));
        Assert.Throws<ArgumentException>(() => CookedLevelAsset.Write(Path.GetTempPath(), "/Game/Mods/Test/Room", new[] { Actor("WorldSettings") }));
        Assert.Throws<ArgumentException>(() => CookedLevelAsset.Write(Path.GetTempPath(), "/Game/Mods/Test/Room", new[] { Actor("None") }));
        Assert.Throws<ArgumentException>(() => CookedLevelAsset.Write(Path.GetTempPath(), "/Game/Mods/Test/Room", new[] { Actor("Model") }));
    }
}
