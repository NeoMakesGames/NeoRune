using System.Text.RegularExpressions;
using NeoRune.Discovery;

namespace NeoRune.Cli;

/// <summary>A crash report the game wrote (Saved\Crashes\UECC-*): when, and the error message.</summary>
sealed record CrashReport(string Folder, DateTime TimeUtc, string Error, string? CommandLine)
{
    public static string CrashesDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dungeons2", "Saved", "Crashes");

    /// <summary>The crash reports, newest first.</summary>
    public static List<CrashReport> All(string? directory = null)
    {
        var dir = directory ?? CrashesDirectory;
        if (!Directory.Exists(dir)) return new();
        return Directory.EnumerateDirectories(dir, "UECC-*")
            .Select(d => Read(d))
            .OfType<CrashReport>()
            .OrderByDescending(c => c.TimeUtc)
            .ToList();
    }

    public static CrashReport? Read(string folder)
    {
        var xml = Path.Combine(folder, "CrashContext.runtime-xml");
        if (!File.Exists(xml)) return null;
        string text;
        try { text = File.ReadAllText(xml); }
        catch (IOException) { return null; }
        string? Tag(string name) => Regex.Match(text, $"<{name}>(.*?)</{name}>", RegexOptions.Singleline) is { Success: true } m
            ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : null;
        // TimeOfCrash is in ticks (100 ns since year 1, UTC), like .NET's DateTime.
        var time = long.TryParse(Tag("TimeOfCrash"), out var ticks) && ticks > 0 && ticks < DateTime.MaxValue.Ticks
            ? new DateTime(ticks, DateTimeKind.Utc) : File.GetLastWriteTimeUtc(xml);
        return new CrashReport(folder, time, Tag("ErrorMessage") ?? "", Tag("CommandLine"));
    }

    /// <summary>What the error message means, in plain words, and whether mods can cause it.</summary>
    public (string Explanation, bool ModsCanCause) Explain()
    {
        var e = Error;
        if (e.Contains("GPU Crash", StringComparison.OrdinalIgnoreCase) || e.Contains("D3D", StringComparison.Ordinal) && e.Contains("removed", StringComparison.OrdinalIgnoreCase))
            return ("The graphics driver crashed (a GPU crash). Mods don't cause this: update the graphics driver or lower the graphics settings.", false);
        if (Regex.Match(e, @"Failed to find function (\S+) in (\S+)") is { Success: true } missing)
            return ($"Script code called the function {missing.Groups[1].Value} on {ShortObject(missing.Groups[2].Value)}, which doesn't exist. " +
                "Usually a mod made for another version of the game: update or rebuild the mods that touch that screen.", true);
        if (e.Contains("ScriptCore.cpp"))
            return ("The Blueprint script engine stopped on an error in script code (a mod's or the game's). The first line of the error says which.", true);
        if (e.Contains("AsyncLoading", StringComparison.Ordinal))
            return ("A package failed to load. Usually a mod built for a different game build, or a damaged mod file: rebuild the mods with the NeoRune for this game build (\"neorune doctor\" checks), or remove outdated ones.", true);
        if (e.Contains("EXCEPTION_ACCESS_VIOLATION writing address 0x0000000000000457"))
            return ("A widget was added to one of the game's UI slots while the game was building that screen. Known for mods built with NeoRune before 0.5 that use GameUI.AddToSlot: rebuild them with the current NeoRune.", true);
        if (e.Contains("EXCEPTION_ACCESS_VIOLATION reading address 0x00000000000000d8"))
            return ("Often a list compared with null or used with ?? in mod code (lists are never null in Unreal, and that comparison reads a list as an object). Check the mods' code for \"list == null\" or \"list ?? ...\".", true);
        if (e.Contains("EXCEPTION_ACCESS_VIOLATION"))
            return ("The game read or wrote invalid memory. That can be the game itself or code it was running for a mod.", true);
        if (e.Contains("LowLevelFatalError") || e.Contains("Fatal error"))
            return ("The engine stopped on a fatal error (the first line of the error says where).", true);
        return ("No explanation known for this error.", true);
    }

    /// <summary>The last part of a long object path (…WorldMap_C_123.WorldMap → WorldMap in W_WorldMap_Activatable_C).</summary>
    static string ShortObject(string path)
    {
        var parts = path.Split('.', ':');
        return parts.Length >= 1 ? parts[^1] : path;
    }
}

/// <summary>A mod's breadcrumbs (NeoRune.Trail): "unixSeconds text" lines.</summary>
sealed record TrailStep(DateTime TimeUtc, string Text);

/// <summary>How one mod relates to a crash, from its trail.</summary>
sealed record ModVerdict(string Mod, List<TrailStep> Steps, string? Unfinished, double? LastSecondsBefore)
{
    /// <summary>A step began less than this long before the crash and never ended: the crash interrupted it.</summary>
    public const double InterruptedWindow = 120;
    /// <summary>Steps this close to the crash mean the mod was busy then.</summary>
    public const double ActiveWindow = 300;

    public bool Interrupted => Unfinished != null && LastSecondsBefore is { } s && s <= InterruptedWindow;
    public bool Active => LastSecondsBefore is { } s && s <= ActiveWindow;

    public static List<TrailStep> Parse(IEnumerable<string> lines)
    {
        var steps = new List<TrailStep>();
        foreach (var line in lines)
        {
            var space = line.IndexOf(' ');
            if (space <= 0 || !long.TryParse(line[..space], out var unix)) continue;
            steps.Add(new TrailStep(DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime, line[(space + 1)..]));
        }
        return steps;
    }

    /// <summary>The steps up to the crash (a few seconds of slack for clock rounding), the unfinished one and how long before the crash the last was.</summary>
    public static ModVerdict For(string mod, List<TrailStep> steps, DateTime crashUtc)
    {
        var before = steps.Where(s => s.TimeUtc <= crashUtc.AddSeconds(2)).ToList();
        string? unfinished = null;
        var open = new List<string>();
        foreach (var s in before)
        {
            if (s.Text.StartsWith("begin ")) open.Add(s.Text[6..]);
            else if (s.Text.StartsWith("end ")) open.Remove(s.Text[4..]);
            else if (s.Text.StartsWith("start ")) open.Clear(); // a new level: whatever ran before finished
        }
        if (open.Count > 0) unfinished = open[^1];
        double? last = before.Count > 0 ? Math.Max(0, (crashUtc - before[^1].TimeUtc).TotalSeconds) : null;
        return new ModVerdict(mod, before, unfinished, last);
    }
}

/// <summary>
/// neorune crash: explains the newest crash report (or "neorune crash 2" for the one before) and lines it up with the
/// breadcrumbs NeoRune mods leave (NeoRune.Trail), naming the mod and the step the crash interrupted.
/// "neorune crash --list" lists the recent reports.
/// </summary>
static class CrashCommand
{
    public static int Run(Args a)
    {
        var crashes = CrashReport.All(a.Get("crashes"));
        if (crashes.Count == 0)
        {
            Console.WriteLine($"No crash reports in {CrashReport.CrashesDirectory}.");
            return 0;
        }
        if (a.Flag("list"))
        {
            for (int i = 0; i < Math.Min(crashes.Count, 15); i++)
                Console.WriteLine($"{i + 1,3}. {crashes[i].TimeUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}  {FirstLine(crashes[i].Error)}");
            Console.WriteLine("Details: neorune crash <number>");
            return 0;
        }
        int index = a.Positional.Count > 0 && int.TryParse(a.Positional[0], out var n) ? n - 1 : 0;
        if (index < 0 || index >= crashes.Count) throw new UsageException($"there are {crashes.Count} crash reports: pick 1 to {crashes.Count}");
        var crash = crashes[index];

        Console.WriteLine($"Crash at {crash.TimeUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} ({Ago(DateTime.UtcNow - crash.TimeUtc)} ago)");
        Console.WriteLine($"  {crash.Folder}");
        Console.WriteLine();
        Console.WriteLine("Error");
        foreach (var line in crash.Error.Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).Take(4))
            Console.WriteLine($"  {line}");
        var (explanation, modsCanCause) = crash.Explain();
        Console.WriteLine();
        Console.WriteLine("What it means");
        Console.WriteLine($"  {explanation}");

        var game = GameInstall.FindAll().FirstOrDefault();
        var mods = game != null && Directory.Exists(GameInstall.ModsDirectory(game))
            ? Directory.EnumerateDirectories(GameInstall.ModsDirectory(game)).Select(Path.GetFileName).OfType<string>()
                .Where(m => !m.StartsWith("BlueprintLoader", StringComparison.OrdinalIgnoreCase)).OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList()
            : new List<string>();
        Console.WriteLine();
        Console.WriteLine("Mods");
        if (mods.Count == 0) { Console.WriteLine("  No mods found in the game's ~mods folder."); return 0; }

        var verdicts = new List<ModVerdict>();
        var untracked = new List<string>();
        foreach (var mod in mods)
        {
            var file = LogCommand.FindSave(mod, "NeoRune_" + mod + "_Trail.sav", "NeoRuneTrailData");
            if (file == null) { untracked.Add(mod); continue; }
            List<string> lines;
            try { lines = LogCommand.ReadStringArray(File.ReadAllBytes(file), "Steps"); }
            catch (IOException) { untracked.Add(mod); continue; }
            verdicts.Add(ModVerdict.For(mod, ModVerdict.Parse(lines), crash.TimeUtc));
        }

        foreach (var v in verdicts.OrderBy(v => v.Interrupted ? 0 : v.Active ? 1 : 2).ThenBy(v => v.LastSecondsBefore ?? double.MaxValue))
        {
            if (v.Interrupted)
                Console.WriteLine($"  [LIKELY] {v.Mod}: the crash came {Seconds(v.LastSecondsBefore!.Value)} into \"{v.Unfinished}\", which never finished.");
            else if (v.Active)
                Console.WriteLine($"  [active] {v.Mod}: was running ({Describe(v.Steps[^1])}, {Seconds(v.LastSecondsBefore!.Value)} before the crash).");
            else if (v.Steps.Count > 0)
                Console.WriteLine($"  [quiet]  {v.Mod}: nothing in the last {ModVerdict.ActiveWindow / 60:0} minutes before the crash (last: {Describe(v.Steps[^1])}, {Ago(TimeSpan.FromSeconds(v.LastSecondsBefore ?? 0))} before).");
            else
                Console.WriteLine($"  [quiet]  {v.Mod}: no breadcrumbs from before the crash.");
            if (v.Interrupted || v.Active)
                foreach (var step in v.Steps.TakeLast(5))
                    Console.WriteLine($"             {step.TimeUtc.ToLocalTime():HH:mm:ss}  {step.Text}");
        }
        if (untracked.Count > 0)
            Console.WriteLine($"  No breadcrumbs (not NeoRune mods, or built with NeoRune before 1.0): {string.Join(", ", untracked)}");

        Console.WriteLine();
        if (!modsCanCause) Console.WriteLine("Verdict: not caused by a mod.");
        else if (verdicts.FirstOrDefault(v => v.Interrupted) is { } culprit)
            Console.WriteLine($"Verdict: most likely {culprit.Mod} (\"{culprit.Unfinished}\"). To confirm, remove it from ~mods and do the same thing again.");
        else if (verdicts.Any(v => v.Active))
            Console.WriteLine("Verdict: no mod was in the middle of a risky step. The active mods above are the first suspects; remove them one at a time to find out.");
        else if (verdicts.Count == 0)
            Console.WriteLine("Verdict: unknown. None of the installed mods leaves breadcrumbs yet (mods built with NeoRune 1.0 do). Remove mods one at a time to find out.");
        else
            Console.WriteLine("Verdict: no NeoRune mod was doing anything right before the crash. If it happens again, remove mods one at a time to find out.");
        return 0;
    }

    static string FirstLine(string text)
    {
        var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return line.Length > 110 ? line[..107] + "..." : line;
    }

    static string Describe(TrailStep s) => s.Text.StartsWith("start ") ? $"started in {s.Text[6..]}" : $"\"{s.Text}\"";

    static string Seconds(double s) => s < 1 ? "under a second" : s < 120 ? $"{s:0} s" : $"{s / 60:0} min";

    static string Ago(TimeSpan t) => t.TotalMinutes < 1 ? $"{t.TotalSeconds:0} s" : t.TotalHours < 1 ? $"{t.TotalMinutes:0} min" : t.TotalDays < 1 ? $"{t.TotalHours:0.#} h" : $"{t.TotalDays:0.#} days";
}
