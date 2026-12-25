using NeoRune.Packaging;
using Xunit;

namespace NeoRune.Tests;

public class SoundFileTests
{
    static string Temp(string name, byte[] bytes)
    {
        var dir = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>A WAV file with one second of silence; <paramref name="extraChunk"/> puts a LIST chunk before the data.</summary>
    static byte[] Wav(int format, int channels, int rate, int bits, bool extraChunk = false)
    {
        var data = new byte[rate * channels * bits / 8];
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8.ToArray()); w.Write(0); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)format); w.Write((short)channels); w.Write(rate);
        w.Write(rate * channels * bits / 8); w.Write((short)(channels * bits / 8)); w.Write((short)bits);
        if (extraChunk) { w.Write("LIST"u8.ToArray()); w.Write(3); w.Write(new byte[4]); }
        w.Write("data"u8.ToArray()); w.Write(data.Length); w.Write(data);
        w.Flush();
        return ms.ToArray();
    }

    [Theory]
    [InlineData(1, 1, 44100, 16, "PCM")]
    [InlineData(1, 2, 48000, 24, "PCM")]
    [InlineData(3, 1, 44100, 32, "float")]
    [InlineData(1, 1, 22050, 8, "PCM")]
    public void PlayableWavsPass(int format, int channels, int rate, int bits, string name)
    {
        Assert.Null(SoundFiles.Check(Temp("s.wav", Wav(format, channels, rate, bits, extraChunk: true)), out var info));
        Assert.Equal(name, info!.Format);
        Assert.Equal(channels, info.Channels);
        Assert.Equal(rate, info.SampleRate);
        Assert.Equal(1.0, info.Seconds, 3);
    }

    [Fact]
    public void ExplainsWhatsWrong()
    {
        Assert.Contains("not a WAV file", SoundFiles.Check(Temp("a.wav", new byte[100]), out _));
        Assert.Contains("encoding 0x55", SoundFiles.Check(Temp("b.wav", Wav(0x55, 1, 44100, 16)), out _));
        var noData = Wav(1, 1, 8000, 16)[..36];
        Assert.Contains("no sound data", SoundFiles.Check(Temp("c.wav", noData.Concat(new byte[16]).ToArray()), out _));
    }

    [Fact]
    public void FindsSoundsInSubfolders()
    {
        var dir = Path.GetDirectoryName(Temp("x.txt", new byte[1]))!;
        Directory.CreateDirectory(Path.Combine(dir, "music"));
        File.WriteAllBytes(Path.Combine(dir, "music", "theme.wav"), Wav(1, 2, 8000, 16));
        File.WriteAllBytes(Path.Combine(dir, "music", "notes.txt"), new byte[3]);
        File.WriteAllBytes(Path.Combine(dir, "click.WAV"), Wav(1, 1, 8000, 16));
        Assert.Equal(new[] { "click.WAV", "music/theme.wav" }, SoundFiles.Find(dir).Select(f => f.Relative));
    }
}
