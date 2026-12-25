using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace NeoRune.Multiplayer;

// Only port forwarding is enabled. Never use serve all, shell, exec, files or exit-node.
internal sealed partial class TailcatProcess(string executable) : IDisposable
{
    readonly List<Process> children = new();
    readonly ChildJob childJob = new();
    readonly SemaphoreSlim hostGate = new(1);
    Process? server;
    string address = "";
    public int WirePort { get; private set; }
    public async Task<string> Host(int port, CancellationToken ct)
    {
        await hostGate.WaitAsync(ct);
        try
        {
            if (server is { HasExited: false }) return address;
            address = "";
            var ready = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            server = Start(new[] { "--json", "serve", "--psk=true", port.ToString() }, line =>
            {
                try
                {
                    using var json = JsonDocument.Parse(line);
                    if (json.RootElement.TryGetProperty("listenAddr", out var value) && value.GetString() is { } addr && AddressPattern().IsMatch(addr)) ready.TrySetResult(addr);
                }
                catch (JsonException) { }
            });
            try
            {
                address = await ready.Task.WaitAsync(TimeSpan.FromSeconds(40), ct);
                WirePort = port;
                return address;
            }
            catch { Stop(server); server = null; throw; }
        }
        finally { hostGate.Release(); }
    }

    public async Task<Forward> Connect(string descriptor, CancellationToken ct)
    {
        var parts = descriptor.Split('|');
        if (parts.Length != 3 || !AddressPattern().IsMatch(parts[0]) || AddressPattern().Match(parts[0]).Value != parts[0]
            || !int.TryParse(parts[1], out var port) || port is < 1 or > 65535 || parts[2].Length != 48 || !parts[2].All(char.IsAsciiHexDigit))
            throw new ArgumentException("Invalid connection descriptor");
        var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = Start(new[] { "forward", "--bind=127.0.0.1", parts[0], $"0:{port}" }, line =>
        {
            var match = ForwardPattern().Match(line);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var local)) ready.TrySetResult(local);
        });
        try { return new Forward(process, await ready.Task.WaitAsync(TimeSpan.FromSeconds(15), ct), parts[2]); }
        catch { Stop(process); throw; }
    }

    Process Start(IEnumerable<string> args, Action<string> output)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        start.ArgumentList.Add("--key=new");
        bool diagnostic = Environment.GetEnvironmentVariable("NEORUNE_TAILCAT_DEBUG") == "1";
        if (diagnostic) start.ArgumentList.Add("--verbose");
        start.Environment.Remove("TAILCAT_ADDR_FILE");
        foreach (var arg in args) start.ArgumentList.Add(arg);
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        // Consume output, but never log it: Tailcat's startup text contains credentials.
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            output(e.Data);
            if (diagnostic && !e.Data.Contains("listenAddr") && !e.Data.Contains("listening with"))
                Console.Error.WriteLine(Regex.Replace(e.Data, @"tc[A-Za-z0-9_-]{30,}", "[address]"));
        };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) output(e.Data); };
        process.Start();
        try { childJob.Add(process); }
        catch { Stop(process); process.Dispose(); throw; }
        lock (children) children.Add(process);
        process.BeginErrorReadLine(); process.BeginOutputReadLine();
        return process;
    }
    static void Stop(Process process) { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } }
    public void Dispose() { lock (children) { foreach (var child in children) { Stop(child); child.Dispose(); } children.Clear(); childJob.Dispose(); } }
    internal sealed record Forward(Process Process, int Port, string Token) : IDisposable
    {
        public string Url => $"http://127.0.0.1:{Port}/wire/{Token}";
        public bool Alive => !Process.HasExited;
        public void Dispose() => Stop(Process);
    }
    [GeneratedRegex(@"^tc[A-Za-z0-9_-]{30,2048}$")] private static partial Regex AddressPattern();
    [GeneratedRegex(@"forwarding 127\.0\.0\.1:(\d+)\s")] private static partial Regex ForwardPattern();
}
