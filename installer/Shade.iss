; Shade installer (Inno Setup 6). Built by build.cmd → dist\Shade-Setup-<version>.exe
; Per-user install: no administrator rights needed.

#define AppName "Shade"
#define AppVersion "1.0.2"
#define AppExe "Shade.exe"
#define Bin "..\bin\Release\net48"

[Setup]
AppId={{3C975FF4-672A-4790-A694-19009E308C31}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
AppCopyright={#AppName}
VersionInfoVersion={#AppVersion}
VersionInfoCompany={#AppName}
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
DisableReadyPage=yes
MinVersion=10.0.19041
OutputDir=..\dist
OutputBaseFilename=Shade-Setup-{#AppVersion}
SetupIconFile=..\Shade.ico
WizardImageFile=wizard-100.bmp,wizard-200.bmp
WizardSmallImageFile=wizard-small-100.bmp,wizard-small-200.bmp
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
WizardSizePercent=100
ShowLanguageDialog=auto
CloseApplications=force
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[CustomMessages]
en.Startup=Start Shade with Windows
ru.Startup=Запускать Shade вместе с Windows
en.Launch=Launch Shade
ru.Launch=Запустить Shade

[Tasks]
Name: "startup"; Description: "{cm:Startup}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Bin}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Bin}\{#AppExe}.config"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; same value the app itself writes from Settings → "Launch at startup"
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Shade"; ValueData: """{app}\{#AppExe}"""; Tasks: startup; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:Launch}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExe}"; Flags: runhidden; RunOnceId: "StopShade"

[Code]
// An update started from inside Shade (/RELAUNCH) closes it first, so start it again at the end:
// after a successful install, and also when setup failed or stopped, so Shade never stays closed.
procedure DeinitializeSetup;
var
  Dir: String;
  Code: Integer;
begin
  if Pos('/RELAUNCH', Uppercase(GetCmdTail)) = 0 then Exit;
  Dir := '';
  try
    Dir := ExpandConstant('{app}');
  except
    Dir := '';
  end;
  if Dir = '' then
    RegQueryStringValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{3C975FF4-672A-4790-A694-19009E308C31}_is1', 'InstallLocation', Dir);
  if (Dir <> '') and FileExists(AddBackslash(Dir) + '{#AppExe}') then
    ShellExec('', AddBackslash(Dir) + '{#AppExe}', '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;

// Shade allows one running copy. Stop any copy (also one started from another folder)
// so the new one can start; notes and settings are saved as you type, nothing is lost.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(300);
  Result := '';
end;

// Autostart can also be switched on from inside the app; remove it on uninstall
// when it points to this installation.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  V: String;
begin
  if (CurUninstallStep = usUninstall) and
     RegQueryStringValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Shade', V) and
     (Pos(Lowercase(ExpandConstant('{app}')), Lowercase(V)) > 0) then
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Shade');
end;
