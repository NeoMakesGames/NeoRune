using System.IO.Compression;
using System.Text.Json;
using NeoRune.Bindings;
using NeoRune.Discovery;
using NeoRune.Packaging;

namespace NeoRune.Cli;

/// <summary>A mod's manifest (&lt;Mod&gt;_P.neorune.json, written by the compiler): what it uses of the game, and for which build.</summary>
sealed record ModManifest(string Mod, string? NeoRune, GameBuild? Game, List<string> Uses, List<string>? Profile = null, string? Version = null, List<string>? Requires = null)
{
    /// <summary>
    /// What's wrong with the installed mods' requirements ("BetterArmor>=2.0"): a required mod missing, or older than
    /// needed. Mods built before 1.0 have no manifest: they count as installed, with an unknown version.
    /// </summary>
    public static List<string> CheckRequirements(IReadOnlyList<ModManifest> manifests, IReadOnlyCollection<string> installedFolders)
    {
        var problems = new List<string>();
        foreach (var m in manifests)
            foreach (var requirement in m.Requires ?? new())
            {
                var parts = requirement.Split(">=", 2, StringSplitOptions.TrimEntries);
                var name = parts[0];
                var other = manifests.FirstOrDefault(o => o.Mod.Equals(name, StringComparison.OrdinalIgnoreCase));
                bool present = other != null || installedFolders.Any(f => f.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (!present) { problems.Add($"{m.Mod} needs {requirement}, which isn't installed."); continue; }
                if (parts.Length < 2 || other?.Version is not { } have) continue;
                if (ParseVersion(have) is { } h && ParseVersion(parts[1]) is { } need && h < need)
                    problems.Add($"{m.Mod} needs {name} {parts[1]} or newer; {have} is installed.");
            }
        return problems;
    }

    static System.Version? ParseVersion(string text)
    {
        var digits = new string(text.TakeWhile(c => char.IsDigit(c) || c == '.').ToArray()).Trim('.');
        if (digits.Length == 0) return null;
        if (!digits.Contains('.')) digits += ".0";
        return System.Version.TryParse(digits, out var v) ? v : null;
    }

    public static ModManifest? Read(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            var game = root.TryGetProperty("game", out var g) && g.ValueKind == JsonValueKind.Object ? g.Deserialize<GameBuild>(ApiDump.Options) : null;
            var uses = root.TryGetProperty("uses", out var u) && u.ValueKind == JsonValueKind.Array
                ? u.EnumerateArray().Select(x => x.GetString()).OfType<string>().ToList() : new List<string>();
            var profile = root.TryGetProperty("profile", out var pr) && pr.ValueKind == JsonValueKind.Array
                ? pr.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : null;
            var requires = root.TryGetProperty("requires", out var rq) && rq.ValueKind == JsonValueKind.Array
                ? rq.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList() : null;
            return new ModManifest(root.GetProperty("mod").GetString() ?? "", root.TryGetProperty("neoRune", out var v) ? v.GetString() : null, game, uses, profile,
                root.TryGetProperty("version", out var mv) ? mv.GetString() : null, requires);
        }
        catch (Exception e) when (e is JsonException or IOException or KeyNotFoundException or InvalidOperationException) { return null; }
    }
}

/// <summary>
/// neorune update: after a game update, says which installed NeoRune mods use something the update removed or changed.
/// It compares the API of the build each mod was made for with the installed game's (API dumps travel with the tool and
/// are cached in %LOCALAPPDATA%\NeoRune\api; a build it hasn't seen is read from the running game, read-only, like
/// "neorune discover"), and checks each change against the mod's manifest.
/// </summary>
static class UpdateCommand
{
    public static string CacheDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeoRune", "api");

    /// <summary>Folders with API dumps: the cache, then the ones shipped with the tool.</summary>
    static IEnumerable<string> DumpFolders()
    {
        yield return CacheDirectory;
        yield return Path.Combine(AppContext.BaseDirectory, "api");
    }

    /// <summary>A dump of that build: the file named after its Steam build id or exe stamp, else any whose header matches.</summary>
    internal static string? FindDump(GameBuild build)
    {
        var files = DumpFolders().Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*.json.gz")).ToList();
        string Stem(string f) => Path.GetFileName(f)[..^".json.gz".Length];
        var named = files.FirstOrDefault(f => build.BuildId.Length > 0 && Stem(f) == build.BuildId || build.ExeStamp.Length > 0 && Stem(f) == build.ExeStamp);
        if (named != null) return named;
        foreach (var f in files)
        {
            try { if (GameInstall.SameBuild(BindingsProject.LoadDump(f).Game, build) == true) return f; }
            catch (Exception e) when (e is IOException or JsonException or InvalidDataException) { }
        }
        return null;
    }

    public static int Run(Args a)
    {
        var game = ModPackager.ResolveGame(a.Get("game"));
        var installed = GameInstall.Identify(game);
        Console.WriteLine($"Game: {GameInstall.Describe(installed)}");
        var modsDir = GameInstall.ModsDirectory(game);
        var manifests = new List<ModManifest>();
        var unknown = new List<string>();
        if (Directory.Exists(modsDir))
            foreach (var dir in Directory.EnumerateDirectories(modsDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith("BlueprintLoader", StringComparison.OrdinalIgnoreCase)) continue;
                var file = Directory.EnumerateFiles(dir, "*" + ModPackager.ManifestExtension).FirstOrDefault();
                if (file != null && ModManifest.Read(file) is { } m) manifests.Add(m);
                else unknown.Add(name);
            }
        if (manifests.Count == 0)
        {
            Console.WriteLine(unknown.Count == 0 ? "No mods installed." : $"No NeoRune 1.0 mods installed (mods built before NeoRune 1.0 have no manifest to check): {string.Join(", ", unknown)}.");
            return 0;
        }

        // The new API: given, known, or read from the running game.
        string? newDump = a.Get("api") ?? FindDump(installed);
        var outdated = manifests.Where(m => m.Game == null || GameInstall.SameBuild(m.Game, installed) != true).ToList();
        if (outdated.Count > 0 && newDump == null)
        {
            if (!GameInstall.IsRunning())
            {
                Console.WriteLine($"NeoRune doesn't know this game build yet. Start the game, wait for the main menu, and run \"neorune update\" again: it reads the game's API (read-only).");
                Console.WriteLine("If the game crashes at startup because of an outdated mod, move that mod's folder out of ~mods first.");
                return 1;
            }
            Console.WriteLine("Reading the running game's API (read-only)...");
            newDump = SaveDump(Discover());
        }

        ApiDump? newApi = newDump != null ? BindingsProject.LoadDump(newDump) : null;
        var diffs = new Dictionary<string, List<ApiChange>>();
        int problems = 0;
        Console.WriteLine();
        foreach (var m in manifests)
        {
            var label = m.NeoRune != null ? $"{m.Mod} (NeoRune {m.NeoRune})" : m.Mod;
            if (m.Game != null && GameInstall.SameBuild(m.Game, installed) == true)
            {
                Console.WriteLine($"  [ok]      {label}: made for this game build.");
                continue;
            }
            if (m.Game == null || FindDump(m.Game) is not { } oldDump)
            {
                Console.WriteLine($"  [unknown] {label}: made for {(m.Game != null ? GameInstall.Describe(m.Game) : "an unknown build")}, whose API this NeoRune doesn't have. Update NeoRune (dotnet tool update -g NeoRune.Tool).");
                continue;
            }
            var key = oldDump;
            if (!diffs.TryGetValue(key, out var changes)) diffs[key] = changes = ApiDiff.Changes(BindingsProject.LoadDump(oldDump), newApi!);
            var hits = changes.Where(c => c.Affects(m.Uses)).ToList();
            if (hits.Count == 0)
            {
                Console.WriteLine($"  [ok]      {label}: made for {GameInstall.Describe(m.Game)}, but none of the {m.Uses.Count} game classes, functions and properties it uses changed. It should keep working.");
                continue;
            }
            problems++;
            Console.WriteLine($"  [BREAKS]  {label}: uses {hits.Count} thing(s) this game update removed or changed:");
            foreach (var h in hits.Take(12)) Console.WriteLine($"              {h.Text}");
            if (hits.Count > 12) Console.WriteLine($"              ... and {hits.Count - 12} more");
            Console.WriteLine("            Its author needs to rebuild it with a NeoRune.Sdk made for this game build (and fix what changed); until then, remove it from ~mods.");
        }
        if (unknown.Count > 0)
            Console.WriteLine($"  Not checked (not NeoRune mods, or built before NeoRune 1.0): {string.Join(", ", unknown)}");
        foreach (var problem in ModManifest.CheckRequirements(manifests, manifests.Select(m => m.Mod).Concat(unknown).ToList()))
        {
            problems++;
            Console.WriteLine($"  [missing] {problem}");
        }
        Console.WriteLine();
        Console.WriteLine(problems == 0 ? "No installed NeoRune mod is affected by the game update." : $"{problems} mod(s) use something the game update changed.");
        return problems == 0 ? 0 : 1;
    }

    static ApiDump Discover()
    {
        using var process = GameProcess.Attach();
        return new ReflectionDumper(process, _ => { }).Dump();
    }

    /// <summary>Saves a dump into the cache as &lt;build id or exe stamp&gt;.json.gz.</summary>
    static string SaveDump(ApiDump dump)
    {
        Directory.CreateDirectory(CacheDirectory);
        var id = dump.Game.BuildId is { Length: > 0 } b ? b : dump.Game.ExeStamp;
        var path = Path.Combine(CacheDirectory, $"{id}.json.gz");
        var tmp = Path.GetTempFileName();
        dump.Save(tmp);
        using (var src = File.OpenRead(tmp)) using (var gz = new GZipStream(File.Create(path), CompressionLevel.SmallestSize)) src.CopyTo(gz);
        File.Delete(tmp);
        Console.WriteLine($"Saved the API of {GameInstall.Describe(dump.Game)} to {path}");
        return path;
    }
}
