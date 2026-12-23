Option Strict Off

Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Text.Json
Imports System.Threading
Imports Microsoft.Diagnostics.Tracing.Parsers
Imports Microsoft.Diagnostics.Tracing.Session

Namespace SimpleFirewall

    Public Class UsageRow
        Public Key As String
        Public Name As String
        Public Down As Long
        Public Up As Long
        Public ReadOnly Property Total As Long
            Get
                Return Down + Up
            End Get
        End Property
    End Class

    ''' <summary>Persisted format of usage.json: app -> day (yyyyMMdd) -> [down, up].</summary>
    Public Class UsageFile
        Public Property Apps As Dictionary(Of String, Dictionary(Of String, Long())) = New Dictionary(Of String, Dictionary(Of String, Long()))
    End Class

    Public Class AppUsage
        Public ReadOnly Daily As New Dictionary(Of String, Long())
        Private ReadOnly _stamp(59) As Long
        Private ReadOnly _down(59) As Long
        Private ReadOnly _up(59) As Long

        Public Sub Add(down As Long, up As Long, minute As Long, dayKey As String)
            Dim i As Integer = CInt(minute Mod 60)
            If _stamp(i) <> minute Then
                _stamp(i) = minute
                _down(i) = 0
                _up(i) = 0
            End If
            _down(i) += down
            _up(i) += up

            Dim d As Long() = Nothing
            If Not Daily.TryGetValue(dayKey, d) Then
                d = New Long(1) {}
                Daily(dayKey) = d
            End If
            d(0) += down
            d(1) += up
        End Sub

        ' last 60 minutes, oldest first
        Public Sub MinuteSeries(nowMinute As Long, down As Long(), up As Long())
            For k As Integer = 0 To 59
                Dim m As Long = nowMinute - 59 + k
                Dim i As Integer = CInt(m Mod 60)
                If _stamp(i) = m Then
                    down(k) += _down(i)
                    up(k) += _up(i)
                End If
            Next
        End Sub
    End Class

    ''' <summary>
    ''' Counts bytes sent/received per application using the Windows kernel network ETW provider.
    ''' Needs administrator rights. Daily totals are saved to %AppData%\SimpleFirewall\usage.json.
    ''' </summary>
    Public Class UsageTracker
        Implements IDisposable

        Private ReadOnly _lock As New Object()
        Private ReadOnly _apps As New Dictionary(Of String, AppUsage)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _pidKeys As New Dictionary(Of Integer, String)
        Private _session As TraceEventSession
        Private _thread As Thread
        Private _dirty As Boolean
        Private _lastError As String = ""

        Public ReadOnly Property IsRunning As Boolean
            Get
                Return _session IsNot Nothing
            End Get
        End Property

        Public ReadOnly Property LastError As String
            Get
                Return _lastError
            End Get
        End Property

        Public Sub New()
            LoadFile()
        End Sub

        ' ---------- start / stop ----------

        Public Sub Start()
            If _session IsNot Nothing Then Return
            _lastError = ""
            Try
                NativeLoader.EnsureKernelTraceControl()
                _session = New TraceEventSession(KernelTraceEventParser.KernelSessionName)
                _session.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP)
                AddHandler _session.Source.Kernel.TcpIpSend, Sub(d) OnData(d.ProcessID, d.size, True, d.saddr, d.daddr)
                AddHandler _session.Source.Kernel.TcpIpRecv, Sub(d) OnData(d.ProcessID, d.size, False, d.saddr, d.daddr)
                AddHandler _session.Source.Kernel.UdpIpSend, Sub(d) OnData(d.ProcessID, d.size, True, d.saddr, d.daddr)
                AddHandler _session.Source.Kernel.UdpIpRecv, Sub(d) OnData(d.ProcessID, d.size, False, d.saddr, d.daddr)

                Dim session = _session
                _thread = New Thread(Sub()
                                         Try
                                             session.Source.Process()
                                         Catch ex As Exception
                                             _lastError = ex.Message
                                             Log.Write("Usage tracking stopped", ex)
                                         End Try
                                     End Sub)
                _thread.IsBackground = True
                _thread.Name = "SimpleFirewall usage tracker"
                _thread.Start()
            Catch ex As Exception
                _lastError = ex.GetType().Name & ": " & ex.Message
                Log.Write("Usage tracking could not start: " & ex.ToString())
                Try
                    If _session IsNot Nothing Then _session.Dispose()
                Catch
                End Try
                _session = Nothing
            End Try
        End Sub

        Public Sub [Stop]()
            Try
                If _session IsNot Nothing Then _session.Dispose()
            Catch
            End Try
            _session = Nothing
            Try
                If _thread IsNot Nothing Then _thread.Join(2000)
            Catch
            End Try
            _thread = Nothing
            SaveIfDirty()
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            [Stop]()
        End Sub

        ' ---------- ETW callback ----------

        Private Shared Function IsLoop(a As Object) As Boolean
            Try
                Return a IsNot Nothing AndAlso IPAddress.IsLoopback(DirectCast(a, IPAddress))
            Catch
                Return False
            End Try
        End Function

        Private Sub OnData(pid As Integer, size As Integer, isUpload As Boolean, a As Object, b As Object)
            Try
                If size <= 0 Then Return
                If IsLoop(a) OrElse IsLoop(b) Then Return
                Dim key As String = KeyForPid(pid)
                Dim minute As Long = DateTime.UtcNow.Ticks \ TimeSpan.TicksPerMinute
                Dim dayKey As String = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
                SyncLock _lock
                    Dim u As AppUsage = Nothing
                    If Not _apps.TryGetValue(key, u) Then
                        u = New AppUsage()
                        _apps(key) = u
                    End If
                    u.Add(If(isUpload, 0, size), If(isUpload, size, 0), minute, dayKey)
                    _dirty = True
                End SyncLock
            Catch
            End Try
        End Sub

        Private Function KeyForPid(pid As Integer) As String
            SyncLock _lock
                Dim k As String = Nothing
                If _pidKeys.TryGetValue(pid, k) Then Return k
            End SyncLock

            Dim result As String
            If pid = 4 OrElse pid = 0 Then
                result = "System"
            Else
                Try
                    Using p = Process.GetProcessById(pid)
                        Try
                            result = p.MainModule.FileName
                        Catch
                            result = p.ProcessName & ".exe"
                        End Try
                    End Using
                Catch
                    ' the program ended before its name could be read: one shared line instead of one per process
                    result = OtherKey
                End Try
            End If
            SyncLock _lock
                _pidKeys(pid) = result
            End SyncLock
            Return result
        End Function

        ' ---------- queries for the UI ----------

        ''' <summary>Traffic of programs that closed before their name could be read.</summary>
        Public Const OtherKey As String = "Other"

        Public Shared Function DisplayName(key As String) As String
            If key Is Nothing Then Return "All apps"
            If key = OtherKey OrElse key.StartsWith("PID ") Then Return Tr("Other (programs that closed quickly)")
            If key = "System" Then Return key
            Dim n As String = Path.GetFileName(key)
            Return If(String.IsNullOrEmpty(n), key, n)
        End Function

        ''' <summary>range: 0 = last hour, 1 = last 7 days, 2 = last 30 days.</summary>
        Public Function GetRows(range As Integer) As List(Of UsageRow)
            Dim rows As New List(Of UsageRow)
            Dim nowMinute As Long = DateTime.UtcNow.Ticks \ TimeSpan.TicksPerMinute
            Dim days As Integer = If(range = 1, 7, 30)
            SyncLock _lock
                For Each kv In _apps
                    Dim row As New UsageRow With {.Key = kv.Key, .Name = DisplayName(kv.Key)}
                    If range = 0 Then
                        Dim d(59) As Long
                        Dim u(59) As Long
                        kv.Value.MinuteSeries(nowMinute, d, u)
                        row.Down = d.Sum()
                        row.Up = u.Sum()
                    Else
                        For k As Integer = 0 To days - 1
                            Dim arr As Long() = Nothing
                            If kv.Value.Daily.TryGetValue(DateTime.Now.AddDays(-k).ToString("yyyyMMdd", CultureInfo.InvariantCulture), arr) Then
                                row.Down += arr(0)
                                row.Up += arr(1)
                            End If
                        Next
                    End If
                    If row.Total > 0 Then rows.Add(row)
                Next
            End SyncLock
            rows.Sort(Function(a, b) b.Total.CompareTo(a.Total))
            Return rows
        End Function

        ''' <summary>key = Nothing means all apps.</summary>
        Public Sub GetSeries(key As String, range As Integer, ByRef labels As String(), ByRef down As Long(), ByRef up As Long())
            Dim n As Integer = If(range = 0, 60, If(range = 1, 7, 30))
            labels = New String(n - 1) {}
            down = New Long(n - 1) {}
            up = New Long(n - 1) {}
            Dim nowMinute As Long = DateTime.UtcNow.Ticks \ TimeSpan.TicksPerMinute

            If range = 0 Then
                For k As Integer = 0 To 59
                    Dim t As DateTime = New DateTime((nowMinute - 59 + k) * TimeSpan.TicksPerMinute, DateTimeKind.Utc).ToLocalTime()
                    labels(k) = t.ToString("HH:mm")
                Next
            Else
                For k As Integer = 0 To n - 1
                    labels(k) = DateTime.Now.AddDays(-(n - 1 - k)).ToString("dd MMM", CultureInfo.CurrentCulture)
                Next
            End If

            SyncLock _lock
                For Each kv In _apps
                    If key IsNot Nothing AndAlso Not kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase) Then Continue For
                    If range = 0 Then
                        kv.Value.MinuteSeries(nowMinute, down, up)
                    Else
                        For k As Integer = 0 To n - 1
                            Dim arr As Long() = Nothing
                            Dim dk As String = DateTime.Now.AddDays(-(n - 1 - k)).ToString("yyyyMMdd", CultureInfo.InvariantCulture)
                            If kv.Value.Daily.TryGetValue(dk, arr) Then
                                down(k) += arr(0)
                                up(k) += arr(1)
                            End If
                        Next
                    End If
                Next
            End SyncLock
        End Sub

        Public Sub Clear()
            SyncLock _lock
                _apps.Clear()
                _dirty = True
            End SyncLock
            SaveIfDirty(True)
        End Sub

        ' ---------- persistence ----------

        Private Shared Function FilePath() As String
            Return Path.Combine(AppSettings.DataFolder(), "usage.json")
        End Function

        Private Sub LoadFile()
            Try
                Dim f As String = FilePath()
                If Not File.Exists(f) Then Return
                Dim data = JsonSerializer.Deserialize(Of UsageFile)(File.ReadAllText(f))
                If data Is Nothing OrElse data.Apps Is Nothing Then Return
                Dim oldest As String = DateTime.Now.AddDays(-40).ToString("yyyyMMdd", CultureInfo.InvariantCulture)
                For Each kv In data.Apps
                    ' older versions kept one line per ended process ("PID 1234"): fold them into one
                    Dim key As String = If(kv.Key.StartsWith("PID ", StringComparison.Ordinal), OtherKey, kv.Key)
                    Dim u As AppUsage = Nothing
                    If Not _apps.TryGetValue(key, u) Then u = New AppUsage()
                    For Each dayEntry In kv.Value
                        If String.CompareOrdinal(dayEntry.Key, oldest) >= 0 AndAlso dayEntry.Value IsNot Nothing AndAlso dayEntry.Value.Length >= 2 Then
                            Dim cur As Long() = Nothing
                            If u.Daily.TryGetValue(dayEntry.Key, cur) Then
                                u.Daily(dayEntry.Key) = {cur(0) + dayEntry.Value(0), cur(1) + dayEntry.Value(1)}
                            Else
                                u.Daily(dayEntry.Key) = {dayEntry.Value(0), dayEntry.Value(1)}
                            End If
                        End If
                    Next
                    If u.Daily.Count > 0 Then _apps(key) = u
                    If key <> kv.Key Then _dirty = True          ' rewrite once, smaller
                Next
            Catch
            End Try
        End Sub

        Private Const SaveEveryMinutes As Integer = 30
        Private _lastSaveUtc As DateTime = DateTime.UtcNow
        Private _lastPidPurge As DateTime = DateTime.UtcNow

        ' Called by the main window every ~30 s. It is cheap: usage.json is only written every 30 minutes (and only
        ' when something changed), plus once when the program exits - not every few seconds.
        Public Sub Maintain()
            Dim now As DateTime = DateTime.UtcNow
            SyncLock _lock
                If (now - _lastPidPurge).TotalMinutes >= 5 Then
                    _pidKeys.Clear()          ' PIDs get reused, so don't remember them for long
                    _lastPidPurge = now
                End If
            End SyncLock
            If _dirty AndAlso (now - _lastSaveUtc).TotalMinutes >= SaveEveryMinutes Then SaveIfDirty()
        End Sub

        Public Sub SaveIfDirty(Optional force As Boolean = False)
            Dim data As New UsageFile()
            SyncLock _lock
                If Not _dirty AndAlso Not force Then Return
                _dirty = False
                For Each kv In _apps
                    data.Apps(kv.Key) = New Dictionary(Of String, Long())(kv.Value.Daily)
                Next
            End SyncLock
            Try
                Directory.CreateDirectory(AppSettings.DataFolder())
                FileUtil.WriteAtomic(FilePath(), JsonSerializer.Serialize(data))
                _lastSaveUtc = DateTime.UtcNow
            Catch ex As Exception
                Log.Write("Could not save usage.json", ex)
            End Try
        End Sub
    End Class
End Namespace
