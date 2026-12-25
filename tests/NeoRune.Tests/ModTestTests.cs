using NeoRune.Cli;
using Xunit;

namespace NeoRune.Tests;

/// <summary>neorune test: a mod's [ModTests] classes run as .NET code.</summary>
public class ModTestTests
{
    static readonly string Root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    [Fact]
    public void TestsPassFailOrNeedTheGame()
    {
        var dir = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "Mod.cs");
        File.WriteAllText(file, """
            using System.Collections.Generic;
            using System.Linq;
            using NeoRune;
            using UE.Engine;

            public static class Stats
            {
                public static string Percent(double value) => $"{(int)(value * 100)}%";
                public static List<int> Big(List<int> xs) => xs.Where(x => x > 2).OrderBy(x => x).ToList();
            }

            public class ModActor : AActor
            {
                protected override void ReceiveBeginPlay() => Log.Write(Stats.Percent(0.5));
            }

            [ModTests]
            public class StatsTests
            {
                public void Percent() => ModAssert.Equal("12%", Stats.Percent(0.12));
                public void Big() => ModAssert.Equal(new List<int> { 3, 5 }, Stats.Big(new List<int> { 5, 1, 3 }));
                public void Wrong() => ModAssert.Equal("13%", Stats.Percent(0.12));
                public void NeedsTheGame() => UGameplayStatics.GetPlayerPawn(null, 0);
                // Not a test: has parameters.
                public void Helper(int x) { }
            }
            """);
        var sdkSources = Directory.GetFiles(Path.Combine(Root, "sdk", "NeoRune.Sdk", "src"), "*.cs");
        var results = TestCommand.RunTests(sdkSources.Append(file).ToList(), Path.Combine(Root, "artifacts", "sdk", "ref"), out var errors);
        Assert.Empty(errors);
        Assert.Equal(new[] { "StatsTests.Percent", "StatsTests.Big", "StatsTests.Wrong", "StatsTests.NeedsTheGame" }, results.Select(r => r.Name));
        Assert.True(results[0].Passed);
        Assert.True(results[1].Passed);
        Assert.False(results[2].Passed);
        Assert.Contains("expected \"13%\", got \"12%\"", results[2].Message);
        Assert.True(results[3].NeedsGame);
        Assert.Contains("GetPlayerPawn", results[3].Message);
    }
}
