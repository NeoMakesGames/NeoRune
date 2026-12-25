using System.Diagnostics;
using System.Net;

namespace NeoRune.Multiplayer;

// Starts only on a native-game hosting/join request. Bound to the existing
// companion's lifetime job; never a game watcher or independently installed service.
internal sealed class GameTransportProcess : IDisposable
{
    readonly SemaphoreSlim gate = new(1);
    readonly ChildJob job = new();
    readonly HttpClient client = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(45) };
    Process? child;
    public async Task<HttpResponseMessage> Request(string action, HttpMethod method, string body, CancellationToken cancellationToken)
    {
        if (action is not ("host" or "join" or "status" or "close")) throw new ArgumentException("Unknown game action");
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (child == null || child.HasExited)
            {
                if (action is "status" or "close") return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("closed|0|0|0|0") };
                var executable = Path.Combine(AppContext.BaseDirectory, "NeoCat.GameTransport.exe");
                if (!File.Exists(executable)) throw new IOException("Native game transport missing");
                child?.Dispose();
                child = Process.Start(new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden }) ?? throw new IOException("Native game transport did not start");
                try { job.Add(child); } catch { child.Kill(true); throw; }
                bool ready = false;
                for (int attempt = 0; attempt < 40; attempt++)
                {
                    if (child.HasExited) throw new IOException("Native game transport exited");
                    try
                    {
                        using var response = await client.GetAsync("http://127.0.0.1:28743/status", cancellationToken);
                        if (response.IsSuccessStatusCode) { ready = true; break; }
                    }
                    catch (HttpRequestException) { }
                    await Task.Delay(100, cancellationToken);
                }
                if (!ready) throw new IOException("Native game transport not ready");
            }
        }
        finally { gate.Release(); }
        using var request = new HttpRequestMessage(method, "http://127.0.0.1:28743/" + action);
        if (method == HttpMethod.Post) request.Content = new StringContent(body);
        return await client.SendAsync(request, cancellationToken);
    }
    public void Dispose()
    {
        if (child != null) { try { if (!child.HasExited) child.Kill(true); } catch (InvalidOperationException) { } child.Dispose(); }
        job.Dispose(); client.Dispose(); gate.Dispose();
    }
}
