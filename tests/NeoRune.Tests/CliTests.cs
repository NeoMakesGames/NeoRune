using NeoRune.Cli;
using NeoRune.Discovery;
using NeoRune.Packaging;
using Xunit;

namespace NeoRune.Tests;

public class CliTests
{
    [Fact]
    public void HelpForOneCommandHasOnlyThatCommand()
    {
        var help = Commands.HelpFor("log");
        Assert.NotNull(help);
        Assert.Contains("--follow", help);
        Assert.DoesNotContain("doctor", help);
        Assert.Null(Commands.HelpFor("nonsense"));
    }

    [Fact]
    public void EveryListedCommandHasHelp()
    {
        foreach (var name in Commands.Names) Assert.NotNull(Commands.HelpFor(name));
    }

    [Theory]
    [InlineData("folow", "'--follow'")]
    [InlineData("FOLLOW", "'--follow'")]
    [InlineData("zzzzzz", "")]
    public void SuggestsTheClosestOption(string typo, string expected)
    {
        var hint = Commands.DidYouMean(typo, ["follow", "game"], "--");
        if (expected == "") Assert.Equal("", hint);
        else Assert.Contains(expected, hint);
    }

    [Fact]
    public void ArgsReportsTheOptionsGiven()
    {
        var a = new Args(["Mod", "--follow", "--game=C:\\Game"]);
        Assert.Equal(new[] { "follow", "game" }, a.Names.OrderBy(n => n));
        Assert.Equal(new[] { "Mod" }, a.Positional);
    }

    [Fact]
    public void MissingResponseFileIsAUsageError() =>
        Assert.Throws<UsageException>(() => Args.Expand(["@" + Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".rsp")]));

    [Fact]
    public void LoneAtSignIsAnArgument() => Assert.Equal(new[] { "@" }, Args.Expand(["@"]));

    [Fact]
    public void InstallReplacesTheWholeSetAndLeavesNoTemporaryFiles()
    {
        if (GameInstall.IsRunning()) return; // Install refuses while the game is running.
        var root = Path.Combine(Path.GetTempPath(), "neorune-install-" + Guid.NewGuid().ToString("N"));
        try
        {
            var game = Path.Combine(root, "game");
            var pak = Path.Combine(root, "Pak");
            Directory.CreateDirectory(pak);
            var stem = Path.Combine(pak, "Demo_P");
            foreach (var round in new[] { "one", "two" })
            {
                foreach (var ext in new[] { ".pak", ".utoc", ".ucas" }) File.WriteAllText(stem + ext, round + ext);
                var mods = ModPackager.Install(stem, "Demo", game);
                foreach (var ext in new[] { ".pak", ".utoc", ".ucas" })
                    Assert.Equal(round + ext, File.ReadAllText(Path.Combine(mods, "Demo_P" + ext)));
                Assert.Empty(Directory.GetFiles(mods, "*.neorune-tmp"));
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
