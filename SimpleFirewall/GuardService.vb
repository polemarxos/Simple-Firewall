Option Strict Off

Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.ServiceProcess
Imports System.Threading

Namespace SimpleFirewall

    ''' <summary>
    ''' The guard's switches live in marker files under %ProgramData% that only administrators can change.
    ''' The guard service reads them; the app writes them.
    ''' </summary>
    Public Module GuardConfig
        Public Const ServiceName As String = "SimpleFirewallGuard"
        Public Const StartupTaskName As String = "SimpleFirewall Startup"   ' the sign-in task (StartupManager), also used to restart the app

        Private Function Marker() As String
            Return Path.Combine(SecureStore.Folder(), "lockdown.on")
        End Function

        Private Function WatchdogMarker() As String
            Return Path.Combine(SecureStore.Folder(), "watchdog.on")
        End Function

        ''' <summary>Written by the app when it closes on purpose (Exit, update, Windows shutting down); removed at start.</summary>
        Public Function CleanExitMarker() As String
            Return Path.Combine(SecureStore.Folder(), "clean-exit")
        End Function

        ''' <summary>Written by the guard when it restarted the app; the app reads it, warns, and removes it.</summary>
        Public Function RestartedMarker() As String
            Return Path.Combine(SecureStore.Folder(), "watchdog-restart.txt")
        End Function

        Public Function LockdownEnabled() As Boolean
            Return FlagSet(Marker())
        End Function

        Public Sub SetLockdownEnabled(enabled As Boolean)
            SetFlag(Marker(), enabled)
        End Sub

        ''' <summary>Restart the app when something other than Exit closes it.</summary>
        Public Function WatchdogEnabled() As Boolean
            Return FlagSet(WatchdogMarker())
        End Function

        Public Sub SetWatchdogEnabled(enabled As Boolean)
            SetFlag(WatchdogMarker(), enabled)
        End Sub

        Private Function FlagSet(file As String) As Boolean
            Try
                Return IO.File.Exists(file)
            Catch
                Return False
            End Try
        End Function

        Private Sub SetFlag(file As String, enabled As Boolean)
            If enabled Then
                SecureStore.Ensure()          ' only SYSTEM and Administrators can change this folder
                IO.File.WriteAllText(file, "1")
            ElseIf IO.File.Exists(file) Then
                IO.File.Delete(file)
            End If
        End Sub
    End Module

    ''' <summary>
    ''' Windows service (runs as SYSTEM, starts at boot). Two jobs, each switched on by its own marker file:
    ''' - Lockdown: while the app is NOT running, keep the block-everything rules armed (boot, crash, kill, shutdown).
    ''' - Watchdog: if the app disappears without closing on purpose (killed or crashed), start it again through the
    '''   sign-in task (in the user's session, as administrator, no UAC prompt), at most 5 times in 10 minutes.
    ''' </summary>
    Public Class GuardService
        Inherits ServiceBase

        Private _timer As System.Threading.Timer
        Private _armedByUs As Boolean
        Private _busy As Integer
        Private _shuttingDown As Boolean

        ' watchdog
        Public Const MaxRestarts As Integer = 5
        Public Shared ReadOnly RestartWindow As TimeSpan = TimeSpan.FromMinutes(10)
        Private _missingTicks As Integer
        Private ReadOnly _restarts As New List(Of DateTime)
        Private _lastRestart As DateTime = DateTime.MinValue
        Private _gaveUpLogged As Boolean

        Public Sub New()
            ServiceName = GuardConfig.ServiceName
            CanStop = True
            CanShutdown = True
            AutoLog = False
        End Sub

        Protected Overrides Sub OnStart(args As String())
            Log.Write("Guard service started")
            _timer = New System.Threading.Timer(AddressOf Tick, Nothing, 0, 3000)
        End Sub

        Protected Overrides Sub OnStop()
            If _timer IsNot Nothing Then _timer.Dispose()
            Log.Write("Guard service stopped")
        End Sub

        Protected Overrides Sub OnShutdown()
            _shuttingDown = True
            Try
                If GuardConfig.LockdownEnabled() Then Call New FirewallManager().SetLockdown(True)
            Catch ex As Exception
                Log.Write("Guard: arming at shutdown failed", ex)
            End Try
        End Sub

        ' Is the window app (not this service) running? A named mutex can be created by any program, so look at the
        ' real processes instead: same exe file, running in a user session (the service itself is in session 0).
        Private Shared Function AppIsRunning() As Boolean
            Try
                Dim myPath As String = Path.GetFullPath(Environment.ProcessPath)
                Dim myId As Integer = Process.GetCurrentProcess().Id
                For Each p As Process In Process.GetProcessesByName(Path.GetFileNameWithoutExtension(myPath))
                    Try
                        If p.Id = myId OrElse p.SessionId = 0 Then Continue For
                        If String.Equals(Path.GetFullPath(p.MainModule.FileName), myPath, StringComparison.OrdinalIgnoreCase) Then Return True
                    Catch
                    Finally
                        p.Dispose()
                    End Try
                Next
            Catch ex As Exception
                Log.Write("Guard: could not look for the app process", ex)
            End Try
            Return False
        End Function

        Private Sub Tick(state As Object)
            If Interlocked.Exchange(_busy, 1) = 1 Then Return
            Try
                If AppIsRunning() Then
                    _armedByUs = False      ' the app lifts the lockdown itself while it runs
                    _missingTicks = 0
                    Return
                End If

                If GuardConfig.LockdownEnabled() Then
                    If Not _armedByUs Then
                        Call New FirewallManager().SetLockdown(True)
                        _armedByUs = True
                        Log.Write("Guard: lockdown armed because Simple Firewall is not running")
                    End If
                Else
                    _armedByUs = False
                End If

                If GuardConfig.WatchdogEnabled() Then TryRestartApp()
            Catch ex As Exception
                Log.Write("Guard: tick failed", ex)
            Finally
                Interlocked.Exchange(_busy, 0)
            End Try
        End Sub

        ''' <summary>The app is gone: start it again unless it closed on purpose, nobody is signed in, or it keeps dying.</summary>
        Private Sub TryRestartApp()
            If _shuttingDown Then Return
            If File.Exists(GuardConfig.CleanExitMarker()) Then                    ' closed on purpose (Exit, update, shutdown)
                _missingTicks = 0
                Return
            End If
            If (DateTime.Now - _lastRestart).TotalSeconds < 20 Then Return        ' the last restart may still be starting up
            _missingTicks += 1
            If _missingTicks < 2 Then Return                                      ' gone for two checks in a row (3-6 s)
            If Process.GetProcessesByName("explorer").Length = 0 Then Return      ' nobody signed in, or signing out

            Dim now As DateTime = DateTime.Now
            _restarts.RemoveAll(Function(t) now - t > RestartWindow)
            If _restarts.Count >= MaxRestarts Then
                If Not _gaveUpLogged Then
                    Log.Write($"Guard: Simple Firewall was closed {MaxRestarts} times in {RestartWindow.TotalMinutes} minutes - not restarting it again for now")
                    _gaveUpLogged = True
                End If
                Return
            End If
            _gaveUpLogged = False

            Try
                File.AppendAllText(GuardConfig.RestartedMarker(), now.ToString("o") & Environment.NewLine)
            Catch ex As Exception
                Log.Write("Guard: could not write the restart note", ex)
            End Try
            Dim psi As New ProcessStartInfo(SysPaths.System32("schtasks.exe"), $"/Run /TN ""{GuardConfig.StartupTaskName}""") With {
                .CreateNoWindow = True, .UseShellExecute = False}
            Using p As Process = Process.Start(psi)
                p.WaitForExit(15000)
                Log.Write($"Guard: Simple Firewall was closed without Exit - restarted it (schtasks exit code {If(p.HasExited, p.ExitCode.ToString(), "?")})")
            End Using
            _restarts.Add(now)
            _lastRestart = now
            _missingTicks = 0
        End Sub
    End Class
End Namespace
