; 负责安装和卸载，由 tools/build.ps1 -Publish -Installer 编译。界面在 HutaoLauncher.Setup，它内嵌这个安装包并静默运行。
; 目录名和注册表项被启动器的更新程序使用（InstalledApp.cs），不要修改 AppId。
#ifndef AppVersion
  #error 请使用 tools/build.ps1 -Publish -Installer
#endif
#define App "HutaoLauncher"
#define Exe "HutaoLauncher.exe"
#define Url "https://github.com/qianmokano/HutaoLauncher"

[Setup]
AppId={#App}
AppName={#App}
AppVersion={#AppVersion}
AppVerName={#App}
AppPublisher=qianmokano
AppPublisherURL={#Url}
VersionInfoVersion={#AppVersion}
; 位置由 HutaoLauncher.Setup 选择，用 /DIR 传入
DefaultDirName={autopf}\{#App}
DisableDirPage=yes
DirExistsWarning=no
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
; 占用检查在 PrepareToInstall 里做。Windows 自带的关闭程序功能可能会关掉正在运行的游戏
CloseApplications=no
SetupIconFile=..\src\HutaoLauncher\Assets\App.ico
UninstallDisplayIcon={app}\{#Exe}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\artifacts\obj\setup
OutputBaseFilename=package

[Languages]
Name: "zh"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Dirs]
; 目录可能是以前手动解压时创建的，卸载时也要删除（只删除空目录）
Name: "{app}"; Flags: uninsalwaysuninstall

[Files]
Source: "..\artifacts\publish\HutaoLauncher\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\{#App}"; Filename: "{app}\{#Exe}"
Name: "{autodesktop}\{#App}"; Filename: "{app}\{#Exe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#Exe}"; Description: "{cm:LaunchProgram,{#App}}"; Flags: postinstall nowait skipifsilent runascurrentuser

[UninstallDelete]
Type: filesandordirs; Name: "{app}\.update"

[Code]
const
  ListName = 'files.txt';
  SYNCHRONIZE = $00100000;
  { 与 MainWindow.xaml.cs 一致 }
  ProgressMessage = $8001;

var
  OldFiles: TArrayOfString;
  PreviousFolder: String;
  PreviousUninstaller: String;
  Maintenance: THandle;

function CreateMaintenanceMutex(Attributes: Integer; Owner: BOOL; Name: String): THandle;
  external 'CreateMutexW@kernel32.dll stdcall';
function WaitForMaintenance(Handle: THandle; Timeout: DWORD): DWORD;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function OpenEvent(Access: DWORD; Inherit: BOOL; Name: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';
function ReadAttributes(Name: String): DWORD;
  external 'GetFileAttributesW@kernel32.dll stdcall';
function GetNamedSecurityInfo(Name: String; ObjectType, Information: DWORD; var Owner: THandle; Group, Dacl, Sacl: THandle; var Descriptor: THandle): DWORD;
  external 'GetNamedSecurityInfoW@advapi32.dll stdcall';
function IsWellKnownSid(Sid: THandle; Kind: DWORD): BOOL;
  external 'IsWellKnownSid@advapi32.dll stdcall';
function LocalFree(Memory: THandle): THandle;
  external 'LocalFree@kernel32.dll stdcall';

{ 与 Updater.cs 共用。持有到安装或卸载进程退出，覆盖替换文件及登记卸载信息的整个过程。 }
function AcquireMaintenance: Boolean;
var
  Status: DWORD;
begin
  Result := Maintenance <> 0;
  if Result then
    Exit;
  Maintenance := CreateMaintenanceMutex(0, False, 'Global\HutaoLauncher.Maintenance');
  if Maintenance = 0 then
    Exit;
  Status := WaitForMaintenance(Maintenance, 0);
  Result := (Status = 0) or (Status = $80); { 已取得，或上次意外退出 }
  if not Result then
  begin
    CloseHandle(Maintenance);
    Maintenance := 0;
  end;
end;

{ 与 App.xaml.cs 的 InstanceName 一致 }
function IsLauncherRunning: Boolean;
var
  Handle: THandle;
begin
  Handle := OpenEvent(SYNCHRONIZE, False, 'Local\HutaoLauncher.Activate');
  Result := Handle <> 0;
  if Result then
    CloseHandle(Handle);
end;

{ 正在运行的 exe 和已加载的 dll 不能以写入方式打开 }
function IsInUse(const FileName: String): Boolean;
var
  Stream: TFileStream;
begin
  Result := False;
  if not FileExists(FileName) then
    Exit;
  try
    Stream := TFileStream.Create(FileName, fmOpenReadWrite or fmShareDenyNone);
    Stream.Free;
  except
    Result := True;
  end;
end;

function GetPreviousLocation: String;
begin
  if not RegQueryStringValue(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{#App}_is1', 'InstallLocation', Result) then
    Result := '';
end;

{ 可以继续时返回空字符串 }
function GetBlocker(const Folder: String): String;
begin
  Result := '';
  if not AcquireMaintenance or IsInUse(Folder + '\.update\lock') then
    Result := '正在安装、卸载或更新启动器，请稍后重试。'
  else if IsLauncherRunning or IsInUse(Folder + '\{#Exe}') then
    Result := '启动器正在运行，请先关闭。如果游戏正在运行，启动器会留在后台，请先退出游戏。'
  else if IsInUse(Folder + '\UnlockerStub.dll') then
    Result := '游戏正在使用启动器的文件，请先退出游戏。';
end;

{ 与 UpdateLayout.ReadList 一样，不接受安装目录以外的路径 }
function IsSafe(const Name: String): Boolean;
begin
  Result := (Name <> '') and (Pos('..', Name) = 0) and (Pos(':', Name) = 0) and (Name[1] <> '\');
end;

function ReadList(const Folder: String): TArrayOfString;
var
  I: Integer;
begin
  SetArrayLength(Result, 0);
  if not LoadStringsFromFile(Folder + '\' + ListName, Result) then
    Exit;
  for I := 0 to GetArrayLength(Result) - 1 do
    StringChangeEx(Result[I], '/', '\', True);
end;

{ 自动更新中断时，旧版和新版的清单可能还在 .update 里，安装目录里两个版本的文件都可能有 }
function ReadAllLists(const Folder: String): TArrayOfString;
var
  Parts, Part: TArrayOfString;
  I, J, Count: Integer;
begin
  SetArrayLength(Result, 0);
  SetArrayLength(Parts, 3);
  Parts[0] := Folder;
  Parts[1] := Folder + '\.update\old';
  Parts[2] := Folder + '\.update\new';
  for I := 0 to 2 do
  begin
    Part := ReadList(Parts[I]);
    Count := GetArrayLength(Result);
    SetArrayLength(Result, Count + GetArrayLength(Part));
    for J := 0 to GetArrayLength(Part) - 1 do
      Result[Count + J] := Part[J];
  end;
end;

procedure DeleteListed(const Root, Name: String);
var
  Folder: String;
begin
  if not IsSafe(Name) then
    Exit;
  DeleteFile(Root + '\' + Name);
  Folder := ExtractFileDir(Root + '\' + Name);
  { 不是空目录时 RemoveDir 会失败，用户自己放的文件会保留 }
  while (Length(Folder) > Length(Root)) and RemoveDir(Folder) do
    Folder := ExtractFileDir(Folder);
end;

function IsEmpty(const Folder: String): Boolean;
var
  Entry: TFindRec;
begin
  Result := True;
  if not FindFirst(Folder + '\*', Entry) then
    Exit;
  try
    repeat
      if (Entry.Name <> '.') and (Entry.Name <> '..') then
        Result := False;
    until not Result or not FindNext(Entry);
  finally
    FindClose(Entry);
  end;
end;

{ 文件夹由管理员创建，普通程序不能冒充。与 InstallLocation.cs 的 IsOwnedByAdministrators 一致。
  指向别处的链接不算，它的权限保护不了目标。 }
function IsOwnedByAdministrators(const Folder: String): Boolean;
var
  Owner, Descriptor: THandle;
begin
  Result := False;
  if not DirExists(Folder) or ((ReadAttributes(Folder) and $400) <> 0) then { FILE_ATTRIBUTE_REPARSE_POINT }
    Exit;
  Owner := 0;
  Descriptor := 0;
  { SE_FILE_OBJECT, OWNER_SECURITY_INFORMATION }
  if GetNamedSecurityInfo(Folder, 1, 1, Owner, 0, 0, 0, Descriptor) <> 0 then
    Exit;
  Result := IsWellKnownSid(Owner, 22) or IsWellKnownSid(Owner, 26); { SYSTEM，管理员组 }
  LocalFree(Descriptor);
end;

function RunIcacls(const Parameters: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\icacls.exe'), Parameters, '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function Protect(const Folder: String): Boolean;
begin
  Result := RunIcacls('"' + Folder + '" /setowner *S-1-5-32-544')
    and RunIcacls('"' + Folder + '" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F *S-1-5-32-545:(OI)(CI)RX');
end;

{ Program Files 本来就不允许普通程序修改 }
function IsInProgramFiles(const Folder: String): Boolean;
begin
  Result := Pos(Lowercase(ExpandConstant('{commonpf}\')), Lowercase(Folder)) = 1;
end;

{ 启动器以管理员身份运行，别的磁盘默认允许普通程序修改文件，所以要给安装目录单独设置权限：
  管理员和系统可以修改，其他用户只能读取和运行。只对新建的空目录和以前安装的目录设置，不改动用户已有的文件。 }
function PrepareFolder: String;
var
  Folder: String;
begin
  Result := '';
  Folder := ExpandConstant('{app}');
  if IsInProgramFiles(Folder) then
    Exit;
  { 已登记的安装位置，可以有文件。用户删除后，普通程序可能在原处重新创建了文件夹，这时当作新位置 }
  if (CompareText(RemoveBackslash(GetPreviousLocation), Folder) = 0) and IsOwnedByAdministrators(Folder) then
  begin
    if not Protect(Folder) then
      Result := '无法保护安装目录：' + Folder;
    Exit;
  end;
  RemoveDir(Folder);
  if DirExists(Folder) or FileExists(Folder) then
    Result := '安装位置已经有文件，请选择别的位置：' + Folder
  else if not ForceDirectories(Folder) then
    Result := '无法创建安装目录：' + Folder
  else if not Protect(Folder) or not IsEmpty(Folder) then
  begin
    RemoveDir(Folder);
    Result := '无法保护安装目录，请选择 NTFS 格式的本机硬盘：' + Folder;
  end;
end;

function CheckVersion(const Folder: String): String;
var
  Installed, Version: Int64;
begin
  Result := '';
  { 旧版可能打不开新版升级过的数据 }
  if GetPackedVersion(Folder + '\{#Exe}', Installed) and StrToVersion('{#AppVersion}', Version)
    and (ComparePackedVersion(Installed, Version) > 0) then
    Result := '已经安装了更新的版本，不能用旧版覆盖。';
end;

function CheckInstall: String;
var
  Folder: String;
begin
  Folder := ExpandConstant('{app}');
  Result := GetBlocker(Folder);
  if Result <> '' then
    Exit;
  PreviousFolder := RemoveBackslash(GetPreviousLocation);
  { 自动更新中断后可能没有 exe，但有 .update }
  if (PreviousFolder = '') or (CompareText(PreviousFolder, Folder) = 0)
    or not (FileExists(PreviousFolder + '\{#Exe}') or DirExists(PreviousFolder + '\.update')) then
    PreviousFolder := '';
  { 与 InstallLocation.cs 的 GetInstalled 一致。普通程序冒充的文件夹不清理，否则会以管理员身份删除它指定的文件 }
  if (PreviousFolder <> '') and not IsInProgramFiles(PreviousFolder) and not IsOwnedByAdministrators(PreviousFolder) then
    PreviousFolder := '';
  if PreviousFolder <> '' then
  begin
    { 用户的文件可能占用 unins000.exe，按实际登记的路径清理。 }
    PreviousUninstaller := '';
    if RegQueryStringValue(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{#App}_is1', 'UninstallString', PreviousUninstaller) then
    begin
      PreviousUninstaller := RemoveQuotes(PreviousUninstaller);
      if CompareText(ExtractFileDir(PreviousUninstaller), PreviousFolder) <> 0 then
        PreviousUninstaller := '';
    end;
    Result := GetBlocker(PreviousFolder);
    if Result = '' then
      Result := CheckVersion(PreviousFolder);
    { 目标也可能是指向原位置的别名，不能在安装后清掉新文件 }
    if (Result = '') and ((Pos(Lowercase(PreviousFolder + '\'), Lowercase(Folder)) = 1)
      or (DirExists(Folder) and not IsEmpty(Folder))) then
      Result := '移动时请选择原位置以外的空文件夹。';
  end;
  if Result = '' then
    Result := CheckVersion(Folder);
  if Result = '' then
    Result := PrepareFolder;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ErrorFile: String;
begin
  Result := CheckInstall;
  { 静默运行时没有窗口，把原因交给界面显示 }
  ErrorFile := ExpandConstant('{param:UIERROR|}');
  if (Result <> '') and (ErrorFile <> '') then
    SaveStringToFile(ErrorFile, Utf8Encode(Result), False);
end;

procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
var
  Window: Integer;
begin
  Window := StrToIntDef(ExpandConstant('{param:UIWND|0}'), 0);
  if (Window <> 0) and (MaxProgress > 0) then
    PostMessage(Window, ProgressMessage, Round(CurProgress * 1000.0 / MaxProgress), 0);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  NewFiles: TStringList;
  Files: TArrayOfString;
  I: Integer;
begin
  if CurStep = ssInstall then
    OldFiles := ReadAllLists(ExpandConstant('{app}'));
  { 新位置已经接管卸载登记和快捷方式，不能再运行旧卸载程序。只删除清单里的程序文件。 }
  if (CurStep = ssDone) and (PreviousFolder <> '') then
  begin
    Files := ReadAllLists(PreviousFolder);
    for I := 0 to GetArrayLength(Files) - 1 do
      DeleteListed(PreviousFolder, Files[I]);
    DeleteListed(PreviousFolder, ListName);
    if PreviousUninstaller <> '' then
    begin
      DeleteFile(PreviousUninstaller);
      DeleteFile(ChangeFileExt(PreviousUninstaller, '.dat'));
    end;
    DelTree(PreviousFolder + '\.update', True, True, True);
    RemoveDir(PreviousFolder);
  end;
  if CurStep <> ssPostInstall then
    Exit;
  { 移动后没有选择创建桌面快捷方式时，旧的会指向已删除的程序 }
  if (PreviousFolder <> '') and not WizardIsTaskSelected('desktopicon') then
    DeleteFile(ExpandConstant('{autodesktop}\{#App}.lnk'));
  { 删除旧版有、新版没有的文件 }
  NewFiles := TStringList.Create;
  try
    Files := ReadList(ExpandConstant('{app}'));
    for I := 0 to GetArrayLength(Files) - 1 do
      NewFiles.Add(Lowercase(Files[I]));
    if NewFiles.Count > 0 then
      for I := 0 to GetArrayLength(OldFiles) - 1 do
        if NewFiles.IndexOf(Lowercase(OldFiles[I])) < 0 then
          DeleteListed(ExpandConstant('{app}'), OldFiles[I]);
  finally
    NewFiles.Free;
  end;
end;

function InitializeUninstall: Boolean;
var
  Blocker: String;
begin
  Blocker := GetBlocker(ExpandConstant('{app}'));
  while Blocker <> '' do
  begin
    if SuppressibleMsgBox(Blocker, mbError, MB_RETRYCANCEL, IDCANCEL) <> IDRETRY then
      Break;
    Blocker := GetBlocker(ExpandConstant('{app}'));
  end;
  Result := Blocker = '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Files: TArrayOfString;
  I: Integer;
begin
  if CurUninstallStep <> usUninstall then
    Exit;
  { 自动更新可能加了安装程序不知道的文件 }
  Files := ReadAllLists(ExpandConstant('{app}'));
  for I := 0 to GetArrayLength(Files) - 1 do
    DeleteListed(ExpandConstant('{app}'), Files[I]);
  { 启动器为发送通知做的登记，见 ToastScheduler.cs }
  RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER, 'Software\Classes\AppUserModelId\{#App}');
end;
