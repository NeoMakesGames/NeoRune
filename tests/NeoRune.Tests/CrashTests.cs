using NeoRune.Cli;
using Xunit;

namespace NeoRune.Tests;

/// <summary>neorune crash: reading the game's crash reports and lining them up with the mods' trails.</summary>
public class CrashTests
{
    static readonly DateTime Crash = new(2026, 10, 8, 1, 24, 18, DateTimeKind.Utc);

    static string Line(DateTime t, string text) => $"{new DateTimeOffset(t).ToUnixTimeSeconds()} {text}";

    [Fact]
    public void ReadsTheReportAndItsTime()
    {
        var dir = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N"), "UECC-Windows-1_0000");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "CrashContext.runtime-xml"),
            "<FGenericCrashContext><ErrorMessage>LowLevelFatalError [File:ScriptCore.cpp] [Line: 1544] \nFailed to find function OnToggleAction in W_WorldMap_C /Engine/Transient.X.WorldMap\n</ErrorMessage>" +
            $"<TimeOfCrash>{Crash.Ticks}</TimeOfCrash></FGenericCrashContext>");
        var report = CrashReport.All(Path.GetDirectoryName(dir)).Single();
        Assert.Equal(Crash, report.TimeUtc);
        var (text, modsCanCause) = report.Explain();
        Assert.True(modsCanCause);
        Assert.Contains("OnToggleAction", text);
    }

    [Theory]
    [InlineData("GPU Crash dump Triggered", false, "graphics driver")]
    [InlineData("Unhandled Exception: EXCEPTION_ACCESS_VIOLATION writing address 0x0000000000000457", true, "UI slots")]
    [InlineData("LowLevelFatalError [File:D:\\UnrealEngine\\AsyncLoading2.cpp] [Line: 8281]", true, "game build")]
    public void KnownErrorsAreExplained(string error, bool modsCanCause, string expected)
    {
        var (text, mods) = new CrashReport("x", Crash, error, null).Explain();
        Assert.Equal(modsCanCause, mods);
        Assert.Contains(expected, text);
    }

    [Fact]
    public void AnUnfinishedStepRightBeforeTheCrashIsTheLikelyCause()
    {
        var steps = ModVerdict.Parse(new[]
        {
            Line(Crash.AddMinutes(-10), "start Menu"),
            Line(Crash.AddSeconds(-30), "start Overworld"),
            Line(Crash.AddSeconds(-3), "begin GameUI.AddToSlot QuestTracker"),
            Line(Crash.AddMinutes(5), "start Menu"), // the next session: after the crash, ignored
        });
        var v = ModVerdict.For("Stats", steps, Crash);
        Assert.True(v.Interrupted);
        Assert.Equal("GameUI.AddToSlot QuestTracker", v.Unfinished);
        Assert.Equal(3, v.LastSecondsBefore!.Value, 0.5);
    }

    [Fact]
    public void FinishedStepsAndOldLevelsAreNotBlamed()
    {
        var finished = ModVerdict.For("A", ModVerdict.Parse(new[]
        {
            Line(Crash.AddSeconds(-20), "begin GameUI.Open Menu"),
            Line(Crash.AddSeconds(-19), "end GameUI.Open Menu"),
        }), Crash);
        Assert.False(finished.Interrupted);
        Assert.True(finished.Active);

        // A step left open in an earlier level ended with that level.
        var newLevel = ModVerdict.For("B", ModVerdict.Parse(new[]
        {
            Line(Crash.AddMinutes(-3), "begin something"),
            Line(Crash.AddSeconds(-50), "start Overworld"),
        }), Crash);
        Assert.Null(newLevel.Unfinished);

        var quiet = ModVerdict.For("C", ModVerdict.Parse(new[] { Line(Crash.AddHours(-2), "start Menu") }), Crash);
        Assert.False(quiet.Active);
    }
}
