; BetterRDP host installer (Inno Setup 6+)
; Build: powershell -File scripts\build-installer.ps1

#ifndef MyAppVersion
  #define MyAppVersion "0.1.0"
#endif

#define MyAppName "BetterRDP"
#define MyAppPublisher "UNITRONIX"
#define MyAppURL "https://github.com/UNITRONIX/BetterRDP"
#define MyAppExeName "BetterRDP.exe"

#ifndef HostPublishDir
  #define HostPublishDir "..\artifacts\host"
#endif

#ifndef OutputDir
  #define OutputDir "..\artifacts\setup"
#endif

[Setup]
AppId={{A7C3E9F1-4B2D-4E8A-9C1F-6D5B8A0E2F34}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=BetterRDP-Setup-{#MyAppVersion}
SetupIconFile=..\src\BetterRDP.HostApp\Assets\BetterRDP.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
VersionInfoVersion={#MyAppVersion}.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} Setup
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
CloseApplications=yes
CloseApplicationsFilter=BetterRDP.exe
RestartApplications=no
UsedUserAreasWarning=no
; Show UAC shield on the Next/Install button path
AlwaysRestart=no

[Languages]
Name: "polish"; MessagesFile: "compiler:Languages\Polish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "Uruchom BetterRDP przy logowaniu użytkownika"; GroupDescription: "Autostart:"; Flags: checkedonce

[Files]
Source: "{#HostPublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,*.lnk"
Source: "restore-termservice.ps1"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Registry]
; Same value name as RegistryStartupRegistration so Settings sees installer autostart.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; \
    ValueType: string; ValueName: "BetterRDP"; ValueData: """{app}\{#MyAppExeName}"""; \
    Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent shellexec

[UninstallRun]
; Runs before files are deleted. Restores stock termsrv ServiceDll if the engine was enabled.
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; \
    Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\restore-termservice.ps1"""; \
    RunOnceId: "RestoreTermService"; Flags: runhidden waituntilterminated

[UninstallDelete]
Type: filesandordirs; Name: "{app}\Engine"
Type: dirifempty; Name: "{app}"

[Code]
var
  KillResultCode: Integer;

function InitializeUninstall(): Boolean;
begin
  { Stop the elevated host before removing files / restoring TermService. }
  Exec('taskkill.exe', '/IM BetterRDP.exe /F', '', SW_HIDE, ewWaitUntilTerminated, KillResultCode);
  Result := True;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Exec('taskkill.exe', '/IM BetterRDP.exe /F', '', SW_HIDE, ewWaitUntilTerminated, KillResultCode);
  Result := '';
end;
