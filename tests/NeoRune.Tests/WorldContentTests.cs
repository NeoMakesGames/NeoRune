using System.Numerics;
using NeoRune.Assets;
using NeoRune.Packaging;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.UnrealTypes;
using Xunit;

namespace NeoRune.Tests;

// Source-only until the 2.0 build/acceptance round is authorized.
public class WorldContentTests
{
    [Fact]
    public void NativePlayerModeDoesNotRequireOrReplaceTheHeroModel()
    {
        var map = WorldContent.Map(Temp("""{"entry":[0,0,0],"props":[],"player":{"mode":"native"}}"""));
        Assert.Empty(map.PlayerModel); Assert.Empty(map.PlayerStats); Assert.Empty(map.Enemies);
    }
    [Theory]
    [InlineData("{\"mode\":\"native\",\"model\":\"hero\"}")]
    [InlineData("{\"mode\":\"native\",\"health\":100}")]
    [InlineData("{\"mode\":\"unknown\"}")]
    public void NativePlayerModeRejectsAvatarOverrides(string player)
    {
        Assert.Throws<InvalidDataException>(() => WorldContent.Map(Temp("{\"entry\":[0,0,0],\"props\":[],\"player\":" + player + "}")));
    }
    [Fact]
    public void NativePlayerMapsCannotSilentlySpawnAvatarCombatEnemies()
    {
        Assert.Throws<InvalidDataException>(() => WorldContent.Map(Temp("""{"entry":[0,0,0],"props":[],"player":{"mode":"native"},"enemies":[{"id":"g","enemy":"golem","at":[0,0,0]}]}""")));
    }
    static string Temp(string json)
    {
        var dir = Path.Combine(Path.GetTempPath(), "neorune-world-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "definition.json"); File.WriteAllText(path, json); return path;
    }
    [Fact]
    public void EnemyDefaultsAndExplicitInventoryRewardsArePreserved()
    {
        var definition = WorldContent.Enemy(Temp("""{"version":1,"model":"mobs/golem","health":250,"rewards":["Items.Melee.ExampleSword"]}"""));
        Assert.Equal(250, definition.Health); Assert.Equal(180, definition.Speed);
        Assert.Equal("mobs/golem", definition.Model); Assert.Single(definition.Rewards);
    }
    [Theory]
    [InlineData("{\"model\":\"golem\",\"speed\":1e100}")]
    [InlineData("{\"model\":\"../golem\"}")]
    [InlineData("{\"model\":\"golem\",\"health\":0}")]
    [InlineData("{\"model\":\"golem\",\"cooldown\":-1}")]
    [InlineData("{\"version\":2,\"model\":\"golem\"}")]
    [InlineData("{\"model\":\"golem\",\"rewards\":[\"Bad|Packet\"]}")]
    public void InvalidEnemyDefinitionsCannotReachTheAssetWriter(string json) =>
        Assert.Throws<InvalidDataException>(() => WorldContent.Enemy(Temp(json)));

    [Fact]
    public void MapNavigationAndStableSpawnIdsAreParsed()
    {
        var path = Temp("""
        { "entry":[0,0,80], "props":[], "player":{"model":"hero"},
          "enemies":[{"id":"golem-a","enemy":"golem","at":[100,0,80]}],
          "navigation":{"nodes":[[0,0,80],[100,0,80]],"edges":[[0,1],[1,0]]} }
        """);
        var map = WorldContent.Map(path);
        Assert.Equal(new Vector3(0, 0, 80), map.Entry);
        Assert.Equal(new[] { 0, 1 }, map.Edges); Assert.Equal("hero", map.PlayerModel);
        Assert.Equal("golem-a", Assert.Single(map.Enemies).Id);
        File.WriteAllText(path, """{"entry":[0,0,0],"props":[],"player":{"model":"hero"},"navigation":{"nodes":[[0,0,0]],"edges":[[0,4]]}}""");
        Assert.Throws<InvalidDataException>(() => WorldContent.Map(path));
    }
    [Fact]
    public void CookedWorldAssetsRetainClassIdentityArraysAndNoTrailer()
    {
        var dir = Path.GetDirectoryName(Temp("{}"))!;
        var path = ModelAsset.WriteMap(dir, "/Game/Mods/Test", "/Game/Mods/Test/Maps/arena", Array.Empty<ModelAssetPlacement>(),
            "Overworld", "Arena", Vector3.UnitZ * 80, new[] { "golem-a" }, new[] { "golem" }, new[] { Vector3.Zero },
            Array.Empty<Vector3>(), Array.Empty<int>(), new string('a', 64), "hero", new[] { 100f, 25f, 350f, 180f, .45f });
        var asset = new UAsset(path, EngineVersion.VER_UE5_6);
        var main = Assert.IsType<NormalExport>(asset.Exports[0]);
        Assert.Empty(main.Extras);
        Assert.Equal("MapData_C", asset.Imports[-main.ClassIndex.Index - 1].ObjectName.ToString());
        var info = Assert.IsType<ArrayPropertyData>(main.Data.Single(p => p.Name.ToString() == "Info"));
        Assert.Equal(4, info.Value.Length);
        var stats = Assert.IsType<ArrayPropertyData>(main.Data.Single(p => p.Name.ToString() == "PlayerStats"));
        Assert.Equal(5, stats.Value.Length);
    }
}
