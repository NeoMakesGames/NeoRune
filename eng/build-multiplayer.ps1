param([switch]$WithTestMod)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$art = Join-Path $root "artifacts"
$download = Join-Path $art "tailcat"
$tailcat = Join-Path $download "v0.7.0"
$output = Join-Path $art "multiplayer-test"
$companion = Join-Path $output "Multiplayer"
New-Item -ItemType Directory -Force $download, $tailcat, $companion | Out-Null

# A pinned official archive, checked before extraction. Never silently update the CLI protocol.
$zip = Join-Path $download "tailcat-0.7.0.zip"
$sha256 = "f04cac07e3bf6c700b0b543df0d3315a3b312cd5a05ee76714e1cc848e9b2dff"
if (!(Test-Path $zip)) {
    Invoke-WebRequest "https://github.com/tailscale/tailcat/releases/download/v0.7.0/tailcat_0.7.0_windows_amd64.zip" -OutFile $zip
}
if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant() -ne $sha256) { throw "Tailcat archive checksum mismatch" }
Expand-Archive -LiteralPath $zip -DestinationPath $tailcat -Force
& dotnet publish (Join-Path $root "src/NeoRune.Multiplayer") -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $companion --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Companion publish failed" }
Copy-Item -LiteralPath (Join-Path $tailcat "tailcat.exe") -Destination $companion
Copy-Item -LiteralPath (Join-Path $tailcat "LICENSE") -Destination (Join-Path $companion "TAILCAT-LICENSE.txt")
Copy-Item -LiteralPath (Join-Path $root "THIRD-PARTY-NOTICES.md") -Destination $companion
Copy-Item -LiteralPath (Join-Path $root "LICENSE") -Destination (Join-Path $companion "NEORUNE-LICENSE.txt")
@'
@echo off
cd /d "%~dp0"
NeoRune.Multiplayer.exe
pause
'@ | Set-Content -LiteralPath (Join-Path $companion "Start Multiplayer.cmd") -Encoding ascii

if ($WithTestMod) {
    & dotnet build (Join-Path $root "samples/TailcatDemo") -p:NeoRuneInstall=false --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Test mod build failed (build the SDK with eng/build.ps1 first)" }
    $modOut = Join-Path $output "Mods/TailcatDemo"
    New-Item -ItemType Directory -Force $modOut | Out-Null
    Get-ChildItem -LiteralPath (Join-Path $root "samples/TailcatDemo/bin/NeoRune/Pak") -File | Where-Object { $_.Extension -in @(".pak", ".utoc", ".ucas") -or $_.Name.EndsWith('.neorune.json') } | Copy-Item -Destination $modOut
}
@'
NEORUNE TAILCAT MULTIPLAYER TEST (Windows x64)

Both players use this same package. No account or pasted address is required.

1. With the GAME FULLY CLOSED, put the TailcatDemo folder from Mods into:
   Dungeons/Content/Paks/~mods/
   Move the old NR11Net, NR14Two, NR17Probe and HatParty test folders outside
   ~mods for this test: their keys overlap. Keep Blueprint Loader installed.
2. Open Multiplayer/Start Multiplayer.cmd on EACH PC. Leave it running.
3. Start the game and join the same co-op session. Wait for 'Tailcat connected'
   on BOTH PCs. Initial in-game address exchange may take a few minutes.
4. F5: ping (round trip in milliseconds). F7: send 10 events (F10 shows the log;
   each should appear once, no DUPLICATE warnings). F8: shared colour.
   F9: party round. Then change level and repeat. Restart one companion and
   check that it reconnects automatically. No addresses should appear in logs.

If Tailcat cannot connect, the test uses the old public ntfy relay instead;
it will say so and messages will be slower. Do not send private information.
Every player in the game roster must run the companion and this mod for the
current preview to switch the whole party to Tailcat.

The local smoke test verifies real Tailcat traffic between two programs on one
PC. It does not verify this build's automatic exchange inside your game or
latency between different homes. Those need the co-op test above.

Close the companion window after playing. The companion exits its own Tailcat
processes on a normal shutdown. The archive includes Tailcat v0.7.0 and its
license. No game files have been changed by building this package.
'@ | Set-Content -LiteralPath (Join-Path $output "READ ME.txt") -Encoding utf8
Compress-Archive -Path (Join-Path $output "*") -DestinationPath (Join-Path $art "NeoRune-Tailcat-test.zip") -Force
Write-Host "Built $(Join-Path $art 'NeoRune-Tailcat-test.zip')"
