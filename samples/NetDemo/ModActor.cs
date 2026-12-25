using System.Collections.Generic;
using NeoRune;
using UE.CoreUObject;
using UE.Engine;

namespace NetDemo;

/// <summary>
/// Playing together: the same mod on the other players' games shares values, sends messages and keeps party values. Needs the NeoCat mod, which connects the players.
/// Every event logs "[net] ..." and shows a toast.
///   (automatic) a toast when another player with the mod is found; after 15 s and every minute: who, and whether they are connected
///   F4   share a 100-character value ("cfg"): the other player reports when it arrives, you hear how long it took
///   F5   ping: the other player's mod answers, you see the round trip time
///   F6   connection self-test: sends to your own topic and reads it back, "Net: self-test ..." in the log
///   F7   wave: the others get "X waved"
///   F8   change your hat colour (a shared value): the others get "X's hat is now ..."
///   F9   next party round (a party value kept by the leader): everyone sees the new round
///   F10  log viewer
/// </summary>
public class ModActor : AActor
{
    NetSession? net;
    KeyListener? f4, f5, f6, f7, f8, f9, f10;
    int colour;
    int cfgSerial;
    int pingId;
    double cfgStart;
    double pingStart;
    readonly List<string> colours = new() { "red", "blue", "green", "gold", "purple" };

    protected override void ReceiveBeginPlay()
    {
        net = Net.Start(this);
        Log.Write($"[net] ===== level {World.LevelName(this)}: session {(net != null ? "ready" : "missing")}");
        if (net == null) return;
        net.PeersChanged += OnPeers;
        net.Received += OnMessage;
        net.SharedChanged += OnShared;
        net.StateChanged += OnState;
        net.Share("hat", colours[colour]);
        f4 = Input.OnKey(this, "F4"); if (f4 != null) f4.Pressed += SendConfig;
        f5 = Input.OnKey(this, "F5"); if (f5 != null) f5.Pressed += Ping;
        f6 = Input.OnKey(this, "F6"); if (f6 != null) f6.Pressed += SelfTest;
        f7 = Input.OnKey(this, "F7"); if (f7 != null) f7.Pressed += Wave;
        f8 = Input.OnKey(this, "F8"); if (f8 != null) f8.Pressed += NextHat;
        f9 = Input.OnKey(this, "F9"); if (f9 != null) f9.Pressed += NextRound;
        f10 = Input.OnKey(this, "F10"); if (f10 != null) f10.Pressed += ShowLog;
        Timer.Start(this, nameof(Status), 15f, false);
    }

    static void Say(UObject context, string text)
    {
        Log.Write($"[net] {text}");
        GameUI.Toast(context, text, 5f);
    }

    string Link() => net != null && net.TailcatReady ? "NeoCat" : "not connected yet";

    static string Seconds(double t) => $"{(int)(t * 10) / 10.0} s";

    void Status()
    {
        if (net == null) return;
        var who = new List<string>();
        foreach (var player in net.Players) who.Add($"{player} ({(net.Peers.Contains(player) ? "has the mod, " : "no mod yet, ")}{Link()})");
        Say(this, $"me={net.Me}; others: {string.Join(", ", who)}; leader={net.Leader}");
        Timer.Start(this, nameof(Status), 60f, false);
    }

    void SelfTest()
    {
        if (net == null) return;
        net.SelfTest(this);
        Say(this, "connection self-test started: see the log (F10) in a few seconds");
    }

    void OnPeers(NetMessage m) => Say(this, m.Key == "joined" ? $"{m.From} has the mod too ({Link()})" : $"{m.From} left");

    void OnMessage(NetMessage m)
    {
        if (m.Key == "wave") Say(this, $"{m.From} waved ({Link()})");
        else if (m.Key == "ping") net?.Send("pong", m.Value);
        else if (m.Key == "pong" && m.Value == pingId.ToString())
            Say(this, $"ping to {m.From}: round trip {Seconds(World.RealTime(this) - pingStart)} (answers came over {Link()})");
        else if (m.Key == "cfgack" && m.Value == cfgSerial.ToString())
            Say(this, $"your value #{cfgSerial} reached {m.From} in {Seconds(World.RealTime(this) - cfgStart)} (over {Link()}, the answer included)");
    }

    void OnShared(NetMessage m)
    {
        if (m.Key == "hat" && m.Value.Length > 0) Say(this, $"{m.From}'s hat is now {m.Value} ({Link()})");
        else if (m.Key == "cfg" && m.Value.Length > 0)
        {
            int colon = m.Value.IndexOf(":");
            Say(this, $"{m.From}'s value #{(colon > 0 ? m.Value.Substring(0, colon) : "?")} arrived: {m.Value.Length} characters");
            if (colon > 0) net?.Send("cfgack", m.Value.Substring(0, colon));
        }
    }

    void OnState(NetMessage m)
    {
        if (m.Key == "round") Say(this, $"party round {m.Value} (set by {m.From})");
    }

    void Wave()
    {
        if (net == null) return;
        net.Send("wave", "");
        Say(this, $"you waved ({net.Peers.Count} will see it)");
    }

    void Ping()
    {
        if (net == null) return;
        pingId++;
        pingStart = World.RealTime(this);
        net.Send("ping", pingId.ToString());
        Say(this, $"ping #{pingId} sent");
    }

    void SendConfig()
    {
        if (net == null) return;
        cfgSerial++;
        var parts = new List<string>();
        for (int i = 0; i < 8; i++) parts.Add($"slot{i}=armor_{i * 7 + cfgSerial}");
        var body = string.Join("|", parts);
        cfgStart = World.RealTime(this);
        net.Share("cfg", $"{cfgSerial}:{body}");
        Say(this, $"shared a {body.Length + 2}-character value (#{cfgSerial}): the other player reports when it arrives");
    }

    void NextHat()
    {
        if (net == null) return;
        colour = (colour + 1) % colours.Count;
        net.Share("hat", colours[colour]);
        Say(this, $"your hat is now {colours[colour]}");
    }

    void NextRound()
    {
        if (net == null) return;
        var current = net.State("round");
        int round = current.Length > 0 ? int.Parse(current) : 0;
        net.SetState("round", (round + 1).ToString());
        Say(this, net.IsLeader ? $"you're the leader: round {round + 1}" : "asked the leader for the next round");
    }

    void ShowLog() => Log.Show(this);
}

