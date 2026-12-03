; Inno Setup script for Greentext Library. Build it with installer\build-installer.ps1, which publishes the app first.
; Compile by hand:  ISCC.exe /DAppVersion=1.0.0 GreentextLibrary.iss

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppName "Greentext Library"
#define AppExe "GreentextLibrary.exe"

[Setup]
; AppId identifies the app to Windows for upgrades and uninstalling. Never change it, or new versions install side by side.
AppId={{6F3C2B8E-4E1A-4C77-9B0D-2A5E8D1F7C43}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup

; Installs for the current user by default (no admin prompt); the first page offers "all users" instead.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763

SetupIconFile=..\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
WizardSizePercent=100

OutputDir=Output
OutputBaseFilename=GreentextLibrary-Setup-{#AppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
LZMAUseSeparateProcess=yes

; The app holds this mutex while it's open (App.RunningMutexName), so Setup and the uninstaller
; ask the user to close it first instead of leaving a locked exe behind.
AppMutex=GreentextLibrary.Running
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "build\app\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; DestName: "README.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

; Uninstalling removes only the program. Stories, .greentextlib.json files and settings
; (%APPDATA%\GreentextLibrary) belong to the user and are left alone.
