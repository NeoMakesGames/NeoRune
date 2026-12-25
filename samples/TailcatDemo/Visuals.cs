using System;
using System.Collections.Generic;
using NeoRune;
using UE.Engine;
using UE.CoreUObject;

namespace TailcatDemo;

public partial class ModActor
{
    Dictionary<string, Halo> halos = new Dictionary<string, Halo>();
    int Theme() { if (net == null) return 0; var value = net.State("round"); return value.Length == 0 ? 0 : int.Parse(value); }
    void Nova()
    {
        if (net == null || !net.TailcatReady) { Say("Wait for Tailcat connected on both PCs before firing a starburst."); return; }
        Pulse(net.Me);
        net.Send("nova", "");
    }
    void Pulse(string player) { UpdateHalos(); if (halos.TryGetValue(player, out var halo)) halo.Burst(); }
    void UpdateHalos()
    {
        if (net == null) return;
        var state = UGameplayStatics.GetGameState(this);
        if (state == null) return;
        var present = new List<string>();
        foreach (var player in state.PlayerArray)
        {
            if (player == null) continue;
            var name = player.GetPlayerName();
            if (name != net.Me && !net.Peers.Contains(name)) continue;
            var pawn = player.GetPawn();
            if (pawn == null) continue;
            present.Add(name);
            if (!halos.TryGetValue(name, out var halo) || !UKismetSystemLibrary.IsValid(halo))
            {
                halo = World.Spawn(this, Unreal.ClassOf<Halo>(), pawn.K2_GetActorLocation()) as Halo;
                if (halo == null) continue;
                halo.Target = pawn;
                halo.Build(); halos[name] = halo;
            }
            halo.Target = pawn;
            halo.Disco = Theme() % 2 == 1;
            halo.ApplyLook(net.Shared(name, "colour"));
        }
        var gone = new List<string>();
        foreach (var pair in halos) if (!present.Contains(pair.Key)) { pair.Value.K2_DestroyActor(); gone.Add(pair.Key); }
        foreach (var name in gone) halos.Remove(name);
    }
    void ClearHalos() { foreach (var pair in halos) pair.Value.K2_DestroyActor(); halos.Clear(); }
}

// Three orbiting jewels and eight reusable burst shards per player. Cosmetic: no collision or gameplay authority.
public class Halo : AActor
{
    public APawn? Target;
    public bool Disco;
    List<Crystal> jewels = new List<Crystal>();
    List<UMaterialInstanceDynamic> palette = new List<UMaterialInstanceDynamic>();
    string currentLook;
    int baseColour;
    double age;
    double burst;
    int lastBand;
    double lastSound;
    double lastFrame;
    public void Build()
    {
        AddSwatch("cyan"); AddSwatch("gold"); AddSwatch("violet"); AddSwatch("red");
        for (int i = 0; i < 11; i++)
        {
            var jewel = World.Spawn(this, Unreal.ClassOf<Crystal>(), Target != null ? Target.K2_GetActorLocation() : new FVector()) as Crystal;
            if (jewel == null) continue;
            jewel.Build();
            jewels.Add(jewel);
        }
        lastBand = -1;
        lastFrame = World.RealTime(this);
        Timer.Start(this, nameof(Animate), 0.025f, true);
        Log.Write($"[star] visual created: {jewels.Count} jewels, {palette.Count} colours");
    }
    void AddSwatch(string name)
    {
        var texture = Images.Load(this, name + ".png");
        if (texture == null) { Log.Write("[star] missing colour swatch: " + name); return; }
        var material = Materials.GlowingTexture(this, texture);
        if (material != null) palette.Add(material);
    }
    public void ApplyLook(string value)
    {
        if (currentLook == value) return;
        currentLook = value; lastBand = -1;
        baseColour = value == "gold" ? 1 : value == "violet" ? 2 : value == "red" ? 3 : 0;
        if (palette.Count == 4) foreach (var jewel in jewels) jewel.SetMaterial(palette[baseColour]);
    }
    public void Burst()
    {
        burst = 1.2;
        double now = World.RealTime(this);
        if (Target != null && now - lastSound > 0.3) { lastSound = now; ModSounds.PlayFileAt(this, "starburst", Target.K2_GetActorLocation()); }
    }
    void Animate()
    {
        double now = World.RealTime(this);
        double delta = now - lastFrame; lastFrame = now;
        if (delta > 0.1) delta = 0.1;
        if (Target == null || !UKismetSystemLibrary.IsValid(Target)) { K2_DestroyActor(); return; }
        age += delta;
        if (burst > 0) burst -= delta;
        int band = baseColour; // Theme changes motion; the player-selected colour always wins.
        if (band != lastBand && palette.Count == 4)
        {
            lastBand = band;
            for (int i = 0; i < jewels.Count; i++) jewels[i].SetMaterial(palette[band]);
        }
        var centre = Target.K2_GetActorLocation(); centre.Z += 110;
        for (int i = 0; i < jewels.Count; i++)
        {
            bool spark = i >= 3;
            jewels[i].SetActorHiddenInGame(spark && burst <= 0);
            if (spark && burst <= 0) continue;
            double phase = spark ? (i - 3) * Math.PI / 4 : age * (Disco ? 4 : 1.8) + i * Math.PI * 2 / 3;
            double radius = spark ? (1.2 - burst) * 230 + 20 : (Disco ? 90 : 48) + Math.Sin(age * 3) * 6;
            var at = centre;
            at.X += Math.Cos(phase) * radius; at.Y += Math.Sin(phase) * radius;
            at.Z += spark ? Math.Sin((1.2 - burst) * Math.PI / 1.2) * 90 : Math.Sin(age * 2.4 + i * 2) * (Disco ? 45 : 15);
            jewels[i].K2_SetActorLocation(at, false, out _, true);
            jewels[i].K2_SetActorRotation(new FRotator { Yaw = age * 90 + i * 45, Pitch = spark ? age * 120 : 15 }, true);
        }
    }
    protected override void ReceiveEndPlay(EEndPlayReason reason) { foreach (var jewel in jewels) if (UKismetSystemLibrary.IsValid(jewel)) jewel.K2_DestroyActor(); }
}
