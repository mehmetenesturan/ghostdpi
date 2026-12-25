; GhostDPI installer (Inno Setup 6)
; Built by ..\build.ps1, which passes /DMyAppVersion=<version from Directory.Build.props>.
; GoodbyeDPI binaries come from ..\vendor\goodbyedpi (scripts\fetch-goodbyedpi.ps1, hash-checked);
; goodbyedpi-browser.exe is compiled there by scripts\build-engine.ps1.

#ifndef MyAppVersion
  #error MyAppVersion is not defined - build with build.ps1
#endif
#ifndef VendorDir
  #define VendorDir "..\vendor\goodbyedpi"
#endif
#ifndef AppBinDir
  #define AppBinDir "..\src\GhostDpi\bin\Release\net48"
#endif

#define MyAppName "GhostDPI"
#define MyAppExeName "GhostDPI.exe"

[Setup]
AppId={{7F3A9C41-5D2B-4E8F-9A17-C6B0D4E52A88}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher=mehmetenesturan
AppPublisherURL=https://github.com/mehmetenesturan/ghostdpi
AppSupportURL=https://github.com/mehmetenesturan/ghostdpi/issues
AppUpdatesURL=https://github.com/mehmetenesturan/ghostdpi/releases
VersionInfoVersion={#MyAppVersion}
DefaultDirName={autopf}\GhostDPI
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=GhostDPI-Setup
SetupIconFile=..\assets\ghostdpi.ico
Compression=lzma2/max
SolidCompression=yes
PrivilegesRequired=admin
; WinDivert ships only an x64 driver: refuse ARM64 and 32-bit Windows instead of installing a broken app
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
WizardStyle=modern
; the panel is closed by PrepareToInstall, no "please close the app" prompt
CloseApplications=no

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[InstallDelete]
; v3.0 recreated the service from this script on every install, losing the chosen method
Type: files; Name: "{app}\install_service.cmd"

[Files]
Source: "{#AppBinDir}\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#AppBinDir}\{#MyAppExeName}.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#VendorDir}\x86_64\goodbyedpi.exe"; DestDir: "{app}\x86_64"; Flags: ignoreversion restartreplace
Source: "{#VendorDir}\x86_64\goodbyedpi-browser.exe"; DestDir: "{app}\x86_64"; Flags: ignoreversion restartreplace
Source: "{#VendorDir}\x86_64\WinDivert.dll"; DestDir: "{app}\x86_64"; Flags: ignoreversion restartreplace
Source: "{#VendorDir}\x86_64\WinDivert64.sys"; DestDir: "{app}\x86_64"; Flags: ignoreversion restartreplace
Source: "{#VendorDir}\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "..\assets\discord-blacklist.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\assets\browser-list.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\scripts\remove_service.cmd"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autodesktop}\GhostDPI"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Comment: "GhostDPI - DPI bypass paneli"; Tasks: desktopicon
Name: "{autoprograms}\GhostDPI"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "GhostDPI'ı başlat"; Flags: postinstall nowait skipifsilent shellexec

[UninstallRun]
Filename: "{app}\remove_service.cmd"; RunOnceId: "RemoveGhostDpiSvc"; Flags: runhidden waituntilterminated

[Code]
var
  ServiceWasRunning: Boolean;

function RunHidden(const FileName, Params: String): Integer;
var
  ResultCode: Integer;
begin
  if Exec(ExpandConstant(FileName), Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Result := ResultCode
  else
    Result := -1;
end;

function ServiceIsRunning(): Boolean;
begin
  Result := RunHidden('{cmd}', '/C sc query GhostDPI | find "RUNNING" >nul') = 0;
end;

procedure WaitForServiceStop();
var
  i: Integer;
begin
  for i := 1 to 30 do
  begin
    if RunHidden('{cmd}', '/C sc query GhostDPI | find "STOPPED" >nul') = 0 then
      Exit;
    if RunHidden('{cmd}', '/C sc query GhostDPI >nul') <> 0 then
      Exit;
    Sleep(300);
  end;
end;

// Files are in use while the panel, the service or the WinDivert driver run;
// stop them all before copying (v3.0 copied over running binaries).
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  ServiceWasRunning := ServiceIsRunning();
  RunHidden('{sys}\taskkill.exe', '/F /IM GhostDPI.exe');
  RunHidden('{sys}\sc.exe', 'stop GhostDPI');
  WaitForServiceStop();
  RunHidden('{sys}\sc.exe', 'stop WinDivert');
  Sleep(500);
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  // keep protection on across an upgrade
  if (CurStep = ssPostInstall) and ServiceWasRunning then
    RunHidden('{sys}\sc.exe', 'start GhostDPI');
end;

function InitializeUninstall(): Boolean;
begin
  RunHidden('{sys}\taskkill.exe', '/F /IM GhostDPI.exe');
  Result := True;
end;
