using System.Text;

namespace NeoRune.Packaging;

/// <summary>One sound in a generated bank: an event that plays a sound object whose media is the given .wem.</summary>
public sealed record WwiseSound(string Name, uint EventId, uint ActionId, uint SoundId, uint MediaId, byte[] Wem);

/// <summary>
/// Writes Wwise SoundBanks (.bnk) for mod sounds. This game has no Unreal audio device: everything it hears goes
/// through Wwise, so a mod's .wav files become a bank with one event per sound (Event -> Play action -> Sound with the
/// PCM media embedded). The layout follows wwiser's bank parser (bnnm/wwiser).
/// The engine only loads banks of its own version, so the version is a parameter.
/// </summary>
public static class WwiseBank
{
    /// <summary>Bank versions of the Wwise releases a UE 5.6 game can use (2022.1 ... 2025.1).</summary>
    public static readonly int[] CandidateVersions = { 145, 150, 154, 160, 168, 169, 171, 172 };

    /// <summary>Wwise's id of a name: 32-bit FNV-1 of the lowercase name.</summary>
    public static uint Id(string name)
    {
        uint h = 2166136261;
        foreach (var b in Encoding.UTF8.GetBytes(name.ToLowerInvariant())) { h *= 16777619; h ^= b; }
        return h;
    }

    public const uint PcmCodec = 0x00010001;
    const uint ActionPlay = 0x0403;
    const int Alignment = 16;

    /// <summary>Minecraft Dungeons II's Wwise: bank version 154 (Wwise 2024.1), project id 12608, master bus "Master Audio Bus" (read from its own banks 2026-10-09).</summary>
    public const int GameVersion = 154;
    public const uint GameProjectId = 12608;
    public static readonly uint GameMasterBus = Id("Master Audio Bus");
    /// <summary>
    /// The bus the game's gameplay sound effects play on (the bus its top "gameplay" mixer outputs to, read from the
    /// bridge sound's bank). The sound effects slider is applied there, so mod sounds on it follow the slider like the
    /// game's own (an RTPC curve of our own on RTPC_SoundEffectsVolume muted them: the game drives that differently).
    /// </summary>
    public const uint GameSfxBus = 0x02FEB549;
    /// <summary>Bank types (BKHD dwSoundBankType): user-defined, or an auto-defined bank for one event (what the game's are).</summary>
    public const uint UserBank = 0, EventBank = 30;

    /// <param name="embedMedia">Put the .wem files in the bank (DIDX/DATA). Otherwise the bank only references them by id and they're loaded separately (as the game's event banks do).</param>
    public static byte[] Build(int version, uint bankId, uint busId, IReadOnlyList<WwiseSound> sounds, uint projectId = GameProjectId, uint bankType = UserBank, bool embedMedia = true)
    {
        // Media offsets inside DATA, each aligned.
        var offsets = new List<int>();
        int dataSize = 0;
        foreach (var s in sounds)
        {
            dataSize = Align(dataSize);
            offsets.Add(dataSize);
            dataSize += s.Wem.Length;
        }
        bool hasData = embedMedia && sounds.Count > 0;

        using var ms = new MemoryStream();
        var w = new BinaryWriter(ms);

        // BKHD, padded so DATA starts aligned (the padding is allowed: readers skip the rest of the chunk).
        int didxSize = 12 * sounds.Count;
        int bkhdBody = 0x28;
        int dataStart = 8 + bkhdBody + 8 + didxSize + 8;
        if (hasData) bkhdBody += (Alignment - dataStart % Alignment) % Alignment;
        Chunk(w, "BKHD", bkhdBody, () =>
        {
            w.Write((uint)version);
            w.Write(bankId);
            w.Write(Id("sfx"));
            w.Write((uint)Alignment);   // uAltValues: alignment, not device memory
            w.Write(projectId);
            w.Write(bankType);
            w.Write(new byte[16]);      // bank hash
            w.Write(new byte[bkhdBody - 0x28]);
        });

        if (hasData)
        {
            Chunk(w, "DIDX", didxSize, () =>
            {
                for (int i = 0; i < sounds.Count; i++) { w.Write(sounds[i].MediaId); w.Write((uint)offsets[i]); w.Write((uint)sounds[i].Wem.Length); }
            });
            Chunk(w, "DATA", dataSize, () =>
            {
                long start = ms.Position;
                for (int i = 0; i < sounds.Count; i++)
                {
                    while (ms.Position - start < offsets[i]) w.Write((byte)0);
                    w.Write(sounds[i].Wem);
                }
            });
        }

        var items = new List<(byte Type, byte[] Body)>();
        foreach (var s in sounds) items.Add((2, SoundObject(version, s, busId)));
        foreach (var s in sounds) items.Add((3, PlayAction(version, s, bankId)));
        foreach (var s in sounds) items.Add((4, Event(version, s)));
        int hircSize = 4 + items.Sum(i => 5 + i.Body.Length);
        Chunk(w, "HIRC", hircSize, () =>
        {
            w.Write((uint)items.Count);
            foreach (var (type, body) in items) { w.Write(type); w.Write((uint)body.Length); w.Write(body); }
        });
        w.Flush();
        return ms.ToArray();
    }

    static int Align(int n) => (n + Alignment - 1) / Alignment * Alignment;

    static void Chunk(BinaryWriter w, string tag, int size, Action body)
    {
        w.Write(Encoding.ASCII.GetBytes(tag));
        w.Write((uint)size);
        long start = w.BaseStream.Position;
        body();
        if (w.BaseStream.Position - start != size) throw new InvalidOperationException($"{tag}: wrote {w.BaseStream.Position - start} bytes, expected {size}");
    }

    static byte[] Body(Action<BinaryWriter> write)
    {
        using var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        write(w);
        w.Flush();
        return ms.ToArray();
    }

    static byte[] SoundObject(int version, WwiseSound s, uint busId) => Body(w =>
    {
        w.Write(s.SoundId);
        // AkBankSourceData: PCM codec, media in memory (from this bank's DATA).
        w.Write(PcmCodec);
        w.Write((byte)0);
        w.Write(s.MediaId);
        if (version > 150) w.Write(s.MediaId);  // cacheID (the game's are hashes; any id unique to this media)
        w.Write((uint)s.Wem.Length);
        w.Write((byte)0);                       // source bits
        // NodeBaseParams
        w.Write((byte)0); w.Write((byte)0);     // FX: no override, none
        if (version > 136) { w.Write((byte)0); w.Write((byte)0); } // metadata: no override, none
        if (version <= 145) w.Write((byte)0);   // override attachment params
        w.Write(busId);                         // output bus (no parent)
        w.Write(0u);                            // direct parent
        w.Write((byte)0);                       // priority bits
        w.Write((byte)0);                       // props: none
        w.Write((byte)0);                       // ranged props: none
        w.Write((byte)0);                       // positioning: inherit (2D)
        w.Write((byte)0);                       // aux: none
        if (version > 134) w.Write(0u);         // reflections aux bus
        w.Write((byte)0); w.Write((byte)1); w.Write((ushort)0); w.Write((byte)0); w.Write((byte)0); // advanced settings (virtual voice: play from elapsed time, as the game's)
        w.Write((byte)0); w.Write((byte)0);     // state props, state groups (var ints)
        w.Write((ushort)0);                     // RTPC curves (volume comes from the bus, like the game's sounds)
    });

    static byte[] PlayAction(int version, WwiseSound s, uint bankId) => Body(w =>
    {
        w.Write(s.ActionId);
        w.Write((ushort)ActionPlay);
        w.Write(s.SoundId);
        w.Write((byte)0);                       // not a bus
        w.Write((byte)0); w.Write((byte)0);     // props, ranged props
        w.Write((byte)4);                       // fade curve: linear
        w.Write(bankId);
        if (version >= 144) w.Write(0u);        // bank type: User
    });

    static byte[] Event(int version, WwiseSound s) => Body(w =>
    {
        w.Write(s.EventId);
        if (version > 154) { w.Write((byte)0); w.Write((ushort)0); w.Write(0f); }
        w.Write((byte)1);                       // one action (var int)
        w.Write(s.ActionId);
    });

    /// <summary>
    /// A Wwise PCM media file (.wem) from a .wav: 16-bit PCM in a RIFF WAVE with Wwise's short WAVE_FORMAT_EXTENSIBLE
    /// header (cbSize 6: valid bits + channel mask, no sub-format GUID).
    /// </summary>
    public static byte[] Wem(string path) => Wem(path, out _);

    /// <summary>The .wem of any sound file NeoRune can decode (see <see cref="AudioDecoder"/>), and its length.</summary>
    public static byte[] Wem(string path, out double seconds)
    {
        var (channels, rate, samples) = AudioDecoder.ReadPcm16(path);
        seconds = samples.Length / (double)(rate * channels);
        using var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        int dataBytes = samples.Length * 2;
        w.Write("RIFF"u8.ToArray()); w.Write(4 + 8 + 0x18 + 8 + dataBytes); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(0x18);
        w.Write((ushort)0xFFFE); w.Write((ushort)channels); w.Write(rate); w.Write(rate * channels * 2);
        w.Write((ushort)(channels * 2)); w.Write((ushort)16); w.Write((ushort)6); w.Write((ushort)16);
        w.Write(channels switch { 1 => 0x4u, 2 => 0x3u, 4 => 0x33u, 6 => 0x3Fu, _ => 0u });
        w.Write("data"u8.ToArray()); w.Write(dataBytes);
        foreach (var v in samples) w.Write(v);
        w.Flush();
        return ms.ToArray();
    }
}

/// <summary>Reads a .wav (PCM 8/16/24/32-bit or 32-bit float) as interleaved 16-bit samples.</summary>
public static class WavReader
{
    public static (int Channels, int Rate, short[] Samples) ReadPcm16(string path)
    {
        var bytes = File.ReadAllBytes(path);
        int format = 0, channels = 0, rate = 0, bits = 0, dataOffset = -1, dataSize = 0;
        int p = 12;
        while (p + 8 <= bytes.Length)
        {
            var id = Encoding.ASCII.GetString(bytes, p, 4);
            int size = BitConverter.ToInt32(bytes, p + 4);
            if (id == "fmt ")
            {
                format = BitConverter.ToUInt16(bytes, p + 8); channels = BitConverter.ToUInt16(bytes, p + 10);
                rate = BitConverter.ToInt32(bytes, p + 12); bits = BitConverter.ToUInt16(bytes, p + 22);
                if (format == 0xFFFE && size >= 26) format = BitConverter.ToUInt16(bytes, p + 32);
            }
            else if (id == "data") { dataOffset = p + 8; dataSize = Math.Min(size, bytes.Length - dataOffset); break; }
            p += 8 + size + (size & 1);
        }
        if (dataOffset < 0 || channels == 0) throw new InvalidDataException("not a WAV file with sound data");
        if (format is not (1 or 3)) throw new InvalidDataException("only PCM and float WAV files can be converted");
        int bytesPer = bits / 8;
        int count = dataSize / bytesPer;
        var samples = new short[count];
        for (int i = 0; i < count; i++)
        {
            int o = dataOffset + i * bytesPer;
            double v = (format, bits) switch
            {
                (3, 32) => BitConverter.ToSingle(bytes, o),
                (1, 8) => (bytes[o] - 128) / 128.0,
                (1, 16) => BitConverter.ToInt16(bytes, o) / 32768.0,
                (1, 24) => ((bytes[o] | bytes[o + 1] << 8 | (sbyte)bytes[o + 2] << 16)) / 8388608.0,
                (1, 32) => BitConverter.ToInt32(bytes, o) / 2147483648.0,
                _ => throw new InvalidDataException($"{bits}-bit {(format == 3 ? "float" : "PCM")} WAV files aren't supported"),
            };
            samples[i] = (short)Math.Clamp(Math.Round(v * 32767), short.MinValue, short.MaxValue);
        }
        return (channels, rate, samples);
    }
}

