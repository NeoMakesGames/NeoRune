using System.Text;

namespace NeoRune.Discovery;

/// <summary>
/// Reads UObjects and FNames from the running game. Layout constants are for UE 5.6 shipping
/// builds; the ones that vary between builds are calibrated at runtime (see <see cref="Layout"/>).
/// </summary>
public sealed class ObjectReader
{
    // UObjectBase
    public const int ObjClass = 0x10, ObjName = 0x18, ObjOuter = 0x20;
    // UField / UStruct
    public const int FieldNext = 0x28, StructSuper = 0x40, StructChildren = 0x48, StructChildProperties = 0x50, StructSize = 0x58;
    // FField
    public const int FFieldClass = 0x08, FFieldNext = 0x18, FFieldName = 0x20;

    readonly GameProcess p;
    readonly ulong nameBlocks, objectArray;
    readonly Dictionary<uint, string> names = new();
    readonly Dictionary<ulong, string> objectNames = new();
    public List<ulong> Objects { get; } = new();
    public HashSet<ulong> ObjectSet { get; } = new();
    readonly Dictionary<ulong, string> classNameCache = new();

    public ObjectReader(GameProcess process)
    {
        p = process;
        (nameBlocks, objectArray) = Locate();
        LoadObjects();
    }

    /// <summary>Finds FNamePool blocks and GUObjectArray by scanning the exe's .data section.</summary>
    (ulong Blocks, ulong Guo) Locate()
    {
        var hdr = p.Read(p.Base, 0x1000)!;
        int e = BitConverter.ToInt32(hdr, 0x3c);
        int nsec = BitConverter.ToUInt16(hdr, e + 6), opt = BitConverter.ToUInt16(hdr, e + 20);
        ulong lo = 0, hi = 0;
        for (int i = 0; i < nsec; i++)
        {
            int o = e + 24 + opt + 40 * i;
            var name = Encoding.ASCII.GetString(hdr, o, 8).TrimEnd('\0');
            if (name == ".data") { lo = p.Base + BitConverter.ToUInt32(hdr, o + 12); hi = lo + BitConverter.ToUInt32(hdr, o + 8); }
        }
        ulong blocks = 0, guo = 0;
        for (ulong a = lo; a < hi && (blocks == 0 || guo == 0); a += 0x100000)
        {
            var b = p.Read(a, (int)Math.Min(0x100000UL, hi - a));
            if (b == null) continue;
            for (int off = 8; off < b.Length - 48; off += 8)
            {
                ulong v = BitConverter.ToUInt64(b, off);
                if (v < 0x10000 || v > 0x7fffffffffff) continue;
                if (blocks == 0)
                {
                    uint cb = BitConverter.ToUInt32(b, off - 8), cur = BitConverter.ToUInt32(b, off - 4);
                    if (cb > 0 && cb < 4096 && cur < 0x40000)
                    {
                        var h = p.Read(v, 8);
                        if (h != null && Encoding.ASCII.GetString(h, 2, 4) == "None") blocks = a + (ulong)off;
                    }
                }
                if (guo == 0 && off >= 0x10)
                {
                    int mx = BitConverter.ToInt32(b, off + 16), num = BitConverter.ToInt32(b, off + 20);
                    int mc = BitConverter.ToInt32(b, off + 24), nc = BitConverter.ToInt32(b, off + 28);
                    if (mx > 100000 && mx < 10000000 && num > 1000 && num <= mx && nc == (num + 65535) / 65536 && nc > 0 && nc <= mc)
                    {
                        var ch = p.U64(v); var o0 = ch != 0 ? p.U64(ch) : 0;
                        if (o0 != 0 && p.Read(o0, 8) != null) guo = a + (ulong)off - 0x10;
                    }
                }
            }
        }
        if (blocks == 0 || guo == 0) throw new InvalidOperationException("Could not locate FNamePool / GUObjectArray; the game may still be loading.");
        return (blocks, guo);
    }

    void LoadObjects()
    {
        var hdr = p.Read(objectArray + 0x10, 32)!;
        ulong objs = BitConverter.ToUInt64(hdr, 0);
        int nume = BitConverter.ToInt32(hdr, 20), numc = BitConverter.ToInt32(hdr, 28);
        for (int c = 0; c < numc; c++)
        {
            var chunk = p.U64(objs + 8 * (ulong)c);
            int n = Math.Min(65536, nume - c * 65536);
            var raw = p.Read(chunk, 24 * n);
            if (raw == null) continue;
            for (int i = 0; i < raw.Length / 24; i++)
            {
                var o = BitConverter.ToUInt64(raw, 24 * i);
                if (o != 0) { Objects.Add(o); ObjectSet.Add(o); }
            }
        }
    }

    public string NameEntry(uint index)
    {
        if (names.TryGetValue(index, out var s)) return s;
        var blk = p.U64(nameBlocks + 8 * (index >> 16));
        if (blk == 0) return "?";
        var e = blk + 2 * (index & 0xffff);
        var hdr = p.U16(e);
        int len = hdr >> 6; bool wide = (hdr & 1) != 0;
        var raw = p.Read(e + 2, len * (wide ? 2 : 1)) ?? System.Array.Empty<byte>();
        s = wide ? Encoding.Unicode.GetString(raw) : Encoding.Latin1.GetString(raw);
        names[index] = s;
        return s;
    }

    /// <summary>Reads an FName (ComparisonIndex + Number) at the address.</summary>
    public string FName(ulong addr)
    {
        var b = p.Read(addr, 8);
        if (b == null) return "?";
        uint ci = BitConverter.ToUInt32(b, 0), num = BitConverter.ToUInt32(b, 4);
        var s = NameEntry(ci);
        return num == 0 ? s : $"{s}_{num - 1}";
    }

    public ulong Class(ulong o) => p.U64(o + ObjClass);
    public ulong Outer(ulong o) => p.U64(o + ObjOuter);
    public string Name(ulong o) => objectNames.TryGetValue(o, out var n) ? n : objectNames[o] = FName(o + ObjName);
    public string ClassName(ulong o) { var c = Class(o); return classNameCache.TryGetValue(c, out var n) ? n : classNameCache[c] = Name(c); }

    /// <summary>Full path: "/Script/Engine.Actor", "/Script/Engine.Actor:ReceiveBeginPlay".</summary>
    public string PathName(ulong o)
    {
        var parts = new List<string>();
        for (var x = o; x != 0; x = Outer(x)) parts.Add(Name(x));
        parts.Reverse();
        if (parts.Count == 1) return parts[0];
        var sb = new StringBuilder(parts[0]).Append('.').Append(parts[1]);
        for (int i = 2; i < parts.Count; i++) sb.Append(':').Append(parts[i]);
        return sb.ToString();
    }

    public string PackageName(ulong o)
    {
        while (Outer(o) != 0) o = Outer(o);
        return Name(o);
    }
}
