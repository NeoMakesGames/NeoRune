# NeoRune.Sdk

Write **Minecraft Dungeons II** mods in C#. NeoRune compiles your C# into Blueprint bytecode and packs it as a mod for [Blueprint Loader](https://www.nexusmods.com/minecraftdungeons2/mods/2). You don't need Unreal Engine, and nothing is injected into the game.

This is an MSBuild project SDK. A mod project is one line:

```xml
<Project Sdk="NeoRune.Sdk/2.0.0" />
```

```csharp
using NeoRune;
using UE.Engine;

public class ModActor : AActor
{
    protected override void ReceiveBeginPlay()
    {
        Log.Write($"Hello from {World.LevelName(this)}!");
    }
}
```

`dotnet build` type-checks, compiles to bytecode, packs `<Mod>_P.pak/.utoc/.ucas` and installs them into the game's `Paks\~mods` folder.

## What's included

- **The game API**: C# bindings for 18,000+ classes, structs, enums and functions of Minecraft Dungeons II, generated from the game itself (`UE.*` namespaces).
- **The compiler**: C# (classes, methods, loops, switch statements and expressions, string interpolation, `List`/`Dictionary`/`HashSet`, LINQ, structs, enums, casts and pattern matching, lambdas, coroutines) → Kismet bytecode → cooked UE 5.6 packages.
- **Helpers**: logging that works in the shipping game (`Log`), timers, the game's own UI and events, settings pages, saving, translations, sounds, 3D models, and multiplayer through the NeoCat library mod.
- **Editor diagnostics** for C# that can't run in a Blueprint (exceptions, async, generic methods, lambdas that capture locals...), each with what to do instead.
- **Experimental in 2.0**: authored levels and co-op for the game's own hero (`NativeLevels`, `NativeCombat`, `Maps` and more). They give warning NR0100 and may change in 2.1.

## Getting started

```
dotnet new install NeoRune.Templates
dotnet tool install -g NeoRune.Tool
dotnet new neorune-mod -n MyMod
cd MyMod
dotnet build
```

Requires Windows, the .NET 10 SDK, and Blueprint Loader installed in the game. Mods run client-side only.
