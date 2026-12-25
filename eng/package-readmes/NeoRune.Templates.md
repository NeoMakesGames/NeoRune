# NeoRune.Templates

`dotnet new` template for [NeoRune](https://www.nuget.org/packages/NeoRune.Sdk), the C# modding SDK for **Minecraft Dungeons II**.

```
dotnet new install NeoRune.Templates
dotnet new neorune-mod -n MyMod
cd MyMod
dotnet build
```

| Template | |
|---|---|
| `neorune-mod` | A `ModActor` (spawned by Blueprint Loader on every level load) with a first `Log.Write`. |
| `neorune-hud` | A box in the game's HUD, under the quest tracker. |
| `neorune-menu` | Your own menu on F7, with the game's sounds and a toast (Esc / B closes it). |
| `neorune-settings` | A mod set up from its page in the Mods tab (toggle, slider, keybind). |

`dotnet build` compiles the mod and installs it into the game's `Paks\~mods` folder.

Requires Windows, the .NET 10 SDK, and [Blueprint Loader](https://www.nexusmods.com/minecraftdungeons2/mods/2) in the game.
