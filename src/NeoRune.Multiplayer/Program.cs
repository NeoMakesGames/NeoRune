using System.Collections.Concurrent;
using System.Net;
using System.Text;
using NeoRune.Multiplayer;

// Two loopback listeners: Tailcat exposes ONLY the wire listener, never local controls.
var builder = WebApplication.CreateSlimBuilder(args);
builder.Logging.ClearProviders(); // Request paths and bodies can contain room credentials.
int localPort = int.Parse(builder.Configuration["local-port"] ?? "28741");
int wirePort = int.Parse(builder.Configuration["wire-port"] ?? "28742");
if (localPort == wirePort || localPort is < 1024 or > 65535 || wirePort is < 1024 or > 65535) throw new ArgumentException("Invalid ports");
builder.WebHost.ConfigureKestrel(k =>
{
    k.Listen(IPAddress.Loopback, localPort);
    k.Listen(IPAddress.Loopback, wirePort);
    k.Limits.MaxRequestBodySize = 16384;
});
using var tailcat = new TailcatProcess(Path.GetFullPath(builder.Configuration["tailcat"] ?? Path.Combine(AppContext.BaseDirectory, "tailcat.exe")));
var broker = new Broker();
using var gameTransport = new GameTransportProcess();
var routes = new ConcurrentDictionary<string, Route>();
var identities = new ConcurrentDictionary<string, string>();
using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(25) };
var app = builder.Build();
app.Lifetime.ApplicationStopping.Register(() => { foreach (var route in routes.Values) route.Dispose(); tailcat.Dispose(); });

RequestDelegate controls = async context =>
{
    var request = context.Request;
    // Web pages must not be able to control the companion through loopback requests.
    if (request.Headers.ContainsKey("Origin") || request.Headers.ContainsKey("Sec-Fetch-Site")) { context.Response.StatusCode = 403; return; }
    if (!request.Host.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)) { context.Response.StatusCode = 403; return; }
    var path = request.Path.Value!.Split('/', StringSplitOptions.RemoveEmptyEntries);
    try
    {
        if (context.Connection.LocalPort == wirePort)
        {
            if (path.Length < 3 || path[0] != "wire") { context.Response.StatusCode = 404; return; }
            await ServeBroker(context, path[1], path.Skip(2).ToArray());
            return;
        }
        if (path.Length != 3 || path[0] != "v1" || !Broker.ValidMod(path[2])) { context.Response.StatusCode = 404; return; }
        var mod = path[2];
        if (mod == "NeoCat" && path[1].StartsWith("game-", StringComparison.Ordinal))
        {
            var action = path[1][5..];
            if (request.Method != (action == "status" ? "GET" : "POST")) { context.Response.StatusCode = 405; return; }
            using var response = await gameTransport.Request(action, new HttpMethod(request.Method), request.Method == "POST" ? await Read(context) : "", context.RequestAborted);
            context.Response.StatusCode = (int)response.StatusCode;
            await context.Response.WriteAsync(await response.Content.ReadAsStringAsync(context.RequestAborted));
            return;
        }
        if (request.Method == "GET" && path[1] == "status" && mod == "NeoCat")
        {
            await context.Response.WriteAsync("NeoCat/1");
        }
        else if (request.Method == "POST" && path[1] == "room")
        {
            var body = await Read(context);
            var names = body.Split('\n');
            var room = broker.Configure(mod, names[0], names.Skip(1).Where(n => n.Length > 0));
            identities[mod] = names[0];
            var addr = await tailcat.Host(wirePort, context.RequestAborted);
            await context.Response.WriteAsync($"{addr}|{wirePort}|{room.Token}");
        }
        else if (request.Method == "POST" && path[1] == "connect")
        {
            if (broker.TokenFor(mod) == null) { context.Response.StatusCode = 409; return; }
            var descriptor = await Read(context);
            var route = routes.GetOrAdd(mod, _ => new Route());
            await route.Gate.WaitAsync(context.RequestAborted);
            try
            {
                if (route.Descriptor != descriptor || (route.Forward != null && !route.Forward.Alive))
                {
                    var token = descriptor.Split('|').Last();
                    var own = token == broker.TokenFor(mod);
                    var forward = own ? null : await tailcat.Connect(descriptor, context.RequestAborted);
                    // Readiness below checks that the whole roster has reached this room.
                    var url = own ? $"http://127.0.0.1:{wirePort}/wire/{token}" : forward!.Url;
                    route.Forward?.Dispose(); route.Forward = forward;
                    route.Url = url; route.Descriptor = descriptor;
                }
            }
            finally { route.Gate.Release(); }
            using var probe = await client.GetAsync(route.Url + "/ready?topic=" + Broker.Topic(mod, identities[mod]), context.RequestAborted);
            if (!probe.IsSuccessStatusCode) { context.Response.StatusCode = 503; return; }
            await context.Response.WriteAsync(probe.StatusCode == HttpStatusCode.OK ? "ready" : "waiting");
        }
        else { context.Response.StatusCode = 404; }
    }
    catch (ArgumentException) { context.Response.StatusCode = 400; }
    catch (BadHttpRequestException) { context.Response.StatusCode = 413; }
    catch (Exception e) when (e is HttpRequestException or TimeoutException or OperationCanceledException or System.ComponentModel.Win32Exception or IOException)
    {
        Console.Error.WriteLine($"Connection attempt failed ({e.GetType().Name}/{e.InnerException?.GetType().Name}/{(e as HttpRequestException)?.HttpRequestError}); retrying is safe.");
        // Never echo exception messages: process arguments/URLs can include the secret address.
        if (!context.Response.HasStarted) context.Response.StatusCode = 503;
    }
};

// Relay-compatible paths keep NetSession's existing protocol, cursor and per-mod isolation.
// Handle these before the control handler above; expose them only on the local listener.
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value!.Split('/', StringSplitOptions.RemoveEmptyEntries);
    if (path.Length < 4 || path[0] != "v1" || path[1] != "relay") { await next(context); return; }
    if (context.Connection.LocalPort != localPort || context.Request.Headers.ContainsKey("Origin") || context.Request.Headers.ContainsKey("Sec-Fetch-Site")
        || context.Request.Host.Host != "127.0.0.1") { context.Response.StatusCode = 403; return; }
    if (!routes.TryGetValue(path[2], out var route) || route.Url.Length == 0) { context.Response.StatusCode = 503; return; }
    var suffix = string.Join('/', path.Skip(3));
    if (suffix.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or ',' or '/'))) { context.Response.StatusCode = 400; return; }
    try
    {
        using var message = new HttpRequestMessage(new HttpMethod(context.Request.Method), route.Url + "/" + suffix + context.Request.QueryString);
        if (context.Request.Method == "POST") message.Content = new StringContent(await Read(context), Encoding.UTF8, "text/plain");
        else if (context.Request.Method != "GET") { context.Response.StatusCode = 405; return; }
        using var response = await client.SendAsync(message, context.RequestAborted);
        context.Response.StatusCode = (int)response.StatusCode;
        await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
    }
    catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or BadHttpRequestException)
    { if (!context.Response.HasStarted) context.Response.StatusCode = 503; }
});
app.Run(controls);

async Task ServeBroker(HttpContext context, string token, string[] path)
{
    if (path.Length == 1 && path[0] == "ready" && context.Request.Method == "GET")
    { context.Response.StatusCode = broker.Ready(token, context.Request.Query["topic"].ToString()); return; }
    if (path.Length == 1 && context.Request.Method == "POST")
    { context.Response.StatusCode = broker.Publish(token, path[0], await Read(context)) ? 200 : 403; return; }
    if (path.Length == 2 && path[1] == "json" && context.Request.Method == "GET")
    {
        var data = context.Request.Query["wait"] == "1"
            ? await broker.PollAsync(token, path[0], context.Request.Query["since"].ToString(), context.RequestAborted)
            : broker.Poll(token, path[0], context.Request.Query["since"].ToString());
        if (data == null) { context.Response.StatusCode = 403; return; }
        context.Response.ContentType = "application/x-ndjson";
        await context.Response.WriteAsync(data); return;
    }
    context.Response.StatusCode = 404;
}
static async Task<string> Read(HttpContext context)
{
    using var reader = new StreamReader(context.Request.Body, new UTF8Encoding(false, true));
    var buffer = new char[16385];
    int count = 0, n;
    while (count < buffer.Length && (n = await reader.ReadAsync(buffer.AsMemory(count), context.RequestAborted)) > 0) count += n;
    if (count > 16384) throw new ArgumentException("Request too large");
    return new string(buffer, 0, count);
}
Console.WriteLine("NeoRune multiplayer companion is running. Keep it open while playing. Connection addresses are shared by the mods.");
await app.RunAsync();

internal sealed class Route : IDisposable
{
    public readonly SemaphoreSlim Gate = new(1);
    public string Descriptor = "", Url = "";
    public TailcatProcess.Forward? Forward;
    public void Dispose() => Forward?.Dispose();
}
