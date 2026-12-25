using NeoRune;
using UE.CoreUObject;
using UE.Engine;

namespace CrystalArena;

public class ModActor : AActor
{
    ModEncounter? encounter;
    KeyListener? enterKey, leaveKey, inventoryKey, logKey;
    protected override void ReceiveBeginPlay()
    {
        encounter = Encounters.Open(this, true);
        if (encounter == null) { Log.Write("Crystal Arena requires the separate NeoCat library mod."); return; }
        enterKey = Input.OnKey(this, "F6"); if (enterKey != null) enterKey.Pressed += Enter;
        leaveKey = Input.OnKey(this, "F7"); if (leaveKey != null) leaveKey.Pressed += Leave;
        inventoryKey = Input.OnKey(this, "F8"); if (inventoryKey != null) inventoryKey.Pressed += Inventory;
        logKey = Input.OnKey(this, "F10"); if (logKey != null) logKey.Pressed += Logs;
        Log.Write("Crystal Arena source example: start from a safe area. F6 enter; WASD move, left mouse attack, Space dodge; F7/Escape exit. F8 logs native inventory item tags before entering.");
    }
    void Enter()
    {
        if (encounter == null) return;
        var pawn = World.Player(this);
        if (pawn == null) return;
        var origin = pawn.K2_GetActorLocation();
        if (pawn is ACharacter character && character.CapsuleComponent != null) origin.Z -= character.CapsuleComponent.GetScaledCapsuleHalfHeight();
        origin.X += 2200; origin.Y += 2200; origin.Z += 2000;
        if (!encounter.Start("arena", origin, 0)) Log.Write("Arena: " + encounter.Problem);
    }
    void Leave() => encounter?.Stop();
    void Inventory() => InventoryRewards.LogInventory(this);
    void Logs() => Log.Show(this);
    protected override void ReceiveEndPlay(EEndPlayReason reason) { encounter?.Stop(); }
}
