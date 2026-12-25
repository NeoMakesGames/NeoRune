using System.Text;

namespace NeoRune.Cli;

/// <summary>neorune log: prints the lines a mod wrote with NeoRune.Log (a GVAS save with a "Lines" string array).</summary>
static class LogCommand
{
    public static string SaveGames => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dungeons2", "Saved", "SaveGames");

    public static int Run(Args a)
    {
        if (a.Positional.Count != 1) throw new UsageException("log needs <ModName> or a .sav path");
        var arg = a.Positional[0];
        var path = arg.EndsWith(".sav") ? arg : Find(arg);
        if (path == null)
            throw new FileNotFoundException($"No log for {arg} yet: neither {Path.Combine(SaveGames, $"NeoRune_{arg}.sav")} nor an Xbox app save exists. " +
                "The mod has not logged anything, or it has not run (try \"neorune doctor\").");
        if (!path.EndsWith(".sav")) Console.Error.WriteLine($"(from Xbox app save storage: {path})");
        var lines = ReadLines(path);
        foreach (var line in lines) Console.WriteLine(line);
        if (a.Flag("follow")) Follow(arg, path, lines.Count);
        return 0;
    }

    /// <summary>
    /// --follow: prints new lines as the mod writes them, until Ctrl+C. The game rewrites the whole file on each save, so new
    /// lines are the ones past the previous count; a shorter log means Log.Clear() ran (a new level), and it starts over.
    /// On the Xbox app version every save is a new blob, so the newest log is looked up again on each change.
    /// </summary>
    static void Follow(string arg, string path, int printed)
    {
        Console.Error.WriteLine("(following: Ctrl+C to stop)");
        var lastWrite = File.GetLastWriteTimeUtc(path);
        while (true)
        {
            Thread.Sleep(500);
            var current = arg.EndsWith(".sav") ? path : Find(arg) ?? path;
            if (!File.Exists(current)) continue;
            var written = File.GetLastWriteTimeUtc(current);
            if (current == path && written == lastWrite) continue;
            List<string> lines;
            try { lines = ReadLines(current); }
            catch (IOException) { continue; } // the game is writing it: try again next time
            if (lines.Count < printed) { Console.WriteLine("--- log cleared ---"); printed = 0; }
            for (int i = printed; i < lines.Count; i++) Console.WriteLine(lines[i]);
            printed = lines.Count;
            path = current;
            lastWrite = written;
        }
    }

    static List<string> ReadLines(string path) => ReadStringArray(File.ReadAllBytes(path), "Lines");

    /// <summary>
    /// The newest log of a mod: SaveGames\NeoRune_&lt;Mod&gt;.sav (Steam), or the Xbox app version's save storage, where
    /// SaveGameToSlot writes each slot as a blob in %LOCALAPPDATA%\Packages\&lt;game package&gt;\SystemAppData\wgs.
    /// Those blobs hold the same GVAS bytes; a mod's log is recognized by its save class, /Game/Mods/&lt;Mod&gt;/NeoRuneLogData.
    /// </summary>
    public static string? Find(string mod) => FindSave(mod, $"NeoRune_{mod}.sav", "NeoRuneLogData");

    /// <summary>The newest copy of one of a mod's NeoRune saves: SaveGames\fileName, or the Xbox app blob of that save class.</summary>
    public static string? FindSave(string mod, string fileName, string saveClass)
    {
        var file = Path.Combine(SaveGames, fileName);
        var xbox = FindXboxSave(mod, saveClass);
        if (!File.Exists(file)) return xbox;
        if (xbox == null) return file;
        return File.GetLastWriteTimeUtc(xbox) > File.GetLastWriteTimeUtc(file) ? xbox : file;
    }

    /// <summary>The Xbox app saves folders of Minecraft Dungeons II (one per signed-in user, under each package's wgs).</summary>
    public static IEnumerable<string> XboxSaveFolders()
    {
        var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        if (!Directory.Exists(packages)) return Array.Empty<string>();
        return Directory.EnumerateDirectories(packages)
            .Where(p => Path.GetFileName(p).Contains("Dungeons2", StringComparison.OrdinalIgnoreCase))
            .Select(p => Path.Combine(p, "SystemAppData", "wgs"))
            .Where(Directory.Exists);
    }

    static string? FindXboxSave(string mod, string saveClass)
    {
        var marker = Encoding.ASCII.GetBytes($"/Game/Mods/{mod}/{saveClass}");
        string? best = null;
        var bestTime = DateTime.MinValue;
        foreach (var wgs in XboxSaveFolders())
            foreach (var f in Directory.EnumerateFiles(wgs, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(f);
                if (name == "containers.index" || name.StartsWith("container.")) continue;
                var info = new FileInfo(f);
                if (info.Length > 16 * 1024 * 1024 || info.LastWriteTimeUtc <= bestTime) continue;
                try { if (IndexOfIgnoreCase(File.ReadAllBytes(f), marker) < 0) continue; }
                catch (IOException) { continue; }
                best = f; bestTime = info.LastWriteTimeUtc;
            }
        return best;
    }

    /// <summary>
    /// Finds the named array property and reads its FString elements. Names are matched ignoring case: Unreal names keep the
    /// spelling of their first use in the game, so "Lines" can be saved as "lines".
    /// </summary>
    public static List<string> ReadStringArray(byte[] data, string property)
    {
        var marker = Encoding.ASCII.GetBytes(property + "\0");
        int at = IndexOfIgnoreCase(data, marker);
        if (at < 0) return new();
        // Skip the tag's type names ("ArrayProperty", "StrProperty").
        var inner = Encoding.ASCII.GetBytes("StrProperty" + "\0");
        int typeAt = IndexOfIgnoreCase(data.AsSpan(at), inner);
        if (typeAt >= 0 && typeAt < 128) at += typeAt + inner.Length - marker.Length;
        // The tag layout differs between engine versions; scan for "count, then count valid FStrings".
        List<string>? fallback = null;
        int fallbackBytes = 0;
        for (int pos = at + marker.Length; pos < Math.Min(data.Length - 4, at + 256); pos++)
        {
            int count = BitConverter.ToInt32(data, pos);
            if (count <= 0 || count > 1_000_000) continue;
            var result = new List<string>();
            int p = pos + 4;
            while (result.Count < count && TryReadFString(data, ref p, out var s)) result.Add(s);
            if (result.Count != count) continue;
            // UE5.6 writes a four-byte payload size and one flags byte before the array. A byte inside that
            // size can itself look like count=1 and a tiny valid FString; don't accept the first weak match.
            bool sizedPayload = pos >= 5 && BitConverter.ToInt32(data, pos - 5) == p - pos;
            int after = p;
            bool terminal = TryReadFString(data, ref after, out var next) && next.Equals("None", StringComparison.OrdinalIgnoreCase);
            if (sizedPayload || terminal) return result;
            if (p - pos > fallbackBytes) { fallback = result; fallbackBytes = p - pos; }
        }
        return fallback ?? new();
    }

    /// <summary>Index of an ASCII byte pattern, ignoring letter case; -1 when absent.</summary>
    static int IndexOfIgnoreCase(ReadOnlySpan<byte> data, byte[] pattern)
    {
        static byte Lower(byte b) => b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b + 32) : b;
        for (int i = 0; i <= data.Length - pattern.Length; i++)
        {
            int j = 0;
            while (j < pattern.Length && Lower(data[i + j]) == Lower(pattern[j])) j++;
            if (j == pattern.Length) return i;
        }
        return -1;
    }

    static bool TryReadFString(byte[] d, ref int p, out string s)
    {
        s = "";
        if (p + 4 > d.Length) return false;
        int len = BitConverter.ToInt32(d, p);
        if (len == 0) { p += 4; return true; }
        if (len > 0)
        {
            if (len > 100_000 || p + 4 + len > d.Length || d[p + 4 + len - 1] != 0) return false;
            s = Encoding.Latin1.GetString(d, p + 4, len - 1);
            p += 4 + len;
            return true;
        }
        int chars = -len;
        if (chars > 100_000 || p + 4 + chars * 2 > d.Length) return false;
        s = Encoding.Unicode.GetString(d, p + 4, (chars - 1) * 2);
        p += 4 + chars * 2;
        return true;
    }
}
