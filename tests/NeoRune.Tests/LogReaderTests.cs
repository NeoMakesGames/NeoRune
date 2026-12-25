using System.Text;
using NeoRune.Cli;
using Xunit;

namespace NeoRune.Tests;

public class LogReaderTests
{
    static void String(BinaryWriter writer, string text, bool wide = false)
    {
        writer.Write(wide ? -(text.Length + 1) : Encoding.Latin1.GetByteCount(text) + 1);
        writer.Write((wide ? Encoding.Unicode : Encoding.Latin1).GetBytes(text + "\0"));
    }
    static byte[] Save(string[] lines, bool wide)
    {
        using var payload = new MemoryStream();
        using (var writer = new BinaryWriter(payload, Encoding.UTF8, true))
        { writer.Write(lines.Length); foreach (var line in lines) String(writer, line, wide); }
        using var save = new MemoryStream();
        using (var writer = new BinaryWriter(save, Encoding.UTF8, true))
        {
            String(writer, "lines"); String(writer, "ArrayProperty"); writer.Write(1);
            String(writer, "StrProperty"); writer.Write(0);
            writer.Write((int)payload.Length); writer.Write((byte)0); writer.Write(payload.ToArray());
            String(writer, "None"); writer.Write(0);
        }
        return save.ToArray();
    }
    [Fact]
    public void PayloadSizeCannotMasqueradeAsATinyOneStringLog()
    {
        // 475-byte payload: its header contains a false count=1, len=2, "¼" candidate before the real array.
        var lines = new[] { new string('a', 187), new string('b', 274) };
        Assert.Equal(lines, LogCommand.ReadStringArray(Save(lines, false), "Lines"));
    }
    [Fact]
    public void SingleUnicodeLineAndEmptyArraysStillRead()
    {
        Assert.Equal(new[] { "こんにちは 😀" }, LogCommand.ReadStringArray(Save(new[] { "こんにちは 😀" }, true), "Lines"));
        Assert.Empty(LogCommand.ReadStringArray(Save(Array.Empty<string>(), false), "Lines"));
    }
}
