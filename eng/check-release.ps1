# The release gate: run this before publishing. It stops at the first failure.
#   powershell -ExecutionPolicy Bypass -File eng/check-release.ps1 [-Version 2.0.0] [-SkipBuild]
#
#  1. eng/release.ps1: the NuGet packages and the Nexus zip (and the SDK staging the tests use)
#  2. the regression tests
#  3. the API reference is up to date with the SDK's doc comments
#  4. the Nexus zip holds no executables or scripts
#  5. every sample in the zip builds against the new packages, as a modder would build it
#  6. a fresh "dotnet new neorune-mod" builds
# Steps 5 and 6 use a private NuGet cache and template folder under artifacts\check, so nothing a modder (or you)
# has installed is used or changed, and nothing is installed into the game.
param(
    [string]$Version = "2.0.0",
    [switch]$SkipBuild
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$art = Join-Path $root "artifacts"
$work = Join-Path $art "check"
$failures = New-Object System.Collections.Generic.List[string]

function Step($name) { Write-Host ""; Write-Host "== $name" -ForegroundColor Cyan }
function Run($exe, [string[]]$arguments) {
    & $exe @arguments | Out-Host
    return $LASTEXITCODE -eq 0
}
# A command that runs while the script goes on. Finish waits for it, prints its output and returns whether it succeeded.
function Start-Run($exe, [string[]]$arguments, $log) {
    $quoted = $arguments | ForEach-Object { if ($_ -match '\s') { "`"$_`"" } else { $_ } }
    $process = Start-Process $exe -ArgumentList $quoted -NoNewWindow -PassThru -RedirectStandardOutput $log -RedirectStandardError "$log.err"
    $null = $process.Handle   # without this, ExitCode stays empty in Windows PowerShell
    return [pscustomobject]@{ Process = $process; Log = $log }
}
function Finish($run) {
    $run.Process.WaitForExit()
    Get-Content $run.Log, "$($run.Log).err" | Out-Host
    return $run.Process.ExitCode -eq 0
}

Step "1. Packages and Nexus zip ($Version)"
if (-not $SkipBuild) {
    & powershell -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "release.ps1") -Version $Version
    if ($LASTEXITCODE -ne 0) { throw "release.ps1 failed" }
}
$packages = Join-Path $art "packages"
foreach ($id in "NeoRune.Sdk", "NeoRune.Tool", "NeoRune.Templates") {
    if (-not (Test-Path (Join-Path $packages "$id.$Version.nupkg"))) { throw "$id.$Version.nupkg is missing from $packages" }
}
$zip = Join-Path $art "release/NeoRune-$Version.zip"
if (-not (Test-Path $zip)) { throw "$zip is missing" }

# The tests run next to steps 3 to 6, which don't touch what they use; their result comes at the end.
$logs = Join-Path $art "check-logs"
if (Test-Path $logs) { Remove-Item -Recurse -Force $logs }
New-Item -ItemType Directory -Force $logs | Out-Null
$tests = Start-Run dotnet @("test", (Join-Path $root "tests/NeoRune.Tests"), "--nologo", "-v", "q") (Join-Path $logs "tests.log")

Step "3. API reference"
$apiDocs = Join-Path $work "api-reference.md"
New-Item -ItemType Directory -Force $work | Out-Null
Push-Location $root
try { $ok = Run dotnet @((Join-Path $art "sdk/tools/neorune.dll"), "apidocs", "--out", $apiDocs) } finally { Pop-Location }
if (-not $ok) { $failures.Add("neorune apidocs") }
elseif ([IO.File]::ReadAllText($apiDocs).Replace("`r`n", "`n") -ne [IO.File]::ReadAllText((Join-Path $root "docs/api-reference.md")).Replace("`r`n", "`n")) {
    Write-Host "docs/api-reference.md is out of date: run 'neorune apidocs' from the repository root (or copy $apiDocs)." -ForegroundColor Yellow
    $failures.Add("API reference out of date")
}
else { Write-Host "Up to date." }

Step "4. Nexus zip contents"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try { $bad = $archive.Entries | Where-Object { $_.FullName -match '\.(exe|dll|ps1|bat|cmd|nupkg)$' -or $_.FullName -match '(^|/)(bin|obj)/' } | ForEach-Object { $_.FullName } }
finally { $archive.Dispose() }
if ($bad) { Write-Host ("Not allowed in the Nexus zip:`n  " + ($bad -join "`n  ")) -ForegroundColor Yellow; $failures.Add("zip contents") }
else { Write-Host "No executables, scripts or build output." }

# A private NuGet setup: only the packages just built, plus nuget.org for everything else.
if (Test-Path $work) { Get-ChildItem $work -Exclude "api-reference.md" | Remove-Item -Recurse -Force }
$env:NUGET_PACKAGES = Join-Path $work "nuget-cache"
$nugetConfig = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="NeoRune (just built)" value="$packages" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
"@
[IO.File]::WriteAllText((Join-Path $work "nuget.config"), $nugetConfig)

Step "5. Samples from the Nexus zip"
$unzipped = Join-Path $work "zip"
Expand-Archive -Path $zip -DestinationPath $unzipped
# The first sample fills the private NuGet cache; the rest build four at a time.
$builds = New-Object System.Collections.Generic.List[object]
foreach ($sample in Get-ChildItem (Join-Path $unzipped "NeoRune/samples") -Directory) {
    $project = Get-ChildItem $sample.FullName -Filter *.csproj | Select-Object -First 1
    if (-not $project) { $failures.Add("sample $($sample.Name): no project"); continue }
    if ((Get-Content $project.FullName -Raw) -notmatch "NeoRune\.Sdk/$([regex]::Escape($Version))`"") { $failures.Add("sample $($sample.Name): not on NeoRune.Sdk/$Version"); continue }
    while (@($builds | Where-Object { -not $_.Run.Process.HasExited }).Count -ge 4) { Start-Sleep -Milliseconds 200 }
    $run = Start-Run dotnet @("build", $project.FullName, "-p:NeoRuneInstall=false", "-p:NeoRuneCheckGameBuild=false", "--nologo", "-v", "q") (Join-Path $logs "$($sample.Name).log")
    if ($builds.Count -eq 0) { $run.Process.WaitForExit() }
    $builds.Add([pscustomobject]@{ Name = $sample.Name; Run = $run })
}
foreach ($build in $builds) {
    Write-Host "-- $($build.Name)"
    if (-not (Finish $build.Run)) { $failures.Add("sample $($build.Name)") }
}

Step "6. A new mod from the template"
$hive = Join-Path $work "templates"
$newMod = Join-Path $work "new/SmokeMod"
if (-not (Run dotnet @("new", "install", (Join-Path $packages "NeoRune.Templates.$Version.nupkg"), "--debug:custom-hive", $hive))) { $failures.Add("template install") }
elseif (-not (Run dotnet @("new", "neorune-mod", "-n", "SmokeMod", "-o", $newMod, "--debug:custom-hive", $hive))) { $failures.Add("dotnet new neorune-mod") }
else {
    if ((Get-Content (Join-Path $newMod "SmokeMod.csproj") -Raw) -notmatch "NeoRune\.Sdk/$([regex]::Escape($Version))`"") { $failures.Add("template doesn't use NeoRune.Sdk/$Version") }
    if (-not (Run dotnet @("build", $newMod, "-p:NeoRuneInstall=false", "-p:NeoRuneCheckGameBuild=false", "--nologo", "-v", "q"))) { $failures.Add("new mod build") }
}
Remove-Item Env:NUGET_PACKAGES

Step "2. Regression tests"
if (-not (Finish $tests)) { $failures.Add("regression tests") }

Write-Host ""
if ($failures.Count -gt 0) {
    Write-Host "RELEASE CHECK FAILED ($($failures.Count)):" -ForegroundColor Red
    foreach ($f in $failures) { Write-Host "  - $f" -ForegroundColor Red }
    exit 1
}
Write-Host "Release check passed for $Version. Next: the smoke test in the game (docs/publishing-on-nexus.md, step 2)." -ForegroundColor Green
