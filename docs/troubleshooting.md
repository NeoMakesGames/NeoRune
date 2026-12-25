# Troubleshooting

## Logging

> **Xbox app / Game Pass / Minecraft Launcher version:** that version (`Dungeons-WinGDK-Shipping.exe`) keeps saves in Xbox save storage (`%LOCALAPPDATA%\Packages\<game package>\SystemAppData\wgs`), not in `SaveGames`. `neorune log` reads logs from there too: it picks the newest save that belongs to your mod and says where it came from. The storage folder only appears after the game has saved something. `neorune doctor` tells you which version you have and whether the storage was found.

The game is a shipping build: *Print String* and Unreal's log output go nowhere. Use `NeoRune.Log`:

```csharp
Log.Write($"pawn={pawn} hp={hp}");
```

```
neorune log MyMod
```

The file is `%LOCALAPPDATA%\Dungeons2\Saved\SaveGames\NeoRune_MyMod.sav`. `Log.Clear()` deletes it, e.g. at the start of `ReceiveBeginPlay`.

- **Watch it live:** `neorune log MyMod --follow` keeps printing new lines while you play.
- **Logging every frame:** each `Log.Write` saves the file, which is too slow for code that runs every frame. Keep a `LogBuffer` in a field instead (`log = LogBuffer.Create(this);`, then `log.Write(...)`). It saves at most every 2 seconds; call `log.Flush()` in `ReceiveEndPlay`.
- **Logs from players:** add a way for players to open the log in game, e.g. a key or button that calls `Log.Show(this)`. It shows the latest lines, and its **Copy** button puts the whole log on the clipboard to paste into a bug report. This works on the Xbox app version too, where players can't easily find the save files.

To see exactly what your C# compiled to:

```
neorune disasm bin\NeoRune\Assets\ModActor.uasset
```

## The mod doesn't seem to run

**Start with `neorune doctor`** in the mod's folder. It checks every item below and says what to fix ([details](cli.md#neorune-doctor)).

1. **Are you looking in the right place?** Many mods, including both samples, change nothing on screen: they only write a log. Reach the main menu and run `neorune log <Mod>`. If it prints lines, the mod is running.
2. **Blueprint Loader installed?** `Paks\~mods\BlueprintLoader` must exist, with its `.pak`, `.utoc` and `.ucas`. NeoRune mods are loaded by Blueprint Loader: without it nothing runs and nothing is logged.
3. **Installed?** `Paks\~mods\<Mod>\<Mod>_P.pak/.utoc/.ucas` must exist. If the build printed `NR0002`, the game was open: close it and build again.
4. **Right game folder?** If you have more than one install (Steam and Game Pass, or an old copy), builds install into the first one found. `neorune doctor` lists them all; set `NeoRuneGameDir` to pick one.
5. **Class named `ModActor`** deriving from `AActor`? The build fails otherwise.
6. **Log something** in `ReceiveBeginPlay` and check `neorune log <Mod>` after reaching the main menu.
7. Two installed mods with the same `NeoRuneModName` overwrite each other's files.

## The game isn't found

The build stops with "Minecraft Dungeons II was not found". NeoRune searches every Steam library and the Xbox app library on every drive (Game Pass and the Minecraft Launcher install there). If your copy lives elsewhere, set the folder that contains `Dungeons` in your `.csproj`:

```xml
<PropertyGroup>
  <NeoRuneGameDir>D:\XboxGames\Minecraft Dungeons II\Content</NeoRuneGameDir>
</PropertyGroup>
```

Steam installs look like `...\steamapps\common\Minecraft Dungeons II`; Xbox app installs like `...\XboxGames\Minecraft Dungeons II\Content`.

## Warning NR0003: a different game build

The game updated since this SDK was made, and the update changed something your mod uses. The warning names what changed. The mod is still built and installed. If it fails to load or misbehaves, change the code that uses those things, or update to an SDK made for the new build (change the version in `<Project Sdk="NeoRune.Sdk/x.y.z">`) and rebuild.

Updates that change nothing your mod uses don't warn. If the warning says NeoRune doesn't know the new build's API yet, start the game, wait for the main menu and run `neorune update` once: it reads the game's API (read-only) and later builds check automatically.

Set `NeoRuneCheckGameBuild` to `false` to turn the warning off.

## The build can't install: an error says the installed copy was left unchanged

Installing copies all of the mod's files first and only then replaces the installed ones, so a failure never leaves a mix of old and new files (which would crash the game). Something was holding the `~mods` folder: usually the game or its launcher, sometimes a virus scanner or a sync tool. Close it and build again.

## The build can't install: files are locked

The game locks everything in `~mods` while it runs. Close it fully (check Task Manager for `Dungeons-Win64-Shipping.exe`, or `Dungeons-WinGDK-Shipping.exe` for the Xbox app version), and for the Minecraft Launcher version, the launcher too.

## The game crashes

Run `neorune crash` first: it explains the newest crash report and names the NeoRune mod (and the step) that was
running when it happened (see [the command line docs](cli.md#neorune-crash)). Mark your own risky code so it shows up there:

```csharp
Trail.Begin("spawn pets");
SpawnPets();
Trail.End("spawn pets");
```

Crash reports are in `%LOCALAPPDATA%\Dungeons2\Saved\Crashes`. Common causes:

- **A widget without content in a game slot.** `GameUI.AddToSlot` takes `ModWidget` classes, which build their content when they're created; a widget with no content crashes the game in some slots.
- **Wrong asset paths or table row types.** `Unreal.DataTableRow<T>` returns `false` for a mismatched struct, but loading a wrong class through casts can still fail later. Check the paths in FModel or with `neorune discover`.
- **A compiler bug.** If your code is simple and still crashes, please report it with the C# and the `neorune disasm` output.

To narrow it down, comment out half of the mod (or return early), rebuild and retest, and log before and after suspicious calls.

## No sound

- **A `ModSounds` call returned null:** the log says why: no game sound by that name (`ModSounds.LogGameSounds(this, "part")` lists names), or no such file in the mod's `Sounds` folder (check the name and the folder: it's next to the `.csproj`).
- **"didn't start (Wwise refused it)" in the log:** the sound's Wwise data didn't load in time. Try again a moment later; if it keeps happening for one game sound, use another one.
- **It plays but is quiet or silent:** the game's Sound Effects and Master sliders apply to mod sounds. A quiet source file stays quiet: normalize it before adding it.
- **Unreal sound classes (`USoundWave`, `UAudioComponent`, media players) are silent in this game:** it has no Unreal audio device, everything goes through Wwise. Use `ModSounds`.

## Playing together: nothing arrives

- **Check the relay from your game:** call `net.SelfTest(this)` (on a key) alone in any level. The log ends with "the relay works from this game" when sending and reading back work; otherwise its `Net: self-test:` lines say which step failed (a status of -1 means the request never reached the relay: no internet, or something blocking the game).
- **`Net: ...` lines in the log** report refused sends, failed polls and "the relay asked to slow down" (too many requests: several networked mods share the budget, so updates come slower for a while).
- **"with the mod" stays 0:** the other player's game has to run the same mod (matched by its name) and be in the same co-op session; in the main menu each player is on their own.
- **It's slow:** updates take about 2 to 8 seconds by design (the relay's request budget). Use it for values and events, not movement.

## Common compile errors

| Message | Fix |
|---|---|
| `type 'X' has no Unreal equivalent` | Use the mapped types ([C# subset](csharp-subset.md#type-mapping)): `List<T>` instead of arrays, game classes instead of `object`. |
| `'X' cannot be called from a mod (not an Unreal function)` | Only game functions, your own methods, SDK helpers and the supported `string`/`Math`/collection members can be called. |
| `out/ref arguments must be variables` | Store the value in a local first. |
| `field initializers ... are only supported on actor classes` | Set the value after creating the object. |
| `the mod needs a class named ModActor` | Add `public class ModActor : AActor`. |

## After a game update

Run `neorune update` first: it says which installed NeoRune mods use something the update removed or changed, and which
are unaffected (see [the command line docs](cli.md#neorune-update)).

If the game's API changed, a mod built against older bindings can fail to load or misbehave. Update to an SDK version made for the new game build (see [Maintaining](maintaining.md)) and rebuild. Usually no code changes are needed. For 1.2.2.0, `error CS0103: The name 'UMinimapHelpersLibrary' does not exist` is the common one: use `text.SetFont(Ui.DefaultFont(text, 22))` instead of the game's old font helper. Builds warn about this with `NR0003`, and `neorune doctor` shows which game build each SDK in your NuGet cache was made for.
