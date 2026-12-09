; Inno Setup script for Simple Firewall (works with Inno Setup 6 and 7)
; Build with build-installer.bat (publishes the app into ..\publish first), or open this file in Inno Setup.

#define AppName "Simple Firewall"
#define AppVersion "2.0.0"
#define AppExe "SimpleFirewall.exe"

[Setup]
AppId={{B7E0C3C2-6D4B-4C79-9E5F-3A1F2D8A9C11}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Simple Firewall
DefaultDirName={autopf}\SimpleFirewall
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=..\installer-output
OutputBaseFilename=SimpleFirewall-Setup-{#AppVersion}
SetupIconFile=..\SimpleFirewall\app.ico
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#if Ver >= 0x07000000
; Inno Setup 7 builds 32-bit installers by default; this app is 64-bit only
SetupArchitecture=x64
#endif
; the app holds this mutex while it is running; Setup asks you to close it first
AppMutex=SimpleFirewall_SingleInstance

[Tasks]
Name: "startup"; Description: "Start Simple Firewall when I sign in to Windows"; GroupDescription: "Startup:"
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Parameters: "--enable-startup"; Flags: shellexec runhidden waituntilterminated; Tasks: startup
Filename: "{app}\{#AppExe}"; Description: "Launch {#AppName}"; Flags: nowait postinstall shellexec skipifsilent

[UninstallDelete]
; created by the app at runtime (TraceEvent native library)
Type: filesandordirs; Name: "{app}\amd64"

[UninstallRun]
; removes the scheduled tasks and the lockdown rules, so you are never left without network access
Filename: "{app}\{#AppExe}"; Parameters: "--uninstall"; Flags: runhidden waituntilterminated; RunOnceId: "SfwUninstall"

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    if MsgBox('Also delete all firewall rules that Simple Firewall created?', mbConfirmation, MB_YESNO) = IDYES then
      Exec(ExpandConstant('{app}\{#AppExe}'), '--remove-rules', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
end;
