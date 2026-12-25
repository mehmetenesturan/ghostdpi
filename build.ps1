# GhostDPI build script
#   .\build.ps1                 build, test, fetch GoodbyeDPI, build the installer
#   .\build.ps1 -SkipTests      without tests
#   .\build.ps1 -SkipInstaller  app and tests only
# Output: src\GhostDpi\bin\Release\net48\GhostDPI.exe, dist\GhostDPI-Setup.exe
param([switch]$SkipInstaller, [switch]$SkipTests)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
$dotnet = if ($dotnet) { $dotnet.Source } else { Join-Path $env:ProgramFiles 'dotnet\dotnet.exe' }
if (-not (Test-Path $dotnet)) { throw '.NET SDK not found (winget install Microsoft.DotNet.SDK.10)' }

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = $props.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
Write-Output "GhostDPI $version"

# --- icon ---
$icon = Join-Path $root 'assets\ghostdpi.ico'
if (-not (Test-Path $icon)) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'scripts\gen-icon.ps1') -OutPath $icon
}

# --- build ---
& $dotnet build (Join-Path $root 'GhostDPI.sln') -c Release -nologo
if ($LASTEXITCODE -ne 0) { throw "build failed ($LASTEXITCODE)" }

# --- test ---
if (-not $SkipTests) {
    & $dotnet test (Join-Path $root 'GhostDPI.sln') -c Release --no-build -nologo --logger "trx;LogFileName=results.trx" --results-directory (Join-Path $root 'TestResults')
    if ($LASTEXITCODE -ne 0) { throw "tests failed ($LASTEXITCODE)" }
}

if ($SkipInstaller) { return }

# --- GoodbyeDPI binaries (pinned + hash-checked) ---
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'scripts\fetch-goodbyedpi.ps1')
if ($LASTEXITCODE -ne 0) { throw 'fetching GoodbyeDPI failed' }

# --- goodbyedpi-browser.exe (GoodbyeDPI + engine\, needs git and MinGW-w64 gcc) ---
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'scripts\build-engine.ps1')
if ($LASTEXITCODE -ne 0) { throw 'building goodbyedpi-browser.exe failed' }

# --- installer ---
$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found (winget install JRSoftware.InnoSetup)' }

& $iscc /Q "/DMyAppVersion=$version" (Join-Path $root 'installer\GhostDPI.iss')
if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)" }
$setup = Join-Path $root 'dist\GhostDPI-Setup.exe'
Write-Output ("OK: dist\GhostDPI-Setup.exe  SHA256 " + (Get-FileHash $setup -Algorithm SHA256).Hash)
