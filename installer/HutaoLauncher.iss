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

function OpenEvent(Access: DWORD; Inherit: BOOL; Name: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';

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
function GetBlocker: String;
begin
  Result := '';
  if IsLauncherRunning or IsInUse(ExpandConstant('{app}\{#Exe}')) then
    Result := '启动器正在运行，请先关闭。如果游戏正在运行，启动器会留在后台，请先退出游戏。'
  else if IsInUse(ExpandConstant('{app}\UnlockerStub.dll')) then
    Result := '游戏正在使用启动器的文件，请先退出游戏。';
end;

{ 与 UpdateLayout.ReadList 一样，不接受安装目录以外的路径 }
function IsSafe(const Name: String): Boolean;
begin
  Result := (Name <> '') and (Pos('..', Name) = 0) and (Pos(':', Name) = 0) and (Name[1] <> '\');
end;

function ReadList: TArrayOfString;
var
  I: Integer;
begin
  SetArrayLength(Result, 0);
  if not LoadStringsFromFile(ExpandConstant('{app}\') + ListName, Result) then
    Exit;
  for I := 0 to GetArrayLength(Result) - 1 do
    StringChangeEx(Result[I], '/', '\', True);
end;

procedure DeleteListed(const Name: String);
var
  Root, Folder: String;
begin
  if not IsSafe(Name) then
    Exit;
  Root := ExpandConstant('{app}');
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

{ 启动器以管理员身份运行，别的磁盘默认允许普通程序修改文件，所以要给安装目录单独设置权限：
  管理员和系统可以修改，其他用户只能读取和运行。只对新建的空目录设置，不改动用户已有的文件。 }
function PrepareFolder: String;
var
  Folder: String;
  Code: Integer;
begin
  Result := '';
  Folder := ExpandConstant('{app}');
  if Pos(Lowercase(ExpandConstant('{commonpf}\')), Lowercase(Folder)) = 1 then
    Exit;
  { 已登记的安装位置，上次安装时已经设置过 }
  if CompareText(RemoveBackslash(GetPreviousLocation), Folder) = 0 then
    Exit;
  RemoveDir(Folder);
  if DirExists(Folder) or FileExists(Folder) then
    Result := '安装位置已经有文件，请选择别的位置：' + Folder
  else if not ForceDirectories(Folder) then
    Result := '无法创建安装目录：' + Folder
  else if not Exec(ExpandConstant('{sys}\icacls.exe'), '"' + Folder + '" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F *S-1-5-32-545:(OI)(CI)RX',
    '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) or not IsEmpty(Folder) then
  begin
    RemoveDir(Folder);
    Result := '无法保护安装目录，请选择 NTFS 格式的本机硬盘：' + Folder;
  end;
end;

function CheckInstall: String;
var
  Installed, Version: Int64;
begin
  Result := GetBlocker;
  if Result <> '' then
    Exit;
  { 旧版可能打不开新版升级过的数据 }
  if GetPackedVersion(ExpandConstant('{app}\{#Exe}'), Installed) and StrToVersion('{#AppVersion}', Version)
    and (ComparePackedVersion(Installed, Version) > 0) then
    Result := '已经安装了更新的版本，不能用旧版覆盖。'
  else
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
    OldFiles := ReadList;
  if CurStep <> ssPostInstall then
    Exit;
  { 删除旧版有、新版没有的文件 }
  NewFiles := TStringList.Create;
  try
    Files := ReadList;
    for I := 0 to GetArrayLength(Files) - 1 do
      NewFiles.Add(Lowercase(Files[I]));
    if NewFiles.Count > 0 then
      for I := 0 to GetArrayLength(OldFiles) - 1 do
        if NewFiles.IndexOf(Lowercase(OldFiles[I])) < 0 then
          DeleteListed(OldFiles[I]);
  finally
    NewFiles.Free;
  end;
end;

function InitializeUninstall: Boolean;
var
  Blocker: String;
begin
  Blocker := GetBlocker;
  while Blocker <> '' do
  begin
    if SuppressibleMsgBox(Blocker, mbError, MB_RETRYCANCEL, IDCANCEL) <> IDRETRY then
      Break;
    Blocker := GetBlocker;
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
  Files := ReadList;
  for I := 0 to GetArrayLength(Files) - 1 do
    DeleteListed(Files[I]);
  { 启动器为发送通知做的登记，见 ToastScheduler.cs }
  RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER, 'Software\Classes\AppUserModelId\{#App}');
end;
