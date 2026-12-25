# Browser/WASM NeoCat library and two-player test. No native companion or legacy relay.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$art = Join-Path $root 'artifacts'
$output = Join-Path $art 'neocat-derp-test'
foreach ($name in @('NeoCat', 'TailcatDemo')) {
    & dotnet build (Join-Path $root "samples/$name") -p:NeoRuneInstall=false --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "$name build failed" }
    $target = Join-Path $output "Mods/$name"
    New-Item -ItemType Directory -Force $target | Out-Null
    Get-ChildItem -LiteralPath (Join-Path $root "samples/$name/bin/NeoRune/Pak") -File | Copy-Item -Destination $target
}
& python (Join-Path $root 'eng/bundle-neocat-web.py') (Join-Path $output 'Mods/NeoCat/Web')
if ($LASTEXITCODE -ne 0) { throw 'Browser bundle failed; run eng/build-neocat-runtime.py first' }
$notices = Join-Path $output 'Mods/NeoCat/Licenses'
New-Item -ItemType Directory -Force $notices | Out-Null
Copy-Item (Join-Path $root 'src/NeoCat.Web/licenses/*') $notices
@'
NEOCAT 0.2.1 - TWO-PLAYER DERP TEST

Both players need Blueprint Loader. No Native Loader, account, executable,
launcher or background script is needed. All runtime files live in ~mods.

With the game fully closed, copy BOTH folders inside Mods into:
Dungeons/Content/Paks/~mods/
Keep NeoCat/Web and all its files alongside NeoCat's pak files.
Move NeoCatWebProbe, NR11Net, NR14Two, NR17Probe, HatParty and older
NeoCat/TailcatDemo versions outside ~mods before installing this build.

Join the same co-op game normally. Connection details are exchanged via
ntfy automatically while connecting. It stops once DERP is ready, and
resumes only if reconnection is needed. Wait for BOTH PCs to show
"Tailcat connected". All gameplay data uses DERP; disconnected data waits.
The bootstrap topic is public, like the previous relay system.

F5: ping and round-trip time. Each player should try it.
F7: ten events; the friend's F10 log should show ten, each once.
F8: shared colour; both PCs should report the new colour.
F9: party round; both PCs should report the same round.
F10: show logs.
Then change level, wait for reconnection, and repeat F5 and F7.

Browser Tailcat uses DERP relays; this build does not promise direct P2P.
NeoCat is a shared API/library dependency for other multiplayer mods.
This is an experimental test build; integrated two-PC results are pending.
'@ | Set-Content -LiteralPath (Join-Path $output 'READ ME.txt') -Encoding utf8
Compress-Archive -Path (Join-Path $output '*') -DestinationPath (Join-Path $art 'NeoCat-DERP-test.zip') -Force
Write-Host "Built $(Join-Path $art 'NeoCat-DERP-test.zip')"
