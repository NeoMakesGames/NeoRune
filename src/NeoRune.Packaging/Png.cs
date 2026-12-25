using System.IO.Compression;
using StbImageSharp;

namespace NeoRune.Packaging;

/// <summary>PNG reading (StbImageSharp), nearest-neighbour upscaling and writing (RGBA, no filtering).</summary>
public static class Png
{
    /// <summary>
    /// The picture made bigger by a whole factor (each pixel becomes a square of pixels) until its longer side is at least
    /// <paramref name="minSide"/> (and at most <paramref name="maxSide"/>). The game draws textures smoothed; a 16 px
    /// texture blown up 16 times stays sharp-edged.
    /// </summary>
    public static byte[] UpscaleNearest(byte[] png, int minSide, int maxSide)
    {
        var image = ImageResult.FromMemory(png, ColorComponents.RedGreenBlueAlpha);
        int longest = Math.Max(image.Width, image.Height);
        int factor = Math.Max(1, Math.Min((minSide + longest - 1) / longest, maxSide / Math.Max(1, longest)));
        if (factor == 1) return Encode(image.Data, image.Width, image.Height);
        int w = image.Width * factor, h = image.Height * factor;
        var data = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                Buffer.BlockCopy(image.Data, ((y / factor) * image.Width + x / factor) * 4, data, (y * w + x) * 4, 4);
        return Encode(data, w, h);
    }

    /// <summary>How see-through the picture is: 0 not at all, 1 it has clear holes (alpha 0 or 255 only), 2 it has half-clear pixels.</summary>
    public static int Transparency(byte[] png)
    {
        var image = ImageResult.FromMemory(png, ColorComponents.RedGreenBlueAlpha);
        int kind = 0;
        for (int i = 3; i < image.Data.Length; i += 4)
        {
            byte a = image.Data[i];
            if (a == 255) continue;
            if (a > 8 && a < 247) return 2;
            kind = 1;
        }
        return kind;
    }

    /// <summary>The picture's width and height.</summary>
    public static (int Width, int Height) Size(byte[] png)
    {
        var info = ImageInfo.FromStream(new MemoryStream(png));
        return info is { } i ? (i.Width, i.Height) : (0, 0);
    }

    /// <summary>Rows <paramref name="top"/> to <paramref name="top"/> + <paramref name="height"/> of the picture, as a PNG.</summary>
    public static byte[] Rows(byte[] png, int top, int height)
    {
        var image = ImageResult.FromMemory(png, ColorComponents.RedGreenBlueAlpha);
        height = Math.Max(0, Math.Min(height, image.Height - top));
        var data = new byte[image.Width * height * 4];
        Buffer.BlockCopy(image.Data, top * image.Width * 4, data, 0, data.Length);
        return Encode(data, image.Width, height);
    }

    /// <summary>A 4x4 picture of one colour (stands in for a missing texture).</summary>
    public static byte[] Solid(byte r, byte g, byte b)
    {
        var data = new byte[4 * 4 * 4];
        for (int i = 0; i < 16; i++) { data[i * 4] = r; data[i * 4 + 1] = g; data[i * 4 + 2] = b; data[i * 4 + 3] = 255; }
        return Encode(data, 4, 4);
    }

    public static byte[] Encode(byte[] rgba, int width, int height)
    {
        using var ms = new MemoryStream();
        ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var ihdr = new byte[13];
        WriteBig(ihdr, 0, (uint)width);
        WriteBig(ihdr, 4, (uint)height);
        ihdr[8] = 8;   // bit depth
        ihdr[9] = 6;   // RGBA
        Chunk(ms, "IHDR", ihdr);
        using (var raw = new MemoryStream())
        {
            using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
                for (int y = 0; y < height; y++)
                {
                    z.WriteByte(0);   // no filter
                    z.Write(rgba, y * width * 4, width * 4);
                }
            Chunk(ms, "IDAT", raw.ToArray());
        }
        Chunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        WriteBig(len, 0, (uint)data.Length);
        s.Write(len);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        var crc = new byte[4];
        WriteBig(crc, 0, Crc32(typeBytes, data));
        s.Write(crc);
    }

    static void WriteBig(byte[] b, int at, uint v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }

    static uint Crc32(byte[] type, byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (var part in new[] { type, data })
            foreach (var b in part)
            {
                crc ^= b;
                for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
        return ~crc;
    }
}
