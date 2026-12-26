# Runs goodbyedpi-browser.exe for real and checks that
#   - only the program in --app-list is processed,
#   - a processed connection fares no worse than with the original goodbyedpi.exe
#     (some servers do not accept split requests; that is not an error of --app-list).
# Needs administrator rights and internet, and loads the WinDivert driver: meant for CI.
# Do not run it while GhostDPI protection is on.
param([string]$BinDir = (Join-Path $PSScriptRoot '..\vendor\goodbyedpi\x86_64'))

$ErrorActionPreference = 'Stop'
$bin = (Resolve-Path $BinDir).Path
if (Get-Service GhostDPI -ErrorAction SilentlyContinue | Where-Object Status -eq 'Running') { throw 'Turn GhostDPI protection off first' }

$urls = 'https://github.com/', 'https://www.microsoft.com/', 'https://www.google.com/',
    'https://www.cloudflare.com/', 'https://www.wikipedia.org/', 'http://example.com/'
$methods = @(
    @('-f', '2', '-e', '2', '--reverse-frag'), # splitting only
    @('-5', '--set-ttl', '5')                  # the default method of GhostDPI
)

$work = Join-Path ([IO.Path]::GetTempPath()) ('ghostdpi-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work | Out-Null
# the same program under two names: only the name may make a difference
$listed = Join-Path $work 'Listed-Browser.exe'
$other = Join-Path $work 'some-game.exe'
Copy-Item "$env:SystemRoot\System32\curl.exe" $listed
Copy-Item "$env:SystemRoot\System32\curl.exe" $other
Set-Content (Join-Path $work 'apps.txt') "# comment`r`n`r`nlisted-browser.exe`r`n" -Encoding ASCII
Set-Content (Join-Path $work 'hosts.txt') 'blacklisted.invalid' -Encoding ASCII

$script:process = $null
function Start-Engine([string]$Exe, [string[]]$Arguments, [string]$Log) {
    $script:process = Start-Process (Join-Path $bin $Exe) -PassThru -NoNewWindow -RedirectStandardOutput $Log -ArgumentList $Arguments
    Start-Sleep -Seconds 4
    if ($script:process.HasExited) { throw "$Exe exited with code $($script:process.ExitCode): $(Get-Content $Log -Raw)" }
}
function Stop-Engine {
    if ($script:process -and -not $script:process.HasExited) {
        Stop-Process -Id $script:process.Id -Force
        $script:process.WaitForExit(5000) | Out-Null
        Start-Sleep -Seconds 1
    }
    $script:process = $null
}
# Up to three tries; returns Ok, the last HTTP code and the local ports used.
function Get-Page([string]$Program, [string]$Url) {
    $ports = @()
    for ($try = 1; $try -le 3; $try++) {
        $code, $port = (& $Program -s -o NUL --connect-timeout 8 --max-time 10 -w '%{http_code} %{local_port}' $Url) -split ' '
        $ports += $port
        if ($code -match '^[23]\d\d$') { break }
    }
    [pscustomobject]@{ Ok = ($code -match '^[23]\d\d$'); Code = $code; Ports = $ports }
}

$failures = @()
try {
    $direct = @{}
    foreach ($url in $urls) { $direct[$url] = Get-Page $other $url }

    foreach ($method in $methods) {
        $name = $method -join ' '
        Start-Engine 'goodbyedpi.exe' $method (Join-Path $work 'original.log')
        $original = @{}
        foreach ($url in $urls) { $original[$url] = Get-Page $listed $url }
        Stop-Engine

        $log = Join-Path $work 'browser.log'
        Start-Engine 'goodbyedpi-browser.exe' ($method + @('--dns-verb',
            '--blacklist', "`"$work\hosts.txt`"", '--app-list', "`"$work\apps.txt`"")) $log
        Write-Output "`n[$name]"
        foreach ($url in $urls) {
            $browser = Get-Page $listed $url
            $game = Get-Page $other $url
            Start-Sleep -Milliseconds 300
            $lines = @(Get-Content $log)
            foreach ($port in $browser.Ports) {
                if (-not ($lines -match "^\[APP\] local port $port, pid [1-9]\d*: listed$")) { $failures += "[$name] $url : listed program not recognized (port $port)" }
            }
            foreach ($port in $game.Ports) {
                if (-not ($lines -match "^\[APP\] local port $port, pid [1-9]\d*: not listed$")) { $failures += "[$name] $url : other program not told apart (port $port)" }
            }
            if ($direct[$url].Ok -and -not $game.Ok) { $failures += "[$name] $url : other program is affected (HTTP $($game.Code))" }
            if ($original[$url].Ok -and -not $browser.Ok) { $failures += "[$name] $url : works with goodbyedpi.exe but not with goodbyedpi-browser.exe" }
            Write-Output ('  {0,-30} direct {1}  goodbyedpi {2}  browser engine: listed {3}, other {4}' -f $url,
                $direct[$url].Code, $original[$url].Code, $browser.Code, $game.Code)
        }
        Stop-Engine
    }
}
finally {
    Stop-Engine
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
if ($failures) { throw ("engine test failed:`n" + ($failures -join "`n")) }
Write-Output "`nOK: only the listed program is processed, with the same result as the original engine"
