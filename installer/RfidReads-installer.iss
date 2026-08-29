; Inno Setup 6 脚本：RfidReads 安装包
; 编译方式：运行仓库根目录 build-installer.ps1，或用 ISCC.exe 打开本文件编译

#define MyAppName "RFID 标签读取器"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "RfidReads"
#define MyAppExeName "RfidReads.exe"

[Setup]
AppId={{8F3E6A2C-1B4D-4C8E-9A57-D2F0B6C81E34}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\RfidReads
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=output
OutputBaseFilename=RfidReads-Setup-{#MyAppVersion}
SetupIconFile=..\RfidReads\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}:"
Name: "lanws"; Description: "允许局域网设备订阅 WebSocket（端口 45000）"; GroupDescription: "网络选项:"; Flags: unchecked

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; 卸载前保险：仅结束由本安装目录启动的 java 进程（不影响系统其他 Java 程序）
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -Command ""Get-Process java -ErrorAction SilentlyContinue | Where-Object {{ $_.Path -like '{app}\*' }} | Stop-Process -Force"""; Flags: runhidden; RunOnceId: "KillJava"

[Code]
procedure AddFirewallRule(RuleName, ExePath: String);
var
  Rc: Integer;
begin
  Exec(ExpandConstant('{sys}\netsh.exe'),
    'advfirewall firewall delete rule name="' + RuleName + '"', '', SW_HIDE, ewWaitUntilTerminated, Rc);
  Exec(ExpandConstant('{sys}\netsh.exe'),
    'advfirewall firewall add rule name="' + RuleName + '" dir=in action=allow program="' + ExePath + '" enable=yes',
    '', SW_HIDE, ewWaitUntilTerminated, Rc);
end;

procedure RemoveFirewallRule(RuleName: String);
var
  Rc: Integer;
begin
  Exec(ExpandConstant('{sys}\netsh.exe'),
    'advfirewall firewall delete rule name="' + RuleName + '"', '', SW_HIDE, ewWaitUntilTerminated, Rc);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Rc: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    // 防火墙放行主程序与 Java 服务（端口 8000 / 45000 首次运行不再弹窗）
    AddFirewallRule('RfidReads-App', ExpandConstant('{app}\RfidReads.exe'));
    AddFirewallRule('RfidReads-Java', ExpandConstant('{app}\libs\runtime\bin\java.exe'));

    // 可选任务：允许局域网设备订阅 WebSocket（否则仅本机可订阅）
    if WizardIsTaskSelected('lanws') then
      Exec(ExpandConstant('{sys}\netsh.exe'),
        'http add urlacl url=http://+:45000/ sddl=D:(A;;GX;;;WD)',
        '', SW_HIDE, ewWaitUntilTerminated, Rc);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Rc: Integer;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RemoveFirewallRule('RfidReads-App');
    RemoveFirewallRule('RfidReads-Java');
    Exec(ExpandConstant('{sys}\netsh.exe'),
      'http delete urlacl url=http://+:45000/', '', SW_HIDE, ewWaitUntilTerminated, Rc);
  end;
end;
