# GhostDPI build script
# 1) Generates assets\ghostdpi.ico if missing
# 2) Compiles src\*.cs -> bin\GhostDPI.exe (csc, .NET Framework 4.x)
# 3) Builds installer\GhostDPI.iss -> dist\GhostDPI-Setup.exe (if Inno Setup is installed)
param([switch]$SkipInstaller)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

# --- icon ---
$icon = Join-Path $root 'assets\ghostdpi.ico'
if (-not (Test-Path $icon)) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'scripts\gen-icon.ps1')
}

# --- exe ---
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw ".NET Framework csc.exe not found: $csc" }

$binDir = Join-Path $root 'bin'
if (-not (Test-Path $binDir)) { New-Item -ItemType Directory $binDir | Out-Null }

$sources = Get-ChildItem (Join-Path $root 'src') -Filter '*.cs' | ForEach-Object { $_.FullName }
$outArg = '/out:' + (Join-Path $binDir 'GhostDPI.exe')
$manifestArg = '/win32manifest:' + (Join-Path $root 'src\app.manifest')
$iconArg = '/win32icon:' + $icon
& $csc /nologo /target:winexe /codepage:65001 $outArg $manifestArg $iconArg /r:System.ServiceProcess.dll $sources
if ($LASTEXITCODE -ne 0) { throw "csc build failed ($LASTEXITCODE)" }
Write-Output "OK: bin\GhostDPI.exe"

# --- installer ---
if ($SkipInstaller) { return }

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles(x86)\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) {
    Write-Warning 'Inno Setup not found, installer step skipped. (winget install JRSoftware.InnoSetup)'
    return
}

& $iscc /Q (Join-Path $root 'installer\GhostDPI.iss')
if ($LASTEXITCODE -ne 0) { throw "ISCC build failed ($LASTEXITCODE)" }
Write-Output "OK: dist\GhostDPI-Setup.exe"
