# Builds goodbyedpi-browser.exe: GoodbyeDPI 0.2.3rc3 plus --app-list (engine\app-list.patch, engine\appfilter.c).
# Run scripts\fetch-goodbyedpi.ps1 first: the result is linked against the WinDivert.dll that GhostDPI ships.
# Needs git and MinGW-w64 gcc. Output: vendor\goodbyedpi\x86_64\goodbyedpi-browser.exe
param([string]$OutDir = (Join-Path $PSScriptRoot '..\vendor\goodbyedpi'))

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$repo = 'https://github.com/ValdikSS/GoodbyeDPI'
$commit = '8a0bef08bfca05be0d4dfb06509be6309efdc1e4' # tag 0.2.3rc3
$headerUrl = 'https://raw.githubusercontent.com/basil00/WinDivert/v2.2.0/include/windivert.h'
$headerHash = '5017A1768C1592FD664C0C2D3D2D30F81FAD4AB98D322B1914C6F0A33FCACDF9'

$engine = Join-Path (Split-Path $PSScriptRoot -Parent) 'engine'
$binDir = Join-Path (Resolve-Path $OutDir).Path 'x86_64'
$dll = Join-Path $binDir 'WinDivert.dll'
$target = Join-Path $binDir 'goodbyedpi-browser.exe'
if (-not (Test-Path $dll)) { throw "WinDivert.dll not found in $binDir (run fetch-goodbyedpi.ps1 first)" }

$gcc = Get-Command gcc -ErrorAction SilentlyContinue
$gccDir = if ($gcc) { Split-Path $gcc.Source -Parent } else {
    'C:\mingw64\bin', 'C:\msys64\ucrt64\bin', 'C:\msys64\mingw64\bin' |
        Where-Object { Test-Path (Join-Path $_ 'gcc.exe') } | Select-Object -First 1
}
if (-not $gccDir) { throw 'MinGW-w64 gcc not found' }
$env:PATH = "$gccDir;$env:PATH"

function Invoke-Tool([string]$Name, [string[]]$Arguments) {
    & $Name @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Name failed ($LASTEXITCODE)" }
}

$work = Join-Path ([IO.Path]::GetTempPath()) ('ghostdpi-engine-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work | Out-Null
Push-Location $work
try {
    # the commit id is the content hash; autocrlf off so that the patch applies
    Invoke-Tool git @('init', '-q', '.')
    Invoke-Tool git @('config', 'core.autocrlf', 'false')
    Invoke-Tool git @('fetch', '-q', '--depth', '1', $repo, $commit)
    Invoke-Tool git @('checkout', '-q', '--detach', $commit)
    Invoke-Tool git @('apply', (Join-Path $engine 'app-list.patch'))
    Copy-Item (Join-Path $engine 'appfilter.*') 'src'

    Invoke-WebRequest -UseBasicParsing -Uri $headerUrl -OutFile 'src\windivert.h'
    $actual = (Get-FileHash 'src\windivert.h' -Algorithm SHA256).Hash
    if ($actual -ne $headerHash) { throw "windivert.h hash mismatch: $actual" }

    Set-Location 'src'
    Invoke-Tool windres @('goodbyedpi-rc.rc', '-O', 'coff', '-o', 'goodbyedpi-rc.o')
    $sources = @(Get-ChildItem '*.c', 'utils\*.c' | ForEach-Object { Resolve-Path -Relative $_.FullName })
    Invoke-Tool gcc (@('-std=gnu99', '-O2', '-Wall', '-Wextra', '-Wno-unused-parameter', '-fstack-protector-strong', '-I.') +
        $sources + @('goodbyedpi-rc.o', $dll, '-lws2_32', '-liphlpapi', '-static', '-s',
        '-Wl,--dynamicbase,--nxcompat,--high-entropy-va', '-o', 'goodbyedpi-browser.exe'))
    Copy-Item 'goodbyedpi-browser.exe' $target -Force
}
finally {
    Pop-Location
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
Write-Output ("OK: goodbyedpi-browser.exe  SHA256 " + (Get-FileHash $target -Algorithm SHA256).Hash)
