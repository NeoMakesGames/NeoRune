using System.Text.Json;
using NeoRune.Multiplayer;
using Xunit;

namespace NeoRune.Tests;

public class TailcatTests
{
    [Fact]
    public async Task WaitingReceiverWakesOnPublishAndRejectsRotatedCapability()
    {
        var broker = new Broker();
        var room = broker.Configure("Demo", "Alice", new[] { "Bob" });
        var token = room.Token;
        var topic = Broker.Topic("Demo", "Bob");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var pending = broker.PollAsync(token, topic, "0", timeout.Token);
        Assert.False(pending.IsCompleted);
        Assert.True(broker.Publish(token, topic, "instant"));
        Assert.Contains("instant", (await pending)!);
        var json = JsonDocument.Parse(broker.Poll(token, topic, "0")!);
        var next = broker.PollAsync(token, topic, json.RootElement.GetProperty("id").GetString()!, timeout.Token);
        Assert.False(next.IsCompleted);
        broker.Configure("Demo", "Alice", Array.Empty<string>());
        Assert.Null(await next);
    }

    [Fact]
    public void BothPlayersMustReachTheSameRoom()
    {
        var broker = new Broker();
        var room = broker.Configure("HatParty", "Alice", new[] { "Bob" });
        Assert.Equal(202, broker.Ready(room.Token, Broker.Topic("HatParty", "Alice")));
        Assert.Equal(200, broker.Ready(room.Token, Broker.Topic("HatParty", "Bob")));
        Assert.Equal(404, broker.Ready(room.Token, Broker.Topic("HatParty", "Mallory")));
    }

    [Fact]
    public void MailboxesPreserveUnicodeEmptyValuesAndCursors()
    {
        var broker = new Broker();
        var room = broker.Configure("Demo", "Alice", new[] { "Bob" });
        var topic = Broker.Topic("Demo", "Bob");
        const string message = "X\tid-1\tM\twave\t\nM\ttext\tこんにちは\\\t\"\n.";
        Assert.True(broker.Publish(room.Token, topic, message));
        using var json = JsonDocument.Parse(broker.Poll(room.Token, topic, "120s")!);
        Assert.Equal(message, json.RootElement.GetProperty("message").GetString());
        Assert.Equal("message", json.RootElement.GetProperty("event").GetString());
        Assert.Equal("", broker.Poll(room.Token, topic, json.RootElement.GetProperty("id").GetString()!));
    }

    [Fact]
    public void RoomsCannotReadOrWriteAnotherModOrPlayer()
    {
        var broker = new Broker();
        var room = broker.Configure("Demo", "Alice", new[] { "Bob" });
        Assert.False(broker.Publish(room.Token, Broker.Topic("Other", "Bob"), "test"));
        Assert.Null(broker.Poll(room.Token, Broker.Topic("Demo", "Mallory"), ""));
        Assert.False(broker.Publish("invalid", Broker.Topic("Demo", "Bob"), "test"));
        Assert.False(broker.Publish(room.Token, Broker.Topic("Demo", "Bob"), new string('a', 16385)));
    }

    [Fact]
    public void LeavingRotatesTheRoomCapability()
    {
        var broker = new Broker();
        var oldToken = broker.Configure("Demo", "Alice", new[] { "Bob" }).Token;
        var room = broker.Configure("Demo", "Alice", Array.Empty<string>());
        Assert.NotEqual(oldToken, room.Token);
        Assert.False(broker.Exists(oldToken));
        Assert.Null(broker.Poll(oldToken, Broker.Topic("Demo", "Alice"), ""));
    }

    [Fact]
    public void RetentionIsBoundedAndReconfigureKeepsCurrentMessages()
    {
        var broker = new Broker();
        var room = broker.Configure("Demo", "Alice", new[] { "Bob" });
        var topic = Broker.Topic("Demo", "Bob");
        for (var i = 0; i < 1100; i++) Assert.True(broker.Publish(room.Token, topic, "test"));
        Assert.Equal(1024, room.Messages.Count);
        Assert.Same(room, broker.Configure("Demo", "Alice", new[] { "Bob" }));
        Assert.Throws<ArgumentException>(() => broker.Configure("../bad", "Alice", new[] { "Bob" }));
    }
}
