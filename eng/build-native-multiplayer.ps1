param([switch]$RebuildCompanion)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$art = Join-Path $root "artifacts"
if ($RebuildCompanion -or !(Test-Path -LiteralPath (Join-Path $art "multiplayer-test/Multiplayer/NeoRune.Multiplayer.exe"))) {
    & (Join-Path $PSScriptRoot "build-multiplayer.ps1") -WithTestMod
}
$output = Join-Path $art "neocat-native-test"
$native = Join-Path $output "Mods/NeoCat"
$demo = Join-Path $output "Mods/TailcatDemo"
New-Item -ItemType Directory -Force $native, $demo | Out-Null
& gcc -shared -O2 -Wall -Wextra -Werror -static-libgcc (Join-Path $root "src/NeoRune.Multiplayer.Native/bootstrap.c") (Join-Path $root "src/NeoRune.Multiplayer.Native/world_host.c") -luser32 -o (Join-Path $native "NeoCat.dll")
if ($LASTEXITCODE -ne 0) { throw "Native multiplayer bootstrap build failed" }
& python (Join-Path $PSScriptRoot 'build-neocat-game-transport.py')
if ($LASTEXITCODE -ne 0) { throw 'Native game UDP adapter build failed' }
Copy-Item -LiteralPath (Join-Path $art 'hosting-stage/Mods/NeoCat/NeoCat.GameTransport.exe') -Destination $native
Copy-Item -LiteralPath (Join-Path $art 'hosting-stage/Mods/NeoCat/Licenses') -Destination $native -Recurse -Force
foreach ($name in @("NeoRune.Multiplayer.exe", "tailcat.exe", "NEORUNE-LICENSE.txt", "TAILCAT-LICENSE.txt", "THIRD-PARTY-NOTICES.md")) {
    Copy-Item -LiteralPath (Join-Path $art "multiplayer-test/Multiplayer/$name") -Destination $native
}
& dotnet build (Join-Path $root 'samples/TailcatDemo') -p:NeoRuneInstall=false --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'TailcatDemo build failed' }
Get-ChildItem -LiteralPath (Join-Path $root 'samples/TailcatDemo/bin/NeoRune/Pak') -File | Copy-Item -Destination $demo
& dotnet build (Join-Path $root "samples/NeoCat") -p:NeoRuneInstall=false -p:NeoCatNative=true --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "NeoCat shared library build failed" }
Get-ChildItem -LiteralPath (Join-Path $root "samples/NeoCat/bin/NeoRune/Pak") -File | Copy-Item -Destination $native
$loaderSource = Join-Path $art 'native-loader/ewanhowell5195-MCD2-NativeLoader-99e883b/winmm.dll'
if (!(Test-Path -LiteralPath $loaderSource)) { throw 'Build pinned Native Loader first: eng/build-native-loader.ps1' }
$loaderOut = Join-Path $output 'NativeLoader'
New-Item -ItemType Directory -Force $loaderOut | Out-Null
Copy-Item -LiteralPath $loaderSource -Destination $loaderOut
Copy-Item -LiteralPath (Join-Path $art 'native-loader/source-commit.txt') -Destination $loaderOut
"Built from https://github.com/ewanhowell5195/MCD2-NativeLoader (pinned commit in source-commit.txt). Author: ewanhowell5195. Build: upstream build.bat, unmodified." | Set-Content -LiteralPath (Join-Path $loaderOut 'SOURCE.txt')
@'
NEOCAT 0.4.0 SOURCE: NATIVE LOW-LATENCY TEST (Windows x64)

Needs Blueprint Loader AND Native Loader installed on each PC.
Native Loader: https://www.nexusmods.com/minecraftdungeons2/mods/98
Author/source: https://github.com/ewanhowell5195/MCD2-NativeLoader
Install its winmm.dll next to Dungeons-Win64-Shipping.exe (Win64 on Steam,
WinGDK on Minecraft Launcher). A source-built copy is included in NativeLoader.
Both players must install it, unless they already have Native Loader installed.

With the game fully closed, put both folders from Mods into:
Dungeons/Content/Paks/~mods/

NeoCat contains the public API, sessions, protocol, native DLL and entire transport. The game
loads the DLL through Native Loader, which starts the transport silently from
that same folder. Closing the game closes the transport and its Tailcat
processes. No manually launched file, Windows startup entry, service, scheduled
task or background script waiting for the game is needed.

Other NeoRune mods require NeoCat>=0.4.0 and use Net.Start/Share/Send as a thin
client API. Their packages do not contain a copy of NeoCat's transport.
Blueprint callers can use /Game/Mods/NeoCat/API.API_C (API version 1).

Move old NR11Net, NR14Two, NR17Probe and HatParty test folders outside ~mods
for this test, because their keys overlap. Keep Blueprint Loader installed.
Both players join the same co-op game. Wait for 'Tailcat connected' on both
PCs; ntfy exchanges connection details only, then stops.
STAR PARTY: glowing crystals orbit each player (cosmetic, no collision).
F6 shared starburst; F8 crystal colour; F9 orbit/disco party theme.
F5 ping; F7 ten events (each once in F10 log) plus a visual pulse.
F10 opens logs. Effects use fixed reusable objects, not unbounded spawns.
Then change levels and repeat. Do not run the older manual companion at the
same time: it uses the same local ports.

The whole roster needs this preview and its native dependency to switch to
Tailcat. Application data never falls back to ntfy; it waits for native Tailcat.
Native Tailcat attempts direct UDP automatically and can use DERP if direct
connectivity is unavailable. No browser transport is loaded by this build.
Messages send immediately; receivers wait for data instead of repeatedly
polling. The game pumps queues each frame. A 50 ms internet RTT is a target,
not a guarantee. Test F5 repeatedly after the connection has warmed up.
Native startup/lifetime and real Tailcat traffic are tested outside the game;
co-op bootstrap, 19-103 ms RTT, shared values, state and Star Party effects
have been verified in game. Level-travel/rejoin remains a follow-up check.
'@ | Set-Content -LiteralPath (Join-Path $output "READ ME.txt") -Encoding utf8
Compress-Archive -Path (Join-Path $output "*") -DestinationPath (Join-Path $art "NeoCat-native-test.zip") -Force
Write-Host "Built $(Join-Path $art 'NeoCat-native-test.zip')"
& python (Join-Path $root 'eng/package-neocat-release.py')
if ($LASTEXITCODE -ne 0) { throw 'Library-only packaging failed' }
