namespace NeoRune.Packaging;

/// <summary>What a sound file in a mod's Sounds folder holds (read from its header).</summary>
public sealed record SoundInfo(string Format, int Channels, int SampleRate, int BitsPerSample, double Seconds);

/// <summary>
/// The mod's own sounds (ModSounds.PlayFile): .wav, .mp3, .ogg, .flac, .m4a/.aac and .wma files from the Sounds folder.
/// The build decodes each and turns it into a Wwise sound (a cooked event asset, like the game's), since the game plays
/// everything through Wwise.
/// </summary>
public static class SoundFiles
{
    public static readonly string[] Extensions = AudioDecoder.Extensions;

    /// <summary>Largest sound file accepted: bigger ones are usually a mistake (an uncompressed album).</summary>
    public const long MaxBytes = 50L * 1024 * 1024;

    public static bool IsSound(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>The sound files of a Sounds folder, with their path relative to it (forward slashes).</summary>
    public static List<(string Path, string Relative)> Find(string? directory) =>
        directory == null || !Directory.Exists(directory) ? new()
            : Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Where(IsSound).OrderBy(f => f, StringComparer.Ordinal)
                .Select(f => (f, Path.GetRelativePath(directory, f).Replace('\\', '/'))).ToList();

    /// <summary>Checks a sound file; returns why it can't be used, or null. <paramref name="info"/> is filled for a usable .wav.</summary>
    public static string? Check(string path, out SoundInfo? info)
    {
        info = null;
        var length = new FileInfo(path).Length;
        if (length > MaxBytes) return $"is {length / (1024 * 1024)} MB; sounds can be at most {MaxBytes / (1024 * 1024)} MB";
        if (Path.GetExtension(path).ToLowerInvariant() != ".wav") return null; // decoded (and checked) when the build converts it
        using var r = new BinaryReader(File.OpenRead(path));
        if (length < 44 || new string(r.ReadChars(4)) != "RIFF") return "is not a WAV file (no RIFF header): export it again as WAV";
        r.ReadInt32();
        if (new string(r.ReadChars(4)) != "WAVE") return "is not a WAV file (RIFF but not WAVE)";
        int format = 0, channels = 0, rate = 0, bits = 0;
        long dataBytes = -1;
        while (r.BaseStream.Position + 8 <= length)
        {
            var id = new string(r.ReadChars(4));
            long size = r.ReadUInt32();
            long next = r.BaseStream.Position + size + (size & 1);
            if (id == "fmt ")
            {
                format = r.ReadUInt16(); channels = r.ReadUInt16(); rate = r.ReadInt32(); r.ReadInt32(); r.ReadUInt16(); bits = r.ReadUInt16();
                // WAVE_FORMAT_EXTENSIBLE: the real format is the first two bytes of the sub-format GUID.
                if (format == 0xFFFE && size >= 26) { r.ReadUInt16(); r.ReadUInt16(); r.ReadUInt32(); format = r.ReadUInt16(); }
            }
            else if (id == "data") { dataBytes = Math.Min(size, length - r.BaseStream.Position); break; }
            r.BaseStream.Position = Math.Min(next, length);
        }
        if (format == 0) return "has no format chunk (damaged WAV file)";
        if (dataBytes < 0) return "has no sound data (damaged WAV file)";
        var name = format switch { 1 when bits is 8 or 16 or 24 or 32 => "PCM", 3 when bits == 32 => "float", _ => null };
        if (name == null) return $"uses WAV encoding 0x{format:X} that can't be converted: export it as 16-bit PCM WAV";
        if (channels is < 1 or > 8) return $"has {channels} channels";
        double seconds = format is 1 or 3 && bits > 0 && rate > 0 ? dataBytes / (double)(rate * channels * (bits / 8)) : 0;
        info = new SoundInfo(name, channels, rate, bits, seconds);
        return null;
    }
}

/// <summary>A problem with the mod's files, worded as a build error ("file: error NRxxxx: ...").</summary>
public sealed class PackageException(string message) : InvalidOperationException(message);


