using System.Security.Cryptography;
using System.Text;

namespace NeoRune.Multiplayer;

// Bounded, short-lived mailboxes. A room capability is shared only over the game's link.
// The room permits only the mod's topics for players currently listed by the host's game.
internal sealed class Broker
{
    readonly object gate = new();
    readonly Dictionary<string, Room> rooms = new();
    long sequence;
    TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    void Wake()
    {
        var previous = changed;
        changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult();
    }
    internal sealed class Room(string mod, string me)
    {
        public string Mod = mod, Me = me;
        public string Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        public DateTimeOffset Touched = DateTimeOffset.UtcNow;
        public HashSet<string> Topics = new();
        public List<Message> Messages = new();
        public Dictionary<string, DateTimeOffset> Connected = new();
    }
    internal sealed record Message(string id, string topic, string message, long time, string @event = "message");

    public static bool ValidName(string name) => name.Length is > 0 and <= 128 && !name.Any(char.IsControl);
    public static bool ValidMod(string name) => name.Length is > 0 and <= 100 && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
    public static string Topic(string mod, string player)
    {
        long hash = 7;
        foreach (var c in player) hash = (hash * 131 + c) % 2147483629L;
        return $"nr1-{mod}-{hash}";
    }

    public Room Configure(string mod, string me, IEnumerable<string> players)
    {
        if (!ValidMod(mod) || !ValidName(me)) throw new ArgumentException("Invalid session");
        var names = players.Append(me).Distinct().ToArray();
        if (names.Length > 16 || names.Any(n => !ValidName(n))) throw new ArgumentException("Invalid roster");
        lock (gate)
        {
            foreach (var stale in rooms.Where(p => DateTimeOffset.UtcNow - p.Value.Touched > TimeSpan.FromMinutes(2)).Select(p => p.Key).ToArray()) rooms.Remove(stale);
            if (!rooms.TryGetValue(mod, out var room) || room.Me != me)
            {
                if (rooms.Count >= 32 && room == null) throw new ArgumentException("Too many sessions");
                rooms[mod] = room = new Room(mod, me);
            }
            var topics = names.Select(n => Topic(mod, n)).ToHashSet();
            // A departed participant's old capability must not admit them to the next party.
            if (room.Topics.Except(topics).Any())
            {
                room.Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
                room.Messages.Clear();
                room.Connected.Clear();
                Wake();
            }
            room.Topics = topics;
            room.Touched = DateTimeOffset.UtcNow;
            return room;
        }
    }

    public string? TokenFor(string mod)
    {
        lock (gate) return rooms.TryGetValue(mod, out var room) ? room.Token : null;
    }

    public bool Exists(string token)
    {
        lock (gate) return Find(token) != null;
    }

    public int Ready(string token, string topic)
    {
        lock (gate)
        {
            var room = Find(token);
            if (room == null || !room.Topics.Contains(topic)) return 404;
            room.Connected[topic] = DateTimeOffset.UtcNow;
            // Stay on the old transport until the whole roster shares this room. This also makes
            // mixed installations safe: no player is silently stranded on a different transport.
            return room.Topics.Count > 1 && room.Topics.All(t => room.Connected.TryGetValue(t, out var time)
                && DateTimeOffset.UtcNow - time < TimeSpan.FromSeconds(18)) ? 200 : 202;
        }
    }

    Room? Find(string token) => rooms.Values.FirstOrDefault(r => r.Token == token && DateTimeOffset.UtcNow - r.Touched < TimeSpan.FromSeconds(45));

    public bool Publish(string token, string topic, string body)
    {
        if (Encoding.UTF8.GetByteCount(body) > 16384) return false;
        lock (gate)
        {
            var room = Find(token);
            if (room == null || !room.Topics.Contains(topic)) return false;
            Prune(room);
            room.Messages.Add(new Message((++sequence).ToString(), topic, body, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            if (room.Messages.Count > 1024) room.Messages.RemoveAt(0);
            Wake();
            return true;
        }
    }

    public string? Poll(string token, string topics, string since)
    {
        var wanted = topics.Split(',');
        lock (gate)
        {
            var room = Find(token);
            if (room == null || wanted.Length > 16 || wanted.Any(t => !room.Topics.Contains(t))) return null;
            Prune(room);
            long.TryParse(since, out var cursor);
            var response = new StringBuilder(); int bytes = 0;
            foreach (var message in room.Messages.Where(m => wanted.Contains(m.topic) && long.Parse(m.id) > cursor).Take(128))
            {
                var line = Serialize(message); int size = Encoding.UTF8.GetByteCount(line) + 1;
                if (response.Length > 0 && bytes + size > 65536) break;
                if (response.Length > 0) response.Append('\n');
                response.Append(line); bytes += size;
            }
            return response.ToString();
        }
    }

    // Capture the wake task and inspect the mailbox under the same lock: no lost notification between them.
    public async Task<string?> PollAsync(string token, string topics, string since, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        while (true)
        {
            Task wake;
            lock (gate)
            {
                var data = Poll(token, topics, since);
                if (data == null || data.Length > 0) return data;
                wake = changed.Task;
            }
            try { await wake.WaitAsync(deadline.Token); }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { return ""; }
        }
    }

    static void Prune(Room room) => room.Messages.RemoveAll(m => m.time < DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 120);

    // Keep Unicode literal, including non-BMP text. NetSession deliberately has a small JSON reader,
    // so don't turn player text into UTF-16 surrogate escape sequences on the wire.
    static string Quote(string text)
    {
        var result = new StringBuilder("\"");
        foreach (var c in text)
        {
            switch (c)
            {
                case '"': result.Append("\\\""); break;
                case '\\': result.Append("\\\\"); break;
                case '\n': result.Append("\\n"); break;
                case '\r': result.Append("\\r"); break;
                case '\t': result.Append("\\t"); break;
                case '\b': result.Append("\\b"); break;
                case '\f': result.Append("\\f"); break;
                default:
                    if (c < 32) result.Append("\\u").Append(((int)c).ToString("x4"));
                    else result.Append(c);
                    break;
            }
        }
        return result.Append('"').ToString();
    }
    static string Serialize(Message m) => $"{{\"id\":{Quote(m.id)},\"topic\":{Quote(m.topic)},\"message\":{Quote(m.message)},\"time\":{m.time},\"event\":\"message\"}}";
}
