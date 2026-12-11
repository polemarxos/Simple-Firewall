Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Reflection
Imports System.Security
Imports System.Security.Principal
Imports System.Text

Namespace SimpleFirewall

    ''' <summary>
    ''' - "SimpleFirewall Startup" scheduled task: runs the app (elevated, hidden in the tray) when you sign in.
    ''' - "SimpleFirewallGuard" Windows service: keeps the lockdown armed while the app is not running.
    ''' Both run the exe with elevated rights, so they are only created when the exe sits in a folder that
    ''' standard users cannot write to (Program Files, Windows). Otherwise a user could replace the exe and
    ''' get administrator rights.
    ''' </summary>
    Public Module StartupManager

        Public Const LogonTaskName As String = GuardConfig.StartupTaskName
        Private Const LegacyBootTaskName As String = "SimpleFirewall Lockdown at Boot"

        ' ---------- safety check ----------

        Private Function UnderFolder(fullPath As String, folder As String) As Boolean
            If String.IsNullOrEmpty(folder) Then Return False
            Dim f As String = Path.GetFullPath(folder).TrimEnd("\"c) & "\"
            Return Path.GetFullPath(fullPath).StartsWith(f, StringComparison.OrdinalIgnoreCase)
        End Function

        Public Function IsSafeLocation() As Boolean
            Try
                Dim cmd As String = "", prefix As String = ""
                GetLaunchCommand(cmd, prefix)
                Dim target As String = cmd
                If prefix <> "" Then target = Assembly.GetEntryAssembly().Location   ' started as "dotnet X.dll"
                Return UnderFolder(target, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) _
                    OrElse UnderFolder(target, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)) _
                    OrElse UnderFolder(target, Environment.GetFolderPath(Environment.SpecialFolder.Windows))
            Catch
                Return False
            End Try
        End Function

        Private Sub EnsureSafeLocation()
            If Not IsSafeLocation() Then
                Throw New InvalidOperationException(
                    "For security, startup and lockdown can only be set up when Simple Firewall is installed in a folder " &
                    "that standard users cannot modify (for example C:\Program Files\SimpleFirewall)." & vbCrLf & vbCrLf &
                    "These features start the program with administrator rights, so a user-writable folder would let anyone " &
                    "replace it." & vbCrLf & vbCrLf & "Install it with the setup program (build-installer.bat), or copy the " &
                    "published files to Program Files and run it from there." & vbCrLf & vbCrLf & "Current location: " & LaunchTarget())
            End If
        End Sub

        ' ---------- start at sign-in (scheduled task) ----------

        Public Function IsStartupEnabled() As Boolean
            Dim output As String = ""
            Return RunTool("schtasks.exe", $"/Query /TN ""{LogonTaskName}""", output) = 0
        End Function

        Public Sub EnableStartup()
            EnsureSafeLocation()
            Dim cmd As String = "", prefix As String = ""
            GetLaunchCommand(cmd, prefix)
            Dim user = WindowsIdentity.GetCurrent().Name

            Dim trigger = "<LogonTrigger><Enabled>true</Enabled><UserId>" & Esc(user) & "</UserId></LogonTrigger>"
            Dim principal = "<UserId>" & Esc(user) & "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel>"
            CreateTask(LogonTaskName, "Starts Simple Firewall in the tray when you sign in.", trigger, principal, cmd, prefix & "--tray")
        End Sub

        Public Sub DisableStartup()
            DeleteTask(LogonTaskName)
        End Sub

        ' ---------- lockdown guard (Windows service) ----------

        Public Function IsGuardInstalled() As Boolean
            Dim output As String = ""
            Return RunTool("sc.exe", "query " & GuardConfig.ServiceName, output) = 0
        End Function

        Public Sub EnableBootArm()
            InstallGuardService()
            GuardConfig.SetLockdownEnabled(True)
            StartGuardService()
        End Sub

        ''' <summary>Watchdog on: the guard service restarts the app when something other than Exit closes it.</summary>
        Public Sub EnableWatchdog()
            InstallGuardService()
            GuardConfig.SetWatchdogEnabled(True)
            StartGuardService()
        End Sub

        Public Sub DisableWatchdog()
            Try
                GuardConfig.SetWatchdogEnabled(False)
            Catch ex As Exception
                Log.Write("Could not clear the watchdog marker", ex)
            End Try
            If Not GuardConfig.LockdownEnabled() Then RemoveGuardService()
        End Sub

        Private Sub StartGuardService()
            Dim output As String = ""
            RunTool("sc.exe", "start " & GuardConfig.ServiceName, output)   ' fails harmlessly if it is already running
        End Sub

        Private Sub InstallGuardService()
            EnsureSafeLocation()
            Dim cmd As String = "", prefix As String = ""
            GetLaunchCommand(cmd, prefix)
            Dim binPath As String = """" & cmd & """ " & prefix & "--service"

            DeleteTask(LegacyBootTaskName)   ' older versions used a boot task

            Dim output As String = ""
            Dim binEscaped As String = binPath.Replace(Chr(34), "\" & Chr(34))
            Dim common As String = GuardConfig.ServiceName & " binPath= """ & binEscaped & """ start= auto obj= LocalSystem " &
                                   "DisplayName= ""Simple Firewall Guard"" depend= BFE/MpsSvc"
            Dim code As Integer = RunTool("sc.exe", "create " & common, output)
            If code = 1073 Then code = RunTool("sc.exe", "config " & common, output)   ' already exists
            If code <> 0 Then Throw New InvalidOperationException("Could not install the guard service: " & output)

            RunTool("sc.exe", $"description {GuardConfig.ServiceName} ""Keeps network traffic blocked while Simple Firewall is not running (Lockdown) and restarts it if something else closes it.""", output)
            RunTool("sc.exe", $"failure {GuardConfig.ServiceName} reset= 86400 actions= restart/5000/restart/5000/restart/5000", output)
        End Sub

        Public Sub DisableBootArm()
            Try
                GuardConfig.SetLockdownEnabled(False)
            Catch ex As Exception
                Log.Write("Could not clear the lockdown marker", ex)
            End Try
            If Not GuardConfig.WatchdogEnabled() Then RemoveGuardService()
            DeleteTask(LegacyBootTaskName)
        End Sub

        ''' <summary>Stops and deletes the guard service (also used by the uninstaller).</summary>
        Public Sub RemoveGuardService()
            Dim output As String = ""
            RunTool("sc.exe", "stop " & GuardConfig.ServiceName, output)
            For i As Integer = 1 To 20      ' wait up to ~5 s for the service to stop
                If RunTool("sc.exe", "query " & GuardConfig.ServiceName, output) <> 0 OrElse output.Contains("STOPPED") Then Exit For
                Threading.Thread.Sleep(250)
            Next
            RunTool("sc.exe", "delete " & GuardConfig.ServiceName, output)
            DeleteTask(LegacyBootTaskName)
        End Sub

        ''' <summary>Called at startup when lockdown or the watchdog is on: reinstalls the guard if it is missing and starts it.</summary>
        Public Sub EnsureGuardInstalled()
            If Not IsGuardInstalled() Then InstallGuardService()
            StartGuardService()      ' it was stopped by an update; harmless if already running
        End Sub

        ''' <summary>Full path of the program the tasks will launch (shown to the user).</summary>
        Public Function LaunchTarget() As String
            Dim cmd As String = "", prefix As String = ""
            GetLaunchCommand(cmd, prefix)
            Return (cmd & " " & prefix).Trim()
        End Function

        ' ---------- internals ----------

        Private Sub GetLaunchCommand(ByRef command As String, ByRef prefixArgs As String)
            Dim exe As String = Environment.ProcessPath
            If Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase) Then
                ' started as "dotnet SimpleFirewall.dll"
                command = exe
                prefixArgs = """" & Assembly.GetEntryAssembly().Location & """ "
            Else
                command = exe
                prefixArgs = ""
            End If
        End Sub

        Private Function Esc(s As String) As String
            Return SecurityElement.Escape(s)
        End Function

        Private Sub CreateTask(name As String, description As String, triggerXml As String, principalXml As String,
                               command As String, arguments As String)
            Dim lines As New List(Of String) From {
                "<?xml version=""1.0"" encoding=""UTF-16""?>",
                "<Task version=""1.4"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">",
                "  <RegistrationInfo><Description>" & Esc(description) & "</Description></RegistrationInfo>",
                "  <Triggers>" & triggerXml & "</Triggers>",
                "  <Principals><Principal id=""Author"">" & principalXml & "</Principal></Principals>",
                "  <Settings>",
                "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>",
                "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>",
                "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>",
                "    <AllowHardTerminate>true</AllowHardTerminate>",
                "    <StartWhenAvailable>true</StartWhenAvailable>",
                "    <Enabled>true</Enabled>",
                "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>",
                "    <Priority>4</Priority>",
                "  </Settings>",
                "  <Actions Context=""Author"">",
                "    <Exec>",
                "      <Command>" & Esc(command) & "</Command>",
                "      <Arguments>" & Esc(arguments) & "</Arguments>",
                "      <WorkingDirectory>" & Esc(Path.GetDirectoryName(command)) & "</WorkingDirectory>",
                "    </Exec>",
                "  </Actions>",
                "</Task>"
            }

            SecureStore.Ensure()      ' the task definition is read by schtasks with administrator rights: keep it where only administrators can write
            Dim tmp = Path.Combine(SecureStore.Folder(), "sfw_" & Guid.NewGuid().ToString("N") & ".xml")
            Try
                File.WriteAllText(tmp, String.Join(vbCrLf, lines), Encoding.Unicode) ' schtasks wants UTF-16
                Dim output As String = ""
                Dim code = RunTool("schtasks.exe", $"/Create /TN ""{name}"" /XML ""{tmp}"" /F", output)
                If code <> 0 Then Throw New InvalidOperationException("Could not create scheduled task """ & name & """: " & output)
            Finally
                Try
                    File.Delete(tmp)
                Catch
                End Try
            End Try
        End Sub

        Private Sub DeleteTask(name As String)
            Dim output As String = ""
            RunTool("schtasks.exe", $"/Delete /TN ""{name}"" /F", output) ' ignore "task not found"
        End Sub

        Private Function RunTool(fileName As String, args As String, ByRef output As String) As Integer
            Dim psi As New ProcessStartInfo(SysPaths.System32(fileName), args) With {
                .WorkingDirectory = Environment.SystemDirectory,
                .CreateNoWindow = True,
                .UseShellExecute = False,
                .RedirectStandardOutput = True,
                .RedirectStandardError = True
            }
            Using p = Process.Start(psi)
                Dim o = p.StandardOutput.ReadToEnd()
                Dim e = p.StandardError.ReadToEnd()
                p.WaitForExit()
                output = (o & " " & e).Trim()
                Return p.ExitCode
            End Using
        End Function

    End Module
End Namespace
