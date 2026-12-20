Imports System.Collections.Generic
Imports System.Linq
Imports System.Runtime.InteropServices
Imports System.ServiceProcess
Imports System.Threading
Imports System.Windows.Forms

' every DllImport / Declare of this program looks only in the Windows system folder
<Assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)>

Namespace SimpleFirewall
    Public Module Program

        Private Declare Unicode Function RegisterWindowMessage Lib "user32" Alias "RegisterWindowMessageW" (lpString As String) As Integer
        Private Declare Function PostMessage Lib "user32" Alias "PostMessageW" (hWnd As IntPtr, msg As Integer, wParam As IntPtr, lParam As IntPtr) As Boolean

        ''' <summary>Window message a second instance broadcasts so the running one shows its window.</summary>
        Public ReadOnly ShowMeMessage As Integer = RegisterWindowMessage("SimpleFirewall_ShowMe")

        <STAThread>
        Public Sub Main(args As String())
            Dim hasArg = Function(name As String) args.Any(Function(a) a.Equals(name, StringComparison.OrdinalIgnoreCase))

            ' ---- layout check on a build machine: draws the LAN tab with made-up devices, touches nothing else ----
            Dim shot As Integer = Array.FindIndex(args, Function(a) a.Equals("--ui-shot", StringComparison.OrdinalIgnoreCase))
            If shot >= 0 AndAlso shot + 1 < args.Length Then
                UiShots.Render(args(shot + 1))
                Return
            End If

            ' ---- the lockdown guard service (started by the Service Control Manager) ----
            If hasArg("--service") Then
                If Not hasArg("--no-hardening") Then ProcessHardening.Apply()
                ServiceBase.Run(New GuardService())
                Return
            End If

            ' ---- command-line helpers (used by the installer) ----

            ' Installer: create the "start at sign-in" task.
            If hasArg("--enable-startup") Then
                Try
                    StartupManager.EnableStartup()
                Catch ex As Exception
                    Log.Write("--enable-startup failed", ex)
                End Try
                Return
            End If

            ' Uninstaller: remove the task and the guard service, and make sure the user is never left offline.
            If hasArg("--uninstall") Then
                Try
                    StartupManager.DisableStartup()
                Catch ex As Exception
                    Log.Write("Removing the startup task failed", ex)
                End Try
                Try
                    GuardConfig.SetWatchdogEnabled(False)     ' so the guard can't restart the app during uninstall
                    StartupManager.DisableBootArm()
                    StartupManager.RemoveGuardService()
                    SettingsGuard.Forget()
                Catch ex As Exception
                    Log.Write("Removing the guard service failed", ex)
                End Try
                Try
                    Dim fw As New FirewallManager()
                    fw.RemoveLockdownRules()
                    If fw.GetDefaultOutbound().All(Function(v) v = 0) Then fw.SetDefaultOutboundBlocked(False)
                Catch ex As Exception
                    Log.Write("Cleaning up the lockdown rules failed", ex)
                End Try
                Return
            End If

            ' Uninstaller (optional): delete every rule this app created.
            If hasArg("--remove-rules") Then
                Try
                    Call New FirewallManager().RemoveAllOurRules()
                Catch ex As Exception
                    Log.Write("Removing rules failed", ex)
                End Try
                Return
            End If

            ' ---- normal start ----

            ' Only one instance at a time; a second start just brings the first window forward.
            Dim createdNew As Boolean = False
            Using mtx As New Mutex(True, "Global\SimpleFirewall_SingleInstance", createdNew)
                If Not createdNew Then
                    If Not hasArg("--tray") Then
                        PostMessage(New IntPtr(&HFFFF), ShowMeMessage, IntPtr.Zero, IntPtr.Zero)   ' HWND_BROADCAST
                    End If
                    Return
                End If

                If Not hasArg("--no-hardening") Then ProcessHardening.Apply()

                ' The app is running again, so lift the lockdown immediately - unless "Block all internet" (panic) is on:
                ' that stays until you turn it off, also across a restart or after the app was killed.
                Try
                    Call New FirewallManager().SetLockdown(GuardConfig.PanicOn())
                Catch ex As Exception
                    Log.Write("Lifting the lockdown at startup failed", ex)
                End Try

                Try
                    IO.Directory.SetCurrentDirectory(IO.Path.GetDirectoryName(Environment.ProcessPath))
                Catch
                End Try

                Application.SetHighDpiMode(HighDpiMode.SystemAware)
                Application.EnableVisualStyles()
                Application.SetCompatibleTextRenderingDefault(False)
                Try
                    Lang.Init(AppSettings.Load().Language)
                Catch ex As Exception
                    Log.Write("Could not read the language setting", ex)
                End Try
                CheckSettingsChangedWhileOff()
                Application.Run(New MainForm(hasArg("--tray")))
            End Using
        End Sub

        ''' <summary>
        ''' Before the settings are used: were they changed or deleted while Simple Firewall wasn't running? If so, ask
        ''' whether to undo that (put back the last version the app saved itself) or keep it.
        ''' </summary>
        Private Sub CheckSettingsChangedWhileOff()
            Try
                Dim changed As List(Of String) = SettingsGuard.FindChangesWhileOff()
                If changed.Count > 0 Then
                    Log.Write("Changed while Simple Firewall wasn't running: " & String.Join(", ", changed))
                    Dim list As String = String.Join(vbCrLf, changed.Select(Function(n) "  - " & SettingsGuard.FriendlyName(n)))
                    Dim answer = MessageBox.Show(
                        Tr("These Simple Firewall files were changed or deleted while the app wasn't running:") & vbCrLf & vbCrLf &
                        list & vbCrLf & vbCrLf &
                        Tr("If you didn't do this, another program may have. Undo the changes?") & vbCrLf & vbCrLf &
                        Tr("Yes: put back the last version Simple Firewall saved.  No: keep the changes."),
                        Tr("Simple Firewall"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button1, MessageBoxOptions.DefaultDesktopOnly)
                    If answer = DialogResult.Yes Then
                        Dim failed As List(Of String) = SettingsGuard.Undo(changed)
                        If failed.Count > 0 Then
                            MessageBox.Show(Tr("These could not be undone, because the saved copy was changed or deleted too:") & vbCrLf & vbCrLf &
                                            String.Join(vbCrLf, failed.Select(Function(n) "  - " & SettingsGuard.FriendlyName(n))) & vbCrLf & vbCrLf &
                                            Tr("Check them in Settings, and scan your PC for malware."),
                                            Tr("Simple Firewall"), MessageBoxButtons.OK, MessageBoxIcon.Warning,
                                            MessageBoxDefaultButton.Button1, MessageBoxOptions.DefaultDesktopOnly)
                            SettingsGuard.Accept(failed)
                        End If
                        Lang.Init(AppSettings.Load().Language)        ' the language may have changed back
                    Else
                        SettingsGuard.Accept(changed)
                        Log.Write("Kept the changes")
                    End If
                End If
                SettingsGuard.Accept()          ' first start with this check: record the current files (no write if unchanged)
            Catch ex As Exception
                Log.Write("The settings check failed", ex)
            End Try
        End Sub

    End Module
End Namespace
