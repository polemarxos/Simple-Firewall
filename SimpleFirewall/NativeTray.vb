Option Strict On

Imports System.Collections.Generic
Imports System.Drawing
Imports System.Reflection
Imports System.Runtime.InteropServices
Imports System.Windows.Forms

Namespace SimpleFirewall

    ''' <summary>
    ''' Tray notifications with Simple Firewall's own icon. WinForms' ShowBalloonTip only offers Windows' info / warning /
    ''' error symbols; Shell_NotifyIcon with NIIF_USER shows our icon instead. Falls back to ShowBalloonTip if the
    ''' NotifyIcon's window can't be reached.
    ''' </summary>
    Public Module NativeTray

        <StructLayout(LayoutKind.Sequential, CharSet:=CharSet.Unicode)>
        Private Structure NOTIFYICONDATAW
            Public cbSize As UInteger
            Public hWnd As IntPtr
            Public uID As UInteger
            Public uFlags As UInteger
            Public uCallbackMessage As UInteger
            Public hIcon As IntPtr
            <MarshalAs(UnmanagedType.ByValTStr, SizeConst:=128)> Public szTip As String
            Public dwState As UInteger
            Public dwStateMask As UInteger
            <MarshalAs(UnmanagedType.ByValTStr, SizeConst:=256)> Public szInfo As String
            Public uTimeoutOrVersion As UInteger
            <MarshalAs(UnmanagedType.ByValTStr, SizeConst:=64)> Public szInfoTitle As String
            Public dwInfoFlags As UInteger
            Public guidItem As Guid
            Public hBalloonIcon As IntPtr
        End Structure

        Private Const NIM_MODIFY As UInteger = 1
        Private Const NIF_INFO As UInteger = &H10
        Private Const NIIF_USER As UInteger = 4
        Private Const NIIF_LARGE_ICON As UInteger = &H20

        <DllImport("shell32.dll", CharSet:=CharSet.Unicode)>
        Private Function Shell_NotifyIconW(dwMessage As UInteger, ByRef lpData As NOTIFYICONDATAW) As <MarshalAs(UnmanagedType.Bool)> Boolean
        End Function

        Private ReadOnly _bigIcons As New Dictionary(Of String, Icon)

        Private Function BigIcon(resourceName As String) As Icon
            Dim ic As Icon = Nothing
            If _bigIcons.TryGetValue(resourceName, ic) Then Return ic
            Using s = GetType(NativeTray).Assembly.GetManifestResourceStream(resourceName)
                If s IsNot Nothing Then ic = New Icon(s, SystemInformation.IconSize)
            End Using
            If ic IsNot Nothing Then _bigIcons(resourceName) = ic
            Return ic
        End Function

        ''' <summary>The NotifyIcon's hidden window and id (private in WinForms), or False if they can't be found.</summary>
        Private Function GetIds(tray As NotifyIcon, ByRef hwnd As IntPtr, ByRef id As UInteger) As Boolean
            Const flags As BindingFlags = BindingFlags.Instance Or BindingFlags.NonPublic
            Dim win As NativeWindow = Nothing
            Dim gotId As Boolean = False
            For Each f In GetType(NotifyIcon).GetFields(flags)
                If win Is Nothing AndAlso GetType(NativeWindow).IsAssignableFrom(f.FieldType) Then
                    win = TryCast(f.GetValue(tray), NativeWindow)
                ElseIf Not gotId AndAlso f.Name.TrimStart("_"c).Equals("id", StringComparison.OrdinalIgnoreCase) AndAlso
                       (f.FieldType Is GetType(UInteger) OrElse f.FieldType Is GetType(Integer)) Then
                    id = Convert.ToUInt32(f.GetValue(tray))
                    gotId = True
                End If
            Next
            If win Is Nothing OrElse Not gotId OrElse win.Handle = IntPtr.Zero Then Return False
            hwnd = win.Handle
            Return True
        End Function

        ''' <summary>Shows a tray notification with our icon (the amber-dot icon for warnings).</summary>
        Public Sub ShowBalloon(tray As NotifyIcon, title As String, text As String, Optional warning As Boolean = False)
            Try
                Dim hwnd As IntPtr, id As UInteger
                Dim icon As Icon = BigIcon(If(warning, "tray-alert.ico", "app.ico"))
                If icon IsNot Nothing AndAlso tray.Visible AndAlso GetIds(tray, hwnd, id) Then
                    Dim data As New NOTIFYICONDATAW With {
                        .cbSize = CUInt(Marshal.SizeOf(Of NOTIFYICONDATAW)()), .hWnd = hwnd, .uID = id, .uFlags = NIF_INFO,
                        .szTip = "", .szInfo = Left(text, 255), .szInfoTitle = Left(title, 63), .uTimeoutOrVersion = 5000,
                        .dwInfoFlags = NIIF_USER Or NIIF_LARGE_ICON, .hBalloonIcon = icon.Handle}
                    If Shell_NotifyIconW(NIM_MODIFY, data) Then Return
                End If
            Catch ex As Exception
                Log.Write("Own-icon notification failed, using the standard one", ex)
            End Try
            tray.ShowBalloonTip(5000, title, text, If(warning, ToolTipIcon.Warning, ToolTipIcon.Info))
        End Sub

        Private Function Left(s As String, n As Integer) As String
            If s Is Nothing Then Return ""
            Return If(s.Length <= n, s, s.Substring(0, n - 1) & ChrW(&H2026))
        End Function

        ' ---------- the guard service's process id (to wait for it to end without polling) ----------

        <StructLayout(LayoutKind.Sequential)>
        Private Structure SERVICE_STATUS_PROCESS
            Public dwServiceType As UInteger
            Public dwCurrentState As UInteger
            Public dwControlsAccepted As UInteger
            Public dwWin32ExitCode As UInteger
            Public dwServiceSpecificExitCode As UInteger
            Public dwCheckPoint As UInteger
            Public dwWaitHint As UInteger
            Public dwProcessId As UInteger
            Public dwServiceFlags As UInteger
        End Structure

        <DllImport("advapi32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
        Private Function OpenSCManagerW(machine As String, database As String, access As UInteger) As IntPtr
        End Function
        <DllImport("advapi32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
        Private Function OpenServiceW(scm As IntPtr, name As String, access As UInteger) As IntPtr
        End Function
        <DllImport("advapi32.dll", SetLastError:=True)>
        Private Function QueryServiceStatusEx(svc As IntPtr, level As Integer, ByRef buffer As SERVICE_STATUS_PROCESS, size As Integer, ByRef needed As Integer) As <MarshalAs(UnmanagedType.Bool)> Boolean
        End Function
        <DllImport("advapi32.dll")>
        Private Function CloseServiceHandle(h As IntPtr) As <MarshalAs(UnmanagedType.Bool)> Boolean
        End Function

        ''' <summary>Process id of a running service, or 0 when it is not running (or not installed).</summary>
        Public Function ServiceProcessId(serviceName As String) As Integer
            Const SC_MANAGER_CONNECT As UInteger = 1, SERVICE_QUERY_STATUS As UInteger = 4, SERVICE_RUNNING As UInteger = 4
            Dim scm As IntPtr = OpenSCManagerW(Nothing, Nothing, SC_MANAGER_CONNECT)
            If scm = IntPtr.Zero Then Return 0
            Try
                Dim svc As IntPtr = OpenServiceW(scm, serviceName, SERVICE_QUERY_STATUS)
                If svc = IntPtr.Zero Then Return 0
                Try
                    Dim st As New SERVICE_STATUS_PROCESS(), needed As Integer
                    If Not QueryServiceStatusEx(svc, 0, st, Marshal.SizeOf(Of SERVICE_STATUS_PROCESS)(), needed) Then Return 0
                    Return If(st.dwCurrentState = SERVICE_RUNNING, CInt(st.dwProcessId), 0)
                Finally
                    CloseServiceHandle(svc)
                End Try
            Finally
                CloseServiceHandle(scm)
            End Try
        End Function
    End Module
End Namespace
