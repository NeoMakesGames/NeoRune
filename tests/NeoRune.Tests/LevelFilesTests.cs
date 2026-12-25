using System.Numerics;
using NeoRune.Packaging;
using Xunit;

namespace NeoRune.Tests;

public class LevelFilesTests
{
    static string Write(string json)
    {
        var file = Path.Combine(Path.GetTempPath(), "neorune-level-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, json);
        return file;
    }
    [Fact]
    public void ModActorShorthandResolvesIntoTheModsOwnPackage()
    {
        var file = Write("""{"version":1,"actors":[{"name":"Floor","class":"Rooms/Floor","at":[100,20,-5]}]}""");
        try
        {
            var actor = Assert.Single(LevelFiles.Load("Test", file));
            Assert.Equal("/Game/Mods/Test/Rooms/Floor.Floor_C", actor.ClassPath);
            Assert.Equal(new Vector3(100,20,-5), actor.Location);
        }
        finally { File.Delete(file); }
    }
    [Theory]
    [InlineData("""{"version":2,"actors":[]}""")]
    [InlineData("""{"version":1,"actors":[{"name":"None","class":"Floor","at":[0,0,0]}]}""")]
    [InlineData("""{"version":1,"actors":[{"name":"Floor","class":"../Floor","at":[0,0,0]}]}""")]
    [InlineData("""{"version":1,"actors":[{"name":"Floor","class":"/Game/Other/Floor.Floor_C","at":[0,0,0]}]}""")]
    [InlineData("""{"version":1,"actors":[{"name":"Floor","class":"/Script/Engine.World","at":[0,0,0]}]}""")]
    [InlineData("""{"version":1,"actors":[{"name":"Floor","class":"Floor","at":[0,0]}]}""")]
    [InlineData("""{"version":1,"actors":[{"name":"Floor","class":"Floor","at":[0,"bad",0]}]}""")]
    [InlineData("""{"version":1,"actors":[{"name":"Floor","class":"Floor","at":[0,1e99,0]}]}""")]
    [InlineData("""{"version":1,"actors":[{"name":"Floor","class":"Floor","at":[0,0,0]},{"name":"floor","class":"Floor","at":[0,0,0]}]}""")]
    public void InvalidDefinitionsCannotReachTheCookedLevelWriter(string json)
    {
        var file = Write(json);
        try { Assert.Throws<InvalidDataException>(() => LevelFiles.Load("Test", file)); }
        finally { File.Delete(file); }
    }
}
