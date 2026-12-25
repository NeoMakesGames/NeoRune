# Builds the NeoRune SDK package into artifacts/packages.
#   powershell -ExecutionPolicy Bypass -File eng/build.ps1 [-Api data/api/<build>.json.gz] [-Version 2.0.0]
param(
    [string]$Api = "",
    [string]$Version = "2.0.0"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$art = Join-Path $root "artifacts"
$staging = Join-Path $art "sdk"

function Run($exe, [string[]]$arguments) {
    & $exe @arguments
    if ($LASTEXITCODE -ne 0) { throw "$exe $($arguments -join ' ') failed ($LASTEXITCODE)" }
}

if ($Api -eq "") {
    $Api = (Get-ChildItem (Join-Path $root "data/api") -Filter *.json.gz | Sort-Object Name | Select-Object -Last 1).FullName
}
Write-Host "API snapshot: $Api"

if (Test-Path $staging) { Remove-Item -Recurse -Force $staging }
New-Item -ItemType Directory -Force (Join-Path $staging "tools"), (Join-Path $staging "ref") | Out-Null

# 1. Compiler tool
Run dotnet @("publish", (Join-Path $root "src/NeoRune.Cli/NeoRune.Cli.csproj"), "-c", "Release", "-o", (Join-Path $staging "tools"), "-p:NeoRuneVersion=$Version", "--nologo", "-v", "q")
# (the publish output already contains retoc/repak under tools\tools; the SDK expects them next to neorune.dll)
Get-ChildItem -LiteralPath (Join-Path $root 'tools') -File | Where-Object { $_.Name -notlike 'oo2core_*_win64.dll' } | Copy-Item -Destination (Join-Path $staging 'tools')

# 2. Abstractions + game bindings
Run dotnet @("build", (Join-Path $root "src/NeoRune.Abstractions/NeoRune.Abstractions.csproj"), "-c", "Release", "--nologo", "-v", "q")
$bindings = Join-Path $art "bindings"
Run dotnet @((Join-Path $staging "tools/neorune.dll"), "bindings", "--api", $Api, "--out", $bindings, "--abstractions", (Join-Path $root "src/NeoRune.Abstractions/NeoRune.Abstractions.csproj"))
Run dotnet @("build", (Join-Path $bindings "NeoRune.Game.csproj"), "-c", "Release", "--nologo", "-v", "q")
$absOut = Join-Path $root "src/NeoRune.Abstractions/bin/Release/netstandard2.0"
Copy-Item (Join-Path $absOut "NeoRune.Abstractions.dll"), (Join-Path $absOut "NeoRune.Abstractions.xml") (Join-Path $staging "ref")
Copy-Item (Join-Path $bindings "bin/Release/netstandard2.0/NeoRune.Game.dll") (Join-Path $staging "ref")
# The game build the bindings came from: builds compare it with the installed game (NR0003), neorune doctor reports it.
Copy-Item (Join-Path $bindings "NeoRune.Game.json") (Join-Path $staging "ref")

# Editor-time rules
New-Item -ItemType Directory -Force (Join-Path $staging "analyzers") | Out-Null
Run dotnet @("build", (Join-Path $root "src/NeoRune.Analyzers/NeoRune.Analyzers.csproj"), "-c", "Release", "--nologo", "-v", "q")
Copy-Item (Join-Path $root "src/NeoRune.Analyzers/bin/Release/netstandard2.0/NeoRune.Analyzers.dll") (Join-Path $staging "analyzers")

# 3. Package
# Files that name the SDK version for users: the template's default (what "dotnet new neorune-mod" writes) and the
# SDK package README. Stamped here so a release can't ship an older version number, and put back afterwards so a
# build doesn't leave changes in files git tracks.
$stamps = @{
    (Join-Path $root "templates/NeoRune.Templates/content/neorune-mod/.template.config/template.json") = '("defaultValue": ")\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?(")'
    (Join-Path $root "eng/package-readmes/NeoRune.Sdk.md") = '(NeoRune\.Sdk/)\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?()'
}
$originals = @{}
try {
    foreach ($file in $stamps.Keys) {
        $text = [IO.File]::ReadAllText($file)
        $originals[$file] = $text
        $stamped = [regex]::Replace($text, $stamps[$file], "`${1}$Version`${2}")
        # Every version mention must now be exactly $Version (an earlier stamp once appended "-preview.1" on every build).
        $found = [regex]::Matches($stamped, $stamps[$file]) | ForEach-Object { $_.Value }
        if (-not $found) { throw "$file names no SDK version to stamp" }
        foreach ($match in $found) { if (-not $match.Contains("$Version") -or $match -match ([regex]::Escape($Version) + '-')) { throw "$file was stamped wrongly: $match" } }
        if ($stamped -ne $text) { [IO.File]::WriteAllText($file, $stamped) }
    }
    Run dotnet @("pack", (Join-Path $root "sdk/NeoRune.Sdk/NeoRune.Sdk.csproj"), "-c", "Release", "-o", (Join-Path $art "packages"), "-p:NeoRuneVersion=$Version", "--nologo", "-v", "q")

    Run dotnet @("pack", (Join-Path $root "src/NeoRune.Cli/NeoRune.Cli.csproj"), "-c", "Release", "-o", (Join-Path $art "packages"), "-p:NeoRuneVersion=$Version", "--nologo", "-v", "q")
    Run dotnet @("pack", (Join-Path $root "templates/NeoRune.Templates/NeoRune.Templates.csproj"), "-c", "Release", "-o", (Join-Path $art "packages"), "-p:NeoRuneVersion=$Version", "--nologo", "-v", "q")
}
finally {
    foreach ($file in $originals.Keys) {
        if ([IO.File]::ReadAllText($file) -ne $originals[$file]) { [IO.File]::WriteAllText($file, $originals[$file]) }
    }
}

# NuGet caches SDK packages by version: drop the cached copy so local rebuilds are picked up.
$cache = Join-Path $env:USERPROFILE ".nuget/packages/neorune.sdk/$Version"
if (Test-Path $cache) { Remove-Item -Recurse -Force $cache }
Write-Host "Built $(Join-Path $art "packages")\NeoRune.Sdk.$Version.nupkg"
