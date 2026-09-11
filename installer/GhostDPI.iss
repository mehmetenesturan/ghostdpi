; GhostDPI installer script (Inno Setup 6)
; Run ..\build.ps1 first (produces the exe and the icon).
; SrcDir: folder containing the goodbyedpi 0.2.3rc3-turkey binaries.

#define MyAppName "GhostDPI"
#define MyAppVersion "3.0"
#define MyAppExeName "GhostDPI.exe"
#define SrcDir "C:\GoodbyeDPI\goodbyedpi-0.2.3rc3-turkey"

[Setup]
AppId={{7F3A9C41-5D2B-4E8F-9A17-C6B0D4E52A88}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
DefaultDirName={autopf}\GhostDPI
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=GhostDPI-Setup
SetupIconFile=..\assets\ghostdpi.ico
Compression=lzma2
SolidCompression=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#MyAppExeName}
WizardStyle=modern

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\bin\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SrcDir}\x86_64\*"; DestDir: "{app}\x86_64"; Flags: ignoreversion
Source: "{#SrcDir}\discord-blacklist.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SrcDir}\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "..\scripts\install_service.cmd"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\scripts\remove_service.cmd"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autodesktop}\GhostDPI"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Comment: "GhostDPI - DPI bypass paneli"; Tasks: desktopicon
Name: "{autoprograms}\GhostDPI"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"

[Run]
Filename: "{app}\install_service.cmd"; StatusMsg: "GhostDPI servisi kuruluyor..."; Flags: runhidden waituntilterminated
Filename: "{app}\{#MyAppExeName}"; Description: "GhostDPI'ı başlat"; Flags: postinstall nowait skipifsilent shellexec

[UninstallRun]
Filename: "{app}\remove_service.cmd"; RunOnceId: "RemoveGhostDpiSvc"; Flags: runhidden waituntilterminated
