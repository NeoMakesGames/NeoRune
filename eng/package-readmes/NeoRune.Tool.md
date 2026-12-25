# NeoRune.Tool

The `neorune` command line for [NeoRune](https://www.nuget.org/packages/NeoRune.Sdk), the C# modding SDK for **Minecraft Dungeons II**.

```
dotnet tool install -g NeoRune.Tool
```

| Command | |
|---|---|
| `neorune doctor` | Checks your setup (game folder, Blueprint Loader, installed mods, SDK versions) and says what to fix. |
| `neorune log <Mod>` | Prints what a mod wrote with `NeoRune.Log` (the shipping game ignores Print String), on the Steam and Xbox app versions. |
| `neorune crash` | Explains the newest crash report and names the mod (and step) that was running. |
| `neorune update` | After a game update: which installed NeoRune mods use something it changed. |
| `neorune perf <Mod>` | What each function of your mod costs, from a profiling build (`dotnet build -p:NeoRuneProfile=true`). |
| `neorune test` | Runs your mod's `[ModTests]` classes as .NET tests, without the game. |
| `neorune tune <Mod>` | Changes a running mod's `Tuner` values while you play (Debug builds). |
| `neorune pack` | Builds the mod in Release and zips it for Nexus, with a README. |
| `neorune disasm <file.uasset>` | Shows the bytecode your C# compiled to. |
| `neorune install --mod <Mod> --pak <dir>` | Copies a built mod into `Paks\~mods`. |
| `neorune build ...` | Compiles and packs a mod (what `dotnet build` runs for NeoRune.Sdk projects). |
| `neorune discover` | Dumps the running game's reflected API (read-only; nothing is injected). |
| `neorune bindings` / `neorune diff` | Generates the C# bindings from a dump and lists API changes after a game update. |

You don't need this tool to build mods (`dotnet build` does that), but `neorune log` is the easiest way to see what your mod is doing.
