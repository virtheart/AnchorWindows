; Anchor for Windows — Inno Setup script (Inno Setup 6.3+).
; Built per architecture from CI:
;   ISCC.exe /DMyArch=x64 installer.iss
; Produces installer-out\AnchorWindows-<arch>-setup.exe

#ifndef MyArch
  #define MyArch "x64"
#endif

#define AppName "Anchor"
#define AppVersion "1.0.0"
#define AppPublisher "Virtheart"
#define AppExe "AnchorWindows.exe"

[Setup]
AppId={{8F3B1C2A-5D4E-4B7A-9C1D-2E6F8A0B3C4D}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=installer-out
OutputBaseFilename=AnchorWindows-{#MyArch}-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog

#if MyArch == "ARM64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional tasks:"; Flags: unchecked

[Files]
Source: "artifacts\{#MyArch}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch {#AppName}"; Flags: nowait postinstall skipifsilent
