; Inno Setup script for Simple Firewall (works with Inno Setup 6 and 7)
; Build with build-installer.bat (publishes the app into ..\publish first), or open this file in Inno Setup.

#define AppName "Simple Firewall"
#ifndef AppVersion
  #define AppVersion "2.1.2"
#endif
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
; the setup speaks Greek on a Greek Windows, English otherwise (the language list only shows when neither fits)
ShowLanguageDialog=auto

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
; Greek.isl: Inno Setup's Greek translation (jrsoftware/issrc, Files/Languages/Unofficial)
Name: "greek"; MessagesFile: "Greek.isl"

[CustomMessages]
english.StartupTask=Start Simple Firewall when I sign in to Windows
english.StartupGroup=Startup:
english.DesktopIcon=Create a &desktop shortcut
english.ShortcutsGroup=Shortcuts:
english.LaunchApp=Launch {#AppName}
greek.StartupTask=Εκκίνηση του Simple Firewall με τη σύνδεση στα Windows
greek.StartupGroup=Εκκίνηση:
greek.DesktopIcon=Δημιουργία συντόμευσης στην &επιφάνεια εργασίας
greek.ShortcutsGroup=Συντομεύσεις:
greek.LaunchApp=Εκκίνηση του {#AppName}
english.DeleteRules=Also delete all firewall rules that Simple Firewall created?
greek.DeleteRules=Να διαγραφούν και όλοι οι κανόνες τείχους προστασίας που δημιούργησε το Simple Firewall;

[Tasks]
Name: "startup"; Description: "{cm:StartupTask}"; GroupDescription: "{cm:StartupGroup}"
Name: "desktopicon"; Description: "{cm:DesktopIcon}"; GroupDescription: "{cm:ShortcutsGroup}"; Flags: unchecked

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
; Windows caches program icons (Start menu, notifications); refresh it so a new icon shows up after an update
Filename: "{sys}\ie4uinit.exe"; Parameters: "-show"; Flags: runhidden nowait skipifdoesntexist
Filename: "{app}\{#AppExe}"; Parameters: "--enable-startup"; Flags: shellexec runhidden waituntilterminated; Tasks: startup
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall shellexec skipifsilent
; started by the in-app updater (it passes /UPDATE=1): bring the new version back up in the tray
Filename: "{app}\{#AppExe}"; Parameters: "--tray"; Flags: nowait shellexec; Check: IsUpdateRun

[UninstallDelete]
; created by the app at runtime (TraceEvent native library)
Type: filesandordirs; Name: "{app}\amd64"

[UninstallRun]
; removes the scheduled tasks and the lockdown rules, so you are never left without network access
Filename: "{app}\{#AppExe}"; Parameters: "--uninstall"; Flags: runhidden waituntilterminated; RunOnceId: "SfwUninstall"

[Code]
function IsUpdateRun: Boolean;
begin
  Result := ExpandConstant('{param:update|0}') = '1';
end;

// the lockdown guard service runs SimpleFirewall.exe, so it must be stopped before the file is replaced
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop SimpleFirewallGuard', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(2500);
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    if MsgBox(CustomMessage('DeleteRules'), mbConfirmation, MB_YESNO) = IDYES then
      Exec(ExpandConstant('{app}\{#AppExe}'), '--remove-rules', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
end;
