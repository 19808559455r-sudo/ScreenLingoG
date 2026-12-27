; ScreenLingoG 0.5.4 无模型版安装器脚本（Inno Setup 7）
; 构建：scripts\build-installer.ps1 -NoModels
; 发布目录：..\artifacts\ScreenLingoG-0.5.4-NoModels-win-x64
; 本版本不附带 Hy-MT3 7B / 1.8B 翻译模型，用户需在“模型”页导入自己的 GGUF。

#define MyAppName "ScreenLingoG"
#define MyAppVersion "0.5.4"
#define MyAppPublisher "ScreenLingoG contributors"
#define MyAppExeName "ScreenLingoG.exe"

[Setup]
AppId={{59ABD007-76ED-4089-ACA1-27B0E41215E0}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion} (无模型版)
AppPublisher={#MyAppPublisher}
AppCopyright=Copyright (C) 2026 ScreenLingoG contributors
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
AllowNoIcons=yes
LicenseFile={#SourcePath}\..\licenses\Apache-2.0.txt
OutputDir={#SourcePath}\..\artifacts\ScreenLingoG-{#MyAppVersion}-NoModels-Setup
OutputBaseFilename=ScreenLingoG-{#MyAppVersion}-NoModels-Setup
SetupIconFile={#SourcePath}\..\src\ScreenLingoG.App\Assets\screenlingog.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName} (#MyAppVersion 无模型版)
Compression=lzma2/fast
SolidCompression=no
; No translation weights are bundled, so this installer is a single EXE and does not need
; disk spanning. DiskSpanning stays off explicitly so Setup.exe never depends on .bin files.
DiskSpanning=no
WizardStyle=modern
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=commandline
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
UsePreviousAppDir=yes
CloseApplications=yes
RestartApplications=no
ShowLanguageDialog=auto
VersionInfoVersion=0.5.4.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription=ScreenLingoG No-Models Setup
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoOriginalFileName=ScreenLingoG-{#MyAppVersion}-NoModels-Setup.exe

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[CustomMessages]
english.InstallVCRuntime=Installing Microsoft Visual C++ Runtime...
chinesesimplified.InstallVCRuntime=正在安装 Microsoft Visual C++ 运行库...

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Dirs]
; The application stores settings, history, logs and imported models inside the installation
; folder. Grant modify access to this data folder so a normal (non-elevated) run can write it.
Name: "{app}\Data"; Permissions: users-modify

[Files]
Source: "{#SourcePath}\..\artifacts\ScreenLingoG-{#MyAppVersion}-NoModels-win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\使用说明"; Filename: "{app}\README.txt"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\redist\vc_redist.x64.exe"; Parameters: "/install /quiet /norestart"; StatusMsg: "{cm:InstallVCRuntime}"; Flags: runhidden waituntilterminated; Check: NeedVCRuntime and IsAdminInstallMode
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
function NeedVCRuntime: Boolean;
begin
  Result := (not FileExists(ExpandConstant('{sys}\msvcp140.dll'))) or
            (not FileExists(ExpandConstant('{sys}\vcruntime140.dll'))) or
            (not FileExists(ExpandConstant('{sys}\vcruntime140_1.dll')));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    { The optional startup entry is created by the application in HKCU. }
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'ScreenLingoG');
    { Also remove the pre-rebrand ScreenLingo startup entry, if any. }
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'ScreenLingo');
  end;
end;
