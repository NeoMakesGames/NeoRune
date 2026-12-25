# Changelog

## 2.0.0

NeoRune 2.0 is built for game version 1.2.2.0 (Steam build 26808837). It keeps mods working across game updates with less noise, adds your own sounds, 3D models and materials, assets other mods can use, and co-op messages between players, and polishes the tools. Authored levels and co-op combat are included as **experimental** APIs.

**Updating from 1.0.** Change the version in your `.csproj` to `NeoRune.Sdk/2.0.0` and rebuild. Every SDK member from 1.0 is still there. If your mod uses something the game itself removed in 1.2.2.0, the build names it. The one most mods hit is the game's font helper, which 1.0's docs and samples used:

```csharp
// 1.0: UMinimapHelpersLibrary went away in 1.2.2.0
var font = UMinimapHelpersLibrary.GetDefaultFont();
font.Size = 22;
text.SetFont(font);

// 2.0
text.SetFont(Ui.DefaultFont(text, 22));
```

**Experimental: authored levels and co-op**

These APIs give warning `NR0100` when a mod uses them. They work in the cases their documentation names, but haven't passed in-game co-op testing yet and may change in 2.1. Add `<NoWarn>$(NoWarn);NR0100</NoWarn>` to accept that. See [Maps, enemies and co-op combat](docs/levels-and-coop.md).

- Authored maps and enemies as JSON files in `Maps`, `Enemies` and `Levels` folders, checked at build time and cooked into the game's own streaming levels (`Maps`, `MapRooms`, `MapNavigation`).
- Levels played by the real hero with their own equipment, abilities and inventory: `NativeLevels` shares ordered goals with the party through NeoCat, without taking over the hero, the camera or the input.
- The game's own enemies: `NativeCombat` ties existing enemies to level progress by their real health and death, `NativeWorld` and `NativeEncounters` spawn native enemies where the game has authority (Offline or a listen server), and `NativeEnemies` shows a mod model on a game enemy while its AI, damage and loot stay the game's. Solo Offline combat is confirmed in game; co-op is not yet.
- `NativeControls`: movement and ability requests for the player's own hero, through the game's normal controls.
- `InventoryRewards`: request existing game items as rewards, with saved receipts so a reward is never requested twice. Delivery and persistence are not yet confirmed in game. Custom items are planned for 2.1.
- `Encounters`: NeoCat-hosted encounters with a separate avatar (the Crystal Arena sample). A prototype, not the intended level experience.
- Samples: Moon Gate (walk-in rooms and shared gates), Moon Forge (`NativeCombatDemo`) and Crystal Arena.

**Game updates**

- Warning `NR0003` now appears only when a game update changed something your mod uses, and names what changed. Updates that change nothing your mod uses no longer warn on every build. When NeoRune doesn't know the new build yet, the warning says how to teach it (`neorune update` once, with the game at the main menu).

**Local co-op**

- `World.Players(context)`: the pawns of all players on this screen, so a mod can work for everyone in local co-op. `World.Player` and `UGameplayStatics.GetPlayerPawn(this, 0)` are player 1 only; the docs and doc comments now say so.

**Main menu**

- The "N NeoRune mods loaded" mark sits at the bottom right of the main menu (it was at the top left), and uses the text block's own font, so it no longer depends on a game function that 1.2.2.0 removed.

**Command line**

- `neorune --version`, and `neorune <command> --help` (or `neorune help <command>`) for one command's options.
- An option a command doesn't have, such as `--folow`, gets a warning naming the closest real one instead of being ignored.
- A missing `@file.rsp` is an error instead of being passed on as an argument.
- Unexpected errors print one readable line; `NEORUNE_DEBUG=1` shows the details to include in a bug report.

**Fixes**

- Installing a mod replaces all of its files or none: a failure halfway (a virus scanner or sync tool holding the folder) no longer leaves a mix of old and new files that crashes the game.
- The compiler rejects two variables whose names differ only in case (`Changed` and `changed`) instead of writing a package that can crash the game at startup.
- `neorune log` reads logs that hold arrays written by newer saves, including the log left in a crash save.
- The NuGet page of NeoRune.Sdk showed a broken version number and an outdated feature list.
- New mods from the templates and all samples use NeoRune.Sdk 2.0.0. Building NeoRune no longer leaves changes in the repository's files.

**Playing together**

- `Net`: the same mod on other players' games shares values, sends messages and keeps party state. It needs NeoCat, a separate mod that each player installs. See [Playing together](docs/tailcat-multiplayer.md).
- Sample: `samples/TailcatDemo` (Star Party)

**Assets other mods can use**
- `[Asset("/Game/...")]` puts a class, Blueprint interface, struct (with fixed field names via `[UName]` and a `Guid`) or enum at a path of your choosing, so a mod can provide assets other mods and Blueprints load by path, e.g. a stand-in for another mod's
- Interfaces declared in the mod are Blueprint interfaces: classes implement them, `is`/`as` and calls through them work like Blueprint interface messages
- Enums with `[Asset]` are Blueprint enums
- Blueprint function libraries: public static methods of a `UBlueprintFunctionLibrary` class become static Blueprint functions other mods can call

**Compiler fixes**
- Casting to or testing for a Blueprint interface (`x is IModSettings`) no longer corrupts the object (the cast wrote 16 bytes into an 8-byte variable)
- A field, parameter or local called `none` (any case) no longer becomes the empty name
- `base.X()` inside an override calls the base's code instead of the override again

**3D models**
- Model files in a `Models` folder: Blockbench (`.bbmodel`: cubes with rotation, inflate, per-face and box UV, mesh elements, groups as bones, locators, textures, animations), glTF (`.gltf`/`.glb`: nodes as bones, base colour textures or colours, animations, skins attached rigidly) and OBJ (`.obj` with `.mtl`). Textures are scaled up so pixels stay sharp; animations are baked at 30 frames a second
- Each model is built in the game once a session (static meshes made at run time) and shared by every copy
- `Models.Spawn` gives an actor (`ModModel`): `AttachTo` a character's socket or bone (kept upright), `Play`/`Stop` animations with blending, `Marker` (timeline keyframes) and `Finished` events, sound keyframes play the mod's or the game's sounds, `Wobble`, `Bone`, `Locator`, `SetMaterial`
- `Models.Place`: still copies without actors, for filling levels with hundreds of models; `Models.ClearPlaced`
- Collision: `Collide(true)` / `Place(..., true)` make models solid, a box per cube or part, or only the boxes in a `collision` group; players stop at them and enemies walk around them
- Looks: clear pixels cut holes, half-clear ones are see-through, Blockbench's Emissive render mode (glTF unlit/emissive) glows; animated textures play by themselves; faces are drawn from the outside only
- Layouts: JSON files in a `Layouts` folder place models in levels (`Layouts.Place`); `Layouts.Here` logs the line for where you stand
- `NR3020` a model that can't be read, warning `NR3021` parts that can't be converted, `NR3022` a layout placing a missing model, `NR3023` a layout that can't be read, `NR3024` two model files with one name
- Sample: `samples/ModelDemo` (a top hat on your head, solid crates, cubes in the game's materials)

**Materials**
- `Materials.Colour`, `Glowing` and `Textured`: instances of the game's own master materials (`M_SolidColour`, `M_SolidColour_Unlit`, `M_Character`, `M_Props`) for your meshes and models; `GlowingTexture`, `Cutout`, `SeeThrough` (the engine's unlit widget materials); `Create`, `Load`, `Apply`, `WithTexture`

**Sounds**
- Your own sounds: `.wav`, `.mp3`, `.ogg`, `.flac`, `.m4a`/`.aac` and `.wma` files in a `Sounds` folder. The build decodes each and turns it into a Wwise sound built like the game's own (an event bank and the media inside a cooked event asset), since this game plays everything through Wwise
- The game's ~4,900 sounds by name: `ModSounds.PlayGame`, `PlayGameAt`, `PlayGameOn`, and `ModSounds.LogGameSounds` to find names
- `ModSounds.PlayFile`, `PlayFileAt`, `PlayFileOn`: on the player, at a place, or following an actor. Each returns a `ModSound` with `Stop`, `FadeOut`, `IsPlaying` and `Finished`
- Mod sounds play on the game's sound effects bus, so the Sound Effects and Master sliders apply to them like to the game's sounds
- `NR3010` for sound files that can't be used (unreadable, damaged, a `.wav` encoding that can't be converted, over 50 MB), `NR3011` for two files that would be the same sound
- Sample: `samples/SoundDemo`

**C#**
- `[Rpc(RpcTarget.Server / Owner / All)]` methods: calling one sends it over the network (replicated actors and components). This game's own server doesn't run mods, so between players use `Net`
- Strings compared by order (`<`, `>`, `OrderBy`) are a clear build error (the game has no string ordering function) instead of "not found in the game bindings"

**More fixes**
- `[Rpc]` classes no longer crash the game while loading (UFunction's RepOffset was missing)
- No more CS0108 warning about `KeyListener.OnReleased` in every mod build
- An empty string used as a name (e.g. `K2_AttachToComponent(parent, "", ...)`) compiles to `None` instead of crashing the build
- `neorune doctor` recognizes both Blueprint Loader packages and checks their companion files

## 1.0.0

"Stable and complete": mods rarely have to work around NeoRune any more, crashes and game updates explain themselves,
and the game's own UI, sounds and events are a line away.

**C#**
- Arrays (`T[]`, `new[] { }`, `new T[n]`) and `IEnumerable<T>` / `IReadOnlyList<T>`
- LINQ over lists, arrays and sets (`Where`, `Select`, `Any`, `All`, `Count`, `First`, `Last`, `Sum`, `Average`, `Min`, `Max`, `OrderBy`, `Distinct`, `Skip`, `Take`, `ToList`...), compiled to plain loops; their lambdas may use locals
- `switch` expressions and patterns (`< 0`, `and`/`or`, `var`, `_`, `when`), pattern `case` labels
- Methods, computed properties and constructors in your structs
- Static fields and properties: one value for the whole game session, kept across levels
- Coroutines: `IEnumerator` methods with `yield return Coroutine.Wait(seconds)`, started with `Coroutine.Start`
- Strings: `Split`, `Join`, `Format`, `PadLeft`/`PadRight`, `TrimStart`/`TrimEnd`, `LastIndexOf`, case-insensitive comparisons; `int`/`double` `Parse` and `TryParse`
- Fixes: `HashSet.Add` as a value (was always `true`), `PadLeft` width

**Game**
- `GameEvents` and `GameChannels`: listen to the game's own messages (388 channels) instead of checking on a timer
- `Input.OnKey`: keys call your method when pressed, nothing checked every frame
- `GameUI.Toast`: short messages in the game's toast area
- `GameKit`: buttons and text that look exactly like the game's (copied from its own widgets, no asset paths)
- `Sounds`: the game's own UI sounds by tag (`SW.UI.Audio...`), click and hover; `WithSounds` for `Ui` buttons
- `ModSave`: your own structs saved across restarts
- `Translations`: a `Translations` folder with one file per language; the game's language is picked, English is the fallback
- `ModEvents` and `Mods.IsInstalled`: mods talk to each other; `NeoRuneRequires` declares the mods yours needs

**Tools**
- `neorune crash`: explains the newest crash and names the mod and step that was running (`Trail` breadcrumbs)
- `neorune update`: after a game update, which installed mods use something it changed (mods carry a manifest of what they use)
- `neorune perf`: what each function of your mod costs, from a profiling build (`-p:NeoRuneProfile=true`)
- `neorune tune`: change a running mod's values while you play (`Tuner`, Debug builds)
- `neorune test`: run your mod's logic as .NET tests without the game (`[ModTests]`, `ModAssert`)
- `neorune pack`: a Release build zipped for Nexus, with a README
- `neorune doctor` also checks mod requirements

**Also**
- The "N NeoRune mods loaded" mark is built into the compiler (one on screen, counting every NeoRune mod)
- New templates: `neorune-hud`, `neorune-menu`, `neorune-settings`
- Built for game build 25754144

## 0.5.0

- The game's own UI: put widgets into its slots (quest tracker, minimap, party, toasts, the pause menu and 16 more) with `GameUI.AddToSlot`, open your own menus on its layers with `ModMenu` and `GameUI.Open` (Esc / B closes them), and add to a named panel of any screen each time it appears with `GameUI.AddToPanel`. `GameUI.Dump` and `GameUI.LogSlots` show what's there
- Call the game's AngelScript functions: the ones that return nothing (almost all of them) are called through a delegate, the way game events reach them
- Pictures: PNG / JPG files in an `Images` folder are packed into the mod; `Images.Load` and `Ui.Image` show them
- `Ui`: text, columns, rows, panels, buttons and pictures in code, with the game's font; `ModWidget` builds its content when it's created
- C#: lists, dictionaries and sets passed to your own methods are passed by reference (a method adding to a list it was given used to change a copy); `List.AddRange`; calls to overloaded methods of abstract classes reach the right overload; virtual methods of abstract classes run the subclass's override
- Fixes: `ScreenWidget` anchors work (the game ignores viewport anchors: the position is worked out from the anchor); built for game build 25754144
- New GameUIDemo sample

## 0.4.2

- Fix: `[ModSetting.Widget("id", typeof(MyWidget))]` no longer fails with NR1009: `typeof` is fine in attribute arguments (it's only an error in code)

## 0.4.1

- The main-menu mark counts the NeoRune mods installed: "3 NeoRune mods loaded". Still shown once; mods built with an older NeoRune aren't counted until they're rebuilt

## 0.4.0

- Blueprint Loader 2.0's Mods tab: every mod gets an entry with its name, version, author and description, set in the `.csproj` (`NeoRuneModTitle`, `Version`, `NeoRuneModAuthor`, `NeoRuneModAuthorUrl`, `NeoRuneModDescription`)
- Settings pages: `[ModSetting.Toggle]`, `Slider`, `Select`, `Keybind`, `TextInput`, `Colour`, buttons, headings and your own widgets on `ModActor`; values arrive in `IModSettings` (`OnSettingChanged`, `OnKeybindChanged`, `OnButtonPressed`, `OnSettingsReset`). Blueprint Loader saves them
- `ModSettings`: read the values (`ToBool`, `ToNumber`, `ToInt`, `ToColour`) and save your own (`Set`, `SetBool`, `SetKeybind`, `Get`...)
- New SettingsDemo sample: a banner set up from its settings page
- C#: classes can implement Blueprint interfaces bound to C# interfaces
- Fixes: text sizes in the log viewer and the samples apply on the main menu too, where the game's font isn't loaded yet

## 0.3.2

- C#: `(ulong)` casts from `long` (the same 8 bytes), e.g. to build an id like `FSWSessionUID.UID` from a number

## 0.3.1

- The log viewer sits at the bottom right with Copy and Close under the text, and `ScreenWidget.AboveGameUI` widgets are on the viewport: after logging in, the main menu takes the clicks on its left side, top and bottom centre, whatever layer a widget is on
- A shown `ScreenWidget` puts itself back on screen when the game rebuilds its UI and removes it. New `widget.Hide()` takes it off for good
- `Http` can't stop a mod from loading any more: the code that uses the Movie Render Pipeline plugin is in a separate class loaded by path, and `Http.Create` returns `null` without it
- **Changed:** `Http.Responded` handlers take an `HttpResponse` (`Request`, `Status`, `Body`) instead of `(int, int, string)`, because that event type belonged to the plugin
- New `Settings`: settings kept in a save game, overridable with launch options (`-<Mod>.<key>=value`). Mods can't read config files; the docs now say so in their own section

## 0.3.0

- Text box events (`OnTextCommitted`, `OnTextChanged`) and 124 other events that were missing from the game API
- C#: `<<` and `>>`, events in your own classes; a warning (NR1011) when a change to a copied list or struct is lost
- `Unreal.LoadClass`: load a class by path at run time, `null` when it's missing (optional dependencies on other mods)
- Logging: `neorune log --follow`, `LogBuffer` for code that runs every frame, `Log.Show` on-screen viewer with Copy
- New helpers: `Http` (web requests), `PausableTimer`, `ScreenWidget`, `WidgetWatcher`, `Debug.DumpActor`
- Mod widgets sit under the game's UI, so its fades and dialogs cover them
- A faint "NeoRune mods loaded" mark at the top left of the main menu, once however many NeoRune mods are installed
- Sharing code between mods (a shared source folder), documented
- The docs as a small website in the download (`docs-site\index.html`)
- Fixes: `neorune log` could print nothing when the game saved the log's field name in different letter case

## 0.2.0

- Works with the Xbox app / Game Pass / Minecraft Launcher version: the game is found on any drive, builds notice when it's running, and `neorune log` reads logs from its Xbox save storage
- New `neorune doctor` command: checks the game folder, Blueprint Loader, installed mods and SDK versions, and says what to fix
- Builds warn (NR0003) when the game has updated past the build the SDK was made for
- New HelloScreen sample: shows "NeoRune mod loaded" on the main menu, to check your setup at a glance
- C#: `foreach` over `Dictionary` and `HashSet`, your own structs and enums, properties with get/set bodies, lambdas and local functions (as event handlers and timer targets)
- Data table row structs now include the fields they inherit (e.g. `ActorReference` on weapon rows)
- Fixes: HelloNeoRune logs where `neorune log` looks; `??` and null checks on lists, strings and structs no longer crash; `?.` on value-type members is a clear error

## 0.1.2

- Number formats in interpolated strings: `{x:0.0}`, `{x:0.##}`, `{x:N0}`, `{x:F2}`
- New EnemyRadar sample

## 0.1.1

- Copyright holder is now NeoMakesGames / NeoPlayzGames (MIT license unchanged)

## 0.1.0

- First release: compiler, game API bindings for build 25647713, SDK helpers (`Log`, `Timer`, `World`), editor diagnostics, `dotnet new` template, `neorune` command line
