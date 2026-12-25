using System;
using System.Collections.Generic;
using NeoRune;
using UE.CoreUObject;
using UE.Engine;
using UE.Dungeons;

namespace MoonGate;

public class ModActor : AActor
{
    NativeLevelSession? level;
    KeyListener? enter, stop, use, report, logs;
    ModModel? gate;
    CombatHud? hud;
    string drawnEpoch;
    int poseSequence;
    int loggedProgress;
    Dictionary<string, int> mismatches = new Dictionary<string, int>();
    protected override void ReceiveBeginPlay()
    {
        drawnEpoch = ""; loggedProgress = -1;
        level = NativeLevels.Open(this);
        if (level == null) { Log.Write("[moon] NeoCat is required."); return; }
        level.Goal("west-seal", new FVector { X = 400, Y = -250, Z = 80 }, 170);
        level.Goal("east-seal", new FVector { X = 1200, Y = 250, Z = 80 }, 170);
        level.Goal("exit", new FVector { X = 1500, Z = 80 }, 170);
        level.Changed += Changed;
        enter = Input.OnKey(this, "F6"); if (enter != null) enter.Pressed += Enter;
        stop = Input.OnKey(this, "F7"); if (stop != null) stop.Pressed += Stop;
        use = Input.OnKey(this, "F8"); if (use != null) use.Pressed += Use;
        report = Input.OnKey(this, "F9"); if (report != null) report.Pressed += Report;
        logs = Input.OnKey(this, "F10"); if (logs != null) logs.Pressed += Logs;
        Timer.Start(this, nameof(Pump), .5f, true);
        Log.Write("[moon] Native hero test. NeoCat leader: F6 place rooms on clear ground. Walk in normally. F8 use seals/exit; F7 unload; F9 report; F10 logs. Normal gear, camera and controls stay active.");
        Log.Write("[moon] This tests native-world movement/collision. New server missions and custom native enemies are not implemented by this preview.");
    }
    void Enter()
    {
        if (level == null) return;
        var hero = World.Player(this) as APlayerCharacter;
        if (hero == null) { Log.Write("[moon] No normal hero in this world yet."); return; }
        var origin = hero.K2_GetActorLocation();
        if (hero.CapsuleComponent != null) origin.Z -= hero.CapsuleComponent.GetScaledCapsuleHalfHeight();
        origin.X += 350;
        if (!level.Start("moon-gate", origin, 0)) GameUI.Toast(this, level.Problem, 5);
    }
    void Stop() { level?.Stop(); HideHud(); gate = null; drawnEpoch = ""; }
    void Use()
    {
        if (level == null || level.Map == null) return;
        if (!level.Interact()) GameUI.Toast(this, "Waiting for matching peers, or all objectives are complete", 3);
    }
    void Changed()
    {
        if (level == null || level.Map == null) return;
        if (drawnEpoch != level.Epoch)
        {
            drawnEpoch = level.Epoch; loggedProgress = -1; mismatches.Clear();
            gate = Models.Spawn(this, "gate", level.Map.ToWorld(new FVector { X = 800, Z = 120 }));
            if (gate != null)
            {
                gate.SetActorScale3D(new FVector { X = .2, Y = 6, Z = 2.4 });
                level.Map.Owned.Add(gate);
            }
            Log.Write("[moon] Region placed 3.5 m along world +X from the leader. Walk through the blue entrance arch; no teleport or new pawn was used.");
            Report();
        }
        if (gate != null && UKismetSystemLibrary.IsValid(gate))
        { gate.Collide(level.Progress == 0); gate.SetActorHiddenInGame(level.Progress > 0); }
        if (loggedProgress != level.Progress)
        {
            loggedProgress = level.Progress;
            var title = level.Progress == 0 ? "Find the blue west seal; F8 near it" : level.Progress == 1 ? "Gate open! Find the gold east seal; F8" : level.Progress == 2 ? "Reach the exit marker; F8" : "Moon Gate complete! F7 unloads the region";
            GameUI.Toast(this, title, 5); Log.Write("[moon] " + title);
        }
    }
    void Pump()
    {
        if (level == null || level.Map == null) { HideHud(); return; }
        if (hud == null)
        {
            hud = Ui.Create(this, Unreal.ClassOf<CombatHud>()) as CombatHud;
            if (hud != null) hud.Build();
        }
        hud?.Status("Moon Gate | NORMAL HERO | " + level.Progress + "/3\nF8 use seal/exit | F7 unload | F9 diagnostics\n" + level.Problem);
        var net = level.Network;
        var hero = World.Player(this) as APlayerCharacter;
        if (net == null || hero == null || net.Players.Count == 0 || !net.TailcatReady) return;
        var at = hero.K2_GetActorLocation(); var velocity = hero.GetVelocity();
        bool still = Math.Abs(velocity.X) + Math.Abs(velocity.Y) + Math.Abs(velocity.Z) < 10;
        poseSequence++;
        net.Share("moon.pose", $"{level.Epoch}|{poseSequence}|{at.X}|{at.Y}|{at.Z}|{(still ? "1" : "0")}");
        foreach (var peer in net.Players)
        {
            var p = net.Shared(peer, "moon.pose").Split('|');
            var native = NativeLevels.Player(this, peer);
            if (native == null || p.Length != 6 || p[0] != level.Epoch || !CombatWire.Position(p[2], p[3], p[4])) continue;
            var v = native.GetVelocity();
            double distance = CombatWire.Distance(native.K2_GetActorLocation(), CombatWire.Vector(p[2], p[3], p[4]));
            int count = mismatches.TryGetValue(peer, out var previous) ? previous : 0;
            count = p[5] == "1" && Math.Abs(v.X) + Math.Abs(v.Y) + Math.Abs(v.Z) < 10 && distance > 150 ? count + 1 : 0;
            mismatches[peer] = count;
            if (count == 6) Log.Write("[moon] Native/NeoCat stationary positions differ by " + (int)distance + " cm for " + peer + ". This may indicate server disagreement or stale transport; save both logs. Not proof of native level support.");
        }
    }
    void Report()
    {
        var hero = World.Player(this) as APlayerCharacter;
        if (hero == null || level == null) return;
        var p = hero.K2_GetActorLocation();
        var controller = World.PlayerController(this);
        bool possessed = controller != null && controller.K2_GetPawn() == hero;
        Log.Write($"[moon] native hero: possessed={possessed} role={(int)hero.GetLocalRole()} server={UKismetSystemLibrary.IsServer(this)} standalone={UKismetSystemLibrary.IsStandalone(this)} pos={p.X},{p.Y},{p.Z}");
        if (level.Network != null)
            foreach (var peer in level.Network.Players)
            {
                var pawn = NativeLevels.Player(this, peer);
                if (pawn == null) { Log.Write("[moon] Native roster pawn missing for " + peer); continue; }
                var at = pawn.K2_GetActorLocation();
                Log.Write($"[moon] game-replicated {peer}: role={(int)pawn.GetLocalRole()} pos={at.X},{at.Y},{at.Z}; NeoCat={level.Network.Shared(peer, "moon.pose")}");
            }
        Log.Write("[moon] Test normal movement, dodge, equipped attacks/artifacts and inventory. Native combat requires an existing game-owned enemy; seals are interactions, not fake combat targets.");
        GameUI.Toast(this, "Native player diagnostics saved; F10 shows the log", 3);
    }
    void HideHud() { if (hud != null) hud.Hide(); hud = null; }
    void Logs() => Log.Show(this);
    protected override void ReceiveEndPlay(EEndPlayReason reason) { HideHud(); if (level != null) { level.Changed -= Changed; level.Stop(); } }
}
