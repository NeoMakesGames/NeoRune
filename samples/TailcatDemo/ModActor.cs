using System.Collections.Generic;
using NeoRune;
using UE.Engine;

namespace TailcatDemo;

public partial class ModActor : AActor
{
    NetSession? net;
    KeyListener? f6, f5, f7, f8, f9, f10;
    int serial;
    int colourIndex;
    string lastPing;
    double pingAt;
    bool wasReady;
    List<string> received = new List<string>();

    protected override void ReceiveBeginPlay()
    {
        net = Net.Start(this);
        if (net == null) return;
        net.Received += Message;
        f6 = Input.OnKey(this, "F6"); if (f6 != null) f6.Pressed += Nova;
        net.Share("colour", "cyan");
        net.SharedChanged += Shared;
        net.StateChanged += State;
        f5 = Input.OnKey(this, "F5"); if (f5 != null) f5.Pressed += Ping;
        f7 = Input.OnKey(this, "F7"); if (f7 != null) f7.Pressed += Burst;
        f8 = Input.OnKey(this, "F8"); if (f8 != null) f8.Pressed += CycleColour;
        f9 = Input.OnKey(this, "F9"); if (f9 != null) f9.Pressed += Round;
        f10 = Input.OnKey(this, "F10"); if (f10 != null) f10.Pressed += ShowLog;
        Say("STAR PARTY: F6 shared starburst, F8 crystal colour, F9 party theme. F5 ping, F7 ten-message test, F10 logs. Join co-op with the same build on both PCs.");
        Timer.Start(this, nameof(Status), 1f, true);
    }

    protected override void ReceiveEndPlay(EEndPlayReason reason)
    {
        ClearHalos();
        if (net == null) return;
        net.Received -= Message;
        net.SharedChanged -= Shared;
        net.StateChanged -= State;
    }

    void Say(string text) { Log.Write("[tailcat] " + text); GameUI.Toast(this, text, 5f); }
    void Status()
    {
        UpdateHalos();
        if (net == null || net.TailcatReady == wasReady) return;
        wasReady = net.TailcatReady;
        Say(wasReady ? $"Tailcat connected! Host: {net.TailcatHost}. F5 ping; F6 starburst; F7 reliability burst; F8 colour; F9 party theme." : "Tailcat reconnecting; messages are waiting. No relay fallback.");
    }
    void Ping()
    {
        if (net == null) return;
        if (!net.TailcatReady) { Say("Exchanging connection details, then connecting via Tailcat. Gameplay data stays queued."); return; }
        serial++;
        lastPing = $"{World.RealTime(this)}-{serial}";
        pingAt = World.RealTime(this);
        net.Send("ping", lastPing);
        Say("Ping sent through Tailcat");
    }
    void Burst()
    {
        if (net == null) return;
        if (!net.TailcatReady) { Say("Exchanging connection details, then connecting via Tailcat. Gameplay data stays queued."); return; }
        Pulse(net.Me);
        serial++;
        for (int i = 0; i < 10; i++) net.Send("burst", $"{World.RealTime(this)}-{serial}-{i}");
        Say("Sent 10 events. Your friend's log should show each once.");
    }
    void CycleColour()
    {
        if (net == null) return;
        colourIndex++;
        var look = colourIndex % 4 == 0 ? "cyan" : colourIndex % 4 == 1 ? "gold" : colourIndex % 4 == 2 ? "violet" : "red";
        net.Share("colour", look);
        UpdateHalos();
        Say("Your crystals: " + look + " (F8 changes colour in both themes)");
    }
    void Round()
    {
        if (net == null) return;
        var old = net.State("round");
        net.SetState("round", (old.Length == 0 ? 1 : int.Parse(old) + 1).ToString());
    }
    void Message(NetMessage m)
    {
        if (net == null) return;
        if (m.Key == "nova") { Pulse(m.From); return; }
        if (m.Key == "ping") net.Send("pong", m.Value);
        else if (m.Key == "pong" && m.Value == lastPing)
        {
            lastPing = "";
            Say($"Ping round trip: {(int)((World.RealTime(this) - pingAt) * 1000)} ms ({(net.TailcatReady ? "Tailcat" : "reconnecting")})");
        }
        else if (m.Key == "burst")
        {
            var id = m.From + ":" + m.Value;
            if (received.Contains(id)) Say("DUPLICATE burst event: " + id);
            else { Pulse(m.From); received.Add(id); Log.Write("[tailcat] burst event " + id); }
            if (received.Count > 200) received.RemoveAt(0);
        }
    }
    void Shared(NetMessage m) { UpdateHalos(); Say($"{m.From}'s {m.Key}: {m.Value}"); }
    void State(NetMessage m) { UpdateHalos(); Say($"Party theme {m.Value}: " + (Theme() % 2 == 0 ? "orbit" : "disco")); }
    void ShowLog() => Log.Show(this);
}
