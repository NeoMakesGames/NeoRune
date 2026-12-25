using NAudio.Wave;
using NVorbis;

namespace NeoRune.Packaging;

/// <summary>
/// Decodes a mod's sound file into interleaved 16-bit samples for its Wwise media: .wav with NeoRune's reader,
/// .ogg with NVorbis, and .mp3, .flac, .m4a/.aac and .wma with Windows Media Foundation (NAudio).
/// </summary>
public static class AudioDecoder
{
    public static readonly string[] Extensions = { ".wav", ".mp3", ".ogg", ".flac", ".m4a", ".aac", ".wma" };

    public static (int Channels, int Rate, short[] Samples) ReadPcm16(string path)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".wav":
                return WavReader.ReadPcm16(path);
            case ".ogg":
            {
                using var vorbis = new VorbisReader(path);
                var all = new List<float>();
                var buffer = new float[vorbis.SampleRate * vorbis.Channels];
                int read;
                while ((read = vorbis.ReadSamples(buffer, 0, buffer.Length)) > 0) all.AddRange(buffer.AsSpan(0, read).ToArray());
                return (vorbis.Channels, vorbis.SampleRate, ToPcm16(all));
            }
            default:
            {
                using var reader = new MediaFoundationReader(path);
                var samples = reader.ToSampleProvider();
                var all = new List<float>();
                var buffer = new float[samples.WaveFormat.SampleRate * samples.WaveFormat.Channels];
                int read;
                while ((read = samples.Read(buffer, 0, buffer.Length)) > 0) all.AddRange(buffer.AsSpan(0, read).ToArray());
                return (samples.WaveFormat.Channels, samples.WaveFormat.SampleRate, ToPcm16(all));
            }
        }
    }

    static short[] ToPcm16(List<float> samples)
    {
        var result = new short[samples.Count];
        for (int i = 0; i < samples.Count; i++) result[i] = (short)Math.Clamp(Math.Round(samples[i] * 32767), short.MinValue, short.MaxValue);
        return result;
    }
}
