[Setup]
AppId=CinecorePlayer2026-CombinedDelta-1a11e70
AppName=CinecorePlayer Combined Incremental Update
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
OutputBaseFilename=CinecorePlayer-Windows-x64-Combined-Update
SetupIconFile=..\win-native\CinecoreWin\cinecore.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "{#PayloadDir}\delta-main.dll"; DestDir: "{tmp}"; Flags: dontcopy
Source: "{#PayloadDir}\delta-host.dll"; DestDir: "{tmp}"; Flags: dontcopy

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
  MainPath, HostPath, MainStage, HostStage, BackupDir, Failure, MainBefore, HostBefore: String;
  MainChanged, HostChanged, StagingOwned, ReplaceHost: Boolean;
begin
  Result := '';
  MainChanged := False;
  HostChanged := False;
  StagingOwned := False;
  MainPath := ExpandConstant('{app}\CinecorePlayer2026.dll');
  HostPath := ExpandConstant('{app}\VideoHost\VideoHost.dll');
  BackupDir := ExpandConstant('{app}\.cinecore-combined-delta-backup\');
  MainStage := MainPath + '.cinecore-delta-new';
  HostStage := HostPath + '.cinecore-delta-new';
  try
    if not FileExists(ExpandConstant('{app}\CinecorePlayer2026.exe')) then
      RaiseException('请选择 CinecorePlayer 的原安装目录。 / Select the existing CinecorePlayer installation folder.');
    if IsHash(MainPath, '{#MainAfter}') and IsHash(HostPath, '{#HostAfter}') then
    begin
      Log('The exact update is already installed; no files changed.');
      exit;
    end;
    if not FileExists(MainPath) or not FileExists(HostPath) then
      RaiseException('选中的目录缺少播放器组件；没有修改任何文件。 / Required CinecorePlayer files are missing.');
    MainBefore := UpperCase(GetSHA256OfFile(MainPath));
    HostBefore := UpperCase(GetSHA256OfFile(HostPath));
    if Pos(';' + MainBefore + '/' + HostBefore + ';', '{#AllowedPairs}') = 0 then
      RaiseException('选中的目录不是本补丁支持的版本；没有修改任何文件。 / Unsupported installation; no files changed.');
    ReplaceHost := CompareText(HostBefore, '{#HostAfter}') <> 0;
    if FileExists(MainStage) or FileExists(HostStage) then
      RaiseException('Previous staging files exist; no files changed.');
    StagingOwned := True;
    if not ForceDirectories(BackupDir + 'VideoHost') then RaiseException('Cannot create rollback directory.');
    BackupFile(MainPath, BackupDir + 'CinecorePlayer2026.dll', MainBefore);
    if ReplaceHost then BackupFile(HostPath, BackupDir + 'VideoHost\VideoHost.dll', HostBefore);
    StageFile('delta-main.dll', MainStage, '{#MainAfter}');
    if ReplaceHost then StageFile('delta-host.dll', HostStage, '{#HostAfter}');
    if not (IsHash(MainPath, MainBefore) and IsHash(HostPath, HostBefore)) then
      RaiseException('Installed files changed while the update was being staged.');
    if not MovePatchFile(MainStage, MainPath, 9) then RaiseException('Cannot replace the player DLL. Close CinecorePlayer.');
    MainChanged := True;
    if ReplaceHost then
    begin
      if not MovePatchFile(HostStage, HostPath, 9) then RaiseException('Cannot replace the VideoHost DLL. Close CinecorePlayer.');
      HostChanged := True;
    end;
    if not (IsHash(MainPath, '{#MainAfter}') and IsHash(HostPath, '{#HostAfter}')) then
      RaiseException('Installed DLL checksum mismatch.');
    Log('Both updated DLLs are installed and verified.');
  except
    Failure := GetExceptionMessage;
    if HostChanged then
      if not (CopyFile(BackupDir + 'VideoHost\VideoHost.dll', HostStage, False) and MovePatchFile(HostStage, HostPath, 9)) then
        Failure := Failure + ' VideoHost backup retained in ' + BackupDir;
    if MainChanged then
      if not (CopyFile(BackupDir + 'CinecorePlayer2026.dll', MainStage, False) and MovePatchFile(MainStage, MainPath, 9)) then
        Failure := Failure + ' Player backup retained in ' + BackupDir;
    if StagingOwned then
    begin
      DeleteFile(MainStage);
      DeleteFile(HostStage);
    end;
    Result := Failure;
  end;
end;
