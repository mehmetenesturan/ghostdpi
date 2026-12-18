@echo off
rem ============================================================================
rem  GhostDPI - Temiz Kurulum
rem
rem  Ne yapar:
rem    1. Eski GoodbyeDPI'i tamamen kaldirir (servis, WinDivert surucusu,
rem       baslangic kayitlari, goodbyedpi klasorleri).
rem    2. Onceden kurulmus bir GhostDPI varsa onu da ayarlariyla birlikte kaldirir.
rem    3. GhostDPI-Setup.exe ile GhostDPI'i sifirdan kurar ve paneli acar.
rem
rem  Kullanim:
rem    Bu dosyayi GhostDPI-Setup.exe ile ayni klasore koy (Indirilenler de olur)
rem    ve cift tikla. Once ne buldugunu gosterir, onay vermeden hicbir sey silmez.
rem
rem    Sadece ne bulundugunu gormek icin:  GhostDPI-Temiz-Kurulum.cmd /test
rem ============================================================================
setlocal
title GhostDPI - Temiz Kurulum
set "GDPI_SELF=%~f0"
set "GDPI_DRYRUN="
if /i "%~1"=="/test" set "GDPI_DRYRUN=1"

rem 32 bit bir programdan acilsa bile 64 bit PowerShell kullan.
set "PSEXE=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if exist "%SystemRoot%\Sysnative\WindowsPowerShell\v1.0\powershell.exe" set "PSEXE=%SystemRoot%\Sysnative\WindowsPowerShell\v1.0\powershell.exe"

if defined GDPI_DRYRUN goto run

rem Yonetici degilsek kendimizi yonetici olarak yeniden baslat.
whoami /groups | findstr /c:"S-1-16-12288" /c:"S-1-16-16384" >nul 2>&1
if not errorlevel 1 goto run
if /i "%~1"=="/elevated" goto noadmin
echo Yonetici izni isteniyor, acilan pencerede "Evet" de...
"%PSEXE%" -NoProfile -Command "Start-Process -FilePath $env:GDPI_SELF -ArgumentList '/elevated' -Verb RunAs"
if errorlevel 1 goto noadmin
exit /b 0

:noadmin
echo.
echo Yonetici izni alinamadi, hicbir islem yapilmadi.
echo Dosyaya sag tiklayip "Yonetici olarak calistir" secerek tekrar dene.
echo.
pause
exit /b 1

:run
"%PSEXE%" -NoProfile -ExecutionPolicy Bypass -Command "$t=[IO.File]::ReadAllText($env:GDPI_SELF,[Text.Encoding]::UTF8); iex $t.Substring($t.IndexOf('#PS'+'BEGIN#'))"
set "RC=%errorlevel%"
echo.
pause
exit /b %RC%

#PSBEGIN#
# ----------------------------------------------------------------------------
#  Buradan sonrası PowerShell. Yukarıdaki .cmd başlığı bu bölümü okuyup çalıştırır.
# ----------------------------------------------------------------------------
$ErrorActionPreference = 'Continue'
$ProgressPreference    = 'SilentlyContinue'
# Türkçe Windows'ta büyük/küçük harf eşleşmesi I/ı kuralına takılır ("DPI" ile "dpi" eşleşmez).
[Threading.Thread]::CurrentThread.CurrentCulture = [Globalization.CultureInfo]::InvariantCulture

$DryRun   = ($env:GDPI_DRYRUN -eq '1')
$SelfDir  = [IO.Path]::GetDirectoryName($env:GDPI_SELF)
$AnyRx    = 'goodbye[\s._-]*dpi|ghostdpi'    # görev / başlangıç kaydı eşleşmesi
$DirRx    = 'goodbye[\s._-]*dpi'             # tümüyle silinebilecek klasör adı
$SvcRoot  = 'HKLM:\SYSTEM\CurrentControlSet\Services'
$GhostKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{7F3A9C41-5D2B-4E8F-9A17-C6B0D4E52A88}_is1'
$LogFile  = Join-Path $SelfDir 'GhostDPI-Temiz-Kurulum.log'
$Warnings = New-Object System.Collections.ArrayList
$Flags    = @{ Reboot = $false }

# ------------------------------- yardımcılar --------------------------------

function Step([string]$Text) { Write-Host ''; Write-Host "== $Text" -ForegroundColor Cyan }
function Ok([string]$Text)   { Write-Host "   [OK] $Text" -ForegroundColor Green }
function Warn([string]$Text) { Write-Host "   [!]  $Text" -ForegroundColor Yellow; [void]$Warnings.Add($Text) }
function Row([string]$Label, [string]$Value) { Write-Host ('   {0,-17}: {1}' -f $Label, $Value) }

function Finish([int]$Code) {
    if (-not $DryRun) { try { Stop-Transcript | Out-Null } catch {} }
    exit $Code
}

# $Child, $Parent klasörünün kendisi ya da içindeki bir yol mu?
function Test-Inside([string]$Child, [string]$Parent) {
    if (-not $Child -or -not $Parent) { return $false }
    $c = $Child.TrimEnd('\') + '\'
    $p = $Parent.TrimEnd('\') + '\'
    return $c.StartsWith($p, [StringComparison]::OrdinalIgnoreCase)
}

# İç içe yollardan yalnızca en üsttekileri bırakır.
function Select-TopDirs([string[]]$Paths) {
    $kept = @()
    foreach ($path in ($Paths | Where-Object { $_ } | Sort-Object Length)) {
        $nested = $false
        foreach ($k in $kept) { if (Test-Inside $path $k) { $nested = $true; break } }
        if (-not $nested) { $kept += $path }
    }
    return $kept
}

function Test-Svc([string]$Name) { return (Test-Path -LiteralPath "$SvcRoot\$Name") }

# 0 = yok, 1 = durmuş, 4 = çalışıyor (sc.exe durum numaraları)
function Get-SvcState([string]$Name) {
    $out = & sc.exe query $Name 2>&1
    foreach ($line in $out) {
        if ("$line" -match ':\s*(\d)\s+(STOPPED|START_PENDING|STOP_PENDING|RUNNING|CONTINUE_PENDING|PAUSE_PENDING|PAUSED)') {
            return [int]$Matches[1]
        }
    }
    return 0
}

function Stop-Svc([string]$Name) {
    if (-not (Test-Svc $Name)) { return }
    $st = Get-SvcState $Name
    if ($st -eq 0 -or $st -eq 1) { return }
    & sc.exe stop $Name 2>&1 | Out-Null
    for ($i = 0; $i -lt 20; $i++) {
        $st = Get-SvcState $Name
        if ($st -eq 0 -or $st -eq 1) { return }
        Start-Sleep -Milliseconds 500
    }
}

function Remove-Svc([string]$Name, [string]$Label) {
    if (-not (Test-Svc $Name)) { return }
    Stop-Svc $Name
    $st = Get-SvcState $Name
    & sc.exe delete $Name 2>&1 | Out-Null
    for ($i = 0; $i -lt 6 -and (Test-Svc $Name); $i++) { Start-Sleep -Milliseconds 500 }
    if (-not (Test-Svc $Name)) { Ok "$Label kaldırıldı: $Name"; return }
    if ($st -eq 4) {
        Warn "$Label durdurulamadı, başka bir program kullanıyor olabilir: $Name"
    } else {
        $Flags.Reboot = $true
        Warn "$Label silinmek üzere işaretlendi, bilgisayar yeniden başlayınca tamamen kalkacak: $Name"
    }
}

# Klasörü/dosyayı siler. Junction ve symlink'lerin içine girmez, yalnızca bağlantıyı kaldırır.
function Remove-Tree([string]$Path) {
    $ok = $true
    try {
        $attr   = [IO.File]::GetAttributes($Path)
        $isDir  = [bool]($attr -band [IO.FileAttributes]::Directory)
        $isLink = [bool]($attr -band [IO.FileAttributes]::ReparsePoint)
        if ($isDir -and -not $isLink) {
            foreach ($child in [IO.Directory]::GetFileSystemEntries($Path)) {
                if (-not (Remove-Tree $child)) { $ok = $false }
            }
        }
        if ($attr -band [IO.FileAttributes]::ReadOnly) {
            [IO.File]::SetAttributes($Path, ($attr -band (-bnot [IO.FileAttributes]::ReadOnly)))
        }
        if ($isDir) { [IO.Directory]::Delete($Path, $false) } else { [IO.File]::Delete($Path) }
    } catch { $ok = $false }
    return $ok
}

function Remove-PathSafe([string]$Path, [string]$Label) {
    if (-not (Test-Path -LiteralPath $Path)) { return }
    for ($i = 0; $i -lt 4; $i++) {
        [void](Remove-Tree $Path)
        if (-not (Test-Path -LiteralPath $Path)) { Ok "$Label silindi: $Path"; return }
        Start-Sleep -Seconds 1
    }
    Warn "$Label silinemedi (kullanımda olabilir), yeniden başlattıktan sonra elle silebilirsin: $Path"
}

# Servis komut satırından goodbyedpi.exe yolunu çıkarır.
function Get-ExeFromCmdLine([string]$CmdLine) {
    if ($CmdLine -match '"([^"]*\\goodbyedpi\.exe)"')        { return $Matches[1] }
    if ($CmdLine -match '^\s*([^"]*?\\goodbyedpi\.exe)')     { return $Matches[1] }
    return $null
}

function Get-DownloadsDir {
    $dir = $null
    try {
        $key = Get-Item -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders' -ErrorAction Stop
        $dir = $key.GetValue('{374DE290-123F-4565-9164-39C4925E467B}')
    } catch {}
    if (-not $dir) { $dir = Join-Path $env:USERPROFILE 'Downloads' }
    return $dir
}

# Önce script'in yanına, sonra İndirilenler ve Masaüstü'ne bakar.
function Find-Setup {
    $places = @($SelfDir, (Get-DownloadsDir), (Join-Path $env:USERPROFILE 'Downloads'), [Environment]::GetFolderPath('Desktop'))
    foreach ($dir in ($places | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -Unique)) {
        $hit = Get-ChildItem -LiteralPath $dir -Filter 'GhostDPI*.exe' -File -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match 'setup' -and $_.VersionInfo.ProductName -match 'GhostDPI' } |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($hit) { return $hit.FullName }
    }
    return $null
}

# Adında "goodbyedpi" geçen VE içinde goodbyedpi.exe bulunan klasörler.
function Find-GoodbyeDirs {
    $found = @()
    $deep = @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('MyDocuments'), (Get-DownloadsDir),
              (Join-Path $env:USERPROFILE 'Downloads'), (Join-Path $env:PUBLIC 'Desktop'))
    $flat = @("$env:SystemDrive\", $env:USERPROFILE, $env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramData,
              $env:LOCALAPPDATA, $env:APPDATA)
    foreach ($root in ($deep | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -Unique)) {
        $found += @(Get-ChildItem -LiteralPath $root -Directory -Force -Recurse -Depth 1 -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match $DirRx })
    }
    foreach ($root in ($flat | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -Unique)) {
        $found += @(Get-ChildItem -LiteralPath $root -Directory -Force -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match $DirRx })
    }
    foreach ($dir in $found) {
        $exe = Get-ChildItem -LiteralPath $dir.FullName -Filter 'goodbyedpi.exe' -File -Force -Recurse -Depth 3 -ErrorAction SilentlyContinue |
            Select-Object -First 1
        if ($exe) { $dir.FullName }
    }
}

# Yalnızca programın kendisini bekler; kurulumun açtığı panel gibi alt işlemleri beklemez.
function Invoke-AndWait([string]$File, [string]$ArgLine) {
    if ($ArgLine) { $proc = Start-Process -FilePath $File -ArgumentList $ArgLine -PassThru -ErrorAction Stop }
    else          { $proc = Start-Process -FilePath $File -PassThru -ErrorAction Stop }
    $null = $proc.Handle
    $proc.WaitForExit()
    return $proc.ExitCode
}

# --------------------------------- tarama -----------------------------------

Write-Host ''
Write-Host '  GhostDPI - Temiz Kurulum' -ForegroundColor White
Write-Host '  ------------------------'
if ($DryRun) { Write-Host '  TEST MODU: hiçbir şey değiştirilmeyecek.' -ForegroundColor Yellow }
else { try { Start-Transcript -LiteralPath $LogFile -Force | Out-Null } catch {} }

Step 'Bilgisayar taranıyor'

$setup = Find-Setup

# Önceki GhostDPI kurulumu
$ghostReg = Get-ItemProperty -LiteralPath $GhostKey -ErrorAction SilentlyContinue
$ghostDir = Join-Path $env:ProgramFiles 'GhostDPI'
if ($ghostReg -and $ghostReg.InstallLocation) { $ghostDir = ([string]$ghostReg.InstallLocation).TrimEnd('\') }
$ghostUnins = Join-Path $ghostDir 'unins000.exe'
if ($ghostReg -and $ghostReg.UninstallString) { $ghostUnins = ([string]$ghostReg.UninstallString).Trim().Trim('"') }
if (-not (Test-Path -LiteralPath $ghostUnins)) { $ghostUnins = $null }
$ghostData  = Join-Path $env:APPDATA 'GhostDPI'
$ghostFound = [bool]($ghostReg -or (Test-Path -LiteralPath $ghostDir) -or (Test-Path -LiteralPath $ghostData))

# Servisler, sürücüler, çalışan işlemler
$services = @(Get-CimInstance Win32_Service -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match '^(goodbyedpi|ghostdpi)$' -or $_.PathName -match '\\goodbyedpi\.exe' })
$drivers = @(Get-CimInstance Win32_SystemDriver -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match '^windivert' -or $_.PathName -match '\\windivert(32|64)?\.sys' } |
    ForEach-Object { $_.Name })
foreach ($name in 'WinDivert', 'WinDivert14', 'WinDivert1.4') {
    if ((Test-Svc $name) -and ($drivers -notcontains $name)) { $drivers += $name }
}
$procs = @(Get-CimInstance Win32_Process -Filter "Name='goodbyedpi.exe' OR Name='GhostDPI.exe'" -ErrorAction SilentlyContinue)

# Silinecek klasörler: servisin/işlemin çalıştığı yer + bilinen konumlardaki goodbyedpi klasörleri
$exePaths = @()
foreach ($svc in $services) { $exe = Get-ExeFromCmdLine ([string]$svc.PathName); if ($exe) { $exePaths += $exe } }
foreach ($proc in $procs) { if ($proc.Name -ieq 'goodbyedpi.exe' -and $proc.ExecutablePath) { $exePaths += [string]$proc.ExecutablePath } }

$dirs = @(); $files = @()
foreach ($exe in ($exePaths | Select-Object -Unique)) {
    $exeDir = [IO.Path]::GetDirectoryName($exe)
    if (-not $exeDir) { continue }
    $root = $exeDir
    if ([IO.Path]::GetFileName($exeDir) -match '^(x86|x86_64)$') { $root = [IO.Path]::GetDirectoryName($exeDir) }
    if (-not $root) { $root = $exeDir }
    $rootName = [IO.Path]::GetFileName($root.TrimEnd('\'))
    if ((Test-Inside $exeDir $ghostDir) -or ($rootName -match '^ghostdpi$')) { continue }   # GhostDPI'ın kendi kopyası
    if ($rootName -match $DirRx) {
        $dirs += $root
    } else {
        # Klasörün adı goodbyedpi değilse içinde başka şeyler olabilir: yalnızca bilinen dosyaları sil.
        foreach ($name in 'goodbyedpi.exe', 'WinDivert.dll', 'WinDivert32.sys', 'WinDivert64.sys') {
            $file = Join-Path $exeDir $name
            if (Test-Path -LiteralPath $file) { $files += $file }
        }
    }
}
$dirs += @(Find-GoodbyeDirs)
$dirs  = @(Select-TopDirs $dirs)

# Bu script'in ya da kurulum dosyasının durduğu klasörü silme.
$keptDirs = @(); $skippedDirs = @()
foreach ($dir in $dirs) {
    if ((Test-Inside $SelfDir $dir) -or ($setup -and (Test-Inside $setup $dir))) { $skippedDirs += $dir } else { $keptDirs += $dir }
}
$dirs  = $keptDirs
$files = @($files | Select-Object -Unique | Where-Object { $f = $_; -not ($dirs | Where-Object { Test-Inside $f $_ }) })

# Zamanlanmış görevler
$tasks = @()
try {
    $tasks = @(Get-ScheduledTask -ErrorAction Stop | Where-Object {
        $_.TaskName -match $AnyRx -or
        ((@($_.Actions) | ForEach-Object { "$($_.Execute) $($_.Arguments)" }) -join ' ') -match $AnyRx
    })
} catch {}

# Başlangıç (Run) kayıtları
$runEntries = @()
$psProps = 'PSPath', 'PSParentPath', 'PSChildName', 'PSDrive', 'PSProvider'
foreach ($key in 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run',
                 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run',
                 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run') {
    $props = Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue
    if (-not $props) { continue }
    foreach ($prop in $props.PSObject.Properties) {
        if ($psProps -contains $prop.Name) { continue }
        if ("$($prop.Name) $($prop.Value)" -match $AnyRx) {
            $runEntries += [pscustomobject]@{ Key = $key; Name = $prop.Name; Value = "$($prop.Value)" }
        }
    }
}

# Başlangıç klasöründeki kısayollar
$startupItems = @()
$shell = $null
try { $shell = New-Object -ComObject WScript.Shell } catch {}
foreach ($dir in ([Environment]::GetFolderPath('Startup'), [Environment]::GetFolderPath('CommonStartup') | Select-Object -Unique)) {
    if (-not $dir -or -not (Test-Path -LiteralPath $dir)) { continue }
    foreach ($item in (Get-ChildItem -LiteralPath $dir -File -Force -ErrorAction SilentlyContinue)) {
        $desc = $item.Name
        if ($shell -and $item.Extension -ieq '.lnk') {
            try { $lnk = $shell.CreateShortcut($item.FullName); $desc += " $($lnk.TargetPath) $($lnk.Arguments)" } catch {}
        }
        if ($desc -match $AnyRx) { $startupItems += $item.FullName }
    }
}

# --------------------------------- plan -------------------------------------

Step 'Bulunanlar'
foreach ($svc in $services) {
    $durum = 'durmuş'; if ($svc.State -eq 'Running') { $durum = 'çalışıyor' }
    Row 'Servis' "$($svc.Name) ($durum)"
}
foreach ($name in $drivers)       { Row 'Sürücü' $name }
foreach ($proc in $procs)         { Row 'Çalışan program' "$($proc.Name) (PID $($proc.ProcessId))" }
foreach ($task in $tasks)         { Row 'Zamanlanmış görev' "$($task.TaskPath)$($task.TaskName)" }
foreach ($entry in $runEntries)   { Row 'Başlangıç kaydı' "$($entry.Name) = $($entry.Value)" }
foreach ($item in $startupItems)  { Row 'Başlangıç dosyası' $item }
foreach ($dir in $dirs)           { Row 'Silinecek klasör' $dir }
foreach ($file in $files)         { Row 'Silinecek dosya' $file }
if ($ghostFound)                  { Row 'Eski GhostDPI' "$ghostDir (ayarlarıyla birlikte kaldırılacak)" }
foreach ($dir in $skippedDirs)    { Row 'Dokunulmayacak' "$dir (bu script ya da kurulum dosyası içinde)" }

$cleanupCount = $services.Count + $drivers.Count + $procs.Count + $tasks.Count + $runEntries.Count +
                $startupItems.Count + $dirs.Count + $files.Count
if ($ghostFound) { $cleanupCount++ }
if ($cleanupCount -eq 0) { Write-Host '   Eski bir GoodbyeDPI / GhostDPI izi bulunamadı.' }

Step 'Yapılacaklar'
if ($cleanupCount -gt 0) { Write-Host '   - Yukarıda listelenenlerin hepsi durdurulup silinecek.' }
if ($setup) {
    $ver = ([string](Get-Item -LiteralPath $setup).VersionInfo.ProductVersion).Trim()
    Write-Host "   - GhostDPI $ver kurulacak: $setup"
} else {
    Write-Host '   [!]  GhostDPI-Setup.exe bulunamadı, kurulum YAPILMAYACAK.' -ForegroundColor Yellow
    Write-Host '        Kurulum için GhostDPI-Setup.exe dosyasını bu dosyanın yanına koyup tekrar çalıştır.' -ForegroundColor Yellow
}

if ($DryRun) {
    Write-Host ''
    Write-Host '  Test bitti, hiçbir şey değiştirilmedi.' -ForegroundColor Yellow
    Finish 0
}
if ($cleanupCount -eq 0 -and -not $setup) {
    Write-Host ''
    Write-Host '  Yapılacak bir şey yok.'
    Finish 0
}

Write-Host ''
$answer = Read-Host '  Devam edilsin mi? Evet için E, vazgeçmek için H yazıp Enter''a bas'
if ($answer -notmatch '^\s*(e|evet|y|yes)\s*$') {
    Write-Host '  Vazgeçildi, hiçbir şey değiştirilmedi.'
    Finish 0
}

# -------------------------------- temizlik ----------------------------------

Step 'Çalışan DPI araçları durduruluyor'
# Önce panel: açık kalırsa durdurduğumuz servisi yeniden başlatabilir.
Get-Process -Name 'GhostDPI' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
foreach ($svc in $services) { Stop-Svc $svc.Name }
Get-Process -Name 'goodbyedpi' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 700
if (Get-Process -Name 'goodbyedpi', 'GhostDPI' -ErrorAction SilentlyContinue) { Warn 'Bazı programlar kapatılamadı.' }
else { Ok 'Çalışan DPI programı kalmadı.' }

if ($ghostFound -and $ghostUnins) {
    Step 'Eski GhostDPI kaldırılıyor'
    try {
        [void](Invoke-AndWait $ghostUnins '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART')
        for ($i = 0; $i -lt 40 -and (Test-Path -LiteralPath $ghostUnins); $i++) { Start-Sleep -Milliseconds 500 }
        if (Test-Path -LiteralPath $ghostUnins) { Warn 'GhostDPI kaldırıcısı işini bitiremedi, artıklar elle temizlenecek.' }
        else { Ok 'GhostDPI kaldırıldı.' }
    } catch { Warn "GhostDPI kaldırıcısı çalıştırılamadı: $($_.Exception.Message)" }
    Get-Process -Name 'GhostDPI', 'goodbyedpi' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
}

Step 'Servisler ve sürücüler kaldırılıyor'
$svcNames = @($services | ForEach-Object { $_.Name }) + @('GoodbyeDPI', 'GhostDPI') | Select-Object -Unique
foreach ($name in $svcNames) { Remove-Svc $name 'Servis' }
foreach ($name in $drivers)  { Remove-Svc $name 'WinDivert sürücüsü' }

if ($tasks.Count -or $runEntries.Count -or $startupItems.Count) {
    Step 'Başlangıç kayıtları siliniyor'
    foreach ($task in $tasks) {
        if (-not (Get-ScheduledTask -TaskName $task.TaskName -TaskPath $task.TaskPath -ErrorAction SilentlyContinue)) { continue }
        try {
            Unregister-ScheduledTask -TaskName $task.TaskName -TaskPath $task.TaskPath -Confirm:$false -ErrorAction Stop
            Ok "Görev silindi: $($task.TaskPath)$($task.TaskName)"
        } catch { Warn "Görev silinemedi: $($task.TaskPath)$($task.TaskName)" }
    }
    foreach ($entry in $runEntries) {
        try {
            Remove-ItemProperty -LiteralPath $entry.Key -Name $entry.Name -ErrorAction Stop
            Ok "Başlangıç kaydı silindi: $($entry.Name)"
        } catch { Warn "Başlangıç kaydı silinemedi: $($entry.Name)" }
    }
    foreach ($item in $startupItems) { Remove-PathSafe $item 'Başlangıç dosyası' }
}

if ($dirs.Count -or $files.Count -or $ghostFound) {
    Step 'Dosyalar siliniyor'
    foreach ($dir in $dirs)   { Remove-PathSafe $dir 'Klasör' }
    foreach ($file in $files) { Remove-PathSafe $file 'Dosya' }
    if ($ghostFound) {
        if ([IO.Path]::GetFileName($ghostDir) -match '^ghostdpi$') { Remove-PathSafe $ghostDir 'GhostDPI klasörü' }
        Remove-PathSafe $ghostData 'GhostDPI ayarları'
    }
}

& ipconfig.exe /flushdns 2>&1 | Out-Null
Ok 'DNS önbelleği temizlendi.'

# --------------------------------- kurulum ----------------------------------

$installed = $false
if ($setup) {
    Step 'GhostDPI kuruluyor'
    Write-Host '   Windows güvenlik uyarısı gösterirse "Çalıştır" / "Yine de çalıştır" de.'
    $code = -1
    try { $code = Invoke-AndWait $setup '/SILENT /NORESTART' } catch { Write-Host "   Kurulum başlatılamadı: $($_.Exception.Message)" }
    if ($code -ne 0) {
        Write-Host "   Otomatik kurulum tamamlanmadı (kod $code). Kurulum penceresi açılıyor, adımları elle tamamla."
        try { $code = Invoke-AndWait $setup '' } catch { Write-Host "   Kurulum başlatılamadı: $($_.Exception.Message)" }
    }

    $ghostReg = Get-ItemProperty -LiteralPath $GhostKey -ErrorAction SilentlyContinue
    $newDir = Join-Path $env:ProgramFiles 'GhostDPI'
    if ($ghostReg -and $ghostReg.InstallLocation) { $newDir = ([string]$ghostReg.InstallLocation).TrimEnd('\') }
    $panel = Join-Path $newDir 'GhostDPI.exe'

    if ($code -eq 0 -and (Test-Path -LiteralPath $panel)) {
        $installed = $true
        Ok "GhostDPI kuruldu: $newDir"
        Start-Sleep -Seconds 3
        if (-not (Get-Process -Name 'GhostDPI' -ErrorAction SilentlyContinue)) {
            try { Start-Process -FilePath $panel -WorkingDirectory $newDir -ErrorAction Stop } catch { Warn 'Panel açılamadı, masaüstündeki GhostDPI kısayolundan aç.' }
        }
    } else {
        Warn "GhostDPI kurulamadı (kod $code). GhostDPI-Setup.exe dosyasını elle çalıştırmayı dene."
    }
}

# ---------------------------------- sonuç -----------------------------------

Step 'Sonuç'
if ($installed) {
    Write-Host '   Eski kurulum temizlendi, GhostDPI kuruldu ve paneli açıldı.' -ForegroundColor Green
    Write-Host '   Panelden korumayı başlat ve Discord''u dene.'
    Write-Host '   Bağlanmazsa panelde Ayarlar > Otomatik Ayarla''yı çalıştır.'
} elseif ($setup) {
    Write-Host '   Temizlik yapıldı ama GhostDPI KURULAMADI.' -ForegroundColor Red
} else {
    Write-Host '   Temizlik yapıldı. GhostDPI kurulmadı (GhostDPI-Setup.exe bulunamadı).' -ForegroundColor Yellow
}
if ($Flags.Reboot) {
    Write-Host '   Bilgisayarı yeniden başlat. Sonrasında GhostDPI çalışmazsa bu dosyayı bir kez daha çalıştır.' -ForegroundColor Yellow
}
if ($Warnings.Count) {
    Write-Host ''
    Write-Host "   Uyarılar ($($Warnings.Count)):" -ForegroundColor Yellow
    foreach ($w in $Warnings) { Write-Host "    - $w" -ForegroundColor Yellow }
}
Write-Host ''
Write-Host "   Kayıt dosyası: $LogFile"

if ($setup -and -not $installed) { Finish 1 }
Finish 0
