Option Strict Off

Imports System.Collections.Concurrent
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Diagnostics.Eventing.Reader
Imports System.IO
Imports System.Linq
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Xml.Linq

Namespace SimpleFirewall

    Public Class ConnectionInfo
        Inherits EventArgs

        Public Property Time As DateTime = DateTime.Now
        Public Property Pid As Integer
        Public Property Path As String
        Public Property Inbound As Boolean
        Public Property Protocol As String
        Public Property LocalAddress As String
        Public Property LocalPort As String
        Public Property RemoteAddress As String
        Public Property RemotePort As String
        Public Property Blocked As Boolean
        Public Property PackageFamily As String = ""
        Public Property Services As New List(Of String)()
        ''' <summary>Shown instead of the connection details, e.g. why an allowed program was blocked again.</summary>
        Public Property Note As String = ""
        ''' <summary>For a changed program: the directions (True = incoming) whose Allow rules were turned into Block.
        ''' The answer applies to all of them, so allowing the new file also allows incoming again.</summary>
        Public Property BlockedDirections As New List(Of Boolean)()

        ''' <summary>The directions (True = incoming) a popup answer makes rules for.</summary>
        Public Function DecisionDirections(applyBoth As Boolean) As List(Of Boolean)
            Dim dirs As New List(Of Boolean) From {Inbound}
            If applyBoth Then dirs.Add(Not Inbound)
            For Each d In BlockedDirections
                If Not dirs.Contains(d) Then dirs.Add(d)
            Next
            Return dirs
        End Function

        Public ReadOnly Property DirectionText As String
            Get
                Return If(Inbound, "Inbound", "Outbound")
            End Get
        End Property

        Public ReadOnly Property IsStorePackage As Boolean
            Get
                Return PackageFamily <> ""
            End Get
        End Property

        Public ReadOnly Property DisplayName As String
            Get
                If IsStorePackage Then Return PackageFamily.Split("_"c)(0)
                Return System.IO.Path.GetFileName(Path)
            End Get
        End Property

        Public ReadOnly Property PathKey As String
            Get
                Return ConnectionMonitor.MakeKey(Path, Inbound)
            End Get
        End Property

        ''' <summary>Key used to avoid asking about the same thing twice.</summary>
        Public ReadOnly Property Key As String
            Get
                If IsStorePackage Then Return ConnectionMonitor.MakePackageKey(PackageFamily, Inbound)
                If Services.Count > 0 Then Return "svcset:" & String.Join(",", Services.OrderBy(Function(s) s)).ToLowerInvariant() & "|" & If(Inbound, "in", "out")
                Return PathKey
            End Get
        End Property

        ''' <summary>True if existing rules (keys) already cover this connection.</summary>
        Public Function IsCovered(known As HashSet(Of String)) As Boolean
            If known.Contains(PathKey) Then Return True
            If IsStorePackage AndAlso known.Contains(ConnectionMonitor.MakePackageKey(PackageFamily, Inbound)) Then Return True
            If Services.Count > 0 Then
                Return Services.All(Function(s) known.Contains(ConnectionMonitor.MakeServiceKey(s, Inbound)))
            End If
            Return False
        End Function
    End Class

    ''' <summary>
    ''' Watches the Windows Security log for Filtering Platform events:
    '''   5156 = connection allowed, 5157 = connection blocked.
    ''' ConnectionLogged is raised for every connection; ConnectionSeen only the first time per app/direction
    ''' (until ResetSeen() is called).
    ''' </summary>
    Public Class ConnectionMonitor
        Implements IDisposable

        Public Event ConnectionSeen As EventHandler(Of ConnectionInfo)
        Public Event ConnectionLogged As EventHandler(Of ConnectionInfo)

        ' GUID of the "Filtering Platform Connection" audit subcategory (language independent)
        Private Const AuditGuid As String = "{0CCE9226-69AE-11D9-BED3-505054503030}"

        Private _watcher As EventLogWatcher
        Private ReadOnly _seen As New ConcurrentDictionary(Of String, Byte)()
        Private ReadOnly _deviceMap As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _mapLock As New Object()

        <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
        Private Shared Function QueryDosDevice(lpDeviceName As String, lpTargetPath As StringBuilder, ucchMax As Integer) As Integer
        End Function

        Public ReadOnly Property IsRunning As Boolean
            Get
                Return _watcher IsNot Nothing
            End Get
        End Property

        ' ---------- keys ----------
        Public Shared Function MakeKey(programPath As String, inbound As Boolean) As String
            Return If(programPath, "").ToLowerInvariant() & "|" & If(inbound, "in", "out")
        End Function

        Public Shared Function MakeServiceKey(serviceName As String, inbound As Boolean) As String
            Return "svc:" & serviceName.ToLowerInvariant() & "|" & If(inbound, "in", "out")
        End Function

        Public Shared Function MakePackageKey(family As String, inbound As Boolean) As String
            Return "pkg:" & family.ToLowerInvariant() & "|" & If(inbound, "in", "out")
        End Function

        Public Sub ResetSeen()
            _seen.Clear()
        End Sub

        Public Sub Start()
            If _watcher IsNot Nothing Then Return
            _seen.Clear()
            RememberAuditSetting()
            SetAuditing(True, True)
            BuildDeviceMap()

            Dim query As New EventLogQuery("Security", PathType.LogName, "*[System[(EventID=5156 or EventID=5157)]]")
            _watcher = New EventLogWatcher(query)
            AddHandler _watcher.EventRecordWritten, AddressOf OnEventWritten
            _watcher.Enabled = True
        End Sub

        Public Sub [Stop]()
            If _watcher Is Nothing Then Return
            _watcher.Enabled = False
            RemoveHandler _watcher.EventRecordWritten, AddressOf OnEventWritten
            _watcher.Dispose()
            _watcher = Nothing
            Try
                RestoreAuditSetting()
            Catch ex As Exception
                Log.Write("Could not restore the audit policy", ex)
            End Try
        End Sub

        ' ---------- event handling ----------

        Private Sub OnEventWritten(sender As Object, e As EventRecordWrittenEventArgs)
            Try
                If e.EventRecord Is Nothing Then Return
                Dim id As Integer = e.EventRecord.Id
                Dim whenLocal As DateTime = If(e.EventRecord.TimeCreated, DateTime.Now)
                Dim xml As String = e.EventRecord.ToXml()
                e.EventRecord.Dispose()

                Dim ns As XNamespace = "http://schemas.microsoft.com/win/2004/08/events/event"
                Dim data As New Dictionary(Of String, String)()
                For Each d In XDocument.Parse(xml).Descendants(ns + "Data")
                    Dim a = d.Attribute("Name")
                    If a IsNot Nothing Then data(a.Value) = d.Value
                Next

                Dim app As String = GetValue(data, "Application")
                If app = "" OrElse app = "-" OrElse app.Equals("System", StringComparison.OrdinalIgnoreCase) Then Return

                ' %%14592 = Inbound, %%14593 = Outbound
                Dim inbound As Boolean = (GetValue(data, "Direction") = "%%14592")

                Dim src As String = GetValue(data, "SourceAddress")
                Dim dst As String = GetValue(data, "DestAddress")
                Dim remote As String = If(inbound, src, dst)
                If IsLoopback(remote) Then Return

                Dim path As String = ToDosPath(app)
                If path Is Nothing Then Return

                Dim pid As Integer = 0
                Integer.TryParse(GetValue(data, "ProcessID"), pid)

                Dim info As New ConnectionInfo With {
                    .Time = whenLocal,
                    .Pid = pid,
                    .Path = path,
                    .Inbound = inbound,
                    .Blocked = (id = 5157),
                    .Protocol = ProtocolName(GetValue(data, "Protocol")),
                    .LocalAddress = If(inbound, dst, src),
                    .LocalPort = GetValue(data, If(inbound, "DestPort", "SourcePort")),
                    .RemoteAddress = remote,
                    .RemotePort = GetValue(data, If(inbound, "SourcePort", "DestPort"))
                }

                RaiseEvent ConnectionLogged(Me, info)

                ' ---- prompt candidates: first time per app (or per svchost process) ----
                Dim isSvcHost As Boolean = path.EndsWith("\svchost.exe", StringComparison.OrdinalIgnoreCase)
                Dim family As String = AppIdentity.PackageFamilyFromPath(path)
                Dim seenKey As String
                If isSvcHost Then
                    seenKey = MakeKey(path, inbound) & "|" & pid
                ElseIf family IsNot Nothing Then
                    seenKey = MakePackageKey(family, inbound)
                Else
                    seenKey = MakeKey(path, inbound)
                End If
                If Not _seen.TryAdd(seenKey, 0) Then Return
                If Not File.Exists(path) Then
                    If inbound Then Log.Write("Incoming connection to " & path & " not asked about: the file can't be found")
                    Return
                End If

                If family IsNot Nothing Then info.PackageFamily = family
                If isSvcHost Then info.Services = AppIdentity.ServicesForPid(pid)

                RaiseEvent ConnectionSeen(Me, info)
            Catch ex As Exception
                ' never let a bad event kill the watcher
                If _errors < 20 Then
                    _errors += 1
                    Log.Write("Could not process a connection event", ex)
                End If
            End Try
        End Sub

        Private Shared Function GetValue(d As Dictionary(Of String, String), name As String) As String
            Dim v As String = Nothing
            If d.TryGetValue(name, v) Then Return v.Trim()
            Return ""
        End Function

        Private Shared Function IsLoopback(addr As String) As Boolean
            Return addr.StartsWith("127.") OrElse addr = "::1"
        End Function

        Private Shared Function ProtocolName(p As String) As String
            Select Case p
                Case "6" : Return "TCP"
                Case "17" : Return "UDP"
                Case "1" : Return "ICMP"
                Case "58" : Return "ICMPv6"
                Case Else : Return "IP " & p
            End Select
        End Function

        ' ---------- \device\harddiskvolumeN\... -> C:\... ----------

        ''' <summary>\device\mup\server\share\app.exe -> \\server\share\app.exe (Nothing when it is not a network path).</summary>
        Public Shared Function NetworkPathToUnc(p As String) As String
            If String.IsNullOrEmpty(p) Then Return Nothing
            For Each prefix In {"\device\mup\", "\device\lanmanredirector\"}
                If p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) Then
                    Dim rest As String = p.Substring(prefix.Length)
                    ' the old redirector form has a ";Z:000000000001234" part before the server name
                    If rest.StartsWith(";") Then
                        Dim cut As Integer = rest.IndexOf("\"c)
                        If cut < 0 Then Return Nothing
                        rest = rest.Substring(cut + 1)
                    End If
                    ' needs at least server\share\file
                    If rest.Split("\"c).Length < 3 Then Return Nothing
                    Return "\\" & rest
                End If
            Next
            Return Nothing
        End Function

        Private Sub BuildDeviceMap()
            SyncLock _mapLock
                _deviceMap.Clear()
                For code As Integer = AscW("A"c) To AscW("Z"c)
                    Dim letter As String = ChrW(code) & ":"
                    Dim sb As New StringBuilder(1024)
                    If QueryDosDevice(letter, sb, sb.Capacity) > 0 Then
                        Dim dev = sb.ToString().Split(ChrW(0))(0)
                        If dev <> "" Then _deviceMap(dev) = letter
                    End If
                Next
            End SyncLock
        End Sub

        Private Function ToDosPath(p As String) As String
            If Not p.StartsWith("\device\", StringComparison.OrdinalIgnoreCase) Then Return p
            ' programs started from a network share (also mapped drives such as Z:) arrive as \device\mup\server\share\...
            Dim unc As String = NetworkPathToUnc(p)
            If unc IsNot Nothing Then Return unc
            For attempt As Integer = 0 To 1
                SyncLock _mapLock
                    For Each kv In _deviceMap
                        If p.StartsWith(kv.Key & "\", StringComparison.OrdinalIgnoreCase) Then
                            Return kv.Value & p.Substring(kv.Key.Length)
                        End If
                    Next
                End SyncLock
                If attempt = 0 Then BuildDeviceMap() ' e.g. USB drive plugged in later
            Next
            Return Nothing
        End Function

        ' ---------- audit policy (remembered and restored) ----------

        Private _errors As Integer
        Private _prevAudit As Integer = -1   ' 0 none, 1 success, 2 failure, 3 both, -1 unknown

        Private Shared Function BaselineFile() As String
            Return Path.Combine(SecureStore.Folder(), "audit-previous.txt")
        End Function

        ' Reads the current setting with "auditpol /backup" (numeric, so it works in every Windows language).
        Private Shared Function ReadAuditSetting() As Integer
            SecureStore.Ensure()
            Dim tmp As String = Path.Combine(SecureStore.Folder(), "sfw_audit_" & Guid.NewGuid().ToString("N") & ".csv")
            Try
                Dim output As String = ""
                RunAuditPol($"/backup /file:""{tmp}""", output)
                If Not File.Exists(tmp) Then Return -1
                For Each line In File.ReadAllLines(tmp)
                    If line.IndexOf(AuditGuid, StringComparison.OrdinalIgnoreCase) >= 0 Then
                        Dim f = CsvUtil.ParseLine(line)
                        Dim v As Integer
                        If f.Count >= 7 AndAlso Integer.TryParse(f(f.Count - 1).Trim(), v) Then Return v
                    End If
                Next
            Catch ex As Exception
                Log.Write("Could not read the audit policy", ex)
            Finally
                Try
                    If File.Exists(tmp) Then File.Delete(tmp)
                Catch
                End Try
            End Try
            Return -1
        End Function

        Private Sub RememberAuditSetting()
            Try
                Dim f As String = BaselineFile()
                If File.Exists(f) Then
                    ' an earlier session crashed before restoring: that file still holds the ORIGINAL setting
                    Integer.TryParse(File.ReadAllText(f).Trim(), _prevAudit)
                Else
                    _prevAudit = ReadAuditSetting()
                    If _prevAudit >= 0 Then
                        SecureStore.Ensure()
                        File.WriteAllText(f, _prevAudit.ToString())
                    End If
                End If
            Catch ex As Exception
                Log.Write("Could not remember the audit policy", ex)
            End Try
        End Sub

        Private Sub RestoreAuditSetting()
            Dim v As Integer = If(_prevAudit >= 0, _prevAudit, 0)
            SetAuditing((v And 1) <> 0, (v And 2) <> 0)
            _prevAudit = -1
            Try
                If File.Exists(BaselineFile()) Then File.Delete(BaselineFile())
            Catch
            End Try
        End Sub

        Private Shared Function RunAuditPol(args As String, ByRef output As String) As Integer
            Dim psi As New ProcessStartInfo(SysPaths.System32("auditpol.exe"), args) With {
                .CreateNoWindow = True, .WorkingDirectory = Environment.SystemDirectory,
                .UseShellExecute = False,
                .RedirectStandardOutput = True,
                .RedirectStandardError = True
            }
            Using proc = Process.Start(psi)
                output = (proc.StandardOutput.ReadToEnd() & " " & proc.StandardError.ReadToEnd()).Trim()
                proc.WaitForExit()
                Return proc.ExitCode
            End Using
        End Function

        Private Shared Sub SetAuditing(success As Boolean, failure As Boolean)
            Dim output As String = ""
            Dim code As Integer = RunAuditPol(
                $"/set /subcategory:""{AuditGuid}"" /success:{If(success, "enable", "disable")} /failure:{If(failure, "enable", "disable")}", output)
            If code <> 0 AndAlso (success OrElse failure) Then
                Throw New InvalidOperationException("Could not enable Filtering Platform auditing (auditpol failed). Run as administrator.")
            End If
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            [Stop]()
        End Sub

    End Class
End Namespace
