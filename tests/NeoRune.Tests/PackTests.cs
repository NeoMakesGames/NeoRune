using NeoRune.Cli;
using Xunit;

namespace NeoRune.Tests;

/// <summary>neorune pack: the README a mod without its own gets.</summary>
public class PackTests
{
    [Fact]
    public void GeneratedReadmeSaysWhatAndHowToInstall()
    {
        var text = PackCommand.Readme("Better Armor", "2.1", "ArmorVisibility", "NeoPlayzGames", "https://www.nexusmods.com/profile/NeoPlayzGames", "Hide armor.\nWear cosmetics.");
        Assert.StartsWith("BETTER ARMOR 2.1", text);
        Assert.Contains("by NeoPlayzGames (https://www.nexusmods.com/profile/NeoPlayzGames)", text);
        Assert.Contains("Hide armor.\nWear cosmetics.", text);
        Assert.Contains("Blueprint Loader", text);
        Assert.Contains(@"~mods\ArmorVisibility\ArmorVisibility_P.pak", text);
    }
}
