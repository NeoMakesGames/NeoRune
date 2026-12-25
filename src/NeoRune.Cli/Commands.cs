using System.IO.Compression;
using NeoRune.Bindings;
using NeoRune.Compiler;
using NeoRune.Discovery;
using NeoRune.Packaging;

namespace NeoRune.Cli;

static class Commands
{
    public const string Help = """
        NeoRune - C# mods for Minecraft Dungeons II

        Usage: neorune <command> [options]   (arguments can also come from @file.rsp)

          build      Compile a mod's C# sources to Blueprint packages and pack them.
                       --mod <Name> --out <dir> --source <file.cs>... --ref <file.dll>...
                       [--install] [--game <game folder>] [--tools <dir with retoc/repak>]
                       [--title <name>] [--version <x.y>] [--author <name>] [--author-url <url>]
                       [--description <text>]   (the Mods tab of Blueprint Loader 2.0)
                       [--images <dir>]   (PNG/JPG files packed into the mod for NeoRune.Images)
                       [--models <dir>]   (Blockbench .bbmodel files for Models.Spawn)
                       [--maps <dir>] [--enemies <dir>] (2.0 authored maps and custom enemies)
                       [--levels <dir>] (JSON actor placements cooked into native streaming levels)
                       [--layouts <dir>]   (JSON files placing models in levels, for Layouts.Place)
                       [--sounds <dir>]   (WAV/MP3/OGG/FLAC/M4A files for ModSounds.PlayFile, turned into Wwise sounds)
          install    Copy a built mod into the game's ~mods folder (skips unchanged files).
                       --mod <Name> --pak <dir with Name_P.*> [--game <game folder>]
                       [--bindings <NeoRune.Game.json>]  (warns NR0003 if the game is another build)
          doctor     Check the setup: game folders, Blueprint Loader, installed mods, and the game build
                     against your NeoRune.Sdk versions. Run it in a mod folder to also check that mod.
                       [--game <game folder>] [--project <mod folder or .csproj>]
          discover   Dump the running game's reflected API (read-only memory access).
                       [--out <api.json.gz>]
          bindings   Generate the C# bindings project from an API dump.
                       --api <api.json[.gz]> --out <dir> --abstractions <NeoRune.Abstractions.csproj>
          diff       Report API changes between two dumps (run after a game patch).
                       <old.json.gz> <new.json.gz>
          log        Print what a mod wrote with NeoRune.Log.
                       <ModName> | <file.sav>   [--follow]  (keep printing new lines while you play)
          test       Run the mod's [ModTests] classes as normal .NET code, without the game.
                       [--project <dir or .csproj>]
          pack       Build the mod in Release and zip it for Nexus (<Title>-<version>.zip in Release\).
                       [--project <dir or .csproj>] [--out <dir>]
          perf       What a mod's functions cost, from a profiling build (dotnet build -p:NeoRuneProfile=true).
                       <ModName> [--all]
          tune       Live tuning: change a running mod's NeoRune.Tuner values (Debug builds) without restarting.
                       <ModName> [key=value ...]   then type key=value, "list" or "quit"
          update     After a game update: which installed NeoRune mods use something the update changed.
                       [--game <dir>] [--api <new dump>]  (reads the running game's API when it's a build NeoRune hasn't seen)
          crash      Explain the newest crash report and name the mod that was running ([n] for an older one, --list).
          disasm     Print the bytecode of a generated (or any versioned) Blueprint package.
                       <file.uasset>
        """;

    /// <summary>The commands listed in <see cref="Help"/>.</summary>
    public static readonly string[] Names =
        ["build", "install", "doctor", "discover", "bindings", "diff", "log", "test", "pack", "perf", "tune", "update", "crash", "disasm"];

    /// <summary>The options each listed command reads. Anything else is almost always a typo, so it gets a warning.</summary>
    static readonly Dictionary<string, string[]> Options = new()
    {
        ["build"] = ["mod", "out", "source", "ref", "define", "translations", "requires", "install", "game", "tools", "bindings", "title", "version",
            "author", "author-url", "description", "images", "models", "maps", "enemies", "levels", "layouts", "sounds"],
        ["install"] = ["mod", "pak", "game", "bindings"],
        ["doctor"] = ["game", "project"],
        ["discover"] = ["out"],
        ["bindings"] = ["api", "out", "abstractions"],
        ["diff"] = [],
        ["log"] = ["follow"],
        ["test"] = ["project"],
        ["pack"] = ["project", "out"],
        ["perf"] = ["all", "game"],
        ["tune"] = [],
        ["update"] = ["game", "api"],
        ["crash"] = ["list", "crashes"],
        ["disasm"] = [],
    };

    /// <summary>One command's part of <see cref="Help"/>, or null for a command it doesn't list.</summary>
    public static string? HelpFor(string command)
    {
        var lines = Help.Split('\n');
        var start = Array.FindIndex(lines, l => l.StartsWith("  " + command + " "));
        if (start < 0) return null;
        var end = start + 1;
        while (end < lines.Length && lines[end].Length > 2 && lines[end][2] == ' ') end++;
        return "Usage: neorune " + command + "\n\n" + string.Join('\n', lines[start..end]).TrimEnd();
    }

    /// <summary>Warns about options the command doesn't read, such as "--folow", instead of silently ignoring them.</summary>
    public static void WarnUnknownOptions(string command, Args a)
    {
        if (!Options.TryGetValue(command, out var known)) return;
        foreach (var name in a.Names.Where(n => !known.Contains(n)))
            Console.Error.WriteLine($"neorune: warning: {command} has no option --{name}; it is ignored{DidYouMean(name, known, "--")}");
    }

    /// <summary>" (did you mean 'x'?)" for the closest of <paramref name="candidates"/>, or "" when none is close.</summary>
    public static string DidYouMean(string input, IEnumerable<string> candidates, string prefix = "")
    {
        var best = candidates.Select(c => (c, d: Distance(input, c))).OrderBy(x => x.d).FirstOrDefault();
        return best.c != null && best.d <= Math.Max(1, input.Length / 3) ? $" (did you mean '{prefix}{best.c}'?)" : "";
    }

    static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int previous = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int current = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), previous + (char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1));
                previous = current;
            }
        }
        return row[b.Length];
    }

    static string ToolsDir(Args a) =>
        a.Get("tools") ?? new[] { Path.Combine(AppContext.BaseDirectory, "tools"), AppContext.BaseDirectory }
            .FirstOrDefault(d => File.Exists(Path.Combine(d, "retoc.exe"))) ?? throw new UsageException("retoc/repak not found, pass --tools");

    public static int Build(Args a)
    {
        var mod = a.Require("mod");
        var outRoot = a.Require("out");
        var sources = a.All("source");
        if (sources.Count == 0) throw new UsageException("no --source files");
        var compiler = new ModCompiler(mod, sources, a.All("ref"), a.All("define"), a.Get("translations"))
        {
            Requires = (a.Get("requires") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            Info = new NeoRune.Assets.ModInfoData
            {
                ModName = a.Get("title") is { Length: > 0 } title ? title : mod,
                Version = a.Get("version"),
                Author = a.Get("author"),
                AuthorUrl = a.Get("author-url"),
                // A response file line can't hold a line break: "\n" written in the description is one.
                Description = a.Get("description")?.Replace("\\n", "\n"),
            },
        };
        var assets = Path.Combine(outRoot, "Assets");
        var ok = compiler.Compile(assets);
        foreach (var d in compiler.Diagnostics) Console.WriteLine(d);
        if (!ok) return 1;
        var packager = new ModPackager(ToolsDir(a));
        string stem;
        try { stem = packager.Pack(mod, assets, Path.Combine(outRoot, "Pak"), Path.Combine(outRoot, "Temp"), a.Get("images"), a.Get("sounds"), a.Get("models"), a.Get("layouts"), a.Get("maps"), a.Get("enemies"), a.Get("levels")); }
        catch (PackageException e) { Console.WriteLine(e.Message); return 1; }
        foreach (var warning in packager.Warnings) Console.WriteLine(warning);
        // What the mod uses of the game, for "neorune update" after a game update (installed next to the packages).
        compiler.WriteManifest(stem + ModPackager.ManifestExtension);
        Console.WriteLine($"NeoRune: {mod} -> {Path.GetDirectoryName(stem)}");
        if (a.Flag("install"))
        {
            var game = ModPackager.ResolveGame(a.Get("game"));
            if (GameInstall.IsRunning())
            {
                Console.WriteLine($"warning NR0002: {mod} was built but not installed: close Minecraft Dungeons II first (it locks ~mods).");
                return 0;
            }
            Console.WriteLine($"NeoRune: installed to {ModPackager.Install(stem, mod, game)}");
        }
        return 0;
    }

    /// <summary>Copies a packed mod into ~mods when it differs from what is installed.</summary>
    public static int Install(Args a)
    {
        var mod = a.Require("mod");
        var pak = a.Require("pak");
        var stem = Path.Combine(pak, mod + "_P");
        if (!File.Exists(stem + ".utoc")) throw new InvalidOperationException($"{stem}.utoc not found; build the mod first");
        var game = ModPackager.ResolveGame(a.Get("game"));
        if (a.Get("bindings") is { Length: > 0 } bindingsFile) WarnIfOtherBuild(mod, game, bindingsFile, stem);
        var target = Path.Combine(GameInstall.ModsDirectory(game), mod);
        var files = new List<string> { ".pak", ".utoc", ".ucas" };
        if (File.Exists(stem + ModPackager.ManifestExtension)) files.Add(ModPackager.ManifestExtension);
        bool upToDate = files.All(ext =>
        {
            var installed = Path.Combine(target, mod + "_P" + ext);
            return File.Exists(installed) && File.ReadAllBytes(installed).AsSpan().SequenceEqual(File.ReadAllBytes(stem + ext));
        });
        if (upToDate) { Console.WriteLine($"NeoRune: {mod} is already installed and up to date"); return 0; }
        if (GameInstall.IsRunning())
        {
            Console.WriteLine($"warning NR0002: {mod} was not installed: close Minecraft Dungeons II (it locks ~mods) and build again.");
            return 0;
        }
        Console.WriteLine($"NeoRune: installed {mod} to {ModPackager.Install(stem, mod, game)}");
        return 0;
    }

    /// <summary>
    /// NR0003: the installed game is not the build the SDK's bindings were generated from. Game updates are frequent and
    /// usually change nothing a mod uses, so when NeoRune knows both builds' APIs it only warns about what this mod uses
    /// that actually changed. The answer is remembered next to the packages, so unchanged mods aren't re-checked.
    /// </summary>
    static void WarnIfOtherBuild(string mod, string game, string bindingsFile, string stem)
    {
        var made = BindingsProject.ReadGameBuild(bindingsFile);
        if (made == null) return;
        var installed = GameInstall.Identify(game);
        if (GameInstall.SameBuild(made, installed) != false) return;
        var gameText = $"Minecraft Dungeons II is {GameInstall.Describe(installed)}, but this NeoRune.Sdk was made for {GameInstall.Describe(made)}";
        const string silence = "Set NeoRuneCheckGameBuild=false to silence this.";

        var manifestPath = stem + ModPackager.ManifestExtension;
        var manifest = File.Exists(manifestPath) ? ModManifest.Read(manifestPath) : null;
        var oldDump = UpdateCommand.FindDump(made);
        var newDump = UpdateCommand.FindDump(installed);
        if (manifest == null || oldDump == null || newDump == null)
        {
            Console.WriteLine($"warning NR0003: {mod}: {gameText}, and NeoRune doesn't know the new build's API yet, so it can't tell whether anything " +
                "this mod uses changed. Start the game, wait for the main menu and run \"neorune update\" once (it reads the API, read-only); " +
                $"later builds then check automatically. {silence}");
            return;
        }

        // Cached per (old build, new build, what the mod uses).
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            $"{Path.GetFileName(oldDump)}|{Path.GetFileName(newDump)}|{string.Join(",", manifest.Uses.Order(StringComparer.Ordinal))}")))[..16];
        var cache = stem + ".buildcheck";
        List<string> hits;
        if (File.Exists(cache) && File.ReadAllLines(cache) is [var cachedKey, .. var cachedHits] && cachedKey == key) hits = cachedHits.ToList();
        else
        {
            hits = ApiDiff.Changes(BindingsProject.LoadDump(oldDump), BindingsProject.LoadDump(newDump)).Where(c => c.Affects(manifest.Uses)).Select(c => c.Text).ToList();
            try { File.WriteAllLines(cache, hits.Prepend(key)); } catch (IOException) { }
        }
        if (hits.Count == 0) return; // The game changed, but nothing this mod uses: no reason to bother anyone.
        Console.WriteLine($"warning NR0003: {mod}: {gameText}, and the update changed {hits.Count} thing(s) this mod uses: " +
            string.Join("; ", hits.Take(5)) + (hits.Count > 5 ? $"; and {hits.Count - 5} more" : "") +
            $". Check that the mod still works, and update the version in <Project Sdk=\"NeoRune.Sdk/x.y.z\"> when a newer SDK is out. {silence}");
    }

    public static int Discover(Args a)
    {
        using var game = GameProcess.Attach();
        var dump = new ReflectionDumper(game, Console.WriteLine).Dump();
        var outPath = a.Get("out") ?? $"api-{(dump.Game.BuildId is { Length: > 0 } b ? b : dump.Game.ExeStamp)}.json.gz";
        if (outPath.EndsWith(".gz"))
        {
            var tmp = Path.GetTempFileName();
            dump.Save(tmp);
            using (var src = File.OpenRead(tmp)) using (var gz = new GZipStream(File.Create(outPath), CompressionLevel.SmallestSize)) src.CopyTo(gz);
            File.Delete(tmp);
        }
        else dump.Save(outPath);
        Console.WriteLine($"Wrote {outPath}: {dump.Types.Count} types (build {dump.Game.BuildId}, exe {dump.Game.ExeStamp})");
        return 0;
    }

    public static int Bindings(Args a)
    {
        var dump = BindingsProject.LoadDump(a.Require("api"));
        var outDir = a.Require("out");
        Directory.CreateDirectory(outDir);
        var warnings = BindingsProject.Write(dump, outDir, Path.GetFullPath(a.Require("abstractions")));
        File.WriteAllLines(Path.Combine(outDir, "skipped.txt"), warnings);
        Console.WriteLine($"Generated bindings for {dump.Types.Count} types into {outDir} ({warnings.Count} members skipped, see skipped.txt)");
        return 0;
    }

    public static int Diff(Args a)
    {
        if (a.Positional.Count != 2) throw new UsageException("diff needs <old> <new>");
        var report = ApiDiff.Compare(BindingsProject.LoadDump(a.Positional[0]), BindingsProject.LoadDump(a.Positional[1]));
        foreach (var line in report) Console.WriteLine(line);
        Console.WriteLine(report.Count == 0 ? "No breaking API changes." : $"{report.Count} change(s).");
        return 0;
    }

    public static int Disasm(Args a)
    {
        if (a.Positional.Count != 1) throw new UsageException("disasm needs <file.uasset>");
        Console.Write(NeoRune.Assets.Disassembler.Disassemble(a.Positional[0]));
        return 0;
    }
}
