**Title:** I made NeoRune: write Minecraft Dungeons II mods in C#, no Unreal Engine needed

---

Making mods for MD2 so far has meant installing Unreal Engine 5.6 and wiring up Blueprint nodes, or generating them with C++. I wanted something easier, so I built **NeoRune**: you write your mod in plain C#, run `dotnet build`, and it comes out as a normal Blueprint Loader mod that's already copied into your `~mods` folder.

```csharp
using NeoRune;
using UE.Engine;

public class ModActor : AActor
{
    protected override void ReceiveBeginPlay()
    {
        Log.Write($"Hello from {World.LevelName(this)}!");
        Timer.Start(this, nameof(Tick5s), 5f, loop: true);
    }

    void Tick5s() => Log.Write("still here");
}
```

**How it works:** NeoRune reads the game's reflection data to generate C# for the whole game API (18,000+ classes, structs and functions, with autocomplete in VS / Rider / VS Code). Your C# then gets compiled into the same bytecode the game's own Blueprints use and packed as a standard mod. Nothing is injected into the game; it's loaded by Blueprint Loader like any other mod.

**What you get:**
- Real C#: classes, methods, loops, switch, string interpolation, List/Dictionary, structs, casts and pattern matching, timers, game events
- The full game API, including inventory, abilities and UI
- One command: `dotnet build` compiles, packs and installs (about a second when nothing changed)
- Errors in your editor while you type if you use C# that can't run as a Blueprint
- Working logging in the shipping game (`Log.Write` + `neorune log MyMod`), since Print String does nothing there

**Getting started** (needs the .NET 10 SDK and Blueprint Loader):

```
dotnet new install NeoRune.Templates
dotnet tool install -g NeoRune.Tool
dotnet new neorune-mod -n MyMod
cd MyMod
dotnet build
```

To test it, I rewrote a full tooltip-stats mod in about 300 lines of C# instead of a huge node graph, and it works in game. There are two samples included (a language tour, and a little "enemy radar" that logs nearby mobs and their health).

**Limitations, to be upfront:** it's a subset of C#, so no exceptions, lambdas, async or LINQ (the editor tells you what to use instead). Functions the game implements in AngelScript can't be called, because they crash the game, so NeoRune blocks them at compile time. Mods are client-side only.

It's free (MIT license). Docs, samples and download: **[Nexus link]**
Packages: https://www.nuget.org/packages/NeoRune.Sdk

Happy to answer questions, and I'd love to see what people make with it. Bug reports welcome!
