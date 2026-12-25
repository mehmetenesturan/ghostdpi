# Runs goodbyedpi-browser.exe for real and checks that --app-list tells programs apart.
# Needs administrator rights and internet, and loads the WinDivert driver: meant for CI.
# Do not run it while GhostDPI protection is on.
param([string]$BinDir = (Join-Path $PSScriptRoot '..\vendor\goodbyedpi\x86_64'))

$ErrorActionPreference = 'Stop'
$engine = Join-Path (Resolve-Path $BinDir).Path 'goodbyedpi-browser.exe'
if (Get-Service GhostDPI -ErrorAction SilentlyContinue | Where-Object Status -eq 'Running') { throw 'Turn GhostDPI protection off first' }

$work = Join-Path ([IO.Path]::GetTempPath()) ('ghostdpi-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work | Out-Null
$process = $null
try {
    # the same program under two names: only the name may make a difference
    $listed = Join-Path $work 'Listed-Browser.exe'
    $other = Join-Path $work 'some-game.exe'
    Copy-Item "$env:SystemRoot\System32\curl.exe" $listed
    Copy-Item "$env:SystemRoot\System32\curl.exe" $other
    Set-Content (Join-Path $work 'apps.txt') "# comment`r`n`r`nlisted-browser.exe`r`n" -Encoding ASCII
    Set-Content (Join-Path $work 'hosts.txt') 'blacklisted.invalid' -Encoding ASCII
    $log = Join-Path $work 'engine.log'

    # splitting only (no fake packets), so that the result does not depend on the network
    $process = Start-Process $engine -PassThru -NoNewWindow -RedirectStandardOutput $log -ArgumentList @(
        '-f', '2', '-e', '2', '--reverse-frag', '--dns-verb',
        '--blacklist', "`"$work\hosts.txt`"", '--app-list', "`"$work\apps.txt`"")
    Start-Sleep -Seconds 4
    if ($process.HasExited) { throw "engine exited with code $($process.ExitCode): $(Get-Content $log -Raw)" }

    $failures = @()
    foreach ($url in 'https://github.com/', 'https://www.microsoft.com/', 'http://example.com/') {
        foreach ($program in $listed, $other) {
            $name = [IO.Path]::GetFileName($program)
            $answer = (& $program -sS -o NUL --max-time 20 -w '%{http_code} %{local_port}' $url) -split ' '
            if ($answer[0] -notmatch '^[23]\d\d$') { $failures += "$name $url : HTTP $($answer[0])" }
            Start-Sleep -Milliseconds 300
            $expected = if ($program -eq $listed) { 'listed' } else { 'not listed' }
            $line = Get-Content $log | Where-Object { $_ -match "^\[APP\] local port $($answer[1]), pid [1-9]\d*: $expected$" }
            if (-not $line) { $failures += "$name $url : no '$expected' line for port $($answer[1])" }
            Write-Output "$name $url -> HTTP $($answer[0]), $expected"
        }
    }
    if ($failures) {
        Get-Content $log | Write-Output
        throw ("engine test failed:`n" + ($failures -join "`n"))
    }
    Write-Output 'OK: only the listed program is processed'
}
finally {
    if ($process -and -not $process.HasExited) { Stop-Process -Id $process.Id -Force; $process.WaitForExit(5000) | Out-Null }
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
