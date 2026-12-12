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
                Application.Run(New MainForm(hasArg("--tray")))
            End Using
        End Sub

    End Module
End Namespace
