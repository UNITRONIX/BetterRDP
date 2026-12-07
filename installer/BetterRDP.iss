; BetterRDP host installer (Inno Setup 6+)
; Build: powershell -File scripts\build-installer.ps1

#ifndef MyAppVersion
  #define MyAppVersion "0.1.3"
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
; Optional manual recovery helper (uninstall restore runs in [Code], not via this script).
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

[UninstallDelete]
Type: filesandordirs; Name: "{app}\Engine"
Type: dirifempty; Name: "{app}"

[Code]
const
  TermServiceParametersKey = 'SYSTEM\CurrentControlSet\Services\TermService\Parameters';
  DefaultServiceDll = '%SystemRoot%\System32\termsrv.dll';
  OurEngineDllLeaf = 'BetterRDP.SessionEngine.dll';

var
  KillResultCode: Integer;

function IsOurServiceDll(const Path: String): Boolean;
var
  Leaf: String;
begin
  Leaf := ExtractFileName(Trim(Path));
  Result := SameText(Leaf, OurEngineDllLeaf);
end;

function JsonExtractString(const Json, PropName: String): String;
var
  Needle, Slice: String;
  StartPos, EndPos, ColonPos, QuoteStart, QuoteEnd: Integer;
begin
  Result := '';
  Needle := '"' + PropName + '"';
  StartPos := Pos(Needle, Json);
  if StartPos = 0 then
    Exit;
  Slice := Copy(Json, StartPos + Length(Needle), Length(Json));
  ColonPos := Pos(':', Slice);
  if ColonPos = 0 then
    Exit;
  Slice := Copy(Slice, ColonPos + 1, Length(Slice));
  QuoteStart := Pos('"', Slice);
  if QuoteStart = 0 then
    Exit;
  Slice := Copy(Slice, QuoteStart + 1, Length(Slice));
  QuoteEnd := Pos('"', Slice);
  if QuoteEnd = 0 then
    Exit;
  Result := Copy(Slice, 1, QuoteEnd - 1);
end;

procedure RestoreTermServiceFromUninstall;
var
  CurrentDll, RestorePath, StatePath, Kind: String;
  StateJson: AnsiString;
  ResultCode: Integer;
begin
  if not RegQueryStringValue(HKLM, TermServiceParametersKey, 'ServiceDll', CurrentDll) then
    Exit;

  if not IsOurServiceDll(CurrentDll) then
    Exit;

  RestorePath := DefaultServiceDll;
  Kind := 'ExpandString';
  StatePath := ExpandConstant('{app}\Engine\windows-state.json');
  if FileExists(StatePath) then
  begin
    { LoadStringFromFile requires AnsiString in Unicode Inno Setup. }
    if LoadStringFromFile(StatePath, StateJson) then
    begin
      if JsonExtractString(StateJson, 'ServiceDll') <> '' then
        RestorePath := JsonExtractString(StateJson, 'ServiceDll');
      if JsonExtractString(StateJson, 'ServiceDllKind') <> '' then
        Kind := JsonExtractString(StateJson, 'ServiceDllKind');
    end;
  end;

  if SameText(Kind, 'String') then
    RegWriteStringValue(HKLM, TermServiceParametersKey, 'ServiceDll', RestorePath)
  else
    RegWriteExpandStringValue(HKLM, TermServiceParametersKey, 'ServiceDll', RestorePath);

  { Restart TermService so the stock ServiceDll is loaded before files are removed. }
  Exec('net.exe', 'stop TermService /y', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec('net.exe', 'start TermService', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  if ResultCode <> 0 then
    Log('Warning: TermService start returned exit code ' + IntToStr(ResultCode))
  else
    Log('TermService restore completed (start exit 0).');
end;

function InitializeUninstall(): Boolean;
begin
  { Stop the elevated host before removing files / restoring TermService. }
  Exec('taskkill.exe', '/IM BetterRDP.exe /F', '', SW_HIDE, ewWaitUntilTerminated, KillResultCode);
  RestoreTermServiceFromUninstall;
  Result := True;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Exec('taskkill.exe', '/IM BetterRDP.exe /F', '', SW_HIDE, ewWaitUntilTerminated, KillResultCode);
  Result := '';
end;
