; Gufo Manager's setup program (Inno Setup 6). Built by the Release workflow:
;   iscc /DAppVersion=0.9.0 /DPublishDir=..\publish /DOutputDir=..\out installer\GufoManager.iss
; Installs for the current user only (no admin prompt) into the folder scripts/reinstall.ps1 and older ZIP installs used,
; so an existing copy is upgraded in place. Settings, logs and models are never in the program folder.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\out"
#endif

[Setup]
AppId={{6F3C2B6E-4D1A-4E7B-9C55-2A7E1F0B9D41}
AppName=Gufo Manager
AppVersion={#AppVersion}
AppVerName=Gufo Manager {#AppVersion}
AppPublisher=Gufo Manager (unofficial, community-made)
AppComments=Starts, watches and updates Gufo's local AI servers.
DefaultDirName={localappdata}\Programs\GufoManager
DisableDirPage=auto
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
; .NET 10 needs Windows 10 1607 or later; older Windows gets a clear message instead of an app that won't start.
MinVersion=10.0.14393
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
SetupIconFile=..\src\GufoManager.App\Assets\gufo.ico
UninstallDisplayIcon={app}\GufoManager.exe
UninstallDisplayName=Gufo Manager
OutputDir={#OutputDir}
OutputBaseFilename=GufoManager-v{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
; Gufo Manager is closed with its own --quit (below), which keeps the servers running; Windows' Restart Manager isn't needed.
CloseApplications=no

[Tasks]
Name: "desktopicon"; Description: "Add a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Gufo Manager"; Filename: "{app}\GufoManager.exe"
Name: "{autodesktop}\Gufo Manager"; Filename: "{app}\GufoManager.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\GufoManager.exe"; Description: "Start Gufo Manager"; Flags: nowait postinstall skipifsilent
; An update started from Gufo Manager itself (/RESTARTAPP=1) starts it again, also when silent.
Filename: "{app}\GufoManager.exe"; Flags: nowait; Check: RestartApp

[Code]
function RestartApp(): Boolean;
begin
  Result := ExpandConstant('{param:RESTARTAPP|0}') = '1';
end;

// Closes a running Gufo Manager from this folder and waits until it has closed (it waits up to 20 s itself).
// Gufo's servers keep running.
procedure QuitRunning();
var
  Exe: String;
  Code: Integer;
begin
  Exe := ExpandConstant('{app}\GufoManager.exe');
  if FileExists(Exe) then
    Exec(Exe, '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  QuitRunning();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  QuitRunning();
  Result := True;
end;

// Before the files go: stop starting with Windows, and ask whether to remove Gufo Manager's own data
// (unticked: kept). A silent uninstall keeps it without asking.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Exe, Params: String;
  Code: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    Exe := ExpandConstant('{app}\GufoManager.exe');
    Params := '--uninstall';
    if UninstallSilent() then Params := Params + ' --keep-data';
    if FileExists(Exe) then
      Exec(Exe, Params, '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code);
  end;
end;
