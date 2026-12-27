; GithubUP · Inno Setup 安装脚本
; 开发者：ManYi（LuLu）　邮箱：womanyi2023@outlook.com　许可证：GPL-3.0-or-later
; 框架依赖版：不包含 .NET 运行时（目标电脑需 .NET 8 Desktop Runtime x64），包含完整 PortableGit、扩展文件夹与文档；安装过程不联网下载。
; 安装器只为当前用户配置 Git 环境（用户 PATH 段 + GITHUBUP_GIT_PATH），卸载时只移除自己加入的部分。

#define MyAppName "GithubUP"
#define MyAppVersion "0.2.0"
#define MyAppPublisher "ManYi（LuLu）"
#define MyAppURL "https://github.com/Womanyi/GithubUP"
#define MyAppExeName "GithubUP.exe"
#ifndef MyStageDir
  #define MyStageDir "..\pack\publish-fdd"
#endif
#ifndef MyOutputBase
  #define MyOutputBase "GithubUP-0.2.0-win-x64-fdd-setup"
#endif

[Setup]
AppId={{6F1D7D0E-3B7A-4E2B-9C6A-2F5D4A9B8C71}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
AppCopyright=Copyright (C) 2026 ManYi（LuLu）. GPL-3.0-or-later.
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription=GithubUP · GitHub 上传工具 安装程序（框架依赖版）
VersionInfoVersion=0.2.0.0
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoProductTextVersion={#MyAppVersion}
VersionInfoOriginalFileName=GithubUP-{#MyAppVersion}-win-x64-fdd-setup.exe
; 当前用户安装，不需要管理员权限，不写 HKLM
DefaultDirName={localappdata}\Programs\GithubUP
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\pack
OutputBaseFilename={#MyOutputBase}
SetupIconFile=..\src\GithubUP.App\Resources\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
LicenseFile=安装许可协议.txt
#ifdef FrameworkDependent
InfoBeforeFile=框架依赖版说明.txt
#endif
UsePreviousAppDir=yes
ChangesEnvironment=yes
CloseApplications=yes
RestartApplications=no
SetupLogging=yes
ShowLanguageDialog=no
AppMutex=GithubUP_Setup_Mutex

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式（默认不勾选）"; GroupDescription: "附加任务："; Flags: unchecked

[Files]
Source: "{#MyStageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\GithubUP"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Comment: "GithubUP · GitHub 上传工具"
Name: "{group}\用户协议"; Filename: "{app}\docs\用户协议.txt"; WorkingDir: "{app}\docs"
Name: "{group}\卸载 GithubUP"; Filename: "{uninstallexe}"
Name: "{autodesktop}\GithubUP"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "启动 GithubUP"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; 卸载不保留账号：数据目录整体删除；安装目录、开始菜单与 HKCU 卸载项由 Inno 处理。
Type: filesandordirs; Name: "{userappdata}\GithubUP"

[Code]
var
  CleanupOK: Boolean;

function NormalizeSegment(const S: String): String;
var
  T: String;
begin
  T := Trim(S);
  if (Length(T) >= 2) and (T[1] = '"') and (T[Length(T)] = '"') then
    T := Copy(T, 2, Length(T) - 2);
  while (Length(T) > 0) and (T[Length(T)] = '\') do
    Delete(T, Length(T), 1);
  Result := Lowercase(T);
end;

function HasPathSegment(const PathValue, Segment: String): Boolean;
var
  Rest, Part, Target: String;
  P: Integer;
begin
  Result := False;
  Target := NormalizeSegment(Segment);
  Rest := PathValue;
  while Rest <> '' do
  begin
    P := Pos(';', Rest);
    if P > 0 then
    begin
      Part := Copy(Rest, 1, P - 1);
      Rest := Copy(Rest, P + 1, Length(Rest) - P);
    end
    else
    begin
      Part := Rest;
      Rest := '';
    end;
    if (Part <> '') and (NormalizeSegment(Part) = Target) then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

function RemovePathSegment(const PathValue, Segment: String): String;
var
  Rest, Part, Target, Acc: String;
  P: Integer;
begin
  Target := NormalizeSegment(Segment);
  Rest := PathValue;
  Acc := '';
  while Rest <> '' do
  begin
    P := Pos(';', Rest);
    if P > 0 then
    begin
      Part := Copy(Rest, 1, P - 1);
      Rest := Copy(Rest, P + 1, Length(Rest) - P);
    end
    else
    begin
      Part := Rest;
      Rest := '';
    end;
    if (Part <> '') and (NormalizeSegment(Part) <> Target) then
    begin
      if Acc <> '' then
        Acc := Acc + ';';
      Acc := Acc + Part;
    end;
  end;
  Result := Acc;
end;

procedure ConfigureUserGitEnvironment;
var
  GitCmdDir, GitExe, PathValue, NewPath, OldMarker: String;
begin
  GitCmdDir := ExpandConstant('{app}\git\cmd');
  GitExe := GitCmdDir + '\git.exe';
  if not FileExists(GitExe) then
  begin
    Log('未找到内置 git.exe，跳过 Git 环境配置：' + GitExe);
    Exit;
  end;

  // 应用专用变量：GithubUP 的 GitRunner 会优先识别它；只影响当前用户，不影响其它软件。
  RegWriteExpandStringValue(HKCU, 'Environment', 'GITHUBUP_GIT_PATH', GitExe);

  // 若旧版本安装把另一个目录加进过 PATH，先移除旧的那一段（只移除我们自己记录的）。
  if RegQueryStringValue(HKCU, 'Software\GithubUP', 'PathAdded', OldMarker) then
  begin
    if (OldMarker <> '') and (NormalizeSegment(OldMarker) <> NormalizeSegment(GitCmdDir)) then
    begin
      if RegQueryStringValue(HKCU, 'Environment', 'Path', PathValue) and HasPathSegment(PathValue, OldMarker) then
      begin
        NewPath := RemovePathSegment(PathValue, OldMarker);
        RegWriteExpandStringValue(HKCU, 'Environment', 'Path', NewPath);
        Log('升级：已从用户 PATH 移除旧的内置 Git 目录：' + OldMarker);
      end;
      RegDeleteValue(HKCU, 'Software\GithubUP', 'PathAdded');
    end;
  end;

  if RegQueryStringValue(HKCU, 'Environment', 'Path', PathValue) then
  begin
    if not HasPathSegment(PathValue, GitCmdDir) then
    begin
      if PathValue = '' then
        NewPath := GitCmdDir
      else if Copy(PathValue, Length(PathValue), 1) = ';' then
        NewPath := PathValue + GitCmdDir
      else
        NewPath := PathValue + ';' + GitCmdDir;
      if RegWriteExpandStringValue(HKCU, 'Environment', 'Path', NewPath) then
      begin
        // 只有确实由本次安装追加时，才记录所有权供卸载时精确移除。
        RegWriteStringValue(HKCU, 'Software\GithubUP', 'PathAdded', GitCmdDir);
        Log('已把内置 Git 加入当前用户 PATH：' + GitCmdDir);
      end
      else
        Log('写入用户 PATH 失败：' + GitCmdDir);
    end
    else
      Log('用户 PATH 中已有内置 Git 目录，不重复添加：' + GitCmdDir);
  end
  else
  begin
    if RegWriteExpandStringValue(HKCU, 'Environment', 'Path', GitCmdDir) then
    begin
      RegWriteStringValue(HKCU, 'Software\GithubUP', 'PathAdded', GitCmdDir);
      Log('已创建用户 PATH 并加入内置 Git：' + GitCmdDir);
    end;
  end;

  RegWriteStringValue(HKCU, 'Software\GithubUP', 'InstalledGitDir', GitCmdDir);
  RegWriteStringValue(HKCU, 'Software\GithubUP', 'InstalledGitExe', GitExe);
end;

procedure RemoveUserGitEnvironment;
var
  GitCmdDir, GitExe, PathValue, NewPath, EnvGit, Marker: String;
begin
  GitCmdDir := ExpandConstant('{app}\git\cmd');
  GitExe := GitCmdDir + '\git.exe';

  if RegQueryStringValue(HKCU, 'Environment', 'GITHUBUP_GIT_PATH', EnvGit) then
  begin
    if NormalizeSegment(EnvGit) = NormalizeSegment(GitExe) then
      RegDeleteValue(HKCU, 'Environment', 'GITHUBUP_GIT_PATH');
  end;

  // 只移除安装器自己加入的那一段；用户后来手动加的其他路径全部保留。
  if RegQueryStringValue(HKCU, 'Software\GithubUP', 'PathAdded', Marker) then
  begin
    if (Marker <> '') and (NormalizeSegment(Marker) = NormalizeSegment(GitCmdDir)) then
    begin
      if RegQueryStringValue(HKCU, 'Environment', 'Path', PathValue) and HasPathSegment(PathValue, GitCmdDir) then
      begin
        NewPath := RemovePathSegment(PathValue, GitCmdDir);
        RegWriteExpandStringValue(HKCU, 'Environment', 'Path', NewPath);
        Log('已从当前用户 PATH 移除内置 Git 目录：' + GitCmdDir);
      end;
    end;
  end;

  RegDeleteValue(HKCU, 'Software\GithubUP', 'PathAdded');
  RegDeleteValue(HKCU, 'Software\GithubUP', 'InstalledGitDir');
  RegDeleteValue(HKCU, 'Software\GithubUP', 'InstalledGitExe');
  RegDeleteKeyIfEmpty(HKCU, 'Software\GithubUP');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    ConfigureUserGitEnvironment;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    // 先调用主程序去掉 Dsh-GitHub-UP 这一条登记（只尝试这一条，不动其他插件）。
    CleanupOK := True;
    if FileExists(ExpandConstant('{app}\GithubUP.exe')) then
    begin
      if not Exec(ExpandConstant('{app}\GithubUP.exe'), '--uninstall-cleanup', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
        CleanupOK := False
      else if ResultCode <> 0 then
        CleanupOK := False;
      if not CleanupOK then
        Log('--uninstall-cleanup 返回失败，扩展登记可能仍存在。');
    end;
    RemoveUserGitEnvironment;
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    if not CleanupOK then
      MsgBox('扩展登记可能没有完全移除。请在 DeepSeek Harness 的插件列表里删除已失效的 Dsh-GitHub-UP。' + #13#10 + 'GithubUP 本体、内置 Git、账号数据与用户环境变量已按卸载流程清理。', mbInformation, MB_OK);
  end;
end;
