using NeoRune;
using UE.Engine;
using UE.CoreUObject;
using UE.CrossplayOSS;
using UE.Dungeons;
using UE.SWPlayerState;
using UE.MainMenu;
using UE.UIStateContainer;
using UE.PlayerCharacterManager;
using UE.LoginHandler;
using UE.ClientCommonLoginFlow;

namespace NeoCat.Runtime
{
    /// <summary>Native game hosting, separate from mod-message sessions. Call only after normal Offline startup.</summary>
    [Asset("/Game/Mods/NeoCat/Hosting")]
    public class NeoCatHostingApi : UBlueprintFunctionLibrary
    {
        public static NeoCatHostingDriver? Ensure(UObject context)
        {
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<NeoCatHostingDriver>(), out var actors);
            foreach (var actor in actors) if (actor is NeoCatHostingDriver driver) return driver;
            return World.Spawn(context, Unreal.ClassOf<NeoCatHostingDriver>(), new FVector()) as NeoCatHostingDriver;
        }
        public static void Host(UObject context) => Ensure(context)?.Host();
        public static void JoinClipboard(UObject context) => Ensure(context)?.JoinClipboard();
        public static void CopyInvite(UObject context) => Ensure(context)?.CopyInvite();
        public static void CloseInvite(UObject context) => Ensure(context)?.CloseInvite();
    }
    public class NeoCatHostingState : UObject
    {
        public string Status;
        public string Problem;
        public string Invitation;
        public string Packets;
        public bool OwnsWorld;
        public bool Joining;
        public float JoinRemaining;
        public int ProbePhase;
        public bool TravelRequested;
        public bool JoinTravelObserved;
    }
    public class NeoCatHostingDriver : AActor
    {
        NeoCatHostingState? state;
        ModEventListener? listener;
        Http? http;
        int request;
        string action;
        string queuedAction;
        double requestAt;
        double nextPoll;
        protected override void ReceiveBeginPlay()
        {
            request = -2; action = ""; queuedAction = "";
            var instance = UGameplayStatics.GetGameInstance(this);
            if (instance == null) return;
            foreach (var kept in instance.ReferencedObjects) if (kept is NeoCatHostingState existing) state = existing;
            if (state == null)
            {
                state = UGameplayStatics.SpawnObject(Unreal.ClassOf<NeoCatHostingState>(), instance) as NeoCatHostingState;
                if (state == null) return;
                state.Status = "idle"; state.Problem = ""; state.Invitation = ""; state.Packets = "";
                var objects = instance.ReferencedObjects; objects.Add(state); instance.ReferencedObjects = objects;
            }
            listener = ModEvents.Listen(this); if (listener != null) listener.Received += Request;
            http = Http.Create(this); if (http != null) http.Responded += Response;
            Timer.Start(this, nameof(Pump), .5f, true);
            var command = UKismetSystemLibrary.GetCommandLine();
            if (command.Contains("-NeoCatHostProbe") && command.Contains("-userdir=")) Timer.Start(this, nameof(Probe), 2, true);
            Publish();
        }
        void Probe()
        {
            if (state == null) return;
            var command = UKismetSystemLibrary.GetCommandLine();
            if (!command.Contains("-NeoCatHostProbe") || !command.Contains("-userdir=")) return;
            if (UKismetSystemLibrary.GetConsoleVariableStringValue("NL|NativeLoader|ready|") != "1") { Log.Write("NeoCat probe: waiting for Native Loader bridge."); return; }
            bool initialized = command.Contains("-NeoCatInitializedProbe");
            if (state.ProbePhase == 0)
            {
                state.ProbePhase = 1;
                if (initialized)
                {
                    var subsystem = UUIStoreSubsystemLibrary.Get(); var store = subsystem != null ? subsystem.GetStore() : null;
                    if (store != null) { Log.Write("NeoCat probe: selecting Offline through normal menu action in isolated cloned profile."); store.Dispatch(UMainMenuActionLibrary.TrySelectGameMode(World.PlayerController(this), false)); }
                }
                else { Log.Write("NeoCat probe: isolated engine-only standalone bootstrap; no saved-character claim."); UGameplayStatics.OpenLevel(this, "Overworld", true, ""); }
                return;
            }
            if (initialized && state.ProbePhase == 1)
            {
                var login = USubsystemBlueprintLibrary.GetLocalPlayerSubSystemFromPlayerController(World.PlayerController(this), Unreal.ClassOf<UClientLoginHandlerSubsystem>()) as UClientLoginHandlerSubsystem;
                var handler = login != null ? login.GetLoginHandler() : null;
                Log.Write("NeoCat probe: offline=" + !UOnlineUtil.IsOnlineGameMode() + " login=" + UKismetSystemLibrary.GetObjectName(handler != null ? handler.CurrentLoginState : null));
                if (handler == null || handler.CurrentLoginState is not USuccessfulLoginState || UOnlineUtil.IsOnlineGameMode()) return;
                var characters = USubsystemBlueprintLibrary.GetLocalPlayerSubSystemFromPlayerController(World.PlayerController(this), Unreal.ClassOf<UPlayerCharacterManagerSubsystem>()) as UPlayerCharacterManagerSubsystem;
                var manager = characters != null ? characters.Get() : null;
                if (manager == null) return;
                if (manager.GetActiveCharacterIdString().Length == 0)
                {
                    var available = manager.GetAvailableCharacterIDs();
                    if (available.Count == 1) { Log.Write("NeoCat probe: selecting the sole existing character in the private profile copy."); manager.SelectActiveCharacter(available[0]); }
                    return;
                }
                state.ProbePhase = 2;
                if (World.LevelName(this) != "Overworld") { UGameplayStatics.OpenLevel(this, "Overworld", true, ""); return; }
            }
            if (World.LevelName(this) != "Overworld" || World.Player(this) is not APlayerCharacter) return;
            if (state.ProbePhase < 3)
            {
                state.ProbePhase = 3;
                var hero = World.Player(this) as APlayerCharacter;
                if (hero != null) hero.SetReadyToPlay();
                return;
            }
            if (state.ProbePhase < 4)
            {
                state.ProbePhase = 4;
                var before = World.Player(this);
                if (initialized) Host();
                else Log.Write("NeoCat probe: in-place result=" + Bridge("probe_host"));
                Log.Write("NeoCat probe: same hero=" + (before == World.Player(this)) + " standalone=" + UKismetSystemLibrary.IsStandalone(this) + " server=" + UKismetSystemLibrary.IsServer(this));
            }
        }
        bool LoadedHero()
        {
            var hero = World.Player(this) as APlayerCharacter;
            var controller = World.PlayerController(this);
            var player = hero != null ? hero.PlayerState as ABasePlayerState : null;
            var characters = controller != null ? USubsystemBlueprintLibrary.GetLocalPlayerSubSystemFromPlayerController(controller, Unreal.ClassOf<UPlayerCharacterManagerSubsystem>()) as UPlayerCharacterManagerSubsystem : null;
            var manager = characters != null ? characters.Get() : null;
            bool selected = (player != null && player.ActiveCharacterId.Length > 0) || (manager != null && manager.GetActiveCharacterIdString().Length > 0);
            return !UGameplayStatics.IsGamePaused(this) && hero != null && controller != null && controller.IsLocalController() && controller.K2_GetPawn() == hero && selected;
        }
        bool OfflineHero() => LoadedHero() && !UOnlineUtil.IsOnlineGameMode() && UKismetSystemLibrary.IsServer(this) && UGameplayStatics.GetGameMode(this) != null;
        string Bridge(string operation) => UKismetSystemLibrary.GetConsoleVariableStringValue("NL|NeoCat|world|" + operation + "|" + UKismetSystemLibrary.GetObjectName(this));
        public void Host()
        {
            if (!AcceptAction("host") || state == null) return;
            if (!OfflineHero()) { Fail("Load your normal character in Offline mode before hosting."); return; }
            if (!state.OwnsWorld)
            {
                if (!UKismetSystemLibrary.IsStandalone(this)) { Fail("This world already has a network connection."); return; }
                var before = World.Player(this);
                var result = Bridge("host");
                if (result != "ok|listening|world-and-hero-preserved" || World.Player(this) != before)
                { Fail("Native hosting did not start: " + (result.Length > 0 ? result : "Native Loader bridge not ready")); return; }
                state.OwnsWorld = true;
                Log.Write("NeoCat hosting: native listener started; existing world and possessed hero preserved.");
            }
            state.Status = "starting-invite"; state.Problem = ""; Publish();
            Send("host", "");
        }
        public void CopyInvite()
        {
            if (state == null || state.Invitation.Length == 0) { Fail("Host first and wait for the invite to be ready."); return; }
            var copied = UKismetSystemLibrary.GetConsoleVariableStringValue("NL|NeoCat|copy_invite|" + state.Invitation);
            if (copied != "ok") { Fail("Could not copy the invite to the clipboard."); return; }
            GameUI.Toast(this, "NeoCat invite copied. Share it privately with your friend.", 5);
        }
        public void JoinClipboard()
        {
            if (!AcceptAction("join") || state == null) return;
            if (state.OwnsWorld) { Fail("This PC is hosting. Your friend must join from their own Offline world; return to the menu before changing this PC's role."); return; }
            var hero = World.Player(this) as APlayerCharacter;
            var player = hero != null ? hero.PlayerState as ABasePlayerState : null;
            Log.Write("NeoCat hosting: join preflight offline=" + !UOnlineUtil.IsOnlineGameMode() + " paused=" + UGameplayStatics.IsGamePaused(this) + " standalone=" + UKismetSystemLibrary.IsStandalone(this) + " hero=" + (hero != null) + " selected=" + (player != null && player.ActiveCharacterId.Length > 0));
            if (!LoadedHero()) { Fail("Load your normal hero into camp and close menus before joining."); return; }
            var invitation = UKismetSystemLibrary.GetConsoleVariableStringValue("NL|NeoCat|paste_invite|");
            if (!invitation.StartsWith("neocat1:tc") || invitation.Length < 40 || invitation.Length > 2048) { Fail("Copy your friend's NeoCat invite first."); return; }
            state.Status = "connecting"; state.Problem = ""; state.Joining = true; state.JoinRemaining = 100;
            state.TravelRequested = false; state.JoinTravelObserved = false; Publish();
            Send("join", invitation);
        }
        public void CloseInvite()
        {
            if (!AcceptAction("close") || state == null) return;
            state.Invitation = ""; state.Joining = false;
            Send("close", "");
        }
        void Send(string operation, string body)
        {
            if (http == null) { Fail("NeoCat's local transport is unavailable."); return; }
            action = operation; requestAt = World.RealTime(this);
            var url = "http://127.0.0.1:28741/v1/game-" + operation + "/NeoCat";
            request = operation == "status" ? http.Get(url) : http.Post(url, body, "text/plain");
            if (request < 0) { request = -2; Fail("Could not contact NeoCat's local transport."); }
        }
        void Response(HttpResponse response)
        {
            if (state == null || response.Request != request) return;
            request = -2;
            if (response.Status != 200) { Fail("NeoCat game transport request failed (" + response.Status + "). Retry after checking the native runtime files."); return; }
            if (action == "host")
            {
                if (!response.Body.StartsWith("neocat1:tc")) { Fail("Invalid host invitation response."); return; }
                state.Invitation = response.Body; state.Status = "hosting"; state.Problem = "";
                Log.Write("NeoCat hosting: invite ready; native game datagrams use Tailcat. No gameplay relay fallback.");
            }
            else if (action == "join")
            {
                int port = UKismetStringLibrary.Conv_StringToInt(response.Body);
                var controller = World.PlayerController(this);
                if (port < 1024 || port > 65535 || controller == null || !LoadedHero()) { Fail("Native attachment could not start: invalid local port or normal hero no longer ready."); return; }
                UObject? outer = this;
                for (int depth = 0; depth < 12 && outer != null && outer is not UWorld; depth++) outer = UKismetSystemLibrary.GetOuterObject(outer);
                var world = outer as UWorld;
                if (world == null) { Fail("Join handoff failed: the hosting driver could not resolve its native world."); return; }
                var platformUser = controller.GetPlatformUserId();
                if (platformUser.InternalId < 0) { Fail("Join handoff failed: the controller has no valid platform user."); return; }
                var endpoint = "127.0.0.1:" + port;
                state.Status = "joining-native-world";
                state.JoinRemaining = 60;
                Log.Write("NeoCat hosting: UDP route ready; requesting a native client connection to the invited host. Connection not yet confirmed.");
                Log.Write("NeoCat hosting: handoff world=" + UKismetSystemLibrary.GetObjectName(world) + " controller=" + UKismetSystemLibrary.GetObjectName(controller) + " platformUser=" + platformUser.InternalId + " endpoint=" + endpoint + " online=" + UOnlineUtil.IsOnlineGameMode());
                // AttachToLocalServer registers a development party through /dev/.../parties/.../attach.
                // It is not a direct native-game connection. Use the ordinary engine connection flow,
                // only after normal character initialization and only to our established loopback route.
                state.TravelRequested = true;
                controller.ClientTravel(endpoint, ETravelType.TRAVEL_Absolute, false, new FGuid());
                Log.Write("NeoCat hosting: native client travel requested; waiting for actual level transition, client hero and multiplayer roster. This is not a connection acknowledgement.");
            }
            else if (action == "status") state.Packets = response.Body;
            else if (action == "close") { if (state.OwnsWorld) Bridge("close"); state.Status = "invite-closed"; state.Problem = "Return to the menu to stop the native world listener."; }
            Publish();
        }
        void Pump()
        {
            if (state == null) return;
            if (request == -2 && queuedAction.Length > 0)
            {
                var operation = queuedAction; queuedAction = "";
                if (operation == "host") Host(); else if (operation == "join") JoinClipboard(); else if (operation == "close") CloseInvite();
                return;
            }
            if (state.Joining) state.JoinRemaining -= .5f;
            var game = UGameplayStatics.GetGameState(this);
            if (state.Joining && state.TravelRequested && state.JoinTravelObserved && game != null && game.PlayerArray.Count >= 2 && World.Player(this) is APlayerCharacter hero && hero.GetLocalRole() == ENetRole.ROLE_AutonomousProxy && UGameplayStatics.GetGameMode(this) == null && !UKismetSystemLibrary.IsServer(this) && !UKismetSystemLibrary.IsStandalone(this))
            {
                if (state.Status != "joined") Log.Write("NeoCat hosting: native client world loaded; local hero is a client proxy.");
                state.Status = "joined"; state.Joining = false; Publish();
            }
            if (state.Joining && state.JoinRemaining <= 0) { request = -2; Fail("Native world attachment timed out. Return to Offline before retrying."); }
            if (request != -2 && World.RealTime(this) - requestAt > 50) { request = -2; Fail("Game transport startup timed out; the native world was not reloaded."); }
            if (request == -2 && World.RealTime(this) >= nextPoll && (state.Joining || state.OwnsWorld || state.Status == "joined"))
            { nextPoll = World.RealTime(this) + 3; Send("status", ""); }
        }
        void Request(string name, string value)
        {
            if (name != "neocat.game.request") return;
            Log.Write("NeoCat hosting: received action " + value);
            if (value == "host") Host();
            else if (value == "copy") CopyInvite();
            else if (value == "join") JoinClipboard();
            else if (value == "close") CloseInvite();
            else if (value == "status") { Publish(); Log.Write("NeoCat hosting: " + (state != null ? state.Status + " " + state.Problem + " packets=" + state.Packets : "unavailable")); }
        }
        bool AcceptAction(string operation)
        {
            if (state == null) { Log.Write("NeoCat hosting: state unavailable; wait for the normal world to finish loading."); return false; }
            if (request == -2) return true;
            if (action == "status")
            {
                queuedAction = operation;
                state.Problem = operation + " queued behind the status check"; Publish();
                Log.Write("NeoCat hosting: " + operation + " queued behind the status check.");
                GameUI.Toast(this, "NeoCat: " + operation + " queued", 3);
            }
            else Fail("Another NeoCat operation is in progress (" + action + "). Wait for its result before retrying.");
            return false;
        }
        void Fail(string message)
        {
            if (state == null) return;
            if (state.Joining && !state.OwnsWorld)
            {
                state.Joining = false; state.TravelRequested = false; state.JoinTravelObserved = false; state.Status = "connection-failed";
                if (http != null) http.Post("http://127.0.0.1:28741/v1/game-close/NeoCat", "", "text/plain");
            }
            state.Problem = message; Log.Write("NeoCat hosting: " + message); Publish();
        }
        void Publish()
        {
            if (state != null) ModEvents.Send(this, "neocat.game.status", state.Status + "\t" + state.Problem + "\t" + state.Packets);
        }
        protected override void ReceiveEndPlay(EEndPlayReason reason)
        {
            if (listener != null) listener.Received -= Request;
            if (state == null) return;
            if (state.Joining && state.TravelRequested && !state.OwnsWorld && reason == EEndPlayReason.LevelTransition)
            { state.JoinTravelObserved = true; Log.Write("NeoCat hosting: requested connection caused a level transition; preserving the UDP route."); return; }
            if (state.OwnsWorld) Bridge("close");
            if (http != null) http.Post("http://127.0.0.1:28741/v1/game-close/NeoCat", "", "text/plain");
            state.OwnsWorld = false; state.Joining = false; state.Invitation = ""; state.Status = "idle";
        }
    }
}
