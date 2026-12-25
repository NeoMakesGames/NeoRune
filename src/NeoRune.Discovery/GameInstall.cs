using System.Text;
using System.Text.RegularExpressions;

namespace NeoRune.Discovery;

/// <summary>
/// Finds Minecraft Dungeons II installs (Steam libraries, Xbox app / Game Pass / Minecraft Launcher libraries on every
/// drive) and identifies which game build a folder holds, without starting the game.
/// </summary>
public static class GameInstall
{
    public const string FolderName = "Minecraft Dungeons II";

    /// <summary>
    /// The game executable per platform, relative to Dungeons\Binaries: Steam runs the Win64 build, the Xbox app /
    /// Game Pass / Minecraft Launcher version the WinGDK build (same game version, different binary and save system).
    /// </summary>
    public static readonly (string Platform, string Exe)[] Executables =
    {
        ("Win64", "Dungeons-Win64-Shipping.exe"),
        ("WinGDK", "Dungeons-WinGDK-Shipping.exe"),
    };

    /// <summary>The game's executable in a game folder, or null.</summary>
    public static (string Platform, string Path)? FindExecutable(string game)
    {
        foreach (var (platform, exe) in Executables)
        {
            var path = Path.Combine(game, "Dungeons", "Binaries", platform, exe);
            if (File.Exists(path)) return (platform, path);
        }
        return null;
    }

    /// <summary>
    /// True for the WinGDK (Xbox app) build. It keeps saves in Xbox save storage instead of
    /// %LOCALAPPDATA%\Dungeons2\Saved\SaveGames, so NeoRune.Log output can't be read with "neorune log" there.
    /// </summary>
    public static bool IsGdk(string game) => FindExecutable(game)?.Platform == "WinGDK";

    /// <summary>The running game processes (either platform).</summary>
    public static System.Diagnostics.Process[] RunningProcesses() =>
        Executables.SelectMany(e => System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(e.Exe))).ToArray();

    public static bool IsRunning() => RunningProcesses().Length > 0;

    public static string PaksDirectory(string game) => Path.Combine(game, "Dungeons", "Content", "Paks");
    public static string ModsDirectory(string game) => Path.Combine(PaksDirectory(game), "~mods");

    /// <summary>True when the folder looks like a game install (it has Dungeons\Content\Paks).</summary>
    public static bool IsGame(string folder) => Directory.Exists(PaksDirectory(folder));

    /// <summary>The first install found, or null. Prefer <see cref="FindAll"/> when reporting.</summary>
    public static string? Find() => FindAll().FirstOrDefault();

    /// <summary>Every install found: Steam libraries first, then Xbox app libraries.</summary>
    public static List<string> FindAll()
    {
        var found = new List<string>();
        foreach (var candidate in SteamCandidates().Concat(XboxCandidates()))
        {
            string full;
            try { full = Path.GetFullPath(candidate); } catch { continue; }
            if (IsGame(full) && !found.Contains(full, StringComparer.OrdinalIgnoreCase)) found.Add(full);
        }
        return found;
    }

    /// <summary>Where the search looks, for error messages and <c>neorune doctor</c>.</summary>
    public static IEnumerable<string> SearchedLocations() => SteamCandidates().Concat(XboxCandidates()).Distinct(StringComparer.OrdinalIgnoreCase);

    static IEnumerable<string> SteamCandidates()
    {
        var roots = new List<string> { @"C:\Program Files (x86)\Steam", @"C:\Program Files\Steam" };
        if (OperatingSystem.IsWindows())
        {
            foreach (var (key, value) in new[]
            {
                (@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath"),
                (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                (@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath"),
            })
            {
                try { if (Microsoft.Win32.Registry.GetValue(key, value, null) is string s && s.Length > 0) roots.Insert(0, s.Replace('/', '\\')); }
                catch { /* no access: fall back to the default folders */ }
            }
        }
        var libraries = new List<string>();
        foreach (var steam in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            libraries.Add(steam);
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            string text;
            try { if (!File.Exists(vdf)) continue; text = File.ReadAllText(vdf); } catch { continue; }
            foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
                libraries.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        }
        return libraries.Distinct(StringComparer.OrdinalIgnoreCase).Select(l => Path.Combine(l, "steamapps", "common", FolderName));
    }

    /// <summary>
    /// Xbox app libraries: every fixed drive's root .GamingRoot file lists its library folders (usually "XboxGames").
    /// The common folder names are tried as well, for drives where the file is missing or unreadable.
    /// </summary>
    static IEnumerable<string> XboxCandidates()
    {
        var result = new List<string>();
        DriveInfo[] drives;
        try { drives = DriveInfo.GetDrives(); } catch { drives = []; }
        foreach (var drive in drives)
        {
            bool ready;
            try { ready = drive.DriveType == DriveType.Fixed && drive.IsReady; } catch { ready = false; }
            if (!ready) continue;
            var root = drive.RootDirectory.FullName;
            var libraries = ReadGamingRoot(Path.Combine(root, ".GamingRoot")).Select(p => Path.Combine(root, p)).ToList();
            libraries.AddRange(new[] { "XboxGames", "Xbox Games" }.Select(n => Path.Combine(root, n)));
            foreach (var lib in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                result.Add(Path.Combine(lib, FolderName, "Content"));
                result.Add(Path.Combine(lib, FolderName));
            }
        }
        return result;
    }

    /// <summary>.GamingRoot: "RGBX", a uint32 count, then that many NUL-terminated UTF-16 paths relative to the drive root.</summary>
    public static List<string> ReadGamingRoot(string path)
    {
        var result = new List<string>();
        byte[] data;
        try { if (!File.Exists(path)) return result; data = File.ReadAllBytes(path); } catch { return result; }
        if (data.Length < 8 || Encoding.ASCII.GetString(data, 0, 4) != "RGBX") return result;
        int count = BitConverter.ToInt32(data, 4), p = 8;
        for (int i = 0; i < count && p + 1 < data.Length; i++)
        {
            int end = p;
            while (end + 1 < data.Length && (data[end] != 0 || data[end + 1] != 0)) end += 2;
            var s = Encoding.Unicode.GetString(data, p, end - p).TrimStart('\\');
            if (s.Length > 0) result.Add(s);
            p = end + 2;
        }
        return result;
    }

    /// <summary>Identifies the build installed in a game folder (fields stay empty when unknown).</summary>
    public static GameBuild Identify(string game)
    {
        var build = new GameBuild();
        if (FindExecutable(game) is { } found)
        {
            try { build.ExeStamp = ExeStamp(found.Path); } catch { }
            try { build.BuildId = SteamBuildId(found.Path); } catch { }
        }
        try { build.GameVersion = PackageVersion(game); } catch { }
        return build;
    }

    /// <summary>
    /// Whether two builds are the same game version. The executable stamp is exact; the store version and the Steam build id
    /// are used when the stamps are unknown or the installs come from different stores. Null when there is nothing to compare.
    /// </summary>
    public static bool? SameBuild(GameBuild a, GameBuild b)
    {
        if (a.ExeStamp.Length > 0 && b.ExeStamp.Length > 0 && a.ExeStamp == b.ExeStamp) return true;
        if (a.GameVersion.Length > 0 && b.GameVersion.Length > 0) return a.GameVersion == b.GameVersion;
        if (a.BuildId.Length > 0 && b.BuildId.Length > 0) return a.BuildId == b.BuildId;
        if (a.ExeStamp.Length > 0 && b.ExeStamp.Length > 0) return false;
        return null;
    }

    /// <summary>"1.1.1.0 (Steam build 25647713)": the most readable description of a build.</summary>
    public static string Describe(GameBuild b)
    {
        var parts = new List<string>();
        if (b.GameVersion.Length > 0) parts.Add(b.GameVersion);
        if (b.BuildId.Length > 0) parts.Add($"Steam build {b.BuildId}");
        if (parts.Count == 0 && b.ExeStamp.Length > 0) parts.Add($"exe {b.ExeStamp}");
        return parts.Count == 0 ? "unknown build" : parts.Count == 1 ? parts[0] : $"{parts[0]} ({parts[1]})";
    }

    /// <summary>PE timestamp + file size of the game executable: identifies the build offline.</summary>
    public static string ExeStamp(string exe)
    {
        var bytes = new byte[0x400];
        using (var f = File.OpenRead(exe)) f.ReadExactly(bytes);
        int e = BitConverter.ToInt32(bytes, 0x3c);
        var ts = BitConverter.ToUInt32(bytes, e + 8);
        return $"{ts:x8}-{new FileInfo(exe).Length:x}";
    }

    /// <summary>The Steam build id from appmanifest_*.acf, when the exe lives in a Steam library; else empty.</summary>
    public static string SteamBuildId(string exe)
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(exe)!);
        while (dir != null && !dir.Name.Equals("common", StringComparison.OrdinalIgnoreCase)) dir = dir.Parent;
        var steamapps = dir?.Parent;
        if (steamapps == null || !steamapps.Exists) return "";
        foreach (var acf in steamapps.GetFiles("appmanifest_*.acf"))
        {
            var text = File.ReadAllText(acf.FullName);
            if (!text.Contains(FolderName)) continue;
            var m = Regex.Match(text, "\"buildid\"\\s+\"(\\d+)\"");
            if (m.Success) return m.Groups[1].Value;
        }
        return "";
    }

    /// <summary>The game's package version from MicrosoftGame.config (present in Steam and Xbox installs), e.g. "1.1.1.0".</summary>
    public static string PackageVersion(string game)
    {
        var config = Path.Combine(game, "MicrosoftGame.config");
        if (!File.Exists(config)) return "";
        var m = Regex.Match(File.ReadAllText(config), "<Identity\\b[^>]*\\bVersion=\"([^\"]+)\"");
        return m.Success ? m.Groups[1].Value : "";
    }
}
