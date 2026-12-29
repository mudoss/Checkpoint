[Setup]
AppName=Checkpoint
SetupIconFile=src\Checkpoint.ico
; Çalışan uygulama sorulmadan [Code] bölümünde kapatılır.
CloseApplications=no
AppMutex=CheckpointSingle
AppVersion=1.3.1
AppPublisher=mudoss
VersionInfoVersion=1.3.1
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

[Code]
procedure CloseRunningApp;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Checkpoint.exe /IM Checkpoint-Portable.exe', '',
    SW_HIDE, ewWaitUntilTerminated, ResultCode);
  { Dosya kilidinin bırakılması için kısa bekleme }
  Sleep(700);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CloseRunningApp;
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  CloseRunningApp;
  Result := True;
end;
