using System.Text.RegularExpressions;
using NeoRune.Bindings;
using NeoRune.Discovery;

namespace NeoRune.Cli;

/// <summary>
/// neorune doctor: checks everything a mod needs to load (game folder, Blueprint Loader, installed files, game build
/// against the SDK's bindings) and prints what to do about each problem. Read-only.
/// </summary>
static class DoctorCommand
{
    internal static bool IsBlueprintLoader(string name) =>
        name.StartsWith("BlueprintLoader", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("BetterBlueprintLoader", StringComparison.OrdinalIgnoreCase);

    static int problems;

    static void Ok(string text) => Console.WriteLine($"  [ok]   {text}");
    static void Info(string text) => Console.WriteLine($"         {text}");
    static void Warn(string text) => Console.WriteLine($"  [warn] {text}");
    static void Fail(string text) { problems++; Console.WriteLine($"  [FAIL] {text}"); }

    public static int Run(Args a)
    {
        problems = 0;
        var project = FindProject(a.Get("project"));

        Console.WriteLine("Game");
        var game = CheckGame(a.Get("game") ?? project?.GameDir);
        var build = game != null ? GameInstall.Identify(game) : null;
        if (GameInstall.IsRunning()) Warn("The game is running: builds can't install mods until you close it (warning NR0002).");
        else Ok("The game is not running (builds can install).");
        bool gdk = game != null && GameInstall.IsGdk(game);
        if (gdk)
        {
            Info("This is the Xbox app version (WinGDK): saves, and so mod logs, go to Xbox save storage instead of SaveGames.");
            if (LogCommand.XboxSaveFolders().Any()) Ok("Xbox save storage found: \"neorune log <Mod>\" reads logs from there.");
            else Warn("No Xbox save storage found yet (it appears after the game first saves). Until then \"neorune log\" has nothing to read.");
        }

        if (game != null)
        {
            Console.WriteLine();
            Console.WriteLine("Mods folder");
            CheckMods(game);
        }

        Console.WriteLine();
        Console.WriteLine("NeoRune.Sdk versions (NuGet cache)");
        CheckSdks(build);

        if (project != null)
        {
            Console.WriteLine();
            Console.WriteLine($"Mod project {project.Path}");
            CheckProject(project, game, build);
        }

        Console.WriteLine();
        Console.WriteLine(problems > 0
            ? $"{problems} problem(s) found: fix the [FAIL] lines above (more help in docs\\troubleshooting.md of the NeoRune download)."
            : "No problems found. If a mod still seems not to run: mods that only log show nothing in game; check with \"neorune log <ModName>\" after reaching the main menu.");
        return problems == 0 ? 0 : 1;
    }

    static string? CheckGame(string? configured)
    {
        if (configured is { Length: > 0 })
        {
            if (!GameInstall.IsGame(configured))
            {
                Fail($"\"{configured}\" (NeoRuneGameDir / --game) is not a game folder: it must contain Dungeons\\Content\\Paks.");
                return null;
            }
            Ok($"Game folder (configured): {configured}");
            Info($"Build: {GameInstall.Describe(GameInstall.Identify(configured))}");
            return configured;
        }
        var all = GameInstall.FindAll();
        if (all.Count == 0)
        {
            Fail("Minecraft Dungeons II was not found. Looked in:");
            foreach (var place in GameInstall.SearchedLocations()) Info(place);
            Info("Set NeoRuneGameDir in your mod's .csproj to the folder that contains \"Dungeons\", or pass --game here.");
            return null;
        }
        Ok($"Game folder: {all[0]}");
        Info($"Build: {GameInstall.Describe(GameInstall.Identify(all[0]))}");
        foreach (var other in all.Skip(1))
            Warn($"Another install: {other} ({GameInstall.Describe(GameInstall.Identify(other))}). Builds install into the first one; set NeoRuneGameDir to pick another.");
        return all[0];
    }

    static void CheckMods(string game)
    {
        var paks = GameInstall.PaksDirectory(game);
        var mods = GameInstall.ModsDirectory(game);
        if (!Directory.Exists(mods))
        {
            Fail($"{mods} does not exist. Install Blueprint Loader (https://www.nexusmods.com/minecraftdungeons2/mods/2), which goes there.");
            return;
        }

        var loader = Directory.EnumerateFiles(paks, "*.pak", SearchOption.AllDirectories)
            .FirstOrDefault(f => IsBlueprintLoader(Path.GetFileNameWithoutExtension(f)));
        if (loader == null)
            Fail("Blueprint Loader is not installed. NeoRune mods need it: https://www.nexusmods.com/minecraftdungeons2/mods/2 (extract it into ~mods).");
        else
        {
            var stem = loader[..^4];
            if (!File.Exists(stem + ".utoc") || !File.Exists(stem + ".ucas"))
                Fail($"Blueprint Loader is incomplete: {Path.GetFileName(stem)}.pak needs its .utoc and .ucas next to it ({Path.GetDirectoryName(loader)}).");
            else Ok($"Blueprint Loader: {Path.GetRelativePath(paks, Path.GetDirectoryName(loader)!)}");
        }

        // Mods that need other mods (NeoRuneRequires).
        var manifests = Directory.EnumerateDirectories(mods)
            .Select(d => Directory.EnumerateFiles(d, "*" + NeoRune.Packaging.ModPackager.ManifestExtension).FirstOrDefault())
            .OfType<string>().Select(ModManifest.Read).OfType<ModManifest>().ToList();
        var folders = Directory.EnumerateDirectories(mods).Select(Path.GetFileName).OfType<string>().ToList();
        foreach (var problem in ModManifest.CheckRequirements(manifests, folders)) Fail(problem);

        foreach (var dir in Directory.EnumerateDirectories(mods).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(dir);
            if (IsBlueprintLoader(name)) continue;
            var files = Directory.EnumerateFiles(dir).Select(Path.GetFileName).ToList();
            var stems = files.Where(f => f!.EndsWith(".pak") || f.EndsWith(".utoc") || f.EndsWith(".ucas")).Select(f => Path.GetFileNameWithoutExtension(f!)).Distinct().ToList();
            if (stems.Count == 0) { Warn($"{name}: no .pak/.utoc/.ucas files"); continue; }
            foreach (var s in stems)
            {
                var missing = new[] { ".pak", ".utoc", ".ucas" }.Where(ext => !files.Contains(s + ext)).ToList();
                if (missing.Count > 0) Fail($"{name}: {s} is missing {string.Join(", ", missing)} (a mod needs all three files).");
                else
                {
                    var log = LogCommand.Find(name);
                    Ok(log != null
                        ? $"{name} (last logged {File.GetLastWriteTime(log):yyyy-MM-dd HH:mm}: neorune log {name})"
                        : $"{name}");
                }
            }
        }
    }

    static string NuGetPackages() =>
        Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } p ? p
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

    static void CheckSdks(GameBuild? build)
    {
        var root = Path.Combine(NuGetPackages(), "neorune.sdk");
        if (!Directory.Exists(root))
        {
            Info("None yet (they are downloaded by the first \"dotnet build\" of a mod).");
            return;
        }
        foreach (var dir in Directory.EnumerateDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var version = Path.GetFileName(dir);
            var made = BindingsProject.ReadGameBuild(Path.Combine(dir, "ref", BindingsProject.GameBuildFile));
            if (made == null) { Info($"{version}: made before 0.2, game build not recorded"); continue; }
            var same = build == null ? null : GameInstall.SameBuild(made, build);
            var text = $"{version}: made for {GameInstall.Describe(made)}";
            if (same == false) Warn(text + " (not your game's build)");
            else if (same == true) Ok(text + " (matches your game)");
            else Info(text);
        }
    }

    sealed record Project(string Path, string Name, string? SdkVersion, string? GameDir, string Directory);

    /// <summary>The mod project in --project or the current folder: its mod name, SDK version and NeoRuneGameDir.</summary>
    static Project? FindProject(string? hint)
    {
        var path = hint ?? Environment.CurrentDirectory;
        if (System.IO.Directory.Exists(path))
            path = System.IO.Directory.EnumerateFiles(path, "*.csproj").FirstOrDefault() ?? "";
        if (!File.Exists(path)) return null;
        var text = File.ReadAllText(path);
        var sdk = Regex.Match(text, "NeoRune\\.Sdk/([^\"\\s]+)");
        if (!sdk.Success && !text.Contains("NeoRune.Sdk")) return null;
        string? Property(string name) => Regex.Match(text, $"<{name}>([^<]*)</{name}>") is { Success: true } m ? m.Groups[1].Value.Trim() : null;
        return new Project(path, Property("NeoRuneModName") ?? System.IO.Path.GetFileNameWithoutExtension(path),
            sdk.Success ? sdk.Groups[1].Value : null, Property("NeoRuneGameDir"), System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
    }

    static void CheckProject(Project p, string? game, GameBuild? build)
    {
        if (p.SdkVersion == null) Warn("Could not read the NeoRune.Sdk version from <Project Sdk=\"NeoRune.Sdk/x.y.z\">.");
        else
        {
            var sdkDir = Path.Combine(NuGetPackages(), "neorune.sdk", p.SdkVersion.ToLowerInvariant());
            if (!Directory.Exists(sdkDir)) Info($"NeoRune.Sdk {p.SdkVersion} is not downloaded yet: \"dotnet build\" downloads it.");
            else
            {
                Ok($"NeoRune.Sdk {p.SdkVersion}");
                var made = BindingsProject.ReadGameBuild(Path.Combine(sdkDir, "ref", BindingsProject.GameBuildFile));
                if (made != null && build != null && GameInstall.SameBuild(made, build) == false)
                    Warn($"This SDK was made for {GameInstall.Describe(made)}, your game is {GameInstall.Describe(build)}. Use a newer SDK when one is out.");
            }
        }

        var pak = Path.Combine(p.Directory, "bin", "NeoRune", "Pak", p.Name + "_P.utoc");
        if (!File.Exists(pak)) { Fail($"Not built yet: run \"dotnet build\" in {p.Directory}."); return; }
        Ok($"Built: {Path.GetDirectoryName(pak)}");
        if (game == null) return;

        var installed = Path.Combine(GameInstall.ModsDirectory(game), p.Name);
        var stem = pak[..^5];
        var stale = new[] { ".pak", ".utoc", ".ucas" }.Where(ext =>
        {
            var target = Path.Combine(installed, p.Name + "_P" + ext);
            return !File.Exists(target) || !File.ReadAllBytes(target).AsSpan().SequenceEqual(File.ReadAllBytes(stem + ext));
        }).ToList();
        if (stale.Count == 3) Fail($"Not installed in {installed}. Close the game and run \"dotnet build\" again (or \"neorune install --mod {p.Name} --pak {Path.GetDirectoryName(pak)}\").");
        else if (stale.Count > 0) Fail($"The installed copy is out of date ({string.Join(", ", stale)} differ). Close the game and run \"dotnet build\" again.");
        else Ok($"Installed and up to date: {installed}");
    }
}
