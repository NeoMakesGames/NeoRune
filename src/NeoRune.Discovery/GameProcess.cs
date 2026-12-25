using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace NeoRune.Discovery;

/// <summary>
/// Read-only view of the running game's memory (ReadProcessMemory). Nothing is written to or
/// injected into the process.
/// </summary>
public sealed class GameProcess : IDisposable
{
    const uint PROCESS_QUERY_INFORMATION = 0x0400, PROCESS_VM_READ = 0x0010;

    [DllImport("kernel32", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32", SetLastError = true)] static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, nint size, out nint read);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);

    readonly IntPtr handle;
    public ulong Base { get; }
    public int ImageSize { get; }
    public string ExePath { get; }

    GameProcess(Process p)
    {
        handle = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, false, p.Id);
        if (handle == IntPtr.Zero) throw new InvalidOperationException($"OpenProcess failed ({Marshal.GetLastWin32Error()})");
        var m = p.MainModule!;
        Base = (ulong)m.BaseAddress; ImageSize = m.ModuleMemorySize; ExePath = m.FileName!;
    }

    public static GameProcess Attach()
    {
        var p = GameInstall.RunningProcesses().FirstOrDefault()
            ?? throw new InvalidOperationException("Minecraft Dungeons II is not running.");
        return new GameProcess(p);
    }

    public byte[]? Read(ulong addr, int n)
    {
        var buf = new byte[n];
        if (!ReadProcessMemory(handle, (IntPtr)(long)addr, buf, n, out var got) || got == 0) return null;
        if (got < n) System.Array.Resize(ref buf, (int)got);
        return buf;
    }

    public ulong U64(ulong a) { var b = Read(a, 8); return b is { Length: 8 } ? BitConverter.ToUInt64(b) : 0; }
    public uint U32(ulong a) { var b = Read(a, 4); return b is { Length: 4 } ? BitConverter.ToUInt32(b) : 0; }
    public int I32(ulong a) => (int)U32(a);
    public ushort U16(ulong a) { var b = Read(a, 2); return b is { Length: 2 } ? BitConverter.ToUInt16(b) : (ushort)0; }
    public byte U8(ulong a) { var b = Read(a, 1); return b is { Length: 1 } ? b[0] : (byte)0; }

    public void Dispose() => CloseHandle(handle);
}
