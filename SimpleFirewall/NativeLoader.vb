Option Strict Off

Imports System.IO
Imports System.Reflection
Imports System.Runtime.InteropServices

Namespace SimpleFirewall

    ''' <summary>
    ''' Makes sure TraceEvent's native KernelTraceControl.dll can be found.
    ''' TraceEvent looks for it in an "amd64" folder next to the program. A single-file or published build
    ''' does not have that folder, which gives "The specified module could not be found". The DLL is embedded
    ''' in this program (see the .vbproj) and is copied to "amd64" next to the exe the first time it is needed.
    ''' </summary>
    Public Module NativeLoader

        Private Declare Unicode Function LoadLibraryW Lib "kernel32" (lpFileName As String) As IntPtr
        Private Declare Unicode Function GetModuleHandleW Lib "kernel32" (lpModuleName As String) As IntPtr

        Private _ready As Boolean

        Public Sub EnsureKernelTraceControl()
            If _ready Then Return
            If GetModuleHandleW("KernelTraceControl.dll") <> IntPtr.Zero Then
                _ready = True
                Return
            End If

            Dim exeDir As String = Path.GetDirectoryName(Environment.ProcessPath)
            Dim arch As String = If(Environment.Is64BitProcess, "amd64", "x86")
            Dim targetDir As String = Path.Combine(exeDir, arch)
            Dim target As String = Path.Combine(targetDir, "KernelTraceControl.dll")

            If Not File.Exists(target) Then
                Using res As Stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("KernelTraceControl.dll")
                    If res Is Nothing Then
                        Throw New FileNotFoundException(
                            "KernelTraceControl.dll was not found. Copy it from the NuGet package " &
                            "(microsoft.diagnostics.tracing.traceevent\build\native\amd64) to: " & target)
                    End If
                    Directory.CreateDirectory(targetDir)
                    Using fs As New FileStream(target, FileMode.Create, FileAccess.Write, FileShare.Read)
                        res.CopyTo(fs)
                    End Using
                End Using
                Log.Write("Extracted KernelTraceControl.dll to " & target)
            End If

            ' load it by full path now, so later lookups by name find the loaded module
            If LoadLibraryW(target) = IntPtr.Zero Then
                Throw New InvalidOperationException("Could not load " & target & " (Windows error " & Marshal.GetLastWin32Error() & ")")
            End If
            _ready = True
        End Sub
    End Module
End Namespace
