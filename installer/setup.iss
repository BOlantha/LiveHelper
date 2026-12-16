; ────────────────────────────────────────────────────────────
;  LiveHelper 安装包配置（Inno Setup 6）
;
;  由 tools\publish.bat 调用，传入：
;    /DMyAppVersion  版本号
;    /DStageDir      待打包的目录
;    /DOutDir        输出目录
; ────────────────────────────────────────────────────────────

#ifndef MyAppVersion
  #define MyAppVersion "0.1.0"
#endif

#ifndef StageDir
  #define StageDir "..\dist\stage"
#endif

#ifndef OutDir
  #define OutDir "..\dist"
#endif

#define MyAppName "LiveHelper"
#define MyAppPublisher "LiveHelper"
#define MyAppExeName "LiveHelper.exe"
#define MyAppUrl "https://github.com/BOlantha/LiveHelper"

[Setup]
AppId={{8F3A2B14-7C5D-4E9A-B6F1-2D8C4A9E7B35}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppUrl}
AppSupportURL={#MyAppUrl}
AppUpdatesURL={#MyAppUrl}

; 装到用户目录，不需要管理员权限
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog

; 64 位
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

OutputDir={#OutDir}
OutputBaseFilename=LiveHelper-{#MyAppVersion}-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

; 卸载时保留用户数据（配置、插件配置都在 %LOCALAPPDATA%）
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName} {#MyAppVersion}

[Languages]
; ⚠ Inno Setup 6 官方包不带简体中文语言文件（ChineseSimplified.isl 需要单独下载）。
;   这里只用英文界面，但下面 [CustomMessages] 里把关键提示都换成了中文。
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
english.CreateDesktopIcon=创建桌面快捷方式
english.StartupIcon=开机自动启动（后台驻留托盘）
english.LaunchApp=立即运行 LiveHelper
english.CreateStartMenuIcon=添加到开始菜单

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "附加快捷方式:"
Name: "startmenuicon"; Description: "{cm:CreateStartMenuIcon}"; GroupDescription: "附加快捷方式:"
Name: "startupicon"; Description: "{cm:StartupIcon}"; GroupDescription: "启动选项:"; Flags: unchecked

[Files]
; 主程序和依赖
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

; .NET 8 桌面运行时安装包（检测到缺失时才用）
; ⚠ 这是微软官方原版，签名已验证（CN=.NET, O=Microsoft Corporation）
;   约 56MB，只在用户机器上没有 .NET 8 时才会被执行
Source: "prereq\windowsdesktop-runtime-8.0.11-win-x64.exe"; DestDir: "{tmp}"; \
    Flags: deleteafterinstall; Check: NeedsDotNet8

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: startmenuicon
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"; Tasks: startmenuicon
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon
Name: "{userstartup}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--tray"; Tasks: startupicon

[Run]
; 装完问要不要现在运行
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent

[Run]
; 运行时安装 —— 只在缺失时执行，静默安装，装完重启安装程序
Filename: "{tmp}\windowsdesktop-runtime-8.0.11-win-x64.exe"; \
    Parameters: "/install /quiet /norestart"; \
    StatusMsg: "正在安装 .NET 8 运行时（约 1 分钟）..."; \
    Check: NeedsDotNet8; \
    Flags: waituntilterminated

[UninstallRun]
; 卸载前先结束进程，否则文件删不掉
Filename: "{cmd}"; Parameters: "/c taskkill /f /im {#MyAppExeName}"; Flags: runhidden; RunOnceId: "KillApp"

[UninstallDelete]
; 只删安装目录，不动 %LOCALAPPDATA% 里的用户配置
Type: filesandordirs; Name: "{app}"

[Code]
// ── 检测 .NET 8 桌面运行时 ──
//
// ⚠ 两种检测方式，必须都试：
//   1. 查注册表 HKLM\SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\...
//      —— 官方推荐的判断方式
//   2. 查文件系统 C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App\8.*
//      —— 有些安装方式（如绿色版、或旧版安装器）不写注册表
//
// 实测：这台机器装了 8.0.34，但注册表里没有对应键，
// 只查注册表会误判成「没装」，导致重复安装运行时。

function HasDotNet8Files(): Boolean;
var
  FindRec: TFindRec;
  Base: String;
begin
  Result := False;
  Base := ExpandConstant('{commonpf}\dotnet\shared\Microsoft.WindowsDesktop.App');

  if not FindFirst(Base + '\8.*', FindRec) then
    Exit;

  try
    repeat
      if FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0 then
      begin
        Result := True;
        Exit;
      end;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end;
end;

function HasDotNet8Registry(): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;

  if RegGetSubkeyNames(HKLM64,
       'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App',
       Names) then
  begin
    for I := 0 to GetArrayLength(Names) - 1 do
    begin
      if Pos('8.', Names[I]) = 1 then
      begin
        Result := True;
        Exit;
      end;
    end;
  end;
end;

function NeedsDotNet8(): Boolean;
begin
  Result := not (HasDotNet8Registry() or HasDotNet8Files());
end;

function InitializeSetup(): Boolean;
begin
  // 缺运行时的情况交给 [Run] 段自动安装，这里不打断用户。
  Result := True;
end;

// 安装结束后检查运行时是否真的装上了。
//
// 为什么需要：运行时是静默安装的（/install /quiet），如果失败
// （权限不足、文件损坏、系统不支持）用户完全不知道，
// 然后主程序一启动就弹 Windows 那个「You must install .NET Runtime」框，
// 而且那个框的「Download it now」经常点了没反应（issue #2）。
//
// 这里在最后一步检查：如果还是缺，明确告诉用户怎么办 ——
// 直接给出微软官方下载地址，让用户手动装。
procedure CurStepChanged(CurStep: TSetupStep);
var
  ErrCode: Integer;
begin
  if CurStep = ssDone then
  begin
    if NeedsDotNet8() then
    begin
      MsgBox(
        'LiveHelper 需要的 .NET 8 桌面运行时没有安装成功。' + #13#10 + #13#10 +
        '主程序启动时会提示缺少运行时，请手动安装：' + #13#10 + #13#10 +
        '  1. 打开 https://dotnet.microsoft.com/download/dotnet/8.0' + #13#10 +
        '  2. 下载「.NET Desktop Runtime 8.0.x」Windows x64' + #13#10 +
        '  3. 安装完成后重新运行 LiveHelper' + #13#10 + #13#10 +
        '（安装包内的运行时文件可能损坏或静默安装失败）',
        mbInformation, MB_OK);

      // 尝试打开下载页，方便用户直接点
      ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet/8.0',
                '', '', SW_SHOWNORMAL, ewNoWait, ErrCode);
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{localappdata}\LiveHelper');
    if DirExists(DataDir) then
    begin
      if MsgBox('是否同时删除配置和日志？' + #13#10 + #13#10 +
                DataDir + #13#10 + #13#10 +
                '（插件配置和登录状态都在这里，删除后需要重新登录）',
                mbConfirmation, MB_YESNO) = IDYES then
        DelTree(DataDir, True, True, True);
    end;
  end;
end;
