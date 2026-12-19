Imports System.Collections.Concurrent
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Text.Json
Imports System.Threading.Tasks

Namespace SimpleFirewall

    ''' <summary>What an allowed program file looked like when it was allowed (or first seen).</summary>
    Public Class ExeRecord
        Public Property Path As String = ""
        Public Property Length As Long
        Public Property LastWriteUtcTicks As Long
        Public Property Sha256 As String = ""
        Public Property Status As String = ""          ' Valid, NotSigned, Invalid, Unknown
        Public Property Publisher As String = ""
        Public Property FileVersion As String = ""
    End Class

    Public Enum ExeVerdict
        ''' <summary>Same content (only the date changed) - nothing to do.</summary>
        Unchanged
        ''' <summary>A normal update: signed by the same publisher, or an unsigned app when asking for those is off.</summary>
        AcceptedUpdate
        ''' <summary>Looks wrong: block it and ask.</summary>
        Suspicious
    End Enum

    Public Class ExeChange
        Inherits EventArgs
        Public Property Path As String = ""
        Public Property Reason As String = ""
    End Class

    ''' <summary>
    ''' Watches the program files that have an Allow rule. Rules follow the path, so if something replaces an allowed
    ''' program (easy for programs in AppData or Downloads), the new file would inherit the Allow. Normal updates of
    ''' signed programs (same publisher) are accepted silently; a different publisher, a lost or broken signature, or
    ''' (optionally) a changed unsigned program raises <see cref="Changed"/>, and the app blocks it and asks.
    ''' Checking is cheap: the file is only hashed again when its size or date changed. Records are kept in
    ''' %ProgramData%\SimpleFirewall\exe-identities.json (only administrators can change it).
    ''' </summary>
    Public Class ExeGuard

        Public Event Changed As EventHandler(Of ExeChange)

        ''' <summary>Ask when an unsigned program changes (it can't be told apart from a replaced file).</summary>
        Public Property AskForUnsigned As Boolean = True

        Private ReadOnly _file As String
        Private ReadOnly _lock As New Object()
        Private ReadOnly _records As New Dictionary(Of String, ExeRecord)(StringComparer.OrdinalIgnoreCase)
        Private _allowed As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _lastLook As New ConcurrentDictionary(Of String, Long)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _busy As New ConcurrentDictionary(Of String, Byte)(StringComparer.OrdinalIgnoreCase)
        Private Const LookEverySeconds As Integer = 30

        Public Sub New(Optional storeFile As String = Nothing)
            _file = If(storeFile, Path.Combine(SecureStore.Folder(), "exe-identities.json"))
            Load()
        End Sub

        ' ---------- which programs are watched ----------

        ''' <summary>The programs that currently have an enabled Allow rule of ours.</summary>
        Public Sub SetAllowed(paths As IEnumerable(Of String))
            Dim s As New HashSet(Of String)(paths.Where(Function(p) Not String.IsNullOrEmpty(p)), StringComparer.OrdinalIgnoreCase)
            SyncLock _lock
                _allowed = s
            End SyncLock
        End Sub

        ''' <summary>Called when you allow a program yourself: the current file becomes the accepted one.</summary>
        Public Sub Forget(programPath As String)
            SyncLock _lock
                If _records.Remove(programPath) Then Save()
            End SyncLock
            _lastLook.TryRemove(programPath, Nothing)
        End Sub

        ' ---------- watching ----------

        ''' <summary>Called for every connection (background thread). Very cheap unless the file changed.</summary>
        Public Sub Observe(programPath As String)
            If String.IsNullOrEmpty(programPath) Then Return
            Dim watched As Boolean
            SyncLock _lock
                watched = _allowed.Contains(programPath)
            End SyncLock
            If Not watched Then Return

            Dim now As Long = DateTime.UtcNow.Ticks
            Dim last As Long
            If _lastLook.TryGetValue(programPath, last) AndAlso (now - last) < TimeSpan.TicksPerSecond * LookEverySeconds Then Return
            _lastLook(programPath) = now

            Dim fi As FileInfo
            Try
                fi = New FileInfo(programPath)
                If Not fi.Exists Then Return
            Catch
                Return
            End Try

            Dim rec As ExeRecord = Nothing
            SyncLock _lock
                _records.TryGetValue(programPath, rec)
            End SyncLock
            If rec IsNot Nothing AndAlso rec.Length = fi.Length AndAlso rec.LastWriteUtcTicks = fi.LastWriteTimeUtc.Ticks Then Return

            If Not _busy.TryAdd(programPath, 0) Then Return
            Task.Run(Sub() Check(programPath, rec))
        End Sub

        Private Sub Check(programPath As String, old As ExeRecord)
            Try
                Dim tr As TrustResult = FileTrust.Verify(programPath)
                Dim fi As New FileInfo(programPath)
                Dim fresh As New ExeRecord With {
                    .Path = programPath, .Length = fi.Length, .LastWriteUtcTicks = fi.LastWriteTimeUtc.Ticks,
                    .Sha256 = tr.Sha256, .Status = tr.Status, .Publisher = tr.Publisher, .FileVersion = tr.Version}

                If old Is Nothing Then
                    ' first time we see this allowed program: remember it as it is now (no popup)
                    Store(fresh)
                    Return
                End If

                Dim reason As String = ""
                Dim verdict As ExeVerdict = Decide(old, tr, AskForUnsigned, reason)
                Select Case verdict
                    Case ExeVerdict.Unchanged, ExeVerdict.AcceptedUpdate
                        If verdict = ExeVerdict.AcceptedUpdate Then
                            Log.Write($"Accepted update of {programPath} ({If(old.FileVersion <> "", old.FileVersion, "no version")} -> {If(tr.Version <> "", tr.Version, "no version")}, {If(tr.Publisher <> "", tr.Publisher, tr.Status)})")
                        End If
                        Store(fresh)
                    Case ExeVerdict.Suspicious
                        Log.Write($"Allowed program changed: {programPath}: {reason}")
                        RaiseEvent Changed(Me, New ExeChange With {.Path = programPath, .Reason = reason})
                        ' the app now blocks it and asks; remember the new file so that allowing it (in any way) sticks
                        ' and you are not asked twice for the same file
                        Store(fresh)
                End Select
            Catch ex As Exception
                Log.Write("Checking " & programPath & " failed", ex)
            Finally
                _busy.TryRemove(programPath, Nothing)
            End Try
        End Sub

        ''' <summary>The rules for a changed program file (no I/O: used by the tests).</summary>
        Public Shared Function Decide(old As ExeRecord, now As TrustResult, askForUnsigned As Boolean, ByRef reason As String) As ExeVerdict
            reason = ""
            If old.Sha256 <> "" AndAlso now.Sha256 <> "" AndAlso old.Sha256.Equals(now.Sha256, StringComparison.OrdinalIgnoreCase) Then
                Return ExeVerdict.Unchanged
            End If

            ' a Windows tool that malware likes, copied over an allowed program, is never a normal update
            If FileTrust.IsAbusable("", now.OriginalName, now.InternalName) AndAlso
               Not FileTrust.IsAbusable(Path.GetFileName(old.Path), "", "") Then
                reason = Tr("was replaced by a copy of the Windows tool {0}", If(now.OriginalName <> "", now.OriginalName, now.InternalName))
                Return ExeVerdict.Suspicious
            End If

            Dim wasSigned As Boolean = (old.Status = "Valid")
            Dim isSigned As Boolean = (now.Status = "Valid")

            If wasSigned Then
                If isSigned AndAlso now.Publisher <> "" AndAlso now.Publisher.Equals(old.Publisher, StringComparison.OrdinalIgnoreCase) Then
                    Return ExeVerdict.AcceptedUpdate
                End If
                If isSigned Then
                    reason = Tr("is now signed by ""{0}"" instead of ""{1}""", now.Publisher, old.Publisher)
                ElseIf now.Status = "Invalid" Then
                    reason = Tr("has a broken signature (it was signed by ""{0}"")", old.Publisher)
                Else
                    reason = Tr("is no longer signed (it was signed by ""{0}"")", old.Publisher)
                End If
                Return ExeVerdict.Suspicious
            End If

            ' it was not signed: a change can't be told apart from a replaced file
            If Not askForUnsigned Then Return ExeVerdict.AcceptedUpdate
            If now.Sha256 = "" AndAlso old.Sha256 = "" Then Return ExeVerdict.AcceptedUpdate   ' too big to hash: can't compare
            reason = If(isSigned, Tr("changed (it was not signed, now it is signed by ""{0}"")", now.Publisher),
                                   Tr("changed, and it is not signed, so the new file can't be confirmed"))
            Return ExeVerdict.Suspicious
        End Function

        ' ---------- storage ----------

        ' Saving is batched: at most one write a minute (plus one at exit), so a first run that records 100 programs
        ' writes the file once instead of 100 times. Losing an unsaved record is safe: the program is simply checked
        ' and recorded again.
        Private _dirty As Boolean
        Private _saveScheduled As Boolean
        Private Const SaveDelayMs As Integer = 60000

        Private Sub Store(r As ExeRecord)
            SyncLock _lock
                _records(r.Path) = r
                _dirty = True
                If _saveScheduled Then Return
                _saveScheduled = True
            End SyncLock
            Task.Delay(SaveDelayMs).ContinueWith(Sub(t) Flush())
        End Sub

        ''' <summary>Writes pending changes now (called at exit).</summary>
        Public Sub Flush()
            SyncLock _lock
                _saveScheduled = False
                If Not _dirty Then Return
                _dirty = False
                Save()
            End SyncLock
        End Sub

        Private Sub Load()
            Try
                If Not File.Exists(_file) Then Return
                Dim list = JsonSerializer.Deserialize(Of List(Of ExeRecord))(File.ReadAllText(_file))
                If list Is Nothing Then Return
                SyncLock _lock
                    For Each r In list
                        If Not String.IsNullOrEmpty(r.Path) Then _records(r.Path) = r
                    Next
                End SyncLock
            Catch ex As Exception
                Log.Write("Could not read " & _file, ex)
            End Try
        End Sub

        ' caller holds _lock
        Private Sub Save()
            Try
                Directory.CreateDirectory(Path.GetDirectoryName(_file))
                Dim tmp As String = _file & ".tmp"
                File.WriteAllText(tmp, JsonSerializer.Serialize(_records.Values.ToList()))
                SettingsGuard.OwnWrite(_file, Sub() File.Move(tmp, _file, True))
            Catch ex As Exception
                Log.Write("Could not save " & _file, ex)
            End Try
        End Sub

        ''' <summary>For the tests.</summary>
        Friend Function RecordFor(programPath As String) As ExeRecord
            SyncLock _lock
                Dim r As ExeRecord = Nothing
                _records.TryGetValue(programPath, r)
                Return r
            End SyncLock
        End Function
    End Class
End Namespace
