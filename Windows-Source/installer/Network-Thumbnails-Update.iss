[Setup]
AppId=CinecorePlayer2026-NetworkThumbnailsDelta-ac6a2ed
AppName=CinecorePlayer Thumbnail Update
AppVersion=0.4.1
DefaultDirName={code:ExistingInstallDir}
DisableDirPage=no
DisableProgramGroupPage=yes
UsePreviousAppDir=no
CreateAppDir=yes
Uninstallable=no
CreateUninstallRegKey=no
AppMutex=Cinecore.Avalonia.SingleInstance
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=no
RestartApplications=no
OutputDir={#OutputDir}
OutputBaseFilename=CinecorePlayer-Windows-x64-Network-Thumbnails-Update
SetupIconFile=..\win-native\CinecoreWin\cinecore.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "{#PayloadDir}\delta-main.dll"; DestDir: "{tmp}"; Flags: dontcopy

[Code]
function MovePatchFile(const ExistingName, NewName: String; Flags: Cardinal): Boolean;
  external 'MoveFileExW@kernel32.dll stdcall';

function ExistingInstallDir(Param: String): String;
begin
  if not RegQueryStringValue(HKLM64,
    'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{6F3C2B1E-8E4A-4C57-9B0D-3C1E2A7F5D21}_is1',
    'InstallLocation', Result) or (Result = '') then
    Result := ExpandConstant('{autopf}\Cinecore Player 2026');
end;

function IsHash(const Path, Expected: String): Boolean;
begin
  Result := False;
  if FileExists(Path) then
    Result := CompareText(GetSHA256OfFile(Path), Expected) = 0;
end;

procedure StageFile(const PayloadName, StagedName, Expected: String);
begin
  ExtractTemporaryFile(PayloadName);
  if not CopyFile(ExpandConstant('{tmp}\') + PayloadName, StagedName, True) then
    RaiseException('Cannot stage the update file.');
  if not IsHash(StagedName, Expected) then
    RaiseException('Staged update checksum mismatch.');
end;

procedure BackupFile(const Original, Backup, Expected: String);
begin
  if not FileExists(Backup) then
    if not CopyFile(Original, Backup, True) then
      RaiseException('Cannot create the rollback backup.');
  if not IsHash(Backup, Expected) then
    RaiseException('Existing rollback backup does not match the compatible base.');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  MainPath, HostPath, MainStage, BackupDir, Failure, MainBefore: String;
  MainChanged, StagingOwned: Boolean;
begin
  Result := '';
  MainChanged := False;
  StagingOwned := False;
  MainPath := ExpandConstant('{app}\CinecorePlayer2026.dll');
  HostPath := ExpandConstant('{app}\VideoHost\VideoHost.dll');
  BackupDir := ExpandConstant('{app}\.cinecore-network-thumbnails-backup\');
  MainStage := MainPath + '.cinecore-delta-new';
  try
    if not FileExists(ExpandConstant('{app}\CinecorePlayer2026.exe')) then
      RaiseException('请选择 CinecorePlayer 的原安装目录。 / Select the existing CinecorePlayer installation folder.');
    if IsHash(MainPath, '{#MainAfter}') and IsHash(HostPath, '{#HostBefore}') then
    begin
      Log('The exact update is already installed; no files changed.');
      exit;
    end;
    if not FileExists(MainPath) then RaiseException('Missing installed CinecorePlayer DLL.');
    MainBefore := UpperCase(GetSHA256OfFile(MainPath));
    if (Pos(';' + MainBefore + ';', '{#AllowedPlayerHashes}') = 0) or not IsHash(HostPath, '{#HostBefore}') then
      RaiseException('当前版本不是兼容的 a4e8061 / 1a11e70 / ccab7b6 / ac6a2ed；没有修改任何文件。 / Incompatible base; no files changed.');
    if FileExists(MainStage) then
      RaiseException('Previous staging files exist; no files changed.');
    StagingOwned := True;
    if not ForceDirectories(BackupDir) then RaiseException('Cannot create rollback directory.');
    BackupFile(MainPath, BackupDir + 'CinecorePlayer2026.dll', MainBefore);
    StageFile('delta-main.dll', MainStage, '{#MainAfter}');
    if not (IsHash(MainPath, MainBefore) and IsHash(HostPath, '{#HostBefore}')) then
      RaiseException('Installed files changed while the update was being staged.');
    if not MovePatchFile(MainStage, MainPath, 9) then RaiseException('Cannot replace the player DLL. Close CinecorePlayer.');
    MainChanged := True;
    if not (IsHash(MainPath, '{#MainAfter}') and IsHash(HostPath, '{#HostBefore}')) then
      RaiseException('Installed DLL checksum mismatch.');
    Log('Player DLL is installed; VideoHost is unchanged.');
  except
    Failure := GetExceptionMessage;
        Failure := Failure + ' VideoHost backup retained in ' + BackupDir;
    if MainChanged then
      if not (CopyFile(BackupDir + 'CinecorePlayer2026.dll', MainStage, False) and MovePatchFile(MainStage, MainPath, 9)) then
        Failure := Failure + ' Player backup retained in ' + BackupDir;
    if StagingOwned then
    begin
      DeleteFile(MainStage);
    end;
    Result := Failure;
  end;
end;
