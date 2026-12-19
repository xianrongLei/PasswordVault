; PasswordVault 安装版脚本（per-user 安装，免 UAC）
#define MyAppName "PasswordVault"
#define MyAppVersion "1.1.0"
#define MyAppExeName "PasswordVault.exe"

[Setup]
AppId={{7E3B9C41-52D8-4F6A-9B1E-PV1100000001}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher=leixianrong
AppPublisherURL=https://github.com/xianrongLei/PasswordVault
AppSupportURL=https://github.com/xianrongLei/PasswordVault/issues
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
LicenseFile=LICENSE
OutputDir=installer-output
OutputBaseFilename={#MyAppName}-Setup-{#MyAppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务:"
Name: "autostart"; Description: "Windows 登录后自动启动（静默进托盘）"; GroupDescription: "附加任务:"

[Files]
; 单文件 exe 旁边必须带原生 DLL（wpfgfx_cor3/PresentationNative/e_sqlite3 等），只装 exe 会 DllNotFoundException 闪退
Source: "publish\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--silent"; Description: "立即启动 {#MyAppName}"; Flags: nowait postinstall skipifsilent runascurrentuser

[Code]
// 安装/卸载前先退出正在运行的实例（数据在用户目录，不受影响）
procedure StopApp();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{cmd}'), '/C taskkill /IM {#MyAppExeName} /F >NUL 2>&1', '',
       SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopApp();
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    StopApp();
end;
