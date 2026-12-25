# Builds the unmodified, pinned upstream Native Loader (requires Visual Studio C++ tools).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root 'artifacts/native-loader'
$commit = '99e883baed7884dd2d1ec01cac0015bd542b2b47'
$archive = Join-Path $output 'source.tar.gz'
New-Item -ItemType Directory -Force $output | Out-Null
if (!(Test-Path -LiteralPath $archive)) {
    Invoke-WebRequest "https://api.github.com/repos/ewanhowell5195/MCD2-NativeLoader/tarball/$commit" -Headers @{ 'User-Agent'='NeoRune-build' } -OutFile $archive
}
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne '2C799364303D62995A71820F22D4631376DD33F7E6729CF5820F1FA6E87DD80F') { throw 'Native Loader source checksum mismatch' }
& tar -xf $archive -C $output
if ($LASTEXITCODE -ne 0) { throw 'Native Loader source extraction failed' }
$source = Join-Path $output 'ewanhowell5195-MCD2-NativeLoader-99e883b'
Push-Location $source
try {
    & cmd.exe /c build.bat
    if ($LASTEXITCODE -ne 0) { throw 'Native Loader build failed' }
} finally { Pop-Location }
$commit | Set-Content -LiteralPath (Join-Path $output 'source-commit.txt')
Write-Host "Built $(Join-Path $source 'winmm.dll')"
