using System.Text;
using NeoRune.Packaging;
using Xunit;

namespace NeoRune.Tests;

public class WwiseBankTests
{
    [Fact]
    public void IdsAreWwiseHashes()
    {
        // From Wwise_IDs.h of any project: AK::BUSSES::MASTER_AUDIO_BUS.
        Assert.Equal(3803692087u, WwiseBank.Id("Master Audio Bus"));
        Assert.Equal(WwiseBank.Id("master audio bus"), WwiseBank.Id("MASTER AUDIO BUS"));
    }

    static string Wav(int bits, bool isFloat, int channels)
    {
        var path = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N") + ".wav");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        int rate = 8000, frames = 100, bytesPer = bits / 8;
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8.ToArray()); w.Write(36 + frames * channels * bytesPer); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)(isFloat ? 3 : 1)); w.Write((short)channels); w.Write(rate);
        w.Write(rate * channels * bytesPer); w.Write((short)(channels * bytesPer)); w.Write((short)bits);
        w.Write("data"u8.ToArray()); w.Write(frames * channels * bytesPer);
        for (int i = 0; i < frames * channels; i++)
        {
            double v = i % 2 == 0 ? 0.5 : -0.5;
            if (isFloat) w.Write((float)v);
            else if (bits == 8) w.Write((byte)(128 + v * 127));
            else if (bits == 16) w.Write((short)(v * 32767));
            else { int s = (int)(v * 8388607); w.Write((byte)s); w.Write((byte)(s >> 8)); w.Write((byte)(s >> 16)); }
        }
        return path;
    }

    [Theory]
    [InlineData(8, false, 1)]
    [InlineData(16, false, 2)]
    [InlineData(24, false, 1)]
    [InlineData(32, true, 1)]
    public void WavBecomesPcm16Wem(int bits, bool isFloat, int channels)
    {
        var wem = WwiseBank.Wem(Wav(bits, isFloat, channels));
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wem, 0, 4));
        Assert.Equal(0xFFFE, BitConverter.ToUInt16(wem, 20));
        Assert.Equal(channels, BitConverter.ToUInt16(wem, 22));
        Assert.Equal(16, BitConverter.ToUInt16(wem, 34));
        Assert.Equal("data", Encoding.ASCII.GetString(wem, 44, 4));
        Assert.Equal(100 * channels * 2, BitConverter.ToInt32(wem, 48));
        short first = BitConverter.ToInt16(wem, 52);
        Assert.InRange(first, 16000, 16500); // 0.5 in every input format
        Assert.Equal(wem.Length, 8 + BitConverter.ToInt32(wem, 4));
    }

    [Theory]
    [InlineData(".mp3")]
    [InlineData(".m4a")]
    public void CompressedFormatsDecode(string extension)
    {
        // A 1 s 440 Hz tone, encoded with Windows' own encoders (Media Foundation), then decoded the way builds do.
        var wav = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N") + ".wav");
        Directory.CreateDirectory(Path.GetDirectoryName(wav)!);
        using (var writer = new NAudio.Wave.WaveFileWriter(wav, new NAudio.Wave.WaveFormat(44100, 16, 1)))
            for (int i = 0; i < 44100; i++) writer.WriteSample((float)(0.5 * Math.Sin(2 * Math.PI * 440 * i / 44100.0)));
        var encoded = Path.ChangeExtension(wav, extension);
        using (var reader = new NAudio.Wave.WaveFileReader(wav))
        {
            try
            {
                if (extension == ".mp3") NAudio.Wave.MediaFoundationEncoder.EncodeToMp3(reader, encoded, 128000);
                else NAudio.Wave.MediaFoundationEncoder.EncodeToAac(reader, encoded, 128000);
            }
            catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException) { return; } // no encoder on this machine
        }
        var (channels, rate, samples) = AudioDecoder.ReadPcm16(encoded);
        Assert.Equal(1, channels);
        Assert.Equal(44100, rate);
        Assert.InRange(samples.Length, 44100, 44100 + 4096); // encoders pad a little
        Assert.InRange(samples.Max(s => Math.Abs((int)s)), 14000, 18500); // about half of full scale
        var wem = WwiseBank.Wem(encoded, out var seconds);
        Assert.InRange(seconds, 1.0, 1.1);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wem, 0, 4));
    }

    [Theory]
    [InlineData(145)]
    [InlineData(154)]
    [InlineData(172)]
    public void BankHasHeaderMediaAndObjects(int version)
    {
        var wem = WwiseBank.Wem(Wav(16, false, 1));
        var sounds = new List<WwiseSound>
        {
            new("a", 11, 12, 13, 14, wem),
            new("b", 21, 22, 23, 24, wem[..^3]),
        };
        var bank = WwiseBank.Build(version, 1234, WwiseBank.Id("Master Audio Bus"), sounds);

        var chunks = new Dictionary<string, (int Offset, int Size)>();
        for (int p = 0; p < bank.Length;)
        {
            var tag = Encoding.ASCII.GetString(bank, p, 4);
            int size = BitConverter.ToInt32(bank, p + 4);
            chunks[tag] = (p + 8, size);
            p += 8 + size;
            Assert.True(p <= bank.Length, $"{tag} runs past the end");
        }
        Assert.Equal(new[] { "BKHD", "DIDX", "DATA", "HIRC" }, chunks.Keys);

        var (bkhd, _) = chunks["BKHD"];
        Assert.Equal((uint)version, BitConverter.ToUInt32(bank, bkhd));
        Assert.Equal(1234u, BitConverter.ToUInt32(bank, bkhd + 4));

        var (data, dataSize) = chunks["DATA"];
        Assert.Equal(0, data % 16);
        var (didx, didxSize) = chunks["DIDX"];
        Assert.Equal(24, didxSize);
        for (int i = 0; i < 2; i++)
        {
            uint id = BitConverter.ToUInt32(bank, didx + i * 12), offset = BitConverter.ToUInt32(bank, didx + i * 12 + 4), size = BitConverter.ToUInt32(bank, didx + i * 12 + 8);
            Assert.Equal(sounds[i].MediaId, id);
            Assert.Equal(0u, offset % 16);
            Assert.True(offset + size <= dataSize);
            Assert.Equal(sounds[i].Wem, bank[(data + (int)offset)..(data + (int)offset + (int)size)]);
        }

        var (hirc, hircSize) = chunks["HIRC"];
        Assert.Equal(6u, BitConverter.ToUInt32(bank, hirc));
        var types = new List<byte>();
        int q = hirc + 4;
        while (q < hirc + hircSize)
        {
            types.Add(bank[q]);
            int size = BitConverter.ToInt32(bank, q + 1);
            uint id = BitConverter.ToUInt32(bank, q + 5);
            if (bank[q] == 4)
            {
                // Event: id, (v>154: 7 bytes), action count 1, action id.
                int after = q + 9 + (version > 154 ? 7 : 0);
                Assert.Equal(1, bank[after]);
                Assert.Contains(BitConverter.ToUInt32(bank, after + 1), new[] { 12u, 22u });
            }
            if (bank[q] == 3) Assert.Equal(0x0403, BitConverter.ToUInt16(bank, q + 9));
            Assert.Contains(id, new[] { 11u, 12u, 13u, 21u, 22u, 23u });
            q += 5 + size;
        }
        Assert.Equal(hirc + hircSize, q);
        Assert.Equal(new byte[] { 2, 2, 3, 3, 4, 4 }, types);
    }
}
