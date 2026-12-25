# Publishing on Nexus Mods

Two different things get published:

- [**NeoRune itself**](#publishing-neorune): the SDK, for modders. Mainly you, once per version.
- [**Mods built with NeoRune**](#publishing-a-mod-made-with-neorune): for players. Same as any Blueprint Loader mod.

## Publishing NeoRune

NeoRune reaches modders through `dotnet`, which downloads packages from NuGet. The best setup is:

| Where | What | Why |
|---|---|---|
| **nuget.org** | `NeoRune.Sdk`, `NeoRune.Tool`, `NeoRune.Templates` | `<Project Sdk="NeoRune.Sdk/2.0.0">` and `dotnet new install NeoRune.Templates` just work, with nothing to download by hand. |
| **Nexus Mods** | The mod page (description, changelog) + a docs-and-samples zip | Where the game's modders look. Also the place for questions and bug reports. |
| **GitHub** (optional) | Source code and the `docs/` folder | Readable docs with working links, issues, contributions. |

The Nexus zip deliberately contains no executables, packages or scripts: Nexus's virus scan flags unsigned `.exe` files (retoc, repak, the `neorune` launcher) and install scripts, even harmless ones. NeoRune itself is always installed from nuget.org.

### 1. Before the first release

1. **License:** done. NeoRune is MIT (`LICENSE`), and `THIRD-PARTY-NOTICES.md` holds the licenses of everything the packages bundle (UAssetAPI and its dependencies, Roslyn, retoc, repak). Both are packed into every package and the release zip. The copyright holder is NeoMakesGames / NeoPlayzGames; to change it, edit `LICENSE` and the `<Copyright>` of the three package projects, then release a new version.
2. **Package metadata:** license, copyright, tags and the project page (the [Nexus page](https://www.nexusmods.com/minecraftdungeons2/mods/47)) are set in the three package projects.
3. **Check the credits** in `README.md` (UAssetAPI, retoc, repak, Roslyn, Blueprint Loader by Ewan Howell). Nexus asks about permissions and credits when you create the page.

### 2. Build and test the release

```
powershell -ExecutionPolicy Bypass -File eng/release.ps1 -Version 2.0.0
dotnet test tests/NeoRune.Tests
```

Or run the whole release check in one go (build, tests, every released sample against the new SDK, and a fresh `dotnet new` mod): `powershell -ExecutionPolicy Bypass -File eng/check-release.ps1 -Version 2.0.0`.

This produces:

- `artifacts/packages/NeoRune.Sdk.2.0.0.nupkg`, `NeoRune.Tool.2.0.0.nupkg`, `NeoRune.Templates.2.0.0.nupkg`
- `artifacts/release/NeoRune-2.0.0.zip`: `INSTALL.txt`, `README.md`, `CHANGELOG.md`, `LICENSE`, `THIRD-PARTY-NOTICES.md`, `docs/`, `docs-site/` (the same docs as a small website, made by `eng/DocsSite`), `samples/` (no binaries)

`artifacts/packages` also contains `UAssetAPI.2.0.0.nupkg`, a side effect of building the UAssetAPI submodule. Don't publish it.

Smoke test it like a new user would: in an empty folder, `dotnet new neorune-mod -n Test`, `cd Test`, `dotnet build`, start the game, `neorune log Test`.

### 3. Publish the packages on nuget.org

1. Sign in at [nuget.org](https://www.nuget.org) (Microsoft account) and create an **API key** (*API Keys* → *Create*, scope *Push*, glob pattern `NeoRune.*`).
2. Push the three packages:
   ```
   dotnet nuget push artifacts/packages/NeoRune.Sdk.2.0.0.nupkg --api-key <key> --source https://api.nuget.org/v3/index.json
   dotnet nuget push artifacts/packages/NeoRune.Tool.2.0.0.nupkg --api-key <key> --source https://api.nuget.org/v3/index.json
   dotnet nuget push artifacts/packages/NeoRune.Templates.2.0.0.nupkg --api-key <key> --source https://api.nuget.org/v3/index.json
   ```
3. Wait for validation and indexing (usually a few minutes, sometimes up to an hour). Then check from a clean folder that `dotnet new install NeoRune.Templates` works without the local source.

Package IDs are first come, first served: the first push reserves `NeoRune.*` names under your account.

### 4. The Nexus page

The page exists: [mods/47](https://www.nexusmods.com/minecraftdungeons2/mods/47). For a new version, follow [Updating](#6-updating); this table is what the page was made from.

On the game's Nexus page: **Upload a mod**.

| Field | Value |
|---|---|
| Name | NeoRune - C# Modding SDK |
| Category | The modding tools / modders' resources category (pick whatever the game page offers for tools). |
| Version | 2.0.0 |
| Summary | Write Minecraft Dungeons II mods in C#. No Unreal Engine needed: dotnet build compiles, packs and installs your mod. |
| Description | Paste `release/nexus_description.txt` (BBCode). |
| Requirements | Mark *Blueprint Loader* as a requirement with the note "needed to run the mods you make". Add the .NET 10 SDK as an off-site requirement (https://dotnet.microsoft.com/download). |
| Permissions / credits | Your license choice, plus credits for UAssetAPI, retoc, repak, Roslyn and Blueprint Loader. |
| Tags | Modders resources / Utilities, C#, Unreal / Blueprint. Use what the tag list offers. |
| Images | See below. |

**Files tab:** upload `NeoRune-2.0.0.zip` as the *Main file*, with the description "Documentation and sample mods. NeoRune itself installs from NuGet: see INSTALL.txt or the description." Don't enable *Vortex* install: it's not a game mod and doesn't go in `~mods`.

**Images:** a short C# snippet next to its result works best, e.g. the EnemyRadar sample in an editor next to its `neorune log EnemyRadar` output in a terminal. Add a screenshot of autocomplete on `UE.*` and one of `dotnet build` output with an `NR` error. Nexus asks for at least one image; 16:9 screenshots look best on the page.

### 5. After the page exists

1. Add a **Sticky post** in the page's *Posts* tab with the quick start (template, build, `neorune log`) and where to report bugs (ask for the C#, the error or crash report, and `neorune disasm` output).
2. If you made a GitHub repo, link it in the description and enable issues.

### 6. Updating

For every new version:

1. Bump the version: `eng/release.ps1 -Version 2.0.0` (all packages share it).
2. Push the three new packages to nuget.org (step 3).
3. On Nexus: *Manage* → *Files* → upload the new zip, mark the old one *Old version*, set the page version, and copy the new version's entry from `CHANGELOG.md` into the page's *Changelogs* tab, and paste the new `release/nexus_description.txt` over the description.
4. Tell modders to update the version in their `.csproj` (`NeoRune.Sdk/2.0.0`), run `dotnet new install NeoRune.Templates` and `dotnet tool update -g NeoRune.Tool`.

**After a game update:** follow [Maintaining → When the game updates](maintaining.md#when-the-game-updates), release a new version with the new bindings, and say in the changelog which game build it supports. Mods made with the old version keep working unless the game changed something they use. Authors just rebuild.

## Publishing a mod made with NeoRune

This is the same as any Blueprint Loader mod. Players don't need .NET or NeoRune.

1. Set a unique mod name in the `.csproj` (`<NeoRuneModName>BetterTooltips</NeoRuneModName>`; it becomes the folder name), and its title, version and description (they also show in Blueprint Loader's Mods tab).
2. In the mod's folder:
   ```
   neorune pack
   ```
   It builds in Release (live tuning and profiling are off there) and makes `Release\BetterTooltips-1.0.zip`:
   ```
   BetterTooltips-1.0.zip
   ├── BetterTooltips/
   │   ├── BetterTooltips_P.pak
   │   ├── BetterTooltips_P.ucas
   │   ├── BetterTooltips_P.utoc
   │   └── BetterTooltips_P.neorune.json   (what the mod uses of the game: "neorune update" reads it)
   └── README.txt
   ```
   `README.txt` is your project's own `README.txt` if it has one, else one with the title, author, description and the install steps.
3. On Nexus, upload the zip as the main file, list **Blueprint Loader** as a requirement and give the usual install steps: close the game, copy the folder into `Paks\~mods`.
4. Optional: mention "Made with NeoRune" and link the NeoRune page. It helps other modders find the SDK.

Keep the source code somewhere (GitHub, or a zip on the mod's page under *Optional files*). Other people can learn from it, and you can rebuild it after game updates.
