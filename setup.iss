[Setup]
AppName=Checkpoint
SetupIconFile=Checkpoint.ico
AppMutex=CheckpointSingle
AppVersion=0.1.0
DefaultDirName={commonpf}\Checkpoint
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=dist
OutputBaseFilename=Checkpoint-Setup
UninstallDisplayIcon={app}\Checkpoint.exe
WizardStyle=modern dark

[Files]
Source: "dist\Checkpoint-Portable.exe"; DestDir: "{app}"; DestName: "Checkpoint.exe"; Flags: ignoreversion

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"

[Icons]
Name: "{autoprograms}\Checkpoint"; Filename: "{app}\Checkpoint.exe"
Name: "{autodesktop}\Checkpoint"; Filename: "{app}\Checkpoint.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Checkpoint.exe"; Description: "{cm:LaunchProgram,Checkpoint}"; Flags: nowait postinstall skipifsilent
