$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& dotnet build (Join-Path $root 'samples/NeoCatWebProbe') -p:NeoRuneInstall=false --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Browser probe build failed' }
$output = Join-Path $root 'artifacts/neocat-web-probe'
$mod = Join-Path $output 'Mods/NeoCatWebProbe'
New-Item -ItemType Directory -Force $mod | Out-Null
Get-ChildItem -LiteralPath (Join-Path $root 'samples/NeoCatWebProbe/bin/NeoRune/Pak') -File | Copy-Item -Destination $mod
@'
NEOCAT LOADER-FREE BROWSER / TAILCAT PROBE

Needs Blueprint Loader only. No Native Loader, DLL, executable, account or
friend is needed. This is a diagnostic, not a finished transport.

With the game fully closed, install Mods/NeoCatWebProbe under
Dungeons/Content/Paks/~mods/.

Open the game and leave it at the menu or in a level for up to 90 seconds.
The invisible probe runs automatically, once per game session. It checks the
built-in browser, JavaScript round trip and WebAssembly, then loads the
official https://tailscale.github.io/tailcat/ browser demo and attempts a
small real Tailcat echo. Connection addresses are never put in the probe log.
Loading this runtime contacts Tailcat's official demo and relay services.

A toast reports completion. Read the results using:
  neorune log NeoCatWebProbe
The agent can read the saved log after the test. No co-op session is needed.

A pass would show that a loader-free Tailcat backend is feasible in this
game; it does not test the complete NeoCat transport or real two-PC latency.
Browser Tailcat currently uses DERP relays instead of direct peer-to-peer
connections. Production would bundle a pinned runtime, not load a live demo.

Remove NeoCatWebProbe after the test. It is separate from NeoCat and does not
replace its library, alter native loader files, or install a background task.
'@ | Set-Content -LiteralPath (Join-Path $output 'READ ME.txt') -Encoding utf8
Compress-Archive -Path (Join-Path $output '*') -DestinationPath (Join-Path $root 'artifacts/NeoCatWebProbe-test.zip') -Force
