Option Strict Off

Imports System.Diagnostics
Imports System.IO
Imports System.ServiceProcess
Imports System.Threading

Namespace SimpleFirewall

    ''' <summary>
    ''' The lockdown switch lives in a marker file under %ProgramData% that only administrators can change.
    ''' The guard service reads it; the app writes it.
    ''' </summary>
    Public Module GuardConfig
        Public Const ServiceName As String = "SimpleFirewallGuard"

        Private Function Folder() As String
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SimpleFirewall")
        End Function

        Private Function Marker() As String
            Return Path.Combine(Folder(), "lockdown.on")
        End Function

        Public Function LockdownEnabled() As Boolean
            Try
                Return File.Exists(Marker())
            Catch
                Return False
            End Try
        End Function

        Public Sub SetLockdownEnabled(enabled As Boolean)
            If enabled Then
                Directory.CreateDirectory(Folder())
                LockDown(Folder())
                File.WriteAllText(Marker(), "1")
            Else
                If File.Exists(Marker()) Then File.Delete(Marker())
            End If
        End Sub

        ' Only SYSTEM and Administrators may change the folder; everyone else can only read.
        Private Sub LockDown(dir As String)
            Try
                Dim psi As New ProcessStartInfo("icacls.exe",
                    $"""{dir}"" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F *S-1-5-32-545:(OI)(CI)RX") With {
                    .CreateNoWindow = True, .UseShellExecute = False, .RedirectStandardOutput = True, .RedirectStandardError = True
                }
                Using p = Process.Start(psi)
                    p.StandardOutput.ReadToEnd()
                    p.WaitForExit(10000)
                End Using
            Catch ex As Exception
                Log.Write("Could not restrict the guard folder", ex)
            End Try
        End Sub
    End Module

    ''' <summary>
    ''' Windows service (runs as SYSTEM, starts at boot). While lockdown is enabled and the app is NOT running
    ''' it keeps the block-everything rules armed - at boot, after the app crashes or is killed, and at shutdown.
    ''' </summary>
    Public Class GuardService
        Inherits ServiceBase

        Private _timer As System.Threading.Timer
        Private _armedByUs As Boolean
        Private _busy As Integer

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
            Try
                If GuardConfig.LockdownEnabled() Then Call New FirewallManager().SetLockdown(True)
            Catch ex As Exception
                Log.Write("Guard: arming at shutdown failed", ex)
            End Try
        End Sub

        Private Shared Function AppIsRunning() As Boolean
            Dim m As Mutex = Nothing
            Try
                If Mutex.TryOpenExisting("Global\SimpleFirewall_SingleInstance", m) Then
                    m.Dispose()
                    Return True
                End If
            Catch
            End Try
            Return False
        End Function

        Private Sub Tick(state As Object)
            If Interlocked.Exchange(_busy, 1) = 1 Then Return
            Try
                If Not GuardConfig.LockdownEnabled() Then
                    _armedByUs = False
                    Return
                End If
                If AppIsRunning() Then
                    _armedByUs = False      ' the app lifts the lockdown itself while it runs
                    Return
                End If
                If _armedByUs Then Return

                Call New FirewallManager().SetLockdown(True)
                _armedByUs = True
                Log.Write("Guard: lockdown armed because Simple Firewall is not running")
            Catch ex As Exception
                Log.Write("Guard: tick failed", ex)
            Finally
                Interlocked.Exchange(_busy, 0)
            End Try
        End Sub
    End Class
End Namespace
