using System.Globalization;
using NeoRune.Discovery;
using NeoRune.Packaging;

namespace NeoRune.Cli;

/// <summary>One mod function's counters from a profiling build.</summary>
sealed record PerfRow(string Name, long Calls, double Seconds)
{
    public double MsPerFrame(long frames) => frames > 0 ? Seconds * 1000 / frames : 0;
    public double MicrosPerCall => Calls > 0 ? Seconds * 1_000_000 / Calls : 0;
}

/// <summary>The counters a profiling build saved: the session's length and frames, and one row per function.</summary>
sealed record PerfReport(double SessionSeconds, long Frames, List<PerfRow> Rows)
{
    /// <summary>Reads the Profiler's lines ("session &lt;seconds&gt; &lt;frames&gt;", then "&lt;index&gt; &lt;calls&gt; &lt;seconds&gt;") with the names from the manifest.</summary>
    public static PerfReport Parse(IEnumerable<string> lines, IReadOnlyList<string> names)
    {
        double session = 0;
        long frames = 0;
        var rows = new List<PerfRow>();
        foreach (var line in lines)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 3 && parts[0] == "session")
            {
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out session);
                long.TryParse(parts[2], out frames);
            }
            else if (parts.Length == 3 && int.TryParse(parts[0], out var i) && long.TryParse(parts[1], out var calls)
                && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && calls > 0)
                rows.Add(new PerfRow(i < names.Count ? names[i] : $"#{i}", calls, seconds));
        }
        return new PerfReport(session, frames, rows.OrderByDescending(r => r.Seconds).ToList());
    }
}

/// <summary>
/// neorune perf &lt;Mod&gt;: what a mod's functions cost, from a profiling build (dotnet build -p:NeoRuneProfile=true)
/// played for a while. Times include the functions each one calls.
/// </summary>
static class PerfCommand
{
    public static int Run(Args a)
    {
        if (a.Positional.Count != 1) throw new UsageException("perf needs <ModName>");
        var mod = a.Positional[0];
        var game = ModPackager.ResolveGame(a.Get("game"));
        var manifestFile = Path.Combine(GameInstall.ModsDirectory(game), mod, mod + "_P" + ModPackager.ManifestExtension);
        var manifest = File.Exists(manifestFile) ? ModManifest.Read(manifestFile) : null;
        if (manifest?.Profile == null)
        {
            Console.WriteLine($"The installed {mod} isn't a profiling build. In its project folder run:");
            Console.WriteLine("  dotnet build -p:NeoRuneProfile=true");
            Console.WriteLine($"then play for a few minutes doing what you want to measure, close the game and run \"neorune perf {mod}\" again.");
            Console.WriteLine("(Rebuild normally afterwards: profiling builds are a little slower, and never for releases.)");
            return 1;
        }
        var save = LogCommand.FindSave(mod, $"NeoRune_{mod}_Perf.sav", "NeoRunePerfData");
        if (save == null)
        {
            Console.WriteLine($"No measurements yet: start the game and play with {mod} for a few minutes (they're saved every 5 seconds).");
            return 1;
        }
        var report = PerfReport.Parse(LogCommand.ReadStringArray(File.ReadAllBytes(save), "Lines"), manifest.Profile);
        Console.WriteLine($"{mod}: {report.SessionSeconds / 60:0.#} min of play, {report.Frames} frames ({(report.SessionSeconds > 0 ? report.Frames / report.SessionSeconds : 0):0} fps), saved {File.GetLastWriteTime(save):yyyy-MM-dd HH:mm}");
        if (report.Rows.Count == 0) { Console.WriteLine("None of the mod's functions ran."); return 0; }
        var total = report.Rows.Sum(r => r.Seconds);
        Console.WriteLine();
        Console.WriteLine($"  {"Function",-44} {"ms/frame",9} {"calls",10} {"us/call",9} {"total ms",10}");
        int shown = a.Flag("all") ? report.Rows.Count : Math.Min(15, report.Rows.Count);
        foreach (var r in report.Rows.Take(shown))
            Console.WriteLine($"  {Trim(r.Name, 44),-44} {r.MsPerFrame(report.Frames),9:0.000} {r.Calls,10} {r.MicrosPerCall,9:0.0} {r.Seconds * 1000,10:0.0}");
        if (shown < report.Rows.Count) Console.WriteLine($"  ... {report.Rows.Count - shown} more (--all)");
        Console.WriteLine();
        // A 60 fps frame is 16.7 ms: a mod using more than ~0.5 ms of it every frame is noticeable on slower PCs.
        var top = report.Rows[0];
        Console.WriteLine($"Most expensive: {top.Name}, {top.MsPerFrame(report.Frames):0.000} ms per frame. Times include what each function calls, so a caller and its callee both count the callee's time.");
        return 0;
    }

    static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
