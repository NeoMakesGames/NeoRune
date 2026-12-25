using NeoRune.Cli;
using Xunit;

namespace NeoRune.Tests;

/// <summary>neorune perf: reading a profiling build's counters.</summary>
public class PerfTests
{
    [Fact]
    public void RowsAreNamedAndSortedByTime()
    {
        var report = PerfReport.Parse(new[] { "session 60.5 3630", "0 3630 0.012", "1 10 0.5", "2 0 0" }, new[] { "ModActor.ReceiveTick", "ModActor.Refresh", "ModActor.Unused" });
        Assert.Equal(60.5, report.SessionSeconds);
        Assert.Equal(3630, report.Frames);
        // Functions that never ran are left out; the costliest comes first.
        Assert.Equal(new[] { "ModActor.Refresh", "ModActor.ReceiveTick" }, report.Rows.Select(r => r.Name));
        Assert.Equal(50_000, report.Rows[0].MicrosPerCall, 1);
        Assert.Equal(0.5 * 1000 / 3630, report.Rows[0].MsPerFrame(report.Frames), 6);
    }
}
