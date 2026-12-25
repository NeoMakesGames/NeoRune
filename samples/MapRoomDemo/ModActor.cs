using NeoRune;
using UE.CoreUObject;
using UE.Engine;

namespace MapRoomDemo;

public class ModActor : AActor
{
    // Configure this only after a compatible cooked room exists. No automatic streaming on startup.
    string roomPackage = "";
    MapRoom? room;
    KeyListener? loadKey, unloadKey;
    bool announced;
    protected override void ReceiveBeginPlay()
    {
        loadKey = Input.OnKey(this, "F6"); if (loadKey != null) loadKey.Pressed += LoadRoom;
        unloadKey = Input.OnKey(this, "F7"); if (unloadKey != null) unloadKey.Pressed += UnloadRoom;
        Timer.Start(this, nameof(Status), 0.25f, true);
        Log.Write("MapRoomDemo: experimental cooked-room streaming. Set roomPackage before use; F6 load, F7 unload. Not co-op map synchronization.");
    }
    void LoadRoom()
    {
        if (room != null && !room.UnloadRequested) return;
        var pawn = World.Player(this);
        if (pawn == null || roomPackage.Length == 0) { Log.Write("MapRoomDemo: a player and configured cooked room are required"); return; }
        announced = false;
        room = MapRooms.Load(this, roomPackage, pawn.K2_GetActorLocation(), new FRotator());
    }
    void Status()
    {
        if (room == null || announced || !room.IsReady) return;
        announced = true;
        Log.Write("MapRoomDemo: room is loaded and visible");
    }
    void UnloadRoom() { room?.Unload(); }
    protected override void ReceiveEndPlay(EEndPlayReason reason) { room?.Unload(); }
}
