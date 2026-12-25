using System.Net;
using System.Net.Sockets;
using NeoRune.Cli;
using Xunit;

namespace NeoRune.Tests;

/// <summary>neorune tune: the values it serves and the keys the mod reports.</summary>
public class TuneTests
{
    [Fact]
    public void ValuesChangeTheVersionAndGoBackToDefaults()
    {
        var session = new TuneSession();
        Assert.Equal("v0\n", session.Body());
        Assert.Equal("speed = 2.5", session.Apply("speed = 2.5"));
        Assert.Equal("v1\nspeed=2.5\n", session.Body());
        Assert.Contains("default", session.Apply("speed="));
        Assert.Equal("v2\n", session.Body());
        Assert.Null(session.Apply("nonsense"));
    }

    [Fact]
    public async Task ServesTheModOverLocalHttp()
    {
        var session = new TuneSession();
        session.Apply("opacity=0.5");
        IReadOnlyDictionary<string, string>? reported = null;
        session.DefaultsReported += d => reported = d;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = TuneCommand.Serve(listener, "Banner", session);
        try
        {
            using var http = new HttpClient();
            Assert.Equal("v1\nopacity=0.5\n", await http.GetStringAsync($"http://127.0.0.1:{port}/Banner"));
            var post = await http.PostAsync($"http://127.0.0.1:{port}/Banner/defaults", new StringContent("opacity=0.8\nname=hi\n"));
            Assert.Equal(HttpStatusCode.OK, post.StatusCode);
            Assert.Equal("0.8", reported!["opacity"]);
            Assert.Contains(session.Table(), row => row.Key == "opacity" && row.Default == "0.8" && row.Value == "0.5");
            var other = await http.GetAsync($"http://127.0.0.1:{port}/OtherMod");
            Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        }
        finally { listener.Stop(); }
    }
}
