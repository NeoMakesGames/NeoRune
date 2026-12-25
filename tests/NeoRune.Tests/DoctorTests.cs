using NeoRune.Cli;
using Xunit;

namespace NeoRune.Tests;

public class DoctorTests
{
    [Theory]
    [InlineData("BlueprintLoader", true)]
    [InlineData("BlueprintLoader_P", true)]
    [InlineData("BetterBlueprintLoader", true)]
    [InlineData("betterblueprintloader_P", true)]
    [InlineData("TailcatDemo", false)]
    [InlineData("NotBlueprintLoader", false)]
    public void RecognizesSupportedLoaderPackages(string name, bool expected) =>
        Assert.Equal(expected, DoctorCommand.IsBlueprintLoader(name));
}
