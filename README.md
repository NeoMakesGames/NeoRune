# NeoRune

**Write Minecraft Dungeons II mods in C#.** NeoRune compiles C# into Blueprint bytecode and packs it as an ordinary Blueprint mod, which the game loads through [Blueprint Loader](https://www.nexusmods.com/minecraftdungeons2/mods/2). You only need the .NET SDK: no Unreal Engine, no injection, nothing runs outside the game's normal mod loading.

```csharp
using NeoRune;
using UE.Engine;

public class ModActor : AActor
{
    protected override void ReceiveBeginPlay()
    {
        var pawn = UGameplayStatics.GetPlayerPawn(this, 0);   // player 1; World.Players(this) is everyone in local co-op
        Log.Write(pawn != null ? $"Hello, {UKismetSystemLibrary.GetObjectName(pawn)}!" : "Hello from the menu!");
        Timer.Start(this, nameof(Every5Seconds), 5f, loop: true);
    }

    void Every5Seconds() => Log.Write($"Still here in {World.LevelName(this)}");
}
```

```
dotnet new neorune-mod -n MyMod
cd MyMod
dotnet build        # compiles, packs and installs into Paks\~mods\MyMod
```

## Features

- **Real C#** with classes, methods, properties, loops (including `foreach` over lists, dictionaries and sets), `switch` statements and expressions, string interpolation and `string.Format`, `List`/`Dictionary`/`HashSet` and arrays, **LINQ**, game structs, your own structs (with methods) and enums, static fields, **coroutines** (`yield return Coroutine.Wait(1f)`), pattern matching, `?.`/`??`, delegates, lambdas and local functions. See the [C# subset](docs/csharp-subset.md).
- **The whole game API** with autocomplete: 18,000+ classes, structs, enums and functions, generated from the game itself, including the game's own systems (inventory, abilities, UI) and its AngelScript classes.
- **`dotnet build` does everything:** type-check, compile to bytecode, pack, install. Unchanged mods rebuild in about a second.
- **Errors while you type** for C# that can't run as a Blueprint, and build errors with file and line for the rest.
- **When something goes wrong:** `neorune crash` explains the newest crash and names the mod and step that was running; `neorune perf` shows what each of your functions costs; `neorune test` runs your logic as .NET tests without the game; `neorune tune` changes a running mod's values while you play.
- **Game updates:** `neorune update` lists which installed mods use something an update changed.
- **Debug logging** that works in shipping builds (`Log.Write`, `neorune log --follow`, an on-screen viewer players can copy from) and a bytecode disassembler.
- **Helpers** for web requests (`Http`), timers that run while paused, your own widgets under the game's UI (`ScreenWidget`), reacting to the game's widgets (`WidgetWatcher`) and inspecting actors (`Debug.DumpActor`).
- **The game's own UI:** put widgets into its HUD and menu slots (quest tracker, minimap, toasts, pause menu...), open your own menus on its layers (Esc closes them), add to panels of any screen; toasts (`GameUI.Toast`), buttons and text that look exactly like the game's (`GameKit`), and its UI sounds (`Sounds`).
- **Events instead of polling:** the game's own messages (`GameEvents`, 388 channels) and keys (`Input.OnKey`) call your code when they happen.
- **Mods that work together:** messages between mods (`ModEvents`) and requirements (`NeoRuneRequires`), checked by `neorune doctor`.
- **Playing together:** the same mod on other players' games shares values, messages and party state through the [NeoCat library/API mod](docs/tailcat-multiplayer.md). NeoCat is a separate mod that each player installs; it finds the other players and connects to them directly when it can. NeoCat's download is coming soon.
- **Saving and languages:** your own structs saved across restarts (`ModSave`), text in the player's language (`Translations`).
- **Calls the game's AngelScript functions** (the ones that return nothing, which is almost all of them).
- **Pictures:** PNG / JPG files in an `Images` folder, shown with `Ui.Image`.
- **Sounds:** any of the game's ~4,900 sounds by name, and your own `.wav`, `.mp3`, `.ogg`, `.flac` or `.m4a` files from a `Sounds` folder, played on the player, at a place or on an actor (`ModSounds`). They go through the game's Wwise and follow its volume sliders.
- **3D models and materials:** Blockbench, glTF/GLB and OBJ files from a `Models` folder (bones, textures, animations with sound and marker keyframes), spawned, attached to a character's bones, animated and wobbling, or placed by the hundred, solid if you like, also from `Layouts` files (`Models`, `Layouts`); colours, glowing, cut-out and see-through textures on the game's own materials (`Materials`).
- **Blueprint Loader 2.0's Mods tab:** your mod's name, version, author and description, and a settings page (toggles, sliders, choices, keybinds, text, colours, buttons) declared with attributes. Blueprint Loader saves the values.
- **Steam and Xbox app** (Game Pass, Minecraft Launcher) versions, found on any drive. `neorune doctor` checks your setup and says what to fix.
- **Low maintenance across game patches:** regenerate the bindings from the running game, diff them against the previous version, rebuild.
- **Releasing:** `neorune pack` builds in Release and zips the mod for Nexus.

## Documentation

| | |
|---|---|
| [Getting started](docs/getting-started.md) | Install, create, build and run your first mod. |
| [Writing mods](docs/writing-mods.md) | Events, game functions, properties, structs, collections, timers, delegates, data tables, saving, UI. |
| [C# subset](docs/csharp-subset.md) | Supported C#, type mapping, and what to do instead of unsupported features. |
| [Playing together](docs/tailcat-multiplayer.md) | Co-op mods with the NeoCat library. |
| [Maps, enemies and co-op combat](docs/levels-and-coop.md) | Experimental: your own rooms and fights for the normal hero. |
| [SDK reference](docs/sdk-reference.md) | `NeoRune.*` helpers, built-ins, MSBuild properties, diagnostics. |
| [API reference](docs/api-reference.md) | Every public type and member of the SDK, generated from its doc comments. |
| [Command line](docs/cli.md) | `neorune log`, `crash`, `update`, `perf`, `test`, `tune`, `pack`, `doctor`... |
| [Troubleshooting](docs/troubleshooting.md) | Logging, mods that don't run, crashes, common errors. |
| [Publishing on Nexus](docs/publishing-on-nexus.md) | Releasing NeoRune itself, and publishing mods made with it. |
| [Maintaining](docs/maintaining.md) | Architecture, building NeoRune, updating for new game versions. |

## Samples

- [`samples/HelloScreen`](samples/HelloScreen): shows "NeoRune mod loaded" at the top of the main menu. Build it first to check your setup; it's also the smallest example of UI.
- [`samples/HelloNeoRune`](samples/HelloNeoRune): a tour of the language features, logging its results (`neorune log HelloNeoRune`).
- [`samples/EnemyRadar`](samples/EnemyRadar): every few seconds, logs how many enemies are near you and the closest one's distance and health (timers, finding actors, vectors, game attributes).
- [`samples/SettingsDemo`](samples/SettingsDemo): a banner you set up from its page in the Mods tab: text, colour, size, position and a key that shows or hides it (needs Blueprint Loader 2.0).
- [`samples/SoundDemo`](samples/SoundDemo): a chime from the mod's own `Sounds/chime.wav`, a game sound 5 m ahead, and a looping game sound you fade out (`ModSounds`).
- [`samples/ModelDemo`](samples/ModelDemo): a Blockbench top hat on your head that tips, bobs and wobbles as you run, a row of solid crates, and cubes in the game's materials (`Models`, `Materials`).
- [`samples/TailcatDemo`](samples/TailcatDemo/README.md): Star Party, playing together: shared colours, party themes, positional effects and a ping check (`Net`; needs the NeoCat mod).
- [`samples/AssetInteropDemo`](samples/AssetInteropDemo): assets at fixed paths, Blueprint interfaces, structs and enums other mods can use (`[Asset]`).
- Experimental: [`samples/MoonGate`](samples/MoonGate/README.md) (rooms and shared goals for your own hero), [`samples/NativeCombatDemo`](samples/NativeCombatDemo/README.md) (Moon Forge: a fight as a goal), [`samples/MapRoomDemo`](samples/MapRoomDemo) (streaming a cooked room) and [`samples/CrystalArena`](samples/CrystalArena/README.md) (a prototype with a separate avatar).
- [`samples/GameUIDemo`](samples/GameUIDemo): adds to the game's own UI: a note under the quest tracker and in the pause menu, and a menu with a picture on F7.

## Requirements

- Windows, [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Minecraft Dungeons II with [Blueprint Loader](https://www.nexusmods.com/minecraftdungeons2/mods/2)

Mods run client-side only.

## Credits

- [UAssetAPI](https://github.com/atenfyr/UAssetAPI) (MIT) for reading and writing Unreal packages.
- [retoc](https://github.com/trumank/retoc) and [repak](https://github.com/trumank/repak) (MIT/Apache-2.0) for IoStore and pak files.
- [Roslyn](https://github.com/dotnet/roslyn) for the C# front end.
- Blueprint Loader by Ewan Howell, which loads the mods.
