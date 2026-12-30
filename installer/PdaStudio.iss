; Installer for PDA Studio. Built with installer\build.ps1 (Inno Setup).
#define App "PDA Studio"
#define Version "1.19.0"
#ifndef Source
  #error Build with installer\build.ps1
#endif

[Setup]
AppId={{6B0C2E2A-7B1E-4C8E-9D55-2F4A8C1E90D3}
AppName={#App}
AppVersion={#Version}
AppPublisher={#App}
DefaultDirName={autopf}\{#App}
DefaultGroupName={#App}
DisableProgramGroupPage=yes
; for the user who installs it, without administrator rights
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\Installer-Ausgabe
OutputBaseFilename=PDA-Studio-{#Version}-Setup
SetupIconFile=..\src\PdaStudio.App\PdaStudio.ico
UninstallDisplayIcon={app}\PdaStudio.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "..\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#App}"; Filename: "{app}\PdaStudio.exe"
Name: "{autodesktop}\{#App}"; Filename: "{app}\PdaStudio.exe"; Tasks: desktopicon

; No "start now" after the setup: a program started by the setup may not follow folder links
; (RedirectionGuard), and a game folder that is only a link would be invisible to it.
