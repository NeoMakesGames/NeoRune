# SDK reference

Everything in the `NeoRune` namespace, plus the build settings. The game API itself (`UE.*`) is generated from the game; see [Writing mods](writing-mods.md#the-game-api).

## Helpers

The helpers are C# source files shipped with the SDK and compiled into your mod, so they follow the same rules as your code. They are small; read them in the package's `src` folder.

### `Log`

| Member | |
|---|---|
| `Log.Write(string line)` | Appends a line to `SaveGames\NeoRune_<Mod>.sav`. |
| `Log.WriteAll(List<string> lines)` | Appends several lines with one save. |
| `Log.ReadLines()` | The lines logged so far. |
| `Log.Clear()` | Deletes the log file. |
| `Log.Show(UObject context)` | Shows the log on screen (the last 30 lines, refreshed every second) with **Copy** (whole log to the clipboard) and **Close** buttons. Returns the `LogViewer`; `viewer.Close()` removes it. |
| `LogBuffer.Create(UObject owner)` | A buffer to keep in a field: `log.Write(line)` collects lines in memory and saves them at most every 2 seconds; `log.Flush()` saves now. |

Read the log with `neorune log <Mod>` (add `--follow` to watch it while you play). Each `Log.Write` saves the file, so for code that runs every frame use a `LogBuffer`, and call `Flush()` in `ReceiveEndPlay` so the last lines aren't lost.

### `Timer`

| Member | |
|---|---|
| `Timer.Start(UObject owner, string functionName, float seconds, bool loop)` | Calls `owner.functionName()` after `seconds`, repeatedly if `loop`. Pass `nameof(Method)`. Returns an `FTimerHandle`. |
| `Timer.Stop(UObject owner, string functionName)` | Cancels it. |
| `PausableTimer.Start(UObject context, float seconds, bool loop)` | A timer that keeps running while the game is paused (`Timer` stops then), counting real time. Subscribe with `timer.Fired += Method` (a method without parameters); `timer.Stop()` ends it. |
| `TimerEvent` | The event type of `PausableTimer.Fired`: a method without parameters. Also usable for events in your own classes. |

### `World`

| Member | |
|---|---|
| `World.Player(UObject context)` | The first local player's pawn (`null` in menus without a character). In local co-op this is player 1 only. |
| `World.Players(UObject context)` | The pawns of all players on this screen, for mods that should work for everyone in [local co-op](writing-mods.md#local-co-op). Empty in menus without a character. |
| `World.PlayerController(UObject context)` | The first local player's controller (player 1 in local co-op). |
| `World.LevelName(UObject context)` | Current level name, e.g. `Menu_Spicewood`. |
| `World.RealTime(UObject context)` | Seconds since the level started, ignoring pause. |
| `World.FindAll(UObject context, TSubclassOf<AActor> cls)` | All actors of a class in the level. |
| `World.Spawn(UObject context, TSubclassOf<AActor> cls, FVector location)` | Spawns an actor. |

### `ScreenWidget`

Base class for your own widgets (derive an empty class from it and build its content in code, see [UI](writing-mods.md#your-own-widget-on-screen)).

| Member | |
|---|---|
| `widget.ShowAt(FVector2D position)` | Shows it with its top left corner at a position (1080p pixels, scaled with the UI). |
| `widget.ShowAt(FVector2D offset, FVector2D anchor, int zOrder)` | Shows it at an offset from an anchor point: (0, 0) top left, (0.5, 0) top centre, (1, 1) bottom right. `ScreenWidget.UnderGameUI` (looked at: covered by fades and dialogs) or `ScreenWidget.AboveGameUI` (has buttons: on the viewport above the game's UI, not covered by fades; on the main menu only the right side gets clicks). |

| `widget.Hide()` | Takes it off the screen. A shown widget puts itself back if the game rebuilds its UI, so use this rather than `RemoveFromParent()`. |

`ShowAt(position)` and `UnderGameUI` put the widget on the player's screen with the game's UI, waiting for the player if needed. The log viewer and the main-menu watermark use it.

### `GameUI`, `GameSlots`, `GameLayers`

The game's own UI. See [The game's slots](writing-mods.md#the-games-slots), [Your own menus](writing-mods.md#your-own-menus) and [Inside the game's screens](writing-mods.md#inside-the-games-screens).

| Member | |
|---|---|
| `GameUI.AddToSlot(UObject context, string slot, TSubclassOf<ModWidget> widget, int priority)` | Puts a widget into a slot (`GameSlots.QuestTracker`, `MiniMap`, `Hotbar`, `Party`, `LootTicker`, `EventLog`, `BossHealthBars`, `SoulImbalance`, `SoulStormTracker`, `TopTemporary`, `TopTemporaryNotifications`, `SideTemporaryNotifications`, `BottomTemporaryNotifications`, `SideIngameToast`, `FullscreenWithinSafeZone`, `FullscreenOutsideSafeZone`, `Toasts`, `Notification`, `Throbber`, `SystemMenu`) until the level ends, once the slot exists. Returns a `GameSlot`. |
| `slot.Remove()` | Takes the widget out of the slot (`slot` is what `AddToSlot` returned). |
| `slot.Widget` | The widget the slot made, or null while its screen doesn't exist. |
| `GameUI.LogSlots(UObject context)` | Logs the slots that exist right now. |
| `GameUI.Open(UObject context, string layer, TSubclassOf<UCommonActivatableWidget> screen)` | Opens a screen (a `ModMenu`) on a layer: `GameLayers.InGameMenu` in a level, `GameLayers.Menu` on the main menu, `Modal` for dialogs, and `InGame`, `InGameOnboarding`, `Activity`, `ContextMenu`, `TopTemporary`, `System`, `Onboarding`, `Cutscene`. |
| `GameUI.Close(UCommonActivatableWidget screen)` | Closes it. |
| `GameUI.AddToPanel(UObject context, TSubclassOf<UUserWidget> screen, string panel, TSubclassOf<UUserWidget> widget, int index)` | Adds a widget to a named panel of a game screen each time the screen appears (0 first, -1 last). |
| `GameUI.FindOnScreen(UObject context, TSubclassOf<UUserWidget> cls)` | The first visible widget of a class. |
| `GameUI.Find(UUserWidget root, string name)` / `FindOfClass(UUserWidget root, TSubclassOf<UWidget> cls)` | A widget inside another, by name or class. |
| `GameUI.Insert(UPanelWidget panel, UWidget child, int index)` / `InsertNextTo(UWidget sibling, UWidget child, bool after)` | Adds a widget to one of the game's panels, spaced like its children. |
| `GameUI.Dump(UUserWidget root, int depth)` | Logs a widget tree: names and classes. |
| `GameUI.Tag(string name)` | A gameplay tag by name. |

### Toasts

`GameUI.Toast(context, "Settings saved")` (or `GameUI.Toast(context, text, seconds)`, 3 s by default) shows a short message in the game's toast area (its activity toasts, on the main menu and in levels), in the game's text style when one of its buttons is around. Toasts shown together stack; each goes away on its own, and nothing runs once it's gone. `toast.Remove()` takes one away early.

### `GameKit`

Widgets that look exactly like the game's: new copies of the game's own widget classes, taken from one on screen (main
menu, pause menu, inventory...). No asset paths in your mod, so they keep working after game updates. Each returns null
when no such game widget is around: fall back to `Ui`.

| Member | |
|---|---|
| `GameKit.Button(context, label)` | A button like the game's menu buttons. `button.OnButtonBaseClicked += Method` (a method taking the button). |
| `GameKit.Text(context, text)` | A text block in the game's button text style (font, size, colour). |
| `GameKit.Copy(context, Unreal.ClassOf<UAS_...>())` | A new widget of the class of a game widget on screen that derives from that code class. |
| `GameKit.LogAvailable(context)` | Logs the game's button classes on screen right now. |

Put GameKit widgets inside the game's screens (`GameUI.AddToPanel`, `GameUI.Insert`) or in a `ModMenu`: then they fade,
hide and close with that screen like the game's own. Added straight to the viewport they stay on screen through the
game's fades and level changes.

### `ModMenu`, `ModWidget`, `Ui`, `Images`

| Member | |
|---|---|
| `ModMenu` | Base class for a mod's screen opened with `GameUI.Open`: override `UWidget? Build(UWidgetTree tree)`. Takes menu input; Esc, the gamepad's B or `Close()` closes it. |
| `ModWidget` | Base class for a widget that builds its own content when it's created (slots, panels): override `Build`. |
| `Ui.Text(outer, text, size[, color])`, `Ui.Column(outer)`, `Ui.Row(outer)`, `Ui.Panel(outer, content, background, padding)`, `Ui.Button(outer, label, size)` | Common widgets, text in the game's font. |
| `Ui.Image(outer, texture, width, height)` | A picture at a size (0, 0 = its own), kept at that size in columns and rows. |
| `Ui.Create(context, cls)`, `Ui.GameWidget(context, classPath)` | Creates one of your widgets or one of the game's. |
| `Ui.StyleLike(text, gameText)`, `Ui.Color(r, g, b, a)`, `Ui.SlateColor(color)`, `Ui.Margin(all)`, `Ui.Tree(widget)` | Helpers. |
| `Images.Load(UObject context, string file)` | A picture from the mod's `Images` folder as a `UTexture2D`, or null. |

### `Http`

| Member | |
|---|---|
| `Http.Create(UObject owner)` | A request sender (keep it in a field), or `null` if the game build can't send web requests. Using `Http` never stops the mod from loading. |
| `http.Get(string url)` | Sends a GET request; returns its number, or -1. |
| `http.Post(string url, string body, string contentType)` | Sends a POST request. |
| `http.Send(string url, string verb, string body, Dictionary<string, string> headers)` | Any verb with your own headers. |
| `http.Responded += Method` | `void Method(HttpResponse response)`, called when a response arrives: `response.Request` (the number), `response.Status` (200 = OK), `response.Body`. |

It uses the Movie Render Pipeline plugin's HTTP sender, which ships with the game: see [Web requests](writing-mods.md#web-requests).

### `Settings`

Mods can't read config files; settings come from launch options or a save game. See [Settings](writing-mods.md#settings-no-config-files).

| Member | |
|---|---|
| `Settings.Get(string key, string fallback)` | The launch option `-<Mod>.<key>=value` if given, else the saved value, else `fallback`. |
| `Settings.GetInt(string key, int fallback)` / `Settings.GetBool(string key, bool fallback)` | The same, converted (`true`, `1`, `yes`, `on` are true). |
| `Settings.Set(string key, string value)` | Saves a value in `SaveGames\NeoRune_<Mod>_Settings.sav`. |
| `Settings.Remove(string key)` | Removes a saved value. |

### `Input`

| Member | |
|---|---|
| `Input.OnKey(context, "F7")`, `Input.OnKey(context, FKey key)` | A key listener: `listener.Pressed += Method` / `Released += Method` (methods without parameters). The game's input system calls them when the key goes down or up: nothing checks the key every frame. |
| `listener.Stop()` | Stops it (e.g. before listening to another key when a Keybind setting changes). |

Key names are Unreal's (`"F7"`, `"M"`, `"LeftShift"`, `"Gamepad_FaceButton_Top"`). Keys reach mods while the player is in
the game, not while a menu has the keyboard or the game is paused. A listener ends with the level, so start it in
`ReceiveBeginPlay`. With a Keybind setting, stop the old listener in `OnKeybindChanged` and start one for the new key.

### `Translations`

Your mod's text in the player's language. Add a `Translations` folder next to the `.csproj` with one file per language,
named by its code (`en.txt`, `de.txt`, `fr.txt`, `pt-BR.txt`...), each with `key = value` lines (`#` starts a comment,
`\n` in a value is a line break):

```
# de.txt
saved = Gespeichert!
kills = {0} besiegt
```

| Member | |
|---|---|
| `Translations.Get("saved")` | The text in the game's current language: the exact one (`pt-BR`), else its main language (`pt`), else English (`en.txt`), else the key itself. A key missing from a language falls back to English. |
| `Translations.Get("kills", count.ToString())`, `Get(key, a, b)` | The same with `{0}` (and `{1}`) replaced. |
| `Translations.Culture` | The game's language right now, like `de-DE`. |

The files are built into the mod (nothing is read at run time), and a change of the game's language applies at once.

### `Sounds`

The game's own UI sounds. The game names them with tags (`SW.UI.Audio...`), the same ones its screens use.

| Member | |
|---|---|
| `Sounds.Click(context)`, `Sounds.Hover(context)`, `Sounds.Confirm(context)` | Select, hover and confirm sounds (the hero selection's: the game has no single "button click", each of its menus has its own). |
| `Sounds.Forbidden(context)` | The game's "can't do that" sound. |
| `Sounds.Play(context, "SW.UI.Audio.Lobby.Toast.Appear")` | Any of the game's UI sounds by its tag. |
| `Sounds.LogTags(context)` | Logs the game's UI sound tags, by list (common, menu, notification, HUD...). |
| `Sounds.PlayAsset(context, sound)` | Plays a sound asset (a `USoundBase` or a Wwise `UAkAudioEvent`). |
| `WithSounds(button)` (in `ModWidget` and `ModMenu`) | Makes a `Ui` button play the click and hover sounds: `var close = WithSounds(Ui.Button(tree, "Close", 20));` |

`ModMenu`s open and close with the pause menu's sounds, and toasts play the game's toast sound.

### `ModSounds`, `ModSound`

The game's sounds by name and the mod's own sound files, through Wwise (see [Writing mods: Sounds](writing-mods.md#sounds)).

| Member | |
|---|---|
| `ModSounds.PlayGame(context, name)`, `PlayGameAt(context, name, location)`, `PlayGameOn(context, name, actor)` | Plays one of the game's Wwise events by name, on the player, at a place, or on an actor. |
| `ModSounds.PlayFile(context, file)`, `PlayFileAt(...)`, `PlayFileOn(...)` | Plays one of the mod's own sounds (`Sounds` folder: `.wav`, `.mp3`, `.ogg`, `.flac`, `.m4a`, `.aac`, `.wma`). |
| `ModSounds.Play(context, event)`, `PlayAt(...)`, `PlayOn(...)` | Plays any `UAkAudioEvent`. |
| `ModSounds.GameEvent(context, name)`, `ModSounds.FileEvent(context, file)` | The event itself (null if there's none). |
| `ModSounds.LogGameSounds(context, part)` | Logs the game's sound names containing `part` (all for `""`). |
| `ModSound.Stop()`, `FadeOut(seconds)`, `IsPlaying`, `Finished`, `PlayingId` | The playing sound. It removes itself when it ends. |

### `Materials`

Instances of the game's master materials for your own meshes and models (see [Writing mods: Materials](writing-mods.md#materials)).

| Member | |
|---|---|
| `Materials.Colour(context, colour)` | A lit material of one colour (the game's `M_SolidColour`). |
| `Materials.Glowing(context, colour)` | An unlit, glowing colour (`M_SolidColour_Unlit`). |
| `Materials.Textured(context, texture)`, `Textured(context, texture, material)` | A texture, lit like the game's mobs (`M_Character`), or with another master such as `Materials.Props`. |
| `Materials.GlowingTexture(context, texture)`, `Cutout(...)`, `SeeThrough(...)` | A texture drawn unlit: glowing, with holes where it's clear, or see-through (the engine's `Widget3DPassThrough` materials, texture parameter `SlateUI`). |
| `Materials.WithTexture(context, texture, material, parameter)` | An instance of any material with one texture parameter set. |
| `Materials.Create(context, path)`, `Materials.Load(path)` | A new instance of any of the game's materials; the material itself. |
| `Materials.Apply(mesh, material)` | Puts a material on every slot of a mesh. |
| `Materials.Character`, `Props`, `SolidColour`, `SolidColourUnlit`, `UnlitTexture`, `CutoutTexture`, `SeeThroughTexture` | The paths of the masters. |

### `Models`, `ModModel`

Models from the `Models` folder: Blockbench, glTF/GLB and OBJ (see [Writing mods: 3D models](writing-mods.md#3d-models)).

| Member | |
|---|---|
| `Models.Spawn(context, model, location)` | Spawns a model as an actor (`"tophat"` for `Models/tophat.bbmodel`). Null if there's none. |
| `Models.Place(context, model, location, rotation, scale, solid)`, `Place(context, model, transform, solid)` | A still copy without an actor of its own: cheap, for filling levels. Returns its number, or -1. |
| `Models.ClearPlaced(context)` | Removes every placed copy in the level. |
| `Models.Kit(context, model)` | The model as built for the game (shared meshes, materials; `UsesStaticMeshes`), made once a session. |
| `Models.Data(model)` | The converted data (bones, meshes, animation frames, boxes, locators). |
| `ModModel.AttachTo(component, socket)`, `AttachTo(component, socket, offset)` | Follows a component at a socket or bone, kept upright, moved by `offset` (cm, Z up). |
| `ModModel.Play(name, loop)`, `Play(name, loop, blendSeconds)`, `Stop()`, `Stop(blendSeconds)`, `IsPlaying` | Plays an animation, blending from the current pose (0.15 s unless given); `Stop` blends back to the rest pose. |
| `ModModel.Marker`, `ModModel.Finished` | Events (`ModMessage`): a timeline keyframe's text, or the name of an animation that ended; then the model's name. |
| `ModModel.Collide(solid)`, `Boxes` | Makes the model solid (its collision boxes) or not. |
| `ModModel.Wobble(amount)` | Sways and bounces as it moves: 0 off, 1 normal, 2 a lot. |
| `ModModel.Bone(name)`, `Locator(name)`, `Bones`, `Meshes` | A group's (node's) component; a locator's point to attach to; all bone components; the mesh of each part. |
| `ModModel.SetMaterial(material)` | One material on every part. |

### `Layouts`

Models placed in levels by the JSON files of the `Layouts` folder (see [Writing mods: Layouts](writing-mods.md#layouts-models-placed-in-levels)).

| Member | |
|---|---|
| `Layouts.Place(context)` | Places the layouts' models that belong in this level. Returns how many. |
| `Layouts.Here(context, model)` | Shows the model where the player stands and logs its layout line. |

### `Net`, `NetSession`, `NetMessage` (playing together)

`Net.Start(context)` is a thin client for [NeoCat](tailcat-multiplayer.md). Declare `NeoRuneRequires` as `NeoCat>=0.3.0`. NeoCat bundles native Tailcat and requires Blueprint Loader plus Native Loader. Client mods contain no transport implementation. `NeoCatAvailable`, `TailcatReady` and `TailcatHost` report status. The relay exchanges connection details only until DERP connects. Automatic address sharing is required, so `Net.Start(context, false)` is rejected. Disconnected messages stay queued; there is no old relay fallback.

| Member | |
|---|---|
| `Net.Start(context)` | The mod's session (one per game session; null before the game is ready). |
| `Share(key, value)`, `Shared(player, key)`, `SharedChanged` | Each player's shared values; the event when another player's changes. |
| `Send(channel, value)`, `Received` | One-off messages to everyone with the mod. |
| `SetState(key, value)`, `State(key)`, `StateChanged`, `Leader`, `IsLeader` | Party values, kept by the leader. |
| `Me`, `Players`, `Peers`, `PeersChanged` | This player's name; the other players; those with the mod; joined/left. |
| `SelfTest(context)` | Sends to this player's own topic and reads it back, logging `Net: self-test: ...`. |
| `Relay` | Compatibility field, ignored by NeoCat. |
| `NetMessage.From`, `Key`, `Value` | What an event carries. |

### `ModSave`

Your own data, kept across sessions and restarts: any struct (yours, with lists and dictionaries in it, or a game struct).

| Member | |
|---|---|
| `ModSave.Load(name, out T data)` | Reads what was saved under `name`; `false` (and the default value) when nothing was. |
| `ModSave.Save(name, data)` | Saves it; `false` if the game couldn't write it. |
| `ModSave.Exists(name)`, `ModSave.Delete(name)` | |

```csharp
public struct Progress { public int Kills; public List<string> Found; }

if (!ModSave.Load("progress", out Progress progress)) progress = new Progress { Found = new() };
progress.Kills++;
ModSave.Save("progress", progress);
```

Saved as `SaveGames\NeoRune_<Mod>_<name>.sav` (or the Xbox app's save storage). Fields are saved by name: a later
version of the mod can add or remove fields and the rest still loads. Saving writes a file, so save when something
changed, not every frame. Within one session, static fields are simpler (they last across levels); `Settings` and
`ModSettings` are for options.

### `ModEvents`, `Mods` (mods working together)

| Member | |
|---|---|
| `ModEvents.Send(context, name, value)` | Sends a message to every listening NeoRune mod (and this one), right away. |
| `ModEvents.Listen(owner)` | A listener: `listener.Received += Method` with `void Method(string name, string value)`. Ends with its owner. |
| `Mods.IsInstalled("BetterArmor")` | Whether another mod is installed (its `ModActor` class exists). |

```csharp
// ItemStats
ModEvents.Send(this, "ItemStats.Refreshed", itemId);

// another mod, in ReceiveBeginPlay
listener = ModEvents.Listen(this);
if (listener != null) listener.Received += OnModMessage;

void OnModMessage(string name, string value) { if (name == "ItemStats.Refreshed") Refresh(value); }
```

Prefix message names with your mod's name. Values are text (numbers with `ToString` / `int.Parse`). Nothing runs
between messages: sending calls the listeners directly. To say that your mod needs another one, set `NeoRuneRequires`
(below); `neorune update` and `neorune doctor` then report it when that mod is missing or too old.

### `ModSetting`, `IModSettings`, `ModSettings`

The settings page in Blueprint Loader 2.0's Mods tab. See [The Mods tab](writing-mods.md#the-mods-tab-mod-info-and-a-settings-page) for the attributes and an example.

| Member | |
|---|---|
| `[ModSetting.X(...)]` on `ModActor` | One entry of the page each, in order: `Heading`, `Text`, `Spacer`, `Toggle`, `Slider`, `Select`, `UrlButton`, `EventButton`, `Keybind`, `TextInput`, `Colour`, `Widget`. |
| `IModSettings` | Implement on `ModActor` (or a settings widget) and write the methods you need: `OnSettingChanged(string id, string value)`, `OnKeybindChanged(string id, FKey key, FKey secondaryKey)`, `OnButtonPressed(string id)`, `OnSettingsReset()`, `OnWidgetAdded(string id)`. |
| `IModResettable` | On a settings widget that saves its own values: shows the page's Reset button. |
| `ModSettings.ToBool` / `ToNumber` / `ToInt` / `ToColour(string value)` | Turn a value sent to `OnSettingChanged` into a bool, double, int or `FLinearColor` (from `"#RRGGBB"`). |
| `ModSettings.Set` / `SetBool` / `SetNumber` / `SetInt(UObject mod, string id, value)` | Saves a value; under a setting's id it changes that setting (without calling `OnSettingChanged`). |
| `ModSettings.SetKeybind(UObject mod, string id, FKey key, FKey secondaryKey)` | Saves a keybind. |
| `ModSettings.Get` / `GetBool` / `GetNumber` / `GetInt(UObject mod, string id, fallback)` | A saved value, or `fallback`. |

These need Blueprint Loader 2.0 or newer.

### `WidgetWatcher`

| Member | |
|---|---|
| `WidgetWatcher.Start(UObject context, TSubclassOf<UUserWidget> cls, float seconds)` | Checks every `seconds` (also while paused) for widgets of a class and raises `Found` once for each new one. |
| `watcher.Found += Method` | `void Method(UUserWidget widget)`: hook the widget's buttons or add your children here. |
| `watcher.Stop()` | Stops watching. The watcher also ends with the level. |
| `WidgetEvent` | The event type of `Found`. Also usable for events in your own classes. |

### `GameEvents`, `GameChannels`

| Member | |
|---|---|
| `GameEvents.Listen(UObject context, string channel, UScriptStruct? payloadType, bool includeSubChannels)` | Listens to a game message channel; `listener.OnMessageReceived += Method` with `void Method(UAsyncAction_ListenForGameplayMessage? message, FGameplayTag channel)`. Ends with the level. |
| `GameEvents.StructOf<T>()` | The Unreal type of a payload struct, for `Listen`. |
| `GameEvents.Read(message, out T payload)` | The message's payload. False unless the listener was made with type `T`. |
| `GameEvents.Stop(listener)` | Stops a listener. |
| `GameEvents.LogAll(UObject context)` | Logs the channel of every message from now on, until the level ends. |
| `GameChannels.*` | The game's 388 channel names (`GameChannels.ItemEquipped` = `"SW.GMR.Item.Equipped"`). Their documentation names the payload type where it was checked in game. |

See [Game messages](writing-mods.md#game-messages-instead-of-checking-on-a-timer).

### `Coroutine`

| Member | |
|---|---|
| `Coroutine.Start(Routine(args))` | Runs a coroutine (a method of your class returning `IEnumerator`) up to its first `yield`; restarts it if it was running. |
| `yield return Coroutine.Wait(seconds)` | Continues after that much game time (paused with the game). `yield return null`: the next frame; `yield break`: ends it. |
| `Coroutine.Stop(Routine(...))`, `Coroutine.IsRunning(Routine(...))` | Stops it / tells whether it runs (the arguments are ignored). |

See [Coroutines](csharp-subset.md#coroutines).

### `Trail`

| Member | |
|---|---|
| `Trail.Begin(string step)`, `Trail.End(string step)` | Breadcrumbs around a risky step, kept on disk: `neorune crash` names a step that began and never ended before a crash. |
| `Trail.Mark(string what)` | A breadcrumb without an end. |

Every mod already leaves one when its `ModActor` starts in a level, and `GameUI.AddToSlot`, `Open` and `AddToPanel` mark their calls. Each call saves a small file: not for every frame. See [`neorune crash`](cli.md#neorune-crash).

### `Tuner` (live tuning)

| Member | |
|---|---|
| `Tuner.Start(UObject owner)` | A tuner for the mod (keep it in a field). |
| `tuner.Number(key, fallback)`, `Whole`, `Text`, `Switch` | The tuned value, or `fallback` (also when nobody is tuning, and always in Release builds). |
| `tuner.Changed += Method` | Runs after a value changed: apply the values there. |

While the game runs, `neorune tune <Mod>` lets you type `key=value` and the mod picks it up within a second. Only builds
with `NeoRuneLiveTuning` (Debug, the default of `dotnet build`) listen, and only while `neorune tune` runs (a file check
once a second); Release builds don't listen at all. Steam version: the flag file is in `%LOCALAPPDATA%\Dungeons2\Saved\NeoRune`.

```csharp
tuner = Tuner.Start(this);
if (tuner != null) { tuner.Changed += Apply; Apply(); }
...
void Apply() => banner?.SetRenderOpacity((float)tuner!.Number("opacity", 0.8));
```

### `Debug`

| Member | |
|---|---|
| `Debug.DumpActor(AActor actor)` | Logs the actor (class, location, what it's attached to) and one line per component: name and class, mesh, attach parent and socket, relative transform, visibility. Use it to see how the game builds something, for example which socket a piece of gear sits on. To inspect a class that isn't in the level, spawn one with `World.Spawn` and dump it. |

If a file also has `using System.Diagnostics;`, write `NeoRune.Debug` to avoid the name clash.

## Compiler built-ins (`Unreal`)

| Member | |
|---|---|
| `Unreal.ClassOf<T>()` | The Unreal class of `T` as `TSubclassOf<T>`. Works for game classes and your own classes. |
| `Unreal.ClassAt<T>(string path)` | A class by asset path, e.g. `"/Game/Foo/BP_Bar.BP_Bar_C"` (constant). It's a hard dependency: if the class doesn't exist, the mod fails to load. |
| `Unreal.LoadClass<T>(string path)` | Loads a class by path when the code runs, or `null` if it doesn't exist or isn't a `T`. For optional dependencies, such as another mod's classes. The path can be a variable. |
| `Unreal.ObjectAt<T>(string path)` | A game asset by path, resolved when the mod loads (constant). |
| `Unreal.DataTableRow<T>(table, FName row, out T value)` | Reads a data table row into the table's row struct. Returns `false` if the row doesn't exist. |
| `Unreal.ModName` | Your mod's name (constant). |

## Unreal value types

| Type | |
|---|---|
| `FName` | Implicit from `string`; `ToString()`; `==`; `FName.None`. |
| `FText` | Implicit from `string`; `ToString()`. |
| `TSubclassOf<T>` | Class reference; `null` means none. |
| `TSoftObjectPtr<T>`, `TSoftClassPtr<T>` | Soft references (asset paths). Load with `UKismetSystemLibrary.LoadAsset_Blocking`. |
| `TWeakObjectPtr<T>` | Weak reference; implicit from `T`; `.Get()`. |

## Attributes

You rarely need these. They are how the bindings describe the game.

| Attribute | Use |
|---|---|
| `[UName("Name")]` | Give a field, method or enum member a different Unreal name than its C# name (e.g. a struct field's `X_2_ABCDEF...` name, to stand in for another struct). |
| `[Asset("/Game/Folder/Name")]` | Put a class, interface, struct or enum of the mod at that path instead of `/Game/Mods/<Mod>/<Name>`, so other mods and Blueprints load it by path. `Guid = "..."` gives a struct the GUID of the struct it stands in for. |
| `[UClass]`, `[UStruct]`, `[UEnum]`, `[UFunction]`, `[UProperty]`, `[UDelegate]` | Generated on bindings: Unreal path, flags and type descriptors. |
| `[ScriptOnly]` | Generated on functions implemented in AngelScript: NeoRune calls them through a delegate, so only ones that return nothing (NR1006 otherwise). |
| `[Rpc(RpcTarget.Server / Owner / All, Reliable = true)]` | A remote procedure call on a replicated actor or component: calling the method sends it over the network. Minecraft Dungeons II's own server doesn't run mods, so this doesn't reach other players there: use `Net`. |

## MSBuild properties

Set these in your `.csproj` inside a `<PropertyGroup>`:

| Property | Default | |
|---|---|---|
| `NeoRuneModName` | project name | Folder name under `Content/Mods` and `~mods`. Must be unique among installed mods. |
| `NeoRuneInstall` | `true` | Copy the built mod into the game's `~mods` folder after each build. |
| `NeoRuneGameDir` | auto | Game install folder (the one that contains `Dungeons`), if it's not found automatically. Searched: every Steam library (also when Steam itself isn't in `Program Files`), and the Xbox app library on every drive (`XboxGames`, `Xbox Games`, or the folder named in the drive's `.GamingRoot` file), which covers Game Pass and the Minecraft Launcher. `neorune doctor` shows what was found. |
| `NeoRuneCheckGameBuild` | `true` | Warn (`NR0003`) when the game updated since the SDK was made and the update changed something the mod uses. |
| `NeoRuneOutDir` | `bin\NeoRune\` | Where the generated assets (`Assets\`) and the packed mod (`Pak\`) go. |
| `NeoRuneModTitle` | the mod name | Name shown in the Mods tab (Blueprint Loader 2.0). |
| `NeoRuneModVersion` | `Version` | Version shown in the Mods tab. |
| `NeoRuneModAuthor` | | Author shown in the Mods tab. |
| `NeoRuneModAuthorUrl` | | Link on the author's name. |
| `NeoRuneModDescription` | | Description shown in the Mods tab; `\n` is a line break. |
| `NeoRuneLiveTuning` | `true` in Debug, `false` in Release | Whether `Tuner` listens for `neorune tune`. |
| `NeoRuneRequires` | | Other mods this one needs, with an optional minimum version: `BetterArmor>=2.0;ItemStats`. Written to the manifest; `neorune update` and `neorune doctor` report missing or older ones. |
| `NeoRuneProfile` | `false` | A profiling build for `neorune perf` (`dotnet build -p:NeoRuneProfile=true`): every function of the mod counts its calls and time. Never for releases. |

Example:

```xml
<Project Sdk="NeoRune.Sdk/1.0.0">
  <PropertyGroup>
    <NeoRuneModName>BetterTooltips</NeoRuneModName>
    <NeoRuneModTitle>Better Tooltips</NeoRuneModTitle>
    <Version>1.0</Version>
    <NeoRuneModAuthor>Your Name</NeoRuneModAuthor>
    <NeoRuneModDescription>Shows item stats in tooltips.</NeoRuneModDescription>
    <NeoRuneGameDir>D:\Games\Minecraft Dungeons II</NeoRuneGameDir>
  </PropertyGroup>
</Project>
```

The output in `bin\NeoRune\Pak` (`<Mod>_P.pak`, `.utoc`, `.ucas`) is what you publish: players extract it into `Paks\~mods\<Mod>`, next to Blueprint Loader.

## Diagnostics

| Code | Meaning |
|---|---|
| NR0001 | Compiler error: something can't be turned into Blueprint bytecode (message says what). |
| NR0002 | Warning: built, but not installed because the game is running. |
| NR0003 | Warning: the game updated since this SDK version was made, and the update changed something the mod uses (listed in the warning), or NeoRune doesn't know the new build's API yet (run `neorune update` once with the game at the main menu). The mod is still installed. Turn off with `NeoRuneCheckGameBuild=false`. |
| NR0100 | Warning: the mod uses an experimental API (see below). It works in the cases its documentation names, but hasn't passed in-game testing and may change in a minor release. Accept that with `<NoWarn>$(NoWarn);NR0100</NoWarn>`. |
| NR1001–NR1010 | Editor-time rules, see [C# subset](csharp-subset.md#not-supported-and-what-to-do-instead). |
| NR1011 | Warning: a local copied from a field, property or call (lists, dictionaries, sets and structs are values) is changed but never used afterwards, so the change is lost. Change the original (`save.Cos[0] = x;`) or store the copy back (`save.Cos = c;`). |
| NR3010 | A file in the `Sounds` folder can't be used: not a sound file, damaged, a `.wav` encoding that can't be converted (save as 16-bit PCM), or over 50 MB. |
| NR3011 | Two files in the `Sounds` folder would be the same sound (`click.wav` and `click.mp3`): rename one. |
| NR3020 | A file in the `Models` folder can't be read as a model (`.bbmodel`, `.gltf`/`.glb`, `.obj`). |
| NR3021 | Warning: part of a model can't be converted (a texture with no picture shows magenta; a Molang keyframe counts as 0). |
| NR3022 | A layout places a model the mod doesn't have. |
| NR3023 | A file in the `Layouts` folder can't be read (not JSON, or a prop without `"model"` or `"at": [x, y, z]`). |
| NR3024 | Two files in the `Models` folder would be the same model (`crate.bbmodel` and `crate.glb`): rename one. |


### Maps, enemies and co-op combat (experimental)

`NativeLevels`, `NativeCombat`, `NativeWorld`, `NativeEnemies`, `NativeEncounters`, `NativeControls`, `NativeNavigation`, `NativeGround`, `Maps`, `MapRooms`, `MapNavigation`, `Encounters` and `InventoryRewards` give warning NR0100 when a mod uses them and may change in 2.1. The rest of the SDK is stable.

[Maps, enemies and co-op combat](levels-and-coop.md) explains them, with the file formats, the error codes NR3040 to NR3050, and what has been confirmed in game. Members are in the [API reference](api-reference.md).
