using NeoRune;
using UE.Engine;
using UE.Dungeons;
using UE.CoreUObject;

namespace NeoCatHostingTest;

[ModSetting.EventButton("host", "Host Offline world")]
[ModSetting.EventButton("copy", "Copy private invite")]
[ModSetting.EventButton("join", "Join copied invite")]
[ModSetting.EventButton("status", "Connection diagnostics")]
[ModSetting.EventButton("logs", "Show hosting log")]
[ModSetting.EventButton("close", "Close invitation")]
public class ModActor : AActor, IModSettings
{
    ModEventListener? listener;
    KeyListener? host, copy, join, status, spawn, logs, close;
    NativeEnemySpawn? enemy;
    string lastStatus;
    string lastToast;
    string pendingButton;
    bool awaitingReply;
    double replyDeadline;
    protected override void ReceiveBeginPlay()
    {
        lastStatus = ""; lastToast = ""; pendingButton = "";
        listener = ModEvents.Listen(this); if (listener != null) listener.Received += Response;
        host = Input.OnKey(this, "Home"); if (host != null) host.Pressed += Host;
        copy = Input.OnKey(this, "End"); if (copy != null) copy.Pressed += Copy;
        join = Input.OnKey(this, "Insert"); if (join != null) join.Pressed += Join;
        status = Input.OnKey(this, "Delete"); if (status != null) status.Pressed += Report;
        spawn = Input.OnKey(this, "NumPadNine"); if (spawn != null) spawn.Pressed += Spawn;
        logs = Input.OnKey(this, "PageUp"); if (logs != null) logs.Pressed += Logs;
        close = Input.OnKey(this, "PageDown"); if (close != null) close.Pressed += Close;
        Log.Write("[host] Load normal heroes into Offline camp on both PCs. Host: Home then End copy invite. Friend: copy invite then Insert. Delete diagnostics; PageUp log; PageDown close invite. All actions also have Mods-tab buttons; close menus to execute them. Test joining/movement before enemies.");
        Timer.Start(this, nameof(InitialReport), 2, false);
    }
    void InitialReport() { ModEvents.Send(this, "neocat.game.request", "status"); NativeWorld.Report(this); }
    void Host() => Dispatch("host");
    void Copy() => Dispatch("copy");
    void Join() => Dispatch("join");
    void Close() => Dispatch("close");
    void Dispatch(string operation)
    {
        Log.Write("[host] action requested: " + operation);
        GameUI.Toast(this, "NeoCat: " + operation + " requested", 3);
        awaitingReply = operation != "copy"; replyDeadline = World.RealTime(this) + 6;
        ModEvents.Send(this, "neocat.game.request", operation);
    }
    public void OnButtonPressed(string id)
    {
        if (id != "host" && id != "copy" && id != "join" && id != "status" && id != "logs" && id != "close") return;
        pendingButton = id;
        GameUI.Toast(this, "Close the menus to run NeoCat: " + id, 5);
    }
    public override void ReceiveTick(float delta)
    {
        if (pendingButton.Length > 0 && NativeControls.LocalHero(this) != null)
            { var operation = pendingButton; pendingButton = ""; if (operation == "logs") Logs(); else if (operation == "status") Report(); else Dispatch(operation); }
        if (awaitingReply && World.RealTime(this) > replyDeadline)
        {
            awaitingReply = false;
            Log.Write("[host] No response from NeoCat hosting API; verify the matching NeoCat library is installed and loaded.");
            GameUI.Toast(this, "NeoCat did not answer. Check the matching library is installed; PageUp opens this log.", 6);
        }
    }
    void Report()
    {
        ModEvents.Send(this, "neocat.game.request", "status");
        NativeWorld.Report(this);
        var hero = World.Player(this) as APlayerCharacter;
        if (hero != null)
        {
            var at = hero.K2_GetActorLocation();
            Log.Write($"[host] native hero role={(int)hero.GetLocalRole()} pos={at.X},{at.Y},{at.Z} possessed={(World.PlayerController(this)?.K2_GetPawn() == hero)}");
        }
        var game = UGameplayStatics.GetGameState(this);
        Log.Write("[host] native roster count=" + (game != null ? game.PlayerArray.Count : 0));
        if (game != null) foreach (var player in game.PlayerArray) Log.Write("[host] roster player=" + player.GetPlayerName());
        if (enemy != null) Log.Write("[host] spawn response=" + enemy.Finished + " initialized=" + enemy.Initialized + " " + enemy.Problem);
    }
    void Spawn()
    {
        if (enemy != null) { GameUI.Toast(this, "One enemy per test run; check its native combat and drops before another run.", 4); return; }
        var hero = World.Player(this) as APlayerCharacter;
        if (hero == null || !NativeWorld.CanSpawn(this) || UKismetSystemLibrary.IsStandalone(this)) { GameUI.Toast(this, "Only the native host can spawn the test enemy after hosting starts.", 4); return; }
        var location = hero.K2_GetActorLocation(); location.X += 500;
        enemy = NativeWorld.SpawnEnemy(this, "SW.Mob.Bonker", location);
        if (enemy != null) enemy.Changed += EnemyChanged;
        Log.Write("[host] native Bonker factory request accepted=" + (enemy != null));
    }
    void EnemyChanged()
    {
        if (enemy != null) { Log.Write("[host] native spawn initialized=" + enemy.Initialized + " " + enemy.Problem); GameUI.Toast(this, enemy.Problem, 5); }
    }
    void Response(string name, string value)
    {
        if (name != "neocat.game.status") return;
        awaitingReply = false;
        if (value == lastStatus) return;
        lastStatus = value;
        var parts = value.Split('\t');
        if (parts.Length < 2) return;
        Log.Write("[host] " + parts[0] + ": " + parts[1] + (parts.Length > 2 ? " packets=" + parts[2] : ""));
        var toast = "NeoCat: " + parts[0] + (parts[1].Length > 0 ? " — " + parts[1] : "");
        if (toast != lastToast) { lastToast = toast; GameUI.Toast(this, toast, 5); }
    }
    void Logs() => Log.Show(this);
    protected override void ReceiveEndPlay(EEndPlayReason reason) { if (listener != null) listener.Received -= Response; if (enemy != null) enemy.Changed -= EnemyChanged; }
}
