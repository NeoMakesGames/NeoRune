# Maintaining NeoRune

How NeoRune is built, how it works, and what to do when the game updates.

## Repository layout

| Path | |
|---|---|
| `src/NeoRune.Abstractions` | Attributes and intrinsic types mods reference (`FName`, `TSubclassOf<T>`, `Unreal.*`). netstandard2.0. |
| `src/NeoRune.Discovery` | Reads the running game's reflection data (read-only `ReadProcessMemory`) into an API dump. |
| `src/NeoRune.Bindings` | Generates the C# bindings (`NeoRune.Game.dll`) from a dump; `ApiDiff` compares dumps. |
| `src/NeoRune.Compiler` | Roslyn → Kismet compiler: type mapping, class layout, IOperation lowering. |
| `src/NeoRune.Assets` | Writes cooked UE 5.6 Blueprint packages with UAssetAPI; `UType` descriptors; disassembler. |
| `src/NeoRune.Packaging` | Packs assets into IoStore + header pak (retoc, repak) and installs into `~mods`. |
| `src/NeoRune.Analyzers` | Editor-time diagnostics NR1001–NR1010. |
| `src/NeoRune.Cli` | `neorune` command line (also packed as the `NeoRune.Tool` global tool). |
| `sdk/NeoRune.Sdk` | MSBuild SDK package: `Sdk.props/targets` and the helper sources (`Log`, `Timer`, `World`). |
| `docs/api-reference.md` | Generated from the SDK's doc comments by `neorune apidocs`. |
| `templates/` | `dotnet new neorune-mod`, `neorune-hud`, `neorune-menu`, `neorune-settings`. |
| `samples/` | `HelloScreen` (own widget on screen), `HelloNeoRune` (language tour), `EnemyRadar` (timers, actors, game attributes). |
| `tests/` | Compiler and asset tests (run `eng/build.ps1` first; they use the staged bindings). |
| `data/api/<build>.json.gz` | API snapshots per game build (the source of the bindings). |
| `external/UAssetAPI` | Submodule. |
| `tools/` | retoc and repak binaries (MIT/Apache, see their licenses). |
| `eng/DocsSite` | Builds the docs as a small website for the release zip (`docs-site/`). New pages need an entry in its sidebar list; it fails on links to headings that don't exist. |

## Building

```
git submodule update --init
powershell -ExecutionPolicy Bypass -File eng/build.ps1 [-Version 2.0.0] [-Api data/api/<build>.json.gz]
dotnet test tests/NeoRune.Tests
```

`eng/build.ps1` publishes the CLI, generates and compiles the bindings from the newest snapshot, builds the analyzers, and writes `NeoRune.Sdk`, `NeoRune.Tool` and `NeoRune.Templates` packages to `artifacts/packages`. It also removes the cached copy of the SDK package from `~/.nuget/packages`, so local rebuilds are picked up.

## How it works

```
 build time                                                runtime (game)
 ──────────                                                ──────────────
 C# mod ──Roslyn──► IOperation tree ──lowering──► Kismet  ┐
                                                          ├─► .uasset/.uexp ─retoc/repak─► ~mods/<Mod>/<Mod>_P.*
 bindings (NeoRune.Game.dll) ◄── API dump ◄── discover ───┘                                │
                                                                     Blueprint Loader spawns ModActor
```

- **Packages** are versioned (tagged-property) UE 5.6 cooked Blueprints generated from scratch: a `BlueprintGeneratedClass`, its CDO, one `UFunction` export per method, with the import table, preload dependencies and custom versions the UE 5.6 cooker writes. Versioned packages need no `.usmap`. retoc carries the versioning info into IoStore and the game loads them.
- **Functions**: each C# method becomes a standalone UFunction (no ubergraph). Event overrides get the parent's flags and signature and point at it as their super function.
- **Calls** follow `FKismetCompilerVMBackend::EmitFunctionCall`: `EX_CallMath` for static final native functions without wildcards; `EX_FinalFunction` or `EX_VirtualFunction` (by name) otherwise, wrapped in `EX_Context` for other objects or the class default object for static calls. Container library functions are called through the library's CDO.
- **By-reference arguments** (`const T&`, `out`, `ref`) are always variables or literals. A nested call would leave the VM's "most recent property address" pointing at the wrong memory.
- **Discovery** locates `FNamePool` and `GUObjectArray` in the running game and walks UClass/UStruct/UEnum/UFunction/FProperty data. Field offsets that vary between builds (property flags, element size, enum names) are calibrated against known engine functions, so layout changes are detected instead of producing garbage.

## Compatibility (1.x)

From 1.0, NeoRune follows semantic versioning:

- **1.x releases don't break mods.** The public API of the SDK (everything in [the API reference](api-reference.md)
  except members described as "used by the compiled coroutines/profiler" and other internals) keeps its names,
  parameters and behaviour; new members and new overloads are fine. A mod that builds with 1.0 builds with every 1.x.
- **The game's bindings follow the game.** `UE.*` types come from the game itself: when a game update removes or changes
  something, the bindings change with it (`neorune update` tells mod authors which mods are affected). That isn't a
  NeoRune break.
- **The generated packages stay loadable together.** Mods built with different 1.x versions run side by side (the main
  menu mark, `ModEvents` and the trail are shared by class name, not by version).
- Breaking changes wait for 2.0 and are listed in the changelog under **Changed**.

Regenerate the API reference after changing the SDK: `neorune apidocs` (from the repository root).

## When the game updates

1. Start the game and reach the main menu.
2. `neorune discover --out data/api/<steam build id>.json.gz` (the build id is printed and stored in the dump, along with the executable stamp and the package version from `MicrosoftGame.config`).
3. `neorune diff data/api/<old>.json.gz data/api/<new>.json.gz`: removed or changed functions and types.
4. Fix the SDK helpers (`sdk/NeoRune.Sdk/src`) and samples if the diff touches them. Build the samples.
5. `eng/build.ps1 -Version <next>` and run the tests.
6. Test the samples in game, then publish the packages (`dotnet nuget push artifacts/packages/*.nupkg`).

Mods only need a rebuild against the new SDK version unless they used something the diff lists.

**How builds know which game an SDK is for.** `neorune bindings` writes `NeoRune.Game.json` (the dump's `game` header: Steam build id, exe stamp, package version) next to the bindings project, and `eng/build.ps1` ships it as `ref\NeoRune.Game.json` in `NeoRune.Sdk`. On every build the SDK passes it to `neorune install --bindings`, which compares it with the installed game (`GameInstall.Identify`) and warns `NR0003` when they differ. The exe stamp is compared first; the package version identifies the same build across Steam and Xbox installs, whose executables differ. `neorune doctor` reads the same file from every SDK in the NuGet cache.

Game folders are found by `GameInstall` (`src/NeoRune.Discovery`): Steam libraries from the registry and `libraryfolders.vdf`, and Xbox app libraries from each fixed drive's `.GamingRoot` file plus the usual `XboxGames`/`Xbox Games` names.

If `discover` fails with "could not calibrate", the engine's memory layout changed (usually an engine upgrade). Adjust the offsets in `ObjectReader`/`ReflectionDumper` using the diagnostic dump it prints.

## Status against the plan

| Component | State |
|---|---|
| Game API discovery | Done (`neorune discover`, read-only, no injection or .usmap). |
| Bindings generator + per-patch diff | Done. |
| Compiler (Roslyn → Kismet) + analyzers | Done for the subset in [C# subset](csharp-subset.md). |
| Packager | Done (retoc IoStore + header pak). |
| Runtime framework | Blueprint Loader (by design): it spawns each mod's ModActor on every level load. NeoRune does not ship its own loader. |
| Mod API (SDK) | `Log`, `Timer`, `World`. Higher-level game APIs (tooltips, equipment, cosmetics) are next. |
| Tooling | MSBuild SDK, `dotnet new` template, global tool with `doctor` (setup check). VS Code extension / mod manager not started. |

**Checking generated packages without the game:** convert the mod's container back with `retoc to-legacy --version UE5_6 <dir>` (copy the game's `global.utoc/.ucas` next to the mod's `_P` files) and look for `/Engine/UnknownPackage` imports: they're references the game won't resolve either. That's how the struct crash in 0.2 development was found: the class is `/Script/CoreUObject.UserDefinedStruct` in UE 5.6, not `/Script/Engine`.

Next language features: methods on user-defined structs, lambdas that capture locals (would need a generated closure object), class-default values for non-actor classes.
