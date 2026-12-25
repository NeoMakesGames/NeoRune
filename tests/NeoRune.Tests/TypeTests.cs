using NeoRune.Assets;
using Xunit;

namespace NeoRune.Tests;

public class TypeTests
{
    [Theory]
    [InlineData("int")]
    [InlineData("object(/Script/Engine.Actor)")]
    [InlineData("array(struct(/Script/CoreUObject.Vector,24))")]
    [InlineData("map(name,array(string))")]
    [InlineData("enum(/Script/Engine.ECollisionChannel)")]
    [InlineData("enum(/Script/Foo.EBar,int)")]
    [InlineData("mdelegate(/Script/UMG.OnButtonClickedEvent__DelegateSignature)")]
    public void DescriptorsRoundTrip(string descriptor) => Assert.Equal(descriptor, UType.Parse(descriptor).Descriptor);

    [Fact]
    public void GeneratedUserStructIsReadable()
    {
        var dir = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N"));
        var b = new UserStructBuilder("/Game/Mods/T/Score", "Score");
        b.AddField("Name", UType.String);
        b.AddField("Points", UType.Int);
        b.AddField("Tags", new UType.Array(UType.Name));
        var asset = new UAssetAPI.UAsset(b.Write(dir), UAssetAPI.UnrealTypes.EngineVersion.VER_UE5_6);
        var s = asset.Exports.OfType<UAssetAPI.ExportTypes.UserDefinedStructExport>().Single();
        // UE 5.6 has UserDefinedStruct in CoreUObject: importing it from Engine leaves the struct without a class (crash on load).
        var cls = asset.Imports[-s.ClassIndex.Index - 1];
        Assert.Equal("UserDefinedStruct", cls.ObjectName.ToString());
        Assert.Equal("/Script/CoreUObject", asset.Imports[-cls.OuterIndex.Index - 1].ObjectName.ToString());
        Assert.Equal(new[] { "Name", "Points", "Tags" }, s.LoadedProperties.Select(p => p.Name.ToString()));
        // Like a cooked struct: only the Guid, with the default instance read back after the struct.
        var guid = Assert.IsType<UAssetAPI.PropertyTypes.Structs.StructPropertyData>(s.Data.Single());
        Assert.Equal("Guid", guid.Name.ToString());
        Assert.NotEqual(Guid.Empty, Assert.IsType<UAssetAPI.PropertyTypes.Structs.GuidPropertyData>(guid.Value.Single()).Value);
        Assert.All(s.LoadedProperties, p => Assert.Equal(UAssetAPI.UnrealTypes.EPropertyFlags.CPF_Edit | UAssetAPI.UnrealTypes.EPropertyFlags.CPF_BlueprintVisible, p.PropertyFlags));
    }

    [Fact]
    public void GeneratedPackageIsVersionedAndReadable()
    {
        var dir = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N"));
        var b = new BlueprintBuilder("/Game/Mods/T/Save", "Save", "/Script/Engine.SaveGame");
        b.AddVariable("Keys", new UType.Array(UType.String));
        var path = b.Write(dir);
        var asset = new UAssetAPI.UAsset(path, UAssetAPI.UnrealTypes.EngineVersion.VER_UE5_6);
        var cls = asset.Exports.OfType<UAssetAPI.ExportTypes.ClassExport>().Single();
        Assert.Equal("Save_C", cls.ObjectName.ToString());
        Assert.Equal("Keys", cls.LoadedProperties.Single().Name.ToString());
        Assert.False(asset.HasUnversionedProperties);
    }
}
