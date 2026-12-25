using NeoRune;
using UE.CoreUObject;
using UE.Engine;
using UE.Dungeons;

namespace MoonFoundry;

public class ModActor : AActor
{
    ModMap? map;
    NativeEncounter? fight;
    APlayerCharacter? originalHero;
    KeyListener? placeKey, spawnKey, useKey, clearKey, reportKey, logKey, groundKey;
    int progress;
    double nextReport;
    protected override void ReceiveBeginPlay()
    {
        placeKey = Input.OnKey(this, "F6"); if (placeKey != null) placeKey.Pressed += Place;
        spawnKey = Input.OnKey(this, "F5"); if (spawnKey != null) spawnKey.Pressed += Spawn;
        useKey = Input.OnKey(this, "F8"); if (useKey != null) useKey.Pressed += Use;
        clearKey = Input.OnKey(this, "F7"); if (clearKey != null) clearKey.Pressed += Clear;
        reportKey = Input.OnKey(this, "F9"); if (reportKey != null) reportKey.Pressed += Report;
        logKey = Input.OnKey(this, "F10"); if (logKey != null) logKey.Pressed += Logs;
        groundKey = Input.OnKey(this, "F4"); if (groundKey != null) groundKey.Pressed += CheckGround;
        Log.Write("[foundry] Solo native Offline test. Load normal hero and close menus. F6 place ground-checked room; F5 one native Bonker; F8 use blue then gold seals; F4 ground check; F7 scoped cleanup; F9 report; F10 log. No automatic action on startup.");
        var command = UKismetSystemLibrary.GetCommandLine();
        if (command.Contains("-MoonFoundrySmoke") && command.Contains("-userdir=")) Timer.Start(this, nameof(Smoke), 5, false);
    }
    void Smoke()
    {
        var command = UKismetSystemLibrary.GetCommandLine();
        if (!command.Contains("-MoonFoundrySmoke") || !command.Contains("-userdir=") || World.LevelName(this) != "Menu_Spicewood") return;
        var data = Maps.Data("moon-foundry");
        bool content = data != null && data.NativePlayers && data.NavNodes.Count == 3 && Models.Kit(this, "stone") != null && Models.Kit(this, "blue") != null && Models.Kit(this, "gold") != null;
        bool refused = NativeEncounters.Open(this) == null;
        Log.Write("[foundry-smoke] content=" + content + " menuEncounterRefused=" + refused + "; no gameplay world or enemy was created");
    }
    void Place()
    {
        if (map != null) return;
        var hero = NativeControls.LocalHero(this);
        if (hero == null || !NativeWorld.GameplayReady(this) || !UKismetSystemLibrary.IsStandalone(this))
        { Say("This solo test requires the normally initialized Offline world before hosting"); return; }
        var data = Maps.Data("moon-foundry");
        if (data == null) { Say("Missing authored room data"); return; }
        var at = NativeControls.Feet(hero); var direction = hero.GetActorForwardVector();
        at.X += direction.X * 350; at.Y += direction.Y * 350;
        var yaw = hero.K2_GetActorRotation().Yaw;
        var origin = UKismetMathLibrary.MakeTransform(at, new FRotator { Yaw = yaw }, new FVector { X = 1, Y = 1, Z = 1 });
        if (!NativeGround.CheckMap(this, data, origin, out var problem))
        { Say("Room refused: " + problem + ". Find open, mostly level walkable ground and try F6 again"); return; }
        originalHero = hero; progress = 0;
        map = Maps.Load(this, "moon-foundry", at, (float)yaw);
        if (map == null) { Say("Room placement failed; no encounter was requested"); return; }
        Say("Room loaded on existing native walkable ground. Walk through the blue marker and press F8. F5 spawns one native enemy");
        Report();
    }
    void Spawn()
    {
        if (map == null || fight != null) { Say("Place the room with F6 first; F7 clears an earlier run"); return; }
        fight = NativeEncounters.Open(this);
        if (fight == null) { Say("Native host/input is not ready"); return; }
        fight.Changed += FightChanged;
        if (!fight.Add("bonker-a", "SW.Mob.Bonker", map.ToWorld(new FVector { X = 700 })) || !fight.Start())
        { Say(fight.Problem); fight.Changed -= FightChanged; fight.Close(); fight.K2_DestroyActor(); fight = null; return; }
        nextReport = World.RealTime(this) + 2;
        Say("Native factory request sent. Test normal melee, ranged, artifacts and enemy damage. No damage is simulated by this mod");
    }
    void FightChanged() { if (fight != null) { Say(fight.Problem); fight.Report(); } }
    void Use()
    {
        var hero = NativeControls.LocalHero(this);
        if (map == null || hero == null || hero != originalHero) return;
        if (progress >= 2) { Say("Room complete. Check ordinary drops/inventory, then F7 to unload"); return; }
        var point = map.ToWorld(new FVector { X = progress == 0 ? 150 : 1250 });
        if (CombatWire.Distance(NativeControls.Feet(hero), point) > 180) { Say(progress == 0 ? "Move nearer the blue entry marker" : "Move nearer the gold exit marker"); return; }
        if (progress == 1 && (fight == null || !fight.Cleared)) { Say("Exit locked: the native encounter needs confirmed death, not just a missing actor"); return; }
        progress++;
        Say(progress == 1 ? "Entry reached. F5 requests the native encounter; the gold exit waits for it" : "Moon Foundry complete using the normal hero. Native loot and inventory remain game-owned");
    }
    void CheckGround()
    {
        if (map == null || map.Data == null) return;
        bool ready = NativeGround.CheckMap(this, map.Data, map.Origin, out var problem);
        Say(ready ? "All three authored landmarks have complete native paths. This does not generate navigation for new terrain" : problem);
    }
    public override void ReceiveTick(float delta)
    {
        if (fight == null || World.RealTime(this) < nextReport) return;
        nextReport = World.RealTime(this) + 5;
        fight.Report();
    }
    void Report()
    {
        NativeWorld.Report(this);
        var hero = World.Player(this) as APlayerCharacter;
        if (hero != null)
        {
            var at = hero.K2_GetActorLocation();
            Log.Write($"[foundry] sameHero={(originalHero == null || originalHero == hero)} possessed={(World.PlayerController(this)?.K2_GetPawn() == hero)} role={(int)hero.GetLocalRole()} pos={at.X},{at.Y},{at.Z} objectives={progress}/2 room={(map != null)}");
        }
        fight?.Report();
    }
    void Clear()
    {
        if (fight != null) { fight.Changed -= FightChanged; fight.Close(); fight.K2_DestroyActor(); fight = null; }
        map?.Unload(); map = null; progress = 0;
        Say("Only this room and its requested enemies were removed. Cleanup gives no death credit or extra rewards");
    }
    void Say(string message) { Log.Write("[foundry] " + message); GameUI.Toast(this, message, 5); }
    void Logs() => Log.Show(this);
    protected override void ReceiveEndPlay(EEndPlayReason reason)
    {
        if (fight != null) { fight.Changed -= FightChanged; fight.Close(); }
        map?.Unload();
    }
}
