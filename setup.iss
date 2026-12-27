[Setup]
AppName=Checkpoint
SetupIconFile=src\Checkpoint.ico
AppMutex=CheckpointSingle
AppVersion=1.3.0
AppPublisher=mudoss
VersionInfoVersion=1.3.0
DefaultDirName={commonpf}\Checkpoint
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=dist
OutputBaseFilename=Checkpoint-Setup
UninstallDisplayIcon={app}\Checkpoint.exe
WizardStyle=modern dark
LanguageDetectionMethod=uilanguage
ShowLanguageDialog=no
UsePreviousLanguage=no

[Files]
Source: "dist\Checkpoint-Portable.exe"; DestDir: "{app}"; DestName: "Checkpoint.exe"; Flags: ignoreversion

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"

[Icons]
Name: "{autoprograms}\Checkpoint"; Filename: "{app}\Checkpoint.exe"
Name: "{autodesktop}\Checkpoint"; Filename: "{app}\Checkpoint.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Checkpoint.exe"; Description: "{cm:LaunchProgram,Checkpoint}"; Flags: nowait postinstall skipifsilent

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"

[CustomMessages]
en.CreateDesktopIcon=Create a desktop shortcut
tr.CreateDesktopIcon=Masaüstü kısayolu oluştur
en.LaunchProgram=Launch %1
tr.LaunchProgram=%1 uygulamasını başlat
