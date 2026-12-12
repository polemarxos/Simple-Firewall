Option Strict On

Imports System.Collections.Generic
Imports System.IO
Imports System.Security.AccessControl
Imports System.Security.Cryptography
Imports System.Security.Principal
Imports System.Threading
Imports Microsoft.Win32

Namespace SimpleFirewall

    ''' <summary>Where the fingerprints of the protected files are kept.</summary>
    Public Interface IFingerprintStore
        Function GetValue(name As String) As String
        Sub SetValue(name As String, value As String)
        Sub Clear()
    End Interface

    ''' <summary>
    ''' HKLM\SOFTWARE\SimpleFirewall\Integrity, readable and writable only by SYSTEM and Administrators: a second place,
    ''' apart from the files, so a program that edits the settings file doesn't also fix the fingerprint by accident.
    ''' </summary>
    Public Class RegistryFingerprintStore
        Implements IFingerprintStore

        Private Const KeyPath As String = "SOFTWARE\SimpleFirewall\Integrity"

        Private Shared Function OpenKey(write As Boolean) As RegistryKey
            Dim hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
            If Not write Then Return hklm.OpenSubKey(KeyPath, False)
            Dim k = hklm.OpenSubKey(KeyPath, True)
            If k IsNot Nothing Then Return k
            k = hklm.CreateSubKey(KeyPath, True)
            Try
                Dim sec As New RegistrySecurity()
                sec.SetAccessRuleProtection(True, False)            ' no inherited "Users: read"
                For Each sid In {WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid}
                    sec.AddAccessRule(New RegistryAccessRule(New SecurityIdentifier(sid, Nothing), RegistryRights.FullControl,
                                                             InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow))
                Next
                k.SetAccessControl(sec)
            Catch ex As Exception
                Log.Write("Could not restrict the integrity registry key", ex)
            End Try
            Return k
        End Function

        Public Function GetValue(name As String) As String Implements IFingerprintStore.GetValue
            Using k = OpenKey(False)
                Return If(k Is Nothing, Nothing, TryCast(k.GetValue(name), String))
            End Using
        End Function

        Public Sub SetValue(name As String, value As String) Implements IFingerprintStore.SetValue
            Using k = OpenKey(True)
                k.SetValue(name, value, RegistryValueKind.String)
            End Using
        End Sub

        Public Sub Clear() Implements IFingerprintStore.Clear
            Using hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                hklm.DeleteSubKeyTree(KeyPath, False)
            End Using
        End Sub
    End Class

    ''' <summary>
    ''' Protects settings.json and exe-identities.json in %ProgramData%\SimpleFirewall:
    ''' - while the app runs, Windows tells it when one of them changes (no polling). A change it didn't make itself is
    '''   undone from the copy in memory and reported;
    ''' - a fingerprint (SHA-256) and a last good copy are saved whenever the app writes the file itself, so a change
    '''   made while the app wasn't running is found at the next start and can be undone.
    ''' Nothing is written unless a file really changed. An administrator-level program can still defeat this (it can
    ''' change the copies, the fingerprints and the app itself): it catches tampering, it can't make it impossible.
    ''' </summary>
    Public Module SettingsGuard

        Public ReadOnly Names As String() = {"settings.json", "exe-identities.json"}
        Public Const Missing As String = "missing"

        Friend Store As IFingerprintStore = New RegistryFingerprintStore()
        Friend FolderOverride As String = Nothing                ' tests

        Private ReadOnly _lock As New Object()
        Private ReadOnly _good As New Dictionary(Of String, Byte())(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _goodKnown As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _restores As New List(Of DateTime)
        Private _watcher As FileSystemWatcher
        Private _gaveUpAlert As DateTime = DateTime.MinValue
        Private _onTamper As Action(Of String, Boolean)
        Private ReadOnly _timers As New Dictionary(Of String, Timer)(StringComparer.OrdinalIgnoreCase)

        Private Const MaxRestores As Integer = 5                  ' per 10 minutes, then only warn
        Private Const SettleMs As Integer = 800                   ' wait for the other program to finish writing

        ''' <summary>Name shown to the user.</summary>
        Public Function FriendlyName(name As String) As String
            If String.Equals(name, "settings.json", StringComparison.OrdinalIgnoreCase) Then Return Lang.Tr("Settings")
            If String.Equals(name, "exe-identities.json", StringComparison.OrdinalIgnoreCase) Then Return Lang.Tr("List of allowed apps (to notice changed programs)")
            Return name
        End Function

        Public Function Folder() As String
            Return If(FolderOverride, SecureStore.Folder())
        End Function

        Private Function FileOf(name As String) As String
            Return Path.Combine(Folder(), name)
        End Function

        Private Function CopyOf(name As String) As String
            Return Path.Combine(Folder(), "protected", name)
        End Function

        Friend Function Hash(bytes As Byte()) As String
            If bytes Is Nothing Then Return Missing
            Return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()
        End Function

        Private Function TryRead(filePath As String) As Byte()
            For attempt = 1 To 3
                Try
                    If Not File.Exists(filePath) Then Return Nothing
                    Using fs As New FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
                        Using ms As New MemoryStream()
                            fs.CopyTo(ms)
                            Return ms.ToArray()
                        End Using
                    End Using
                Catch ex As IOException
                    Thread.Sleep(100)                             ' being written right now
                End Try
            Next
            Return Nothing
        End Function

        Private Sub WriteAtomic(filePath As String, bytes As Byte())
            Directory.CreateDirectory(Path.GetDirectoryName(filePath))
            If bytes Is Nothing Then
                If File.Exists(filePath) Then File.Delete(filePath)
                Return
            End If
            Dim tmp As String = filePath & ".tmp"
            File.WriteAllBytes(tmp, bytes)
            File.Move(tmp, filePath, True)
        End Sub

        Private Function NameIfProtected(filePath As String) As String
            Try
                Dim full As String = Path.GetFullPath(filePath)
                If Not String.Equals(Path.GetDirectoryName(full), Path.GetFullPath(Folder()).TrimEnd(Path.DirectorySeparatorChar),
                                     StringComparison.OrdinalIgnoreCase) Then Return Nothing
                Dim name As String = Path.GetFileName(full)
                Return If(Array.Exists(Names, Function(n) String.Equals(n, name, StringComparison.OrdinalIgnoreCase)), name, Nothing)
            Catch
                Return Nothing
            End Try
        End Function

        ''' <summary>
        ''' The app's own write of a protected file: runs it, then records the new content as good (copy + fingerprint)
        ''' while holding the lock, so the watcher can't mistake it for someone else's change.
        ''' </summary>
        Public Sub OwnWrite(filePath As String, write As Action)
            Dim name As String = NameIfProtected(filePath)
            If name Is Nothing Then
                write()
                Return
            End If
            SyncLock _lock
                write()
                RememberLocked(name)
            End SyncLock
        End Sub

        ' caller holds _lock
        Private Sub RememberLocked(name As String)
            Dim bytes As Byte() = TryRead(FileOf(name))
            Dim h As String = Hash(bytes)
            _good(name) = bytes
            _goodKnown.Add(name)
            Try
                If Hash(TryRead(CopyOf(name))) <> h Then WriteAtomic(CopyOf(name), bytes)
                If Store.GetValue(name) <> h Then Store.SetValue(name, h)
            Catch ex As Exception
                Log.Write("Could not save the protected copy of " & name, ex)
            End Try
        End Sub

        ''' <summary>Records the current files as good (first start with this feature, or after you kept a change).</summary>
        Public Sub Accept(Optional names As IEnumerable(Of String) = Nothing)
            SyncLock _lock
                For Each n In If(names, SettingsGuard.Names)
                    RememberLocked(n)
                Next
            End SyncLock
        End Sub

        ''' <summary>Pure comparison, for the tests: names whose current fingerprint differs from the saved one.</summary>
        Friend Function Compare(saved As IDictionary(Of String, String), current As IDictionary(Of String, String)) As List(Of String)
            Dim res As New List(Of String)
            For Each kv In saved
                If kv.Value Is Nothing Then Continue For              ' never recorded: nothing to compare with
                Dim cur As String = Nothing
                If Not current.TryGetValue(kv.Key, cur) Then cur = Missing
                If cur <> kv.Value Then res.Add(kv.Key)
            Next
            Return res
        End Function

        ''' <summary>At startup, before the settings are loaded: files changed or deleted while the app wasn't running.</summary>
        Public Function FindChangesWhileOff() As List(Of String)
            Dim saved As New Dictionary(Of String, String)
            Dim current As New Dictionary(Of String, String)
            For Each n In Names
                Try
                    saved(n) = Store.GetValue(n)
                Catch ex As Exception
                    Log.Write("Could not read the fingerprint of " & n, ex)
                    saved(n) = Nothing
                End Try
                current(n) = Hash(TryRead(FileOf(n)))
            Next
            Return Compare(saved, current)
        End Function

        ''' <summary>Puts back the last good version. Returns the names that could not be undone (good copy missing or changed too).</summary>
        Public Function Undo(names As IEnumerable(Of String)) As List(Of String)
            Dim failed As New List(Of String)
            SyncLock _lock
                For Each n In names
                    Try
                        Dim saved As String = Store.GetValue(n)
                        If saved = Missing Then
                            WriteAtomic(FileOf(n), Nothing)
                        Else
                            Dim copy As Byte() = TryRead(CopyOf(n))
                            If copy Is Nothing OrElse Hash(copy) <> saved Then
                                failed.Add(n)
                                Continue For
                            End If
                            WriteAtomic(FileOf(n), copy)
                        End If
                        RememberLocked(n)
                        Log.Write("Undid a change to " & n & " made while Simple Firewall wasn't running")
                    Catch ex As Exception
                        Log.Write("Could not undo the change to " & n, ex)
                        failed.Add(n)
                    End Try
                Next
            End SyncLock
            Return failed
        End Function

        ''' <summary>
        ''' Starts watching the folder. onTamper(name, restored) is called on a background thread when another program
        ''' changed or deleted a file: restored = True when it was put back, False when it keeps happening and the app
        ''' stopped putting it back.
        ''' </summary>
        Public Sub StartWatching(onTamper As Action(Of String, Boolean))
            _onTamper = onTamper
            Try
                Directory.CreateDirectory(Folder())
                _watcher = New FileSystemWatcher(Folder(), "*.json") With {
                    .IncludeSubdirectories = False,
                    .NotifyFilter = NotifyFilters.FileName Or NotifyFilters.LastWrite Or NotifyFilters.Size}
                AddHandler _watcher.Changed, Sub(s, e) Schedule(e.Name)
                AddHandler _watcher.Created, Sub(s, e) Schedule(e.Name)
                AddHandler _watcher.Deleted, Sub(s, e) Schedule(e.Name)
                AddHandler _watcher.Renamed, Sub(s, e)
                                                 Schedule(e.Name)
                                                 Schedule(e.OldName)
                                             End Sub
                AddHandler _watcher.Error, Sub(s, e) Log.Write("Settings watcher error", e.GetException())
                _watcher.EnableRaisingEvents = True
            Catch ex As Exception
                Log.Write("Could not watch the settings folder", ex)
            End Try
        End Sub

        Public Sub StopWatching()
            Try
                If _watcher IsNot Nothing Then _watcher.Dispose()
            Catch
            End Try
            _watcher = Nothing
        End Sub

        Private Sub Schedule(name As String)
            If name Is Nothing OrElse Not Array.Exists(Names, Function(n) String.Equals(n, name, StringComparison.OrdinalIgnoreCase)) Then Return
            SyncLock _timers
                Dim t As Timer = Nothing
                If _timers.TryGetValue(name, t) Then
                    t.Change(SettleMs, Timeout.Infinite)
                Else
                    _timers(name) = New Timer(Sub(o) Check(CStr(o)), name, SettleMs, Timeout.Infinite)
                End If
            End SyncLock
        End Sub

        ''' <summary>Compares the file with the last good content and puts it back if someone else changed it.</summary>
        Friend Sub Check(name As String)
            Dim restored As Boolean
            SyncLock _lock
                If Not _goodKnown.Contains(name) Then Return
                Dim good As Byte() = _good(name)
                If Hash(TryRead(FileOf(name))) = Hash(good) Then Return   ' our own write, or already put back

                Dim now As DateTime = DateTime.UtcNow
                _restores.RemoveAll(Function(t) (now - t).TotalMinutes > 10)
                restored = _restores.Count < MaxRestores
                If restored Then
                    Try
                        WriteAtomic(FileOf(name), good)
                        _restores.Add(now)
                        Log.Write("Another program changed or deleted " & name & "; it was put back")
                    Catch ex As Exception
                        restored = False
                        Log.Write("Could not put back " & name, ex)
                    End Try
                Else
                    Log.Write("Another program keeps changing " & name & "; no longer putting it back")
                    If (now - _gaveUpAlert).TotalMinutes < 10 Then Return  ' already warned
                    _gaveUpAlert = now
                End If
            End SyncLock
            Try
                _onTamper?.Invoke(name, restored)
            Catch ex As Exception
                Log.Write("Tamper alert failed", ex)
            End Try
        End Sub

        ''' <summary>Uninstall: remove the fingerprints.</summary>
        Public Sub Forget()
            Try
                Store.Clear()
            Catch ex As Exception
                Log.Write("Could not remove the fingerprints", ex)
            End Try
        End Sub
    End Module
End Namespace
