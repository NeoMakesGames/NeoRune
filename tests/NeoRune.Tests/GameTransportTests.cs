using NeoRune.Multiplayer;
using Xunit;

namespace NeoRune.Tests;

public class GameTransportTests
{
    [Theory]
    [InlineData("status", "GET")]
    [InlineData("close", "POST")]
    public async Task IdleInspectionDoesNotRequireLaunchingNativeTransport(string action, string method)
    {
        using var transport = new GameTransportProcess();
        using var response = await transport.Request(action, new HttpMethod(method), "", CancellationToken.None);
        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal("closed|0|0|0|0", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UnknownActionIsRejectedBeforeLaunchingAnything()
    {
        using var transport = new GameTransportProcess();
        await Assert.ThrowsAsync<ArgumentException>(() => transport.Request("exec", HttpMethod.Post, "", CancellationToken.None));
    }
}
