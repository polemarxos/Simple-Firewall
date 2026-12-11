Option Strict Off

Imports System.Diagnostics
Imports System.IO

Namespace SimpleFirewall

    ''' <summary>
    ''' Full paths for the Windows tools we start. A bare name like "sc.exe" is searched for in the program's own
    ''' folder (and the current folder) first, so a planted copy there would run with administrator rights.
    ''' </summary>
    Public Module SysPaths
        Public Function System32(fileName As String) As String
            Return Path.Combine(Environment.SystemDirectory, fileName)
        End Function

        Public Function PowerShell() As String
            Return Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe")
        End Function

        Public Function Explorer() As String
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")
        End Function
    End Module

    ''' <summary>
    ''' %ProgramData%\SimpleFirewall: only SYSTEM and Administrators can change it. Holds everything the elevated
    ''' program or the guard service trusts (settings, lockdown marker, update downloads, audit baseline).
    ''' </summary>
    Public Module SecureStore
        Private _ensured As Boolean

        Public Function Folder() As String
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SimpleFirewall")
        End Function

        Public Sub Ensure()
            If _ensured Then Return
            Try
                Dim dir As String = Folder()
                Directory.CreateDirectory(dir)
                Dim icacls As String = SysPaths.System32("icacls.exe")
                ' owner = Administrators (an owner can always change permissions, so a standard user who created the
                ' folder first must not stay its owner), then clean up inherited permissions, then lock it down
                RunQuiet(icacls, $"""{dir}"" /setowner *S-1-5-32-544 /T /C /Q")
                RunQuiet(icacls, $"""{dir}"" /reset /T /C /Q")
                RunQuiet(icacls, $"""{dir}"" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F *S-1-5-32-545:(OI)(CI)RX /C /Q")
                _ensured = True
            Catch ex As Exception
                Log.Write("Could not lock down " & Folder(), ex)
            End Try
        End Sub

        Private Sub RunQuiet(exe As String, args As String)
            Dim psi As New ProcessStartInfo(exe, args) With {
                .CreateNoWindow = True, .UseShellExecute = False, .WorkingDirectory = Environment.SystemDirectory,
                .RedirectStandardOutput = True, .RedirectStandardError = True
            }
            Using p = Process.Start(psi)
                p.StandardOutput.ReadToEnd()
                p.WaitForExit(15000)
            End Using
        End Sub
    End Module

    ''' <summary>
    ''' Makes the running process harder to tamper with. Administrators can still read it and elevated tools that use
    ''' SeDebugPrivilege (Task Manager, Process Explorer) can still end it, but a plain "taskkill /f", a script or a
    ''' simple injector running as administrator can no longer terminate it, write to its memory or change this
    ''' protection. It also stops it from loading DLLs from network shares.
    ''' Admin-level malware can still get around this: it is an obstacle, not a guarantee.
    ''' </summary>
    Public Module ProcessHardening

        Private Declare Unicode Function ConvertStringSecurityDescriptorToSecurityDescriptorW Lib "advapi32" (stringSd As String, revision As Integer, ByRef sd As IntPtr, ByRef sdSize As Integer) As Boolean
        Private Declare Function SetKernelObjectSecurity Lib "advapi32" (handle As IntPtr, securityInformation As Integer, securityDescriptor As IntPtr) As Boolean
        Private Declare Function GetCurrentProcess Lib "kernel32" () As IntPtr
        Private Declare Function LocalFree Lib "kernel32" (hMem As IntPtr) As IntPtr
        Private Declare Function SetProcessMitigationPolicy Lib "kernel32" (policy As Integer, ByRef buffer As Integer, length As IntPtr) As Boolean

        Public Sub Apply()
            If Debugger.IsAttached Then Return          ' do not get in the way of debugging
            Try
                ProtectProcess()
            Catch ex As Exception
                Log.Write("Process protection failed", ex)
            End Try
            Try
                RestrictImageLoading()
            Catch ex As Exception
                Log.Write("Image-load policy failed", ex)
            End Try
        End Sub

        Private Sub ProtectProcess()
            Dim sd As IntPtr = IntPtr.Zero
            Dim size As Integer = 0
            Try
                ' SYSTEM: full access.  Administrators: query, read memory, read the descriptor, wait - nothing else
                ' (no terminate, no create thread, no virtual-memory write/operation, no suspend, no WRITE_DAC).
                ' OWNER RIGHTS (OW) gets the same: without it Windows silently lets the process owner (the admin account that
                ' started us) rewrite this list, grant itself "terminate", and then kill the app.
                If ConvertStringSecurityDescriptorToSecurityDescriptorW("D:P(A;;0x1FFFFF;;;SY)(A;;0x121410;;;BA)(A;;0x121410;;;OW)", 1, sd, size) Then
                    If Not SetKernelObjectSecurity(GetCurrentProcess(), 4, sd) Then   ' 4 = DACL_SECURITY_INFORMATION
                        Log.Write("SetKernelObjectSecurity failed (Windows error " & Runtime.InteropServices.Marshal.GetLastWin32Error() & ")")
                    End If
                End If
            Finally
                If sd <> IntPtr.Zero Then LocalFree(sd)
            End Try
        End Sub

        Private Sub RestrictImageLoading()
            ' PROCESS_MITIGATION_IMAGE_LOAD_POLICY: 1 = no images from network shares, 2 = none from low-integrity
            ' locations, 4 = prefer System32 for system DLLs
            Dim flags As Integer = 7
            If Not SetProcessMitigationPolicy(10, flags, New IntPtr(4)) Then      ' 10 = ProcessImageLoadPolicy
                Log.Write("SetProcessMitigationPolicy failed (Windows error " & Runtime.InteropServices.Marshal.GetLastWin32Error() & ")")
            End If
        End Sub
    End Module
End Namespace

Namespace SimpleFirewall

    Public Module FileUtil
        ''' <summary>Writes to a temporary file and then replaces the target, so a crash or power loss cannot leave a half-written file.</summary>
        Public Sub WriteAtomic(path As String, text As String)
            Dim tmp As String = path & ".tmp"
            File.WriteAllText(tmp, text)
            File.Move(tmp, path, True)
        End Sub
    End Module
End Namespace
