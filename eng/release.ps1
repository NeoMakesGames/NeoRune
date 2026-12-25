# Builds the NeoRune release: the NuGet packages (artifacts/packages) and the Nexus download
# (artifacts/release/NeoRune-<Version>.zip).
#   powershell -ExecutionPolicy Bypass -File eng/release.ps1 [-Version 2.0.0]
#
# The Nexus zip holds only documentation, samples and license text: no executables, packages or
# scripts (those trip virus scanners). The SDK itself is installed from nuget.org with dotnet.
param([string]$Version = "2.0.0")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$art = Join-Path $root "artifacts"

& powershell -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "build.ps1") -Version $Version
if ($LASTEXITCODE -ne 0) { throw "build failed" }

$stage = Join-Path $art "release/NeoRune"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force (Join-Path $stage "docs"), (Join-Path $stage "samples") | Out-Null

Copy-Item (Join-Path $root "docs/*") (Join-Path $stage "docs")
# The same docs as a small website (docs-site\index.html), checked for broken links.
& dotnet run --project (Join-Path $root "eng/DocsSite") -c Release -v q -- (Join-Path $root "docs") (Join-Path $stage "docs-site")
if ($LASTEXITCODE -ne 0) { throw "docs site failed (broken links?)" }
Copy-Item (Join-Path $root "README.md"), (Join-Path $root "CHANGELOG.md"), (Join-Path $root "LICENSE"), (Join-Path $root "THIRD-PARTY-NOTICES.md") $stage
foreach ($s in "HelloScreen", "HelloNeoRune", "EnemyRadar", "SettingsDemo", "GameUIDemo", "AssetInteropDemo", "TailcatDemo", "SoundDemo", "ModelDemo", "MapRoomDemo", "MoonGate", "NativeCombatDemo", "CrystalArena") {
    $dst = Join-Path $stage "samples/$s"
    New-Item -ItemType Directory -Force $dst | Out-Null
    Copy-Item (Join-Path $root "samples/$s/*.cs*") $dst
    foreach ($assets in @('Images', 'Sounds', 'Models', 'Layouts', 'Maps', 'Enemies', 'Levels', 'Translations')) {
        $folder = Join-Path $root "samples/$s/$assets"
        if (Test-Path $folder) { Copy-Item $folder $dst -Recurse }
    }
    $readme = Join-Path $root "samples/$s/README.md"
    if (Test-Path $readme) { Copy-Item $readme $dst }
    foreach ($project in Get-ChildItem -LiteralPath $dst -Filter '*.csproj') {
        $content = [IO.File]::ReadAllText($project.FullName)
        $content = [regex]::Replace($content, 'NeoRune.Sdk/[^"\s]+', "NeoRune.Sdk/$Version")
        [IO.File]::WriteAllText($project.FullName, $content)
    }
}

@"
NEORUNE $Version - C# modding SDK for Minecraft Dungeons II
=============================================================

NeoRune is installed with the .NET SDK from NuGet (nuget.org). This download
contains the documentation and sample mods.


REQUIREMENTS
------------

- Windows and the .NET 10 SDK: https://dotnet.microsoft.com/download
- Blueprint Loader in the game, to run the mods you make:
  https://www.nexusmods.com/minecraftdungeons2/mods/2


INSTALL
-------

Open a terminal (PowerShell or Command Prompt) and run:

    dotnet new install NeoRune.Templates
    dotnet tool install -g NeoRune.Tool


MAKE A MOD
----------

    dotnet new neorune-mod -n MyMod
    cd MyMod
    dotnet build

Close the game before building: the build installs the mod into Paks\~mods\MyMod.
Start the game, then read what your mod logged with:

    neorune log MyMod


SAMPLES
-------

Copy a folder from "samples" anywhere and run "dotnet build" inside it.

    HelloScreen    shows "NeoRune mod loaded" at the top of the main menu: start here
                   to check that your setup works
    HelloNeoRune   a tour of the language features (nothing shows in the game:
                   read it with: neorune log HelloNeoRune)
    EnemyRadar     logs nearby enemies (read it with: neorune log EnemyRadar)
    AssetInteropDemo  1.6 fixed assets, interface casts, structs/enums and base calls
    TailcatDemo    Star Party: NeoCat example (requires the separate NeoCat mod)
    ModelDemo      models/materials; SoundDemo demonstrates custom audio

  Experimental in 2.0 (they give warning NR0100; may change in 2.1):
    MoonGate          walk-in rooms with shared gates, played by your own hero
    NativeCombatDemo  Moon Forge: a fight against the game's own enemies as a
                      level goal (co-op through the separate NeoCat mod)
    MapRoomDemo       authored rooms cooked into native streaming levels
    CrystalArena      prototype encounter with a separate avatar

Mods that only log change nothing on screen. If a mod seems not to run, run
"neorune doctor" in its folder: it checks the game folder, Blueprint Loader
and the installed files, and says what to fix.


DOCUMENTATION
-------------

Open docs-site\index.html in a browser, or read the same pages as text in
the docs folder. Start with Getting Started, then Writing Mods.


UPDATING
--------

    dotnet new install NeoRune.Templates
    dotnet tool update -g NeoRune.Tool

and change the version in your mod's .csproj: <Project Sdk="NeoRune.Sdk/x.y.z">
"@ | Set-Content -Encoding ascii (Join-Path $stage "INSTALL.txt")

$zip = Join-Path $art "release/NeoRune-$Version.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path $stage -DestinationPath $zip
Write-Host "Built $zip"
