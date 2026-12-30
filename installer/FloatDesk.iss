#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"

[Setup]
AppId=Whitesoak.FloatDesk
AppName=FloatDesk
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}.0
AppPublisher=Whitesoak
AppPublisherURL=https://github.com/Whitesoak/FloatDesk
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\FloatDesk
DisableDirPage=no
DisableProgramGroupPage=yes
UsePreviousTasks=no
WizardStyle=modern dynamic
SetupIconFile=..\build\FloatDesk.ico
UninstallDisplayIcon={app}\FloatDesk.exe
OutputDir=..\build
OutputBaseFilename=FloatDesk-{#AppVersion}-Setup
Compression=lzma2
SolidCompression=yes

[Languages]
Name: "zhcn"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Messages]
WizardSelectTasks=启动设置
SelectTasksDesc=要在登录 Windows 时自动启动 FloatDesk 吗？
SelectTasksLabel2=开启后，FloatDesk 会驻留在系统托盘，不会弹出面板。以后可以右键单击托盘图标更改此选项。

[Tasks]
Name: "autostart"; Description: "开机自启（仅当前用户）"; Flags: unchecked

[Files]
Source: "..\build\FloatDesk.exe"; DestDir: "{app}"

[Icons]
Name: "{autoprograms}\FloatDesk"; Filename: "{app}\FloatDesk.exe"

[Registry]
Root: HKCU; Subkey: "{#RunKey}"; ValueName: "FloatDesk"; ValueType: string; ValueData: "{code:StartupCommand}"; Tasks: autostart
Root: HKCU; Subkey: "{#RunKey}"; ValueName: "FloatDesk"; Flags: deletevalue; Tasks: not autostart; Check: ShouldDisableStartup

[Run]
Filename: "{app}\FloatDesk.exe"; Description: "运行 FloatDesk"; Flags: nowait postinstall skipifsilent

[Code]
var
  LastDirectory: String;

function StartupCommand(Param: String): String;
begin
  Result := ExpandConstant('"{app}\FloatDesk.exe" --tray');
end;

function OwnsStartup: Boolean;
var
  Current: String;
begin
  Result := RegQueryStringValue(HKCU, '{#RunKey}', 'FloatDesk', Current) and
    (CompareText(Current, StartupCommand('')) = 0);
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  { Read the tray setting once per destination. Going back must preserve edits. }
  if (CurPageID = wpSelectTasks) and not WizardSilent and (LastDirectory <> WizardDirValue) then
  begin
    LastDirectory := WizardDirValue;
    if OwnsStartup then WizardSelectTasks('autostart')
    else WizardSelectTasks('!autostart');
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID <> wpSelectTasks) or not WizardIsTaskSelected('autostart') then Exit;
  if Length(StartupCommand('')) > 260 then
  begin
    SuppressibleMsgBox('开机自启命令过长，请选择较短的安装路径或取消勾选。', mbError, MB_OK, IDOK);
    Result := False;
  end
  else if RegValueExists(HKCU, '{#RunKey}', 'FloatDesk') and not OwnsStartup then
    Result := SuppressibleMsgBox('已有其他名为 FloatDesk 的启动项。要改用本次安装的程序吗？',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
end;

function ShouldDisableStartup: Boolean;
begin
  Result := not WizardSilent and OwnsStartup;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  { The tray can enable startup after installation or redirect it to another copy. }
  if (CurUninstallStep = usPostUninstall) and OwnsStartup then
    RegDeleteValue(HKCU, '{#RunKey}', 'FloatDesk');
end;
