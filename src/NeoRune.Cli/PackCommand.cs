using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using NeoRune.Packaging;

namespace NeoRune.Cli;

/// <summary>
/// neorune pack: builds the mod in Release (no live tuning, no profiling, not installed) and zips it for Nexus:
/// &lt;Mod&gt;/ with its packages and manifest, and a README.txt (the project's own, or one with install steps).
/// </summary>
static class PackCommand
{
    public static int Run(Args a)
    {
        var project = FindProject(a.Get("project") ?? Environment.CurrentDirectory)
            ?? throw new InvalidOperationException("No mod project here: run it in the mod's folder, or pass --project <folder or .csproj>.");
        var dir = Path.GetDirectoryName(project)!;
        var props = Properties(project, "NeoRuneModName", "NeoRuneModTitle", "NeoRuneModVersion", "Version", "NeoRuneModAuthor", "NeoRuneModAuthorUrl", "NeoRuneModDescription", "NeoRuneOutDir");
        var mod = props["NeoRuneModName"];
        if (mod.Length == 0) throw new InvalidOperationException($"{project} is not a NeoRune mod project (no NeoRuneModName).");
        var title = props["NeoRuneModTitle"] is { Length: > 0 } t ? t : mod;
        var version = props["NeoRuneModVersion"] is { Length: > 0 } v ? v : props["Version"] is { Length: > 0 } pv ? pv : "1.0";

        Console.WriteLine($"Building {title} {version} in Release...");
        var build = Run("dotnet", "build", project, "-c", "Release", "-nologo", "-v", "q",
            "-p:NeoRuneInstall=false", "-p:NeoRuneProfile=false", "-p:NeoRuneLiveTuning=false");
        if (build != 0) { Console.WriteLine("The Release build failed: fix the errors above and run neorune pack again."); return 1; }

        var outDir = props["NeoRuneOutDir"] is { Length: > 0 } o ? o : Path.Combine(dir, "bin", "NeoRune");
        var stem = Path.Combine(outDir, "Pak", mod + "_P");
        var files = new[] { ".pak", ".utoc", ".ucas", ModPackager.ManifestExtension };
        foreach (var ext in files.Take(3))
            if (!File.Exists(stem + ext)) throw new InvalidOperationException($"{stem}{ext} is missing after the build.");
        if (File.Exists(stem + ModPackager.ManifestExtension) && ModManifest.Read(stem + ModPackager.ManifestExtension)?.Profile != null)
            throw new InvalidOperationException("The build is still a profiling build (NeoRuneProfile is set in the project?): remove it before releasing.");

        var readme = File.Exists(Path.Combine(dir, "README.txt")) ? File.ReadAllText(Path.Combine(dir, "README.txt"))
            : Readme(title, version, mod, props["NeoRuneModAuthor"], props["NeoRuneModAuthorUrl"], props["NeoRuneModDescription"]);

        var releaseDir = a.Get("out") ?? Path.Combine(dir, "Release");
        Directory.CreateDirectory(releaseDir);
        var zipPath = Path.Combine(releaseDir, $"{FileName(title)}-{version}.zip");
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (var ext in files)
                if (File.Exists(stem + ext)) zip.CreateEntryFromFile(stem + ext, $"{mod}/{mod}_P{ext}", CompressionLevel.Optimal);
            using var entry = new StreamWriter(zip.CreateEntry("README.txt").Open(), new UTF8Encoding(false));
            entry.Write(readme.Replace("\r\n", "\n").Replace("\n", "\r\n"));
        }
        Console.WriteLine($"Packed {zipPath}");
        using (var zip = ZipFile.OpenRead(zipPath))
            foreach (var e in zip.Entries) Console.WriteLine($"  {e.FullName,-40} {e.Length,9:N0} bytes");
        Console.WriteLine("Upload it to Nexus as the main file. (Your installed copy is unchanged: dotnet build still installs the Debug build.)");
        return 0;
    }

    /// <summary>The README of a mod without its own README.txt: what it is and how to install it.</summary>
    internal static string Readme(string title, string version, string mod, string author, string authorUrl, string description)
    {
        var text = new StringBuilder();
        text.AppendLine($"{title.ToUpperInvariant()} {version}");
        text.AppendLine(new string('=', title.Length + version.Length + 1));
        if (author.Length > 0) text.AppendLine($"by {author}{(authorUrl.Length > 0 ? $" ({authorUrl})" : "")}");
        text.AppendLine();
        if (description.Length > 0) { text.AppendLine(description.Replace("\\n", "\n")); text.AppendLine(); }
        text.AppendLine("INSTALL");
        text.AppendLine("-------");
        text.AppendLine("1. Install Blueprint Loader: https://www.nexusmods.com/minecraftdungeons2/mods/2");
        text.AppendLine($"2. Extract the \"{mod}\" folder from this zip into the game's mods folder:");
        text.AppendLine("     Steam:    ...\\steamapps\\common\\Minecraft Dungeons II\\Dungeons\\Content\\Paks\\~mods");
        text.AppendLine("     Xbox app: ...\\Minecraft Dungeons II\\Content\\Dungeons\\Content\\Paks\\~mods");
        text.AppendLine($"   so that you have ~mods\\{mod}\\{mod}_P.pak (with its .utoc and .ucas next to it).");
        text.AppendLine("3. Start the game.");
        text.AppendLine();
        text.AppendLine("To uninstall, delete that folder.");
        text.AppendLine();
        text.AppendLine("Made with NeoRune (C# modding for Minecraft Dungeons II).");
        return text.ToString();
    }

    static string FileName(string title) => new string(title.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.').ToArray()) is { Length: > 0 } n ? n : "Mod";

    internal static string? FindProject(string path)
    {
        if (File.Exists(path) && path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) return Path.GetFullPath(path);
        if (!Directory.Exists(path)) return null;
        return Directory.EnumerateFiles(path, "*.csproj").FirstOrDefault(f => File.ReadAllText(f).Contains("NeoRune.Sdk"));
    }

    /// <summary>MSBuild properties of the project as a Release build sees them.</summary>
    internal static Dictionary<string, string> Properties(string project, params string[] names)
    {
        var args = new List<string> { "msbuild", project, "-p:Configuration=Release", "-nologo" };
        args.AddRange(names.Select(n => $"-getProperty:{n}"));
        var psi = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"Could not read the project's properties: {output.Trim()}");
        var result = names.ToDictionary(n => n, _ => "");
        using var doc = JsonDocument.Parse(output);
        if (doc.RootElement.TryGetProperty("Properties", out var all))
            foreach (var n in names)
                if (all.TryGetProperty(n, out var value)) result[n] = value.GetString() ?? "";
        return result;
    }

    static int Run(string exe, params string[] args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var p = Process.Start(psi)!;
        p.WaitForExit();
        return p.ExitCode;
    }
}
