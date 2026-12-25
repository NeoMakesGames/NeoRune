using NeoRune.Packaging;
using Xunit;

namespace NeoRune.Tests;

public class LayoutValidationTests
{
    [Theory]
    [InlineData("null")]
    [InlineData("{\"model\":\"crate\",\"at\":[1e100,0,0]}")]
    [InlineData("{\"model\":\"crate\",\"at\":[0,0,0],\"scale\":0}")]
    [InlineData("{\"model\":\"crate\",\"at\":[0,0,0],\"scale\":[1,0,1]}")]
    [InlineData("{\"model\":\"crate\",\"at\":[0,0,0],\"solid\":\"false\"}")]
    [InlineData("{\"model\":\"crate\",\"at\":[0,0,0],\"yaw\":\"east\"}")]
    [InlineData("{\"model\":\"crate\",\"at\":[0,0,0],\"level\":4}")]
    public void RejectsMalformedPlacementsBeforeAssetWriting(string prop)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, "{\"props\":[" + prop + "]}");
            Assert.Throws<InvalidDataException>(() => LayoutFile.Load(path));
        }
        finally { File.Delete(path); }
    }
}
