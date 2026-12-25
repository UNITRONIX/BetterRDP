; BetterRDP host installer (Inno Setup 6+)
; Build: powershell -File scripts\build-installer.ps1

; Version is injected by scripts/build-installer.ps1 (/DMyAppVersion=...) from the VERSION file.
; Do not bump this fallback locally — GitHub Release owns version numbers.
#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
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
DisableDirPage=auto
UsePreviousAppDir=yes
UsePreviousTasks=yes
UsePreviousSetupType=yes
UsePreviousLanguage=yes
DirExistsWarning=no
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
CloseApplicationsFilter=BetterRDP.exe,BetterRDP.Connector.exe
RestartApplications=no
UsedUserAreasWarning=no
; Show UAC shield on the Next/Install button path
AlwaysRestart=no

[Languages]
Name: "polish"; MessagesFile: "compiler:Languages\Polish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
polish.UpgradeWelcome=Wykryto zainstalowaną wersję BetterRDP %1.%n%nSetup zaktualizuje ją do %2 bez zmiany katalogu ani zadań autostartu.%n%nKliknij Dalej, aby kontynuować.
english.UpgradeWelcome=An existing BetterRDP %1 install was found.%n%nSetup will update it to %2 without changing the install folder or autostart tasks.%n%nClick Next to continue.
polish.UpgradeReady=Aktualizacja BetterRDP z %1 do %2.%n%nPliki zostaną zastąpione w:%n%3%n%nUsługa i host zostaną zatrzymane na czas aktualizacji.
english.UpgradeReady=Updating BetterRDP from %1 to %2.%n%nFiles will be replaced in:%n%3%n%nThe service and host will stop briefly during the update.
polish.UpgradeSame=Ponowna instalacja BetterRDP %1 (naprawa / odświeżenie plików).%n%nKatalog:%n%2
english.UpgradeSame=Reinstalling BetterRDP %1 (repair / refresh files).%n%nFolder:%n%2
polish.UpgradeButton=&Aktualizuj
english.UpgradeButton=&Update

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "Uruchom usługę BetterRDP przy starcie systemu"; GroupDescription: "Autostart:"; Flags: checkedonce

[Files]
Source: "{#HostPublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,*.lnk"
; Optional manual recovery helper (uninstall restore runs in [Code], not via this script).
Source: "restore-termservice.ps1"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Registry]
; Older builds started the GUI from this per-user Run value and prompted for UAC at logon.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; \
    ValueName: "BetterRDP"; Flags: deletevalue uninsdeletevalue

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
  // Uninstall key is {AppId}_is1 — braces must be string-concatenated ({...} is a Pascal comment).
  UninstallRegKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\' + '{' + 'A7C3E9F1-4B2D-4E8A-9C1F-6D5B8A0E2F34}_is1';

var
  KillResultCode: Integer;
  EngineWasLinked: Boolean;
  IsUpgradeInstall: Boolean;
  PreviousVersion: String;

function QueryInstalledVersion: String;
begin
  Result := '';
  if RegQueryStringValue(HKLM, UninstallRegKey, 'DisplayVersion', Result) then
    Exit;
  if IsWin64 and RegQueryStringValue(HKLM32, UninstallRegKey, 'DisplayVersion', Result) then
    Exit;
  Result := '';
end;

function InitializeSetup(): Boolean;
begin
  PreviousVersion := QueryInstalledVersion;
  IsUpgradeInstall := PreviousVersion <> '';
  if not IsUpgradeInstall then
    IsUpgradeInstall :=
      RegKeyExists(HKLM, UninstallRegKey)
      or (IsWin64 and RegKeyExists(HKLM32, UninstallRegKey));
  if IsUpgradeInstall and (PreviousVersion = '') then
    PreviousVersion := '?';
  Result := True;
end;

procedure InitializeWizard;
begin
  if not IsUpgradeInstall then
    Exit;

  WizardForm.WelcomeLabel2.Caption :=
    FmtMessage(CustomMessage('UpgradeWelcome'), [PreviousVersion, '{#MyAppVersion}']);
  WizardForm.NextButton.Caption := CustomMessage('UpgradeButton');
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if not IsUpgradeInstall then
    Exit;

  { Keep Welcome + Ready so the user sees from→to, skip the rest of the wizard. }
  case PageID of
    wpLicense, wpPassword, wpInfoBefore, wpUserInfo,
    wpSelectDir, wpSelectComponents, wpSelectProgramGroup,
    wpSelectTasks, wpInfoAfter:
      Result := True;
  end;
end;

function UpdateReadyMemo(
  Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  if not IsUpgradeInstall then
  begin
    Result := MemoDirInfo;
    if MemoTasksInfo <> '' then
      Result := Result + NewLine + NewLine + MemoTasksInfo;
    Exit;
  end;

  if SameText(PreviousVersion, '{#MyAppVersion}') then
    Result := FmtMessage(CustomMessage('UpgradeSame'), [PreviousVersion, ExpandConstant('{app}')])
  else
    Result := FmtMessage(CustomMessage('UpgradeReady'), [PreviousVersion, '{#MyAppVersion}', ExpandConstant('{app}')]);
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if not IsUpgradeInstall then
    Exit;

  if CurPageID = wpReady then
    WizardForm.NextButton.Caption := CustomMessage('UpgradeButton')
  else if CurPageID = wpWelcome then
    WizardForm.NextButton.Caption := CustomMessage('UpgradeButton');
end;

function IsOurServiceDll(const Path: String): Boolean;
var
  Leaf: String;
begin
  Leaf := ExtractFileName(Trim(Path));
  Result := SameText(Leaf, OurEngineDllLeaf);
end;

function QueryCurrentServiceDll: String;
begin
  Result := '';
  RegQueryStringValue(HKLM, TermServiceParametersKey, 'ServiceDll', Result);
end;

procedure RestartTermService;
var
  ResultCode: Integer;
begin
  Exec('net.exe', 'stop TermService /y', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec('net.exe', 'start TermService', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  if ResultCode <> 0 then
    Log('Warning: TermService start returned exit code ' + IntToStr(ResultCode))
  else
    Log('TermService restart completed (start exit 0).');
end;

{ Soften Engine\ ACLs so elevated Setup can replace files hardened by a prior install. }
procedure RelaxEngineAcls;
var
  EngineDir: String;
  ResultCode: Integer;
begin
  EngineDir := ExpandConstant('{app}\Engine');
  if not DirExists(EngineDir) then
    Exit;
  Exec(
    ExpandConstant('{sys}\icacls.exe'),
    '"' + EngineDir + '" /grant *S-1-5-32-544:(OI)(CI)F /T /C /Q',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Log('icacls grant Administrators on Engine exit ' + IntToStr(ResultCode));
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

  { Restart TermService so the stock ServiceDll is loaded before files are removed/replaced. }
  RestartTermService;
end;

procedure RelinkEngineServiceDll;
var
  DllPath: String;
begin
  DllPath := ExpandConstant('{app}\Engine\' + OurEngineDllLeaf);
  if not FileExists(DllPath) then
  begin
    Log('Skip ServiceDll re-link — engine DLL missing after install.');
    Exit;
  end;

  RegWriteExpandStringValue(HKLM, TermServiceParametersKey, 'ServiceDll', DllPath);
  Log('ServiceDll re-linked to ' + DllPath);
  RestartTermService;
end;

procedure RunSc(const Args: String);
var
  ResultCode: Integer;
begin
  if not Exec(ExpandConstant('{sys}\sc.exe'), Args, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Log('sc.exe did not start: ' + Args)
  else if ResultCode <> 0 then
    Log('sc.exe ' + Args + ' exit ' + IntToStr(ResultCode));
end;

procedure StopBackgroundService;
begin
  RunSc('stop BetterRDP');
  Exec('taskkill.exe', '/IM BetterRDP.Service.exe /F', '', SW_HIDE, ewWaitUntilTerminated, KillResultCode);
end;

procedure StopConnectorService;
begin
  RunSc('stop BetterRDP.Connector');
  Exec('taskkill.exe', '/IM BetterRDP.Connector.exe /F', '', SW_HIDE, ewWaitUntilTerminated, KillResultCode);
end;

procedure InstallConnectorService;
var
  BinPath: String;
  ResultCode: Integer;
begin
  RunSc('stop BetterRDP.Connector');
  Sleep(400);
  RunSc('delete BetterRDP.Connector');
  Sleep(400);
  if not WizardIsTaskSelected('autostart') then
    Exit;

  BinPath := ExpandConstant('{app}\Connector\BetterRDP.Connector.exe');
  if not FileExists(BinPath) then
  begin
    Log('Connector executable missing: ' + BinPath);
    Exit;
  end;
  if not Exec(
    ExpandConstant('{sys}\sc.exe'),
    'create BetterRDP.Connector binPath= "' + BinPath + '" start= delayed-auto DisplayName= "BetterRDP Connector" obj= LocalSystem depend= TermService',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Log('sc create BetterRDP.Connector did not start');
    Exit;
  end;
  if ResultCode <> 0 then
  begin
    Log('sc create BetterRDP.Connector exit ' + IntToStr(ResultCode));
    Exit;
  end;

  RunSc('description BetterRDP.Connector "Łączy BetterRDP z serwerem BetterDesk dla sesji zdalnych w przeglądarce."');
  RunSc('start BetterRDP.Connector');
end;

procedure CleanConnectorData;
var
  DataDir: String;
begin
  DataDir := ExpandConstant('{commonappdata}\BetterRDP');
  DeleteFile(DataDir + '\BetterDesk.json');
  DeleteFile(DataDir + '\BetterDesk.json.tmp');
  DeleteFile(DataDir + '\BetterDesk.status.json');
  DeleteFile(DataDir + '\BetterDesk.status.json.tmp');
  RemoveDir(DataDir);
end;

procedure InstallBackgroundService;
var
  BinPath: String;
  ResultCode: Integer;
begin
  RunSc('stop BetterRDP');
  Sleep(400);
  RunSc('delete BetterRDP');
  Sleep(400);
  if not WizardIsTaskSelected('autostart') then
    Exit;

  BinPath := ExpandConstant('{app}\BetterRDP.Service.exe');
  if not Exec(
    ExpandConstant('{sys}\sc.exe'),
    'create BetterRDP binPath= "' + BinPath + '" start= auto DisplayName= "BetterRDP" obj= LocalSystem',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Log('sc create did not start');
    Exit;
  end;
  if ResultCode <> 0 then
  begin
    Log('sc create exit ' + IntToStr(ResultCode));
    Exit;
  end;

  RunSc('description BetterRDP "Utrzymuje nasłuch pulpitu zdalnego BetterRDP przed zalogowaniem."');
  RunSc('start BetterRDP');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    InstallBackgroundService;
    { Upgrade path: engine was linked before PrepareToInstall unlocked the DLL. }
    if EngineWasLinked then
      RelinkEngineServiceDll;
    { Connector depends on TermService, so install/start it after the relink restart. }
    InstallConnectorService;
  end;
end;

function InitializeUninstall(): Boolean;
begin
  { Stop the elevated host and the background services before removing files. }
  Exec('taskkill.exe', '/IM BetterRDP.exe /F', '', SW_HIDE, ewWaitUntilTerminated, KillResultCode);
  StopConnectorService;
  RunSc('delete BetterRDP.Connector');
  StopBackgroundService;
  RunSc('delete BetterRDP');
  RestoreTermServiceFromUninstall;
  CleanConnectorData;
  Result := True;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  CurrentDll: String;
begin
  NeedsRestart := False;
  EngineWasLinked := False;
  Exec('taskkill.exe', '/IM BetterRDP.exe /F', '', SW_HIDE, ewWaitUntilTerminated, KillResultCode);
  StopConnectorService;
  StopBackgroundService;

  { TermService keeps BetterRDP.SessionEngine.dll mapped while ServiceDll points at it.
    DeleteFile then fails with ERROR_ACCESS_DENIED (5) during upgrade — not a missing UAC grant. }
  CurrentDll := QueryCurrentServiceDll;
  if IsOurServiceDll(CurrentDll) then
  begin
    EngineWasLinked := True;
    Log('Engine ServiceDll linked — restoring stock termsrv to unlock ' + OurEngineDllLeaf);
    RestoreTermServiceFromUninstall;
  end;

  RelaxEngineAcls;
  Result := '';
end;
