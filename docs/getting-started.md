# Getting started

This guide takes you from nothing to a running mod in a few minutes. You do **not** need Unreal Engine.

## What you need

| | |
|---|---|
| Windows 10/11 | The game and the tools are Windows-only. |
| [.NET 10 SDK](https://dotnet.microsoft.com/download) | `dotnet --version` should print `10.x`. |
| Minecraft Dungeons II | Steam, Xbox app / Game Pass, or Minecraft Launcher version. |
| [Blueprint Loader](https://www.nexusmods.com/minecraftdungeons2/mods/2) | Loads mods from `Paks\~mods`. Install it once: **NeoRune mods do not run without it.** |

Any editor works. Visual Studio, Rider and VS Code (with the C# Dev Kit) give you autocomplete for the whole game API and show NeoRune's errors as you type.

## 1. Install the template and the CLI

```
dotnet new install NeoRune.Templates
dotnet tool install -g NeoRune.Tool
```

> **Using a local build of NeoRune?** Point NuGet at the folder with the `.nupkg` files first:
> `dotnet nuget add source C:\path\to\NeoRune\artifacts\packages -n NeoRune`, then add
> `--add-source C:\path\to\NeoRune\artifacts\packages` to the `dotnet tool install` command.

## 2. Create a mod

```
dotnet new neorune-mod -n MyFirstMod
cd MyFirstMod
```

Other starting points: `dotnet new neorune-hud` (a box in the game's HUD), `neorune-menu` (your own menu on a key, with
the game's sounds) and `neorune-settings` (a mod set up from its page in the Mods tab).

You get two files:

- `MyFirstMod.csproj`: a one-line project (`<Project Sdk="NeoRune.Sdk/2.0.0">`).
- `ModActor.cs`: your mod.

```csharp
using NeoRune;
using UE.Engine;

namespace MyFirstMod;

public class ModActor : AActor
{
    protected override void ReceiveBeginPlay()
    {
        Log.Write($"MyFirstMod loaded in {World.LevelName(this)}");
    }
}
```

Blueprint Loader spawns `ModActor` every time a level loads, including the main menu, so `ReceiveBeginPlay` is your entry point.

## 3. Build and install

Close the game first. It locks the mod files while it runs.

```
dotnet build
```

The build:

1. type-checks your C# like any .NET project,
2. compiles it to Blueprint bytecode,
3. packs it into `MyFirstMod_P.pak/.utoc/.ucas`,
4. copies those into `Paks\~mods\MyFirstMod` in the game folder.

The game folder is found automatically in Steam libraries and in the Xbox app library on any drive (Game Pass and the Minecraft Launcher). If yours lives somewhere else, set `NeoRuneGameDir` (see [MSBuild properties](sdk-reference.md#msbuild-properties)).

If the game is open, the build still succeeds and warns `NR0002: ... was not installed`. Close the game and run `dotnet build` again: unchanged mods are not recompiled, only installed.

## 4. See it run

Start the game and reach the main menu, then:

```
neorune log MyFirstMod
```

```
MyFirstMod loaded in Menu_Spicewood
```

Shipping builds of the game ignore *Print String*, so `Log.Write` is how you see what your mod is doing. See [Logging and debugging](troubleshooting.md#logging).

On the Xbox app / Game Pass / Minecraft Launcher version, saves (and so logs) go to Xbox save storage instead of `SaveGames`. `neorune log` reads them from there as well ([details](troubleshooting.md#logging)).

This first mod only writes to its log, so **nothing changes in the game itself**. That's expected: `neorune log` is how you know it ran. To put something on screen, see the `HelloScreen` sample or [UI](writing-mods.md).

If `neorune log` says the file doesn't exist yet, the mod hasn't run. Run `neorune doctor` in the mod folder: it checks the game folder, Blueprint Loader, and whether the mod is installed, and says what to fix.

## 5. Uninstall

Delete `Paks\~mods\MyFirstMod`.

## Next steps

- [Writing mods](writing-mods.md): calling game functions, events, properties, structs, collections, timers, UI.
- [C# subset](csharp-subset.md): what C# you can use and how it maps to Unreal.
- [SDK reference](sdk-reference.md): `NeoRune.*` helpers and build settings.
- [Samples](../samples): `HelloScreen` (a message on screen), `HelloNeoRune` (language tour) and `EnemyRadar` (timers, actors, game attributes).
