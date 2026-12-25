#requires -Version 7.0
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $env:NUGET_PACKAGES = Join-Path $root 'artifacts/test-nuget'
    $stage = Join-Path $root 'artifacts/hosting-stage/Mods/NeoCat'
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    & python eng/build-neocat-game-transport.py --test
    if ($LASTEXITCODE) { throw 'UDP build/tests failed.' }
    & gcc -shared -O2 -Wall -Wextra -Werror -static-libgcc src/NeoRune.Multiplayer.Native/bootstrap.c src/NeoRune.Multiplayer.Native/world_host.c -luser32 -o (Join-Path $stage 'NeoCat.dll')
    if ($LASTEXITCODE) { throw 'Native bridge build failed.' }
    & dotnet publish src/NeoRune.Multiplayer/NeoRune.Multiplayer.csproj --no-restore -m:1 -nr:false -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $stage
    if ($LASTEXITCODE) { throw 'Companion publish failed.' }
    foreach ($mod in @('NeoCat', 'NeoCatHostingTest')) {
        & dotnet build "samples/$mod/$mod.csproj" -m:1 -nr:false -p:NeoRuneInstall=false -p:NeoCatNative=true -p:NuGetAudit=false
        if ($LASTEXITCODE) { throw "$mod build failed." }
    }
    Copy-Item -LiteralPath 'artifacts/tailcat/v0.7.0/tailcat.exe' -Destination $stage
    Copy-Item -LiteralPath 'artifacts/tailcat/v0.7.0/LICENSE' -Destination (Join-Path $stage 'TAILCAT-LICENSE.txt')
    Copy-Item -LiteralPath 'LICENSE' -Destination (Join-Path $stage 'NEORUNE-LICENSE.txt')
    Copy-Item -LiteralPath 'THIRD-PARTY-NOTICES.md' -Destination $stage
    Get-ChildItem -LiteralPath 'samples/NeoCat/bin/NeoRune/Pak' -File | Copy-Item -Destination $stage
    & python eng/test-neocat-native.py --dll (Join-Path $stage 'NeoCat.dll')
    if ($LASTEXITCODE) { throw 'Native helper lifetime test failed.' }
    & python eng/package-neocat-hosting.py
    if ($LASTEXITCODE) { throw 'Hosting archive verification failed.' }
}
finally { Pop-Location }
