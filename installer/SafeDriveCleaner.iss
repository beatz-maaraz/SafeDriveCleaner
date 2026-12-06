#define MyAppName "SafeDrive Cleaner"
#define MyAppVersion "3.0.0"
#define MyAppPublisher "SafeDrive Cleaner"
#define MyAppExeName "SafeDriveCleaner.exe"

[Setup]
AppId={{8A9E7D5C-4B21-4E93-9F7A-3C2E1B90D4A1}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableWelcomePage=no
DisableDirPage=no
DisableProgramGroupPage=no
DisableReadyPage=no
PrivilegesRequired=lowest
OutputDir=C:\Users\Beatz-Elitzz\.gemini\antigravity\scratch\SafeDriveCleaner\Step-by-step installer
OutputBaseFilename=SafeDriveCleanerSetup-3.0.0
Compression=lzma
SolidCompression=yes
WizardStyle=modern
WizardImageStretch=yes
WizardImageFile=C:\Users\Beatz-Elitzz\.gemini\antigravity\scratch\SafeDriveCleaner\Assets\wizard_large.bmp
WizardSmallImageFile=C:\Users\Beatz-Elitzz\.gemini\antigravity\scratch\SafeDriveCleaner\Assets\wizard_small.bmp
SetupIconFile=C:\Users\Beatz-Elitzz\.gemini\antigravity\scratch\SafeDriveCleaner\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "C:\Users\Beatz-Elitzz\.gemini\antigravity\scratch\SafeDriveCleaner\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
