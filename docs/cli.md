# Command line (`neorune`)

Install with `dotnet tool install -g NeoRune.Tool`. `dotnet build` runs the compiler for you, so you mostly need `neorune log` and, when something doesn't work, `neorune doctor`. The rest is for debugging and for maintaining the SDK.

```
neorune <command> [options]        arguments can also be read from @file.rsp (one per line)
neorune <command> --help           that command's options (also: neorune help <command>)
neorune --version                  the installed version
```

An option a command doesn't have (usually a typo, like `--folow`) gets a warning that names the closest real one. Set `NEORUNE_DEBUG=1` to see full details of an unexpected error, and include them when you report a problem.

| Command | |
|---|---|
| `neorune doctor [--game <dir>] [--project <dir or .csproj>]` | Checks your setup and says how to fix each problem. See [below](#neorune-doctor). |
| `neorune log <Mod> [--follow]` | Prints what the mod wrote with `Log.Write`, from `SaveGames\NeoRune_<Mod>.sav` (Steam) or the Xbox app version's save storage, whichever is newer. Also accepts a `.sav` path. With `--follow` (put it last), keeps printing new lines as the mod writes them until Ctrl+C; when the log is cleared (a new level), it prints `--- log cleared ---` and starts over. |
| `neorune test [--project <dir or .csproj>]` | Runs the mod's `[ModTests]` classes as normal .NET code, without the game. See [below](#neorune-test). |
| `neorune pack [--project <dir or .csproj>] [--out <dir>]` | Builds the mod in Release (no live tuning, no profiling, not installed) and zips it for Nexus: `Release\<Title>-<version>.zip` with `<Mod>\` (packages and manifest) and `README.txt` (the project's own `README.txt`, or one with what the mod is and how to install it). |
| `neorune perf <Mod> [--all]` | What the mod's functions cost (ms per frame, calls, µs per call), from a profiling build. See [below](#neorune-perf). |
| `neorune tune <Mod> [key=value ...]` | Live tuning: while the game runs, type `key=value` to change a value the mod reads with `NeoRune.Tuner` (Debug builds); `list` shows the keys the mod reported with their defaults, `quit` stops. Serves 127.0.0.1 only. |
| `neorune update [--game <dir>] [--api <dump>]` | After a game update: says which installed NeoRune mods use something the update removed or changed, and which are unaffected. See [below](#neorune-update). |
| `neorune crash [<n>] [--list]` | Explains the newest crash report (or the n-th newest; `--list` lists them) in plain words and lines it up with the breadcrumbs NeoRune mods leave, naming the mod and the step the crash interrupted. See [below](#neorune-crash). |
| `neorune disasm <file.uasset>` | Prints the bytecode of a generated package (in `bin\NeoRune\Assets`), with offsets. Useful to see exactly what your C# became. |
| `neorune install --mod <Mod> --pak <dir> [--game <dir>] [--bindings <NeoRune.Game.json>]` | Copies a built mod into `~mods`, skipping unchanged files. Refuses while the game runs. Installs all files or none. With `--bindings`, warns `NR0003` when the installed game is another build and the update changed something the mod uses. |
| `neorune build --mod <Mod> --out <dir> --source <file.cs>... --ref <file.dll>... [--install] [--game <dir>] [--tools <dir>]` | What `dotnet build` calls: compile, pack, optionally install. |
| `neorune discover [--out api.json.gz]` | **Game must be running.** Dumps the game's reflected API (all classes, structs, enums, functions with flags and parameter types) by reading the game's memory. Read-only: nothing is injected or modified. |
| `neorune bindings --api <dump> --out <dir> --abstractions <NeoRune.Abstractions.csproj>` | Generates the C# bindings project from a dump. |
| `neorune diff <old dump> <new dump>` | Lists API changes that can break mods (removed or changed types, functions, properties, enum values). Run it after a game update. |

Developer commands (for working on NeoRune itself, not in the help): `inspect`, `json`, `roundtrip`, `phase0`, `apidocs`, `seed`, `wwise-asset-compare`.

## `neorune crash`

The game's crash reports have no names in them (the game is a release build without symbols), so on its own a crash
report can't say which mod caused it. NeoRune mods leave breadcrumbs instead (`NeoRune.Trail`): when the mod starts in a
level, and before and after its risky steps (adding widgets to the game's UI, opening menus, and whatever you mark with
`Trail.Begin`/`Trail.End`). `neorune crash` reads the newest report, explains the error, and for each installed mod shows
what it did just before the crash:

```
What it means
  A widget was added to one of the game's UI slots while the game was building that screen. ...

Mods
  [LIKELY] ItemStats: the crash came 2 s into "GameUI.AddToSlot QuestTracker", which never finished.
  [quiet]  BetterArmor: nothing in the last 5 minutes before the crash (last: started in Overworld, 12 min before).
  No breadcrumbs (not NeoRune mods, or built with NeoRune before 1.0): PauseInMenus

Verdict: most likely ItemStats ("GameUI.AddToSlot QuestTracker"). To confirm, remove it from ~mods and do the same thing again.
```

Breadcrumbs are a small save file per mod (`SaveGames\NeoRune_<Mod>_Trail.sav`, the newest 24 steps), written only at
those moments, never every frame. Players can run `neorune crash` too and paste the output into a bug report.

## `neorune test`

Checks your mod's logic before an in-game round. A class marked `[ModTests]` holds tests: its public methods without
parameters, checking results with `ModAssert`:

```csharp
[ModTests]
public class StatsTests
{
    public void Percent() => ModAssert.Equal("12%", Stats.Percent(0.12));
    public void BestFirst() => ModAssert.Equal(new List<int> { 9, 4 }, Stats.Top(new List<int> { 4, 1, 9 }, 2));
}
```

`neorune test` (in the mod's folder) compiles the mod and the SDK as normal .NET code and runs them:

```
  pass  StatsTests.Percent
  FAIL  StatsTests.BestFirst: expected [9, 4], got [4, 9]
  game  StatsTests.Refresh: calls the game (UGameplayStatics.GetPlayerPawn)

1 passed, 1 failed, 1 need the game (they call it: test those in game).
```

Pure logic runs: arithmetic, strings, parsing, LINQ, your structs and helper classes. Anything that calls the game (game
classes, `Log`, `World`, `FName`...) can't run outside it: those tests are listed as needing the game. Keep the logic you
want to test in plain static helpers, separate from the code that talks to the game. Test classes are never part of the
mod, and the NR rules don't apply in them. `ModAssert` has `Equal`, `NotEqual`, `True`, `False`, `Near` (numbers) and `Fail`.

## `neorune perf`

Measures what each function of your mod costs while you play:

1. Build a profiling version: `dotnet build -p:NeoRuneProfile=true`.
2. Play for a few minutes doing what you want to measure, then close the game.
3. `neorune perf MyMod`:

```
MyMod: 4.2 min of play, 15120 frames (60 fps), saved 2026-10-08 18:02

  Function                                      ms/frame      calls   µs/call   total ms
  ModActor.ReceiveTick                             0.412      15120     411.9     6228.1
  ModActor.Refresh                                 0.380        252   22800.0     5745.6
  StatsWidget.Build                                0.021         12   26458.3      317.5
```

Every function of your mod (not the SDK's) times itself with the precise clock and counts its calls; the counters are
saved every 5 seconds (`SaveGames\NeoRune_<Mod>_Perf.sav`). A function's time includes the functions it calls. A 60 fps
frame is 16.7 ms: what runs every frame should stay well under 0.5 ms. Rebuild normally afterwards: only profiling builds
carry the timing code, so normal and Release builds pay nothing for it.

## `neorune update`

Run it after a game update, before reporting that mods broke. Every mod built with NeoRune 1.0 or later has a manifest
next to its files in `~mods` (`<Mod>_P.neorune.json`) listing the game build it was made for and the game classes,
functions and properties it uses. `neorune update` compares the API of that build with the installed game's and checks
each change against the manifest:

```
Game: 1.1.3.0 (Steam build 25801234)

  [ok]      BetterArmor (NeoRune 1.0.0): made for 1.1.2.0, but none of the 214 game classes, functions and properties it uses changed. It should keep working.
  [BREAKS]  ItemStats (NeoRune 1.0.0): uses 1 thing(s) this game update removed or changed:
              removed function /Script/Dungeons.ItemTooltip:SetStats
            Its author needs to rebuild it with a NeoRune.Sdk made for this game build (and fix what changed); until then, remove it from ~mods.
```

The API of the game builds NeoRune knows travels with the tool. For a build it hasn't seen yet, start the game, wait for
the main menu and run `neorune update` again: it reads the running game's API (read-only, like `neorune discover`) and
keeps it in `%LOCALAPPDATA%\NeoRune\api`. "It should keep working" means nothing the mod calls or reads was removed or
changed its signature; a game update can still change how things behave.

## `neorune doctor`

Run it when a mod doesn't seem to load. It only reads files, so it's safe at any time, and the game doesn't need to be running. Run it inside a mod's folder (or pass `--project`) and it checks that mod too.

```
> neorune doctor
Game
  [ok]   Game folder: E:\SteamLibrary\steamapps\common\Minecraft Dungeons II
         Build: 1.1.1.0 (Steam build 25647713)
  [ok]   The game is not running (builds can install).

Mods folder
  [ok]   Blueprint Loader: ~mods\BlueprintLoader
  [ok]   MyMod (last logged 2026-10-02 20:33: neorune log MyMod)

NeoRune.Sdk versions (NuGet cache)
  [ok]   1.0.0: made for 1.1.1.0 (Steam build 25647713) (matches your game)

Mod project D:\Mods\MyMod\MyMod.csproj
  [ok]   NeoRune.Sdk 1.0.0
  [ok]   Built: D:\Mods\MyMod\bin\NeoRune\Pak
  [ok]   Installed and up to date: E:\...\Paks\~mods\MyMod
```

| Check | A `[FAIL]` means |
|---|---|
| Game folder | The game wasn't found in any Steam or Xbox app library (every place it looked is listed), or `NeoRuneGameDir`/`--game` doesn't point at the folder that contains `Dungeons`. |
| Game running | Only a `[warn]`: builds can't install while the game runs. |
| Blueprint Loader | It isn't in `Paks` or `~mods`, or one of its three files is missing. NeoRune mods don't run without it. |
| Installed mods | A mod folder is missing one of `.pak`, `.utoc`, `.ucas`. A mod that has written a log shows when it last did. |
| SDK versions | Only a `[warn]`: an SDK in your NuGet cache was made for another game build. SDKs before 0.2 don't record their build. |
| Mod project | The mod hasn't been built, isn't installed, or the installed copy is older than the last build. |

It exits with 1 when something failed, so it also works in scripts.
