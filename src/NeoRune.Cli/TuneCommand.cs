using System.Net;
using System.Net.Sockets;
using System.Text;

namespace NeoRune.Cli;

/// <summary>The values being tuned for one mod, and what its code reported (keys and defaults).</summary>
sealed class TuneSession
{
    readonly object gate = new();
    readonly Dictionary<string, string> values = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> defaults = new(StringComparer.Ordinal);
    int version;

    public event Action<IReadOnlyDictionary<string, string>>? DefaultsReported;

    /// <summary>"key=value" sets a value, "key=" goes back to the code's default. Returns a message, or null for bad input.</summary>
    public string? Apply(string line)
    {
        var at = line.IndexOf('=');
        if (at <= 0) return null;
        var key = line[..at].Trim();
        var value = line[(at + 1)..].Trim();
        lock (gate)
        {
            if (value.Length == 0) values.Remove(key); else values[key] = value;
            version++;
        }
        return value.Length == 0 ? $"{key}: back to the code's default" : $"{key} = {value}";
    }

    /// <summary>What GET returns: "v&lt;version&gt;" then key=value lines.</summary>
    public string Body()
    {
        lock (gate) return $"v{version}\n" + string.Concat(values.Select(p => $"{p.Key}={p.Value}\n"));
    }

    public void ReportDefaults(string body)
    {
        var reported = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in body.Split('\n'))
        {
            var at = line.IndexOf('=');
            if (at > 0) reported[line[..at].Trim()] = line[(at + 1)..].Trim();
        }
        bool changed;
        lock (gate)
        {
            changed = reported.Any(p => !defaults.TryGetValue(p.Key, out var d) || d != p.Value);
            foreach (var p in reported) defaults[p.Key] = p.Value;
        }
        if (changed) DefaultsReported?.Invoke(reported);
    }

    public List<(string Key, string Default, string? Value)> Table()
    {
        lock (gate)
            return defaults.Keys.Union(values.Keys).OrderBy(k => k, StringComparer.Ordinal)
                .Select(k => (k, defaults.TryGetValue(k, out var d) ? d : "?", values.TryGetValue(k, out var v) ? v : null)).ToList();
    }
}

/// <summary>
/// neorune tune &lt;Mod&gt; [key=value ...]: live tuning of a running mod built in Debug (NeoRune.Tuner). While it runs,
/// a flag file tells the mod to ask for values over a local connection (127.0.0.1 only); type key=value to change one.
/// </summary>
static class TuneCommand
{
    const int Port = 47321;

    /// <summary>Where the game's GetProjectSavedDirectory points (Steam version): %LOCALAPPDATA%\Dungeons2\Saved.</summary>
    static string FlagPath(string mod) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dungeons2", "Saved", "NeoRune", $"tune-{mod}.on");

    public static int Run(Args a)
    {
        if (a.Positional.Count < 1) throw new UsageException("tune needs <ModName>");
        var mod = a.Positional[0];
        var session = new TuneSession();
        foreach (var line in a.Positional.Skip(1))
            Console.WriteLine(session.Apply(line) ?? $"ignored \"{line}\" (write key=value)");

        TcpListener listener;
        try { listener = new TcpListener(IPAddress.Loopback, Port); listener.Start(); }
        catch (SocketException) { throw new InvalidOperationException($"port {Port} is in use: is another \"neorune tune\" running? Close it first."); }

        var flag = FlagPath(mod);
        Directory.CreateDirectory(Path.GetDirectoryName(flag)!);
        File.WriteAllText(flag, "neorune tune");
        void Cleanup() { try { File.Delete(flag); } catch (IOException) { } listener.Stop(); }
        Console.CancelKeyPress += (_, _) => Cleanup();

        session.DefaultsReported += reported =>
            Console.WriteLine($"\n{mod} can be tuned: " + string.Join(", ", reported.Select(p => $"{p.Key} (default {p.Value})")) + "\n> ");
        var serving = Task.Run(() => Serve(listener, mod, session));

        Console.WriteLine($"Tuning {mod} (Debug builds only). Type key=value to change a value, key= to go back to the default, \"list\" to see them, \"quit\" to stop.");
        Console.WriteLine("Waiting for the mod: start the game (or it's already running) and get to where the mod runs.");
        try
        {
            while (true)
            {
                Console.Write("> ");
                var line = Console.ReadLine();
                if (line == null || line.Trim() is "quit" or "exit") break;
                line = line.Trim();
                if (line.Length == 0) continue;
                if (line == "list")
                {
                    var table = session.Table();
                    if (table.Count == 0) Console.WriteLine("  The mod hasn't reported its values yet (it does within a second or two once it runs and asks for one).");
                    foreach (var (key, def, value) in table) Console.WriteLine($"  {key} = {value ?? def}{(value != null ? $"   (default {def})" : "")}");
                    continue;
                }
                Console.WriteLine(session.Apply(line) ?? "write key=value (or \"list\", \"quit\")");
            }
        }
        finally { Cleanup(); }
        return 0;
    }

    /// <summary>A minimal HTTP/1.1 responder: GET /&lt;Mod&gt; returns the values, POST /&lt;Mod&gt;/defaults takes the keys and defaults.</summary>
    internal static async Task Serve(TcpListener listener, string mod, TuneSession session)
    {
        while (true)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(); }
            catch (Exception e) when (e is ObjectDisposedException or SocketException or InvalidOperationException) { return; }
            _ = Task.Run(() => Handle(client, mod, session));
        }
    }

    static async Task Handle(TcpClient client, string mod, TuneSession session)
    {
        using var _ = client;
        try
        {
            var stream = client.GetStream();
            var (method, path, body) = await ReadRequest(stream);
            string status = "200 OK", reply;
            if (method == "GET" && path.Equals("/" + mod, StringComparison.OrdinalIgnoreCase)) reply = session.Body();
            else if (method == "POST" && path.Equals($"/{mod}/defaults", StringComparison.OrdinalIgnoreCase)) { session.ReportDefaults(body); reply = "ok"; }
            else { status = "404 Not Found"; reply = "not tuning that mod"; }
            var bytes = Encoding.UTF8.GetBytes(reply);
            var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(head);
            await stream.WriteAsync(bytes);
        }
        catch (Exception e) when (e is IOException or SocketException or FormatException) { }
    }

    internal static async Task<(string Method, string Path, string Body)> ReadRequest(Stream stream)
    {
        var buffer = new List<byte>();
        var chunk = new byte[4096];
        int headerEnd = -1;
        while (headerEnd < 0)
        {
            int n = await stream.ReadAsync(chunk);
            if (n == 0) throw new IOException("connection closed");
            buffer.AddRange(chunk.AsSpan(0, n).ToArray());
            if (buffer.Count > 64 * 1024) throw new FormatException("request too large");
            headerEnd = IndexOf(buffer, "\r\n\r\n"u8.ToArray());
        }
        var head = Encoding.ASCII.GetString(buffer.GetRange(0, headerEnd).ToArray()).Split("\r\n");
        var parts = head[0].Split(' ');
        if (parts.Length < 2) throw new FormatException("bad request line");
        int length = head.Skip(1).Select(h => h.Split(':', 2)).Where(h => h.Length == 2 && h[0].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            .Select(h => int.TryParse(h[1].Trim(), out var l) ? l : 0).FirstOrDefault();
        if (length > 64 * 1024) throw new FormatException("body too large");
        while (buffer.Count < headerEnd + 4 + length)
        {
            int n = await stream.ReadAsync(chunk);
            if (n == 0) break;
            buffer.AddRange(chunk.AsSpan(0, n).ToArray());
        }
        var body = Encoding.UTF8.GetString(buffer.Skip(headerEnd + 4).Take(length).ToArray());
        return (parts[0], Uri.UnescapeDataString(parts[1]), body);
    }

    static int IndexOf(List<byte> data, byte[] pattern)
    {
        for (int i = 0; i + pattern.Length <= data.Count; i++)
        {
            int j = 0;
            while (j < pattern.Length && data[i + j] == pattern[j]) j++;
            if (j == pattern.Length) return i;
        }
        return -1;
    }
}
