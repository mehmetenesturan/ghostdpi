# Downloads the pinned GoodbyeDPI-Turkey package and verifies every file it ships.
# Output: vendor\goodbyedpi\x86_64\{goodbyedpi.exe,WinDivert.dll,WinDivert64.sys}, vendor\goodbyedpi\licenses\*
# The hashes below are the exact binaries GhostDPI v3.0 shipped.
param([string]$OutDir = (Join-Path $PSScriptRoot '..\vendor\goodbyedpi'))

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$url = 'https://github.com/cagritaskn/GoodbyeDPI-Turkey/releases/download/release-0.2.3rc3-turkey/goodbyedpi-0.2.3rc3-turkey.zip'
$zipHash = 'B1F93B2E9434D93C5321275C4A3D0A87F3B822C552ECEABDBEB1610C879E1863'
$expected = @{
    'x86_64\goodbyedpi.exe'  = '8D412B094BB9C137FF25BA9A794D1122ECC84BB776DEBFF6C249723A13CC31CD'
    'x86_64\WinDivert.dll'   = '6110BFA44667405179C3E15E12AF1B62037E447ED59B054B19042032995E6C7E'
    'x86_64\WinDivert64.sys' = 'E69B5BA3F0CD6CFB2983E442636E7F0B342B61B15264B0328317D4559C82CF50'
}

function Test-Vendor {
    foreach ($entry in $expected.GetEnumerator()) {
        $path = Join-Path $OutDir $entry.Key
        if (-not (Test-Path $path)) { return $false }
        if ((Get-FileHash $path -Algorithm SHA256).Hash -ne $entry.Value) { return $false }
    }
    return (Test-Path (Join-Path $OutDir 'licenses'))
}

if (Test-Vendor) {
    Write-Output "OK: vendor already present and verified ($OutDir)"
    return
}

$work = Join-Path ([IO.Path]::GetTempPath()) ('ghostdpi-vendor-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work | Out-Null
try {
    $zip = Join-Path $work 'goodbyedpi.zip'
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $zip
    $actual = (Get-FileHash $zip -Algorithm SHA256).Hash
    if ($actual -ne $zipHash) { throw "GoodbyeDPI package hash mismatch: $actual" }

    $extract = Join-Path $work 'x'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $extract)

    if (Test-Path $OutDir) { Remove-Item -Recurse -Force $OutDir }
    New-Item -ItemType Directory -Force (Join-Path $OutDir 'x86_64') | Out-Null
    foreach ($entry in $expected.GetEnumerator()) {
        Copy-Item (Join-Path $extract $entry.Key) (Join-Path $OutDir $entry.Key)
    }
    Copy-Item -Recurse (Join-Path $extract 'licenses') (Join-Path $OutDir 'licenses')

    if (-not (Test-Vendor)) { throw 'GoodbyeDPI binaries do not match the pinned hashes' }
    Write-Output "OK: GoodbyeDPI 0.2.3rc3-turkey verified -> $OutDir"
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
