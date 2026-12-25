using System.Text;
using NeoRune.Discovery;
using Xunit;

namespace NeoRune.Tests;

public class GameInstallTests
{
    [Fact]
    public void GamingRootListsXboxLibraries()
    {
        var path = Path.Combine(Path.GetTempPath(), $"neorune-gamingroot-{Guid.NewGuid():N}");
        var data = new List<byte>(Encoding.ASCII.GetBytes("RGBX"));
        data.AddRange(BitConverter.GetBytes(2));
        foreach (var lib in new[] { "XboxGames", "\\Games\\Xbox" }) { data.AddRange(Encoding.Unicode.GetBytes(lib)); data.AddRange(new byte[2]); }
        File.WriteAllBytes(path, data.ToArray());
        try { Assert.Equal(new[] { "XboxGames", "Games\\Xbox" }, GameInstall.ReadGamingRoot(path)); }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("Win64", "Dungeons-Win64-Shipping.exe", false)]
    [InlineData("WinGDK", "Dungeons-WinGDK-Shipping.exe", true)]
    public void FindsSteamAndXboxExecutables(string platform, string exe, bool gdk)
    {
        var game = Path.Combine(Path.GetTempPath(), $"neorune-game-{Guid.NewGuid():N}");
        var bin = Path.Combine(game, "Dungeons", "Binaries", platform);
        Directory.CreateDirectory(bin);
        File.WriteAllBytes(Path.Combine(bin, exe), new byte[16]);
        try
        {
            Assert.Equal(platform, GameInstall.FindExecutable(game)?.Platform);
            Assert.Equal(gdk, GameInstall.IsGdk(game));
        }
        finally { Directory.Delete(game, true); }
    }

    [Fact]
    public void UnreadableGamingRootIsEmpty()
    {
        Assert.Empty(GameInstall.ReadGamingRoot(Path.Combine(Path.GetTempPath(), "does-not-exist.GamingRoot")));
    }

    static GameBuild Build(string exe = "", string version = "", string steam = "") => new() { ExeStamp = exe, GameVersion = version, BuildId = steam };

    [Fact]
    public void SameBuildPrefersExeStampThenVersionThenSteamBuild()
    {
        Assert.True(GameInstall.SameBuild(Build("a", "1.1"), Build("a", "1.2")));
        // Steam and Xbox executables differ; the package version still identifies the build.
        Assert.True(GameInstall.SameBuild(Build("steam-exe", "1.1.1.0", "25647713"), Build("xbox-exe", "1.1.1.0")));
        Assert.False(GameInstall.SameBuild(Build("a", "1.1.1.0"), Build("b", "1.1.2.0")));
        Assert.False(GameInstall.SameBuild(Build(steam: "1"), Build(steam: "2")));
        Assert.False(GameInstall.SameBuild(Build("a"), Build("b")));
        Assert.Null(GameInstall.SameBuild(Build(), Build("b", "1.1.1.0")));
    }

    [Fact]
    public void DescribeIsReadable()
    {
        Assert.Equal("1.1.1.0 (Steam build 25647713)", GameInstall.Describe(Build("x", "1.1.1.0", "25647713")));
        Assert.Equal("1.1.1.0", GameInstall.Describe(Build("x", "1.1.1.0")));
        Assert.Equal("unknown build", GameInstall.Describe(Build()));
    }
}
