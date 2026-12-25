# Asset interoperability acceptance example (NeoRune 1.6)

Build with `dotnet build -p:NeoRuneInstall=false`. To run, close the game and install the three package files from `bin/NeoRune/Pak` under `~mods/AssetInteropDemo`, alongside Blueprint Loader or BetterBlueprintLoader.

Two seconds after each level starts, the example checks fixed class/interface paths, interface casts and calls, object integrity after casts, fixed struct fields/GUID and enums, Blueprint function libraries, `none` variable naming, and base-override calls. It reports a single summary toast and `[interop] PASS/FAIL` entries (`neorune log AssetInteropDemo`). Helper actors are destroyed afterward. It needs no co-op partner or NeoCat.

The fixed paths use `/Game/Mods/AssetInteropShared/` to keep the example independent from other test mods. Do not install another provider of those same paths at the same time. Compiler and serialized-asset checks run offline; in-game acceptance remains a separate verification step.
