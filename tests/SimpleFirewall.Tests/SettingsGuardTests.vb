Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports System.Threading
Imports Xunit

Namespace SimpleFirewall.Tests

    Friend Class MemoryStore
        Implements IFingerprintStore
        Public ReadOnly Values As New Dictionary(Of String, String)
        Public Function GetValue(name As String) As String Implements IFingerprintStore.GetValue
            Dim v As String = Nothing
            Return If(Values.TryGetValue(name, v), v, Nothing)
        End Function
        Public Sub SetValue(name As String, value As String) Implements IFingerprintStore.SetValue
            Values(name) = value
        End Sub
        Public Sub Clear() Implements IFingerprintStore.Clear
            Values.Clear()
        End Sub
    End Class

    ' the guard is a module (shared state): run these one after another
    <Collection("SettingsGuard")>
    Public Class SettingsGuardTests
        Implements IDisposable

        Private ReadOnly _dir As String = Path.Combine(Path.GetTempPath(), "sfw-guard-" & Guid.NewGuid().ToString("N"))
        Private ReadOnly _store As New MemoryStore()

        Public Sub New()
            Directory.CreateDirectory(_dir)
            SettingsGuard.FolderOverride = _dir
            SettingsGuard.Store = _store
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            SettingsGuard.StopWatching()
            SettingsGuard.FolderOverride = Nothing
            Try
                Directory.Delete(_dir, True)
            Catch
            End Try
        End Sub

        Private Function F(name As String) As String
            Return Path.Combine(_dir, name)
        End Function

        Private Sub OwnSave(name As String, text As String)
            SettingsGuard.OwnWrite(F(name), Sub() File.WriteAllText(F(name), text))
        End Sub

        <Fact>
        Public Sub FirstStart_NoFingerprints_NoAlarm()
            File.WriteAllText(F("settings.json"), "{}")
            Assert.Empty(SettingsGuard.FindChangesWhileOff())
        End Sub

        <Fact>
        Public Sub OwnWrites_AreNotChanges()
            OwnSave("settings.json", "{""A"":1}")
            OwnSave("settings.json", "{""A"":2}")
            Assert.Empty(SettingsGuard.FindChangesWhileOff())
        End Sub

        <Fact>
        Public Sub EditWhileOff_IsFound_AndUndone()
            OwnSave("settings.json", "{""AutoAllowMicrosoft"":false}")
            File.WriteAllText(F("settings.json"), "{""AutoAllowMicrosoft"":true}")    ' another program
            Dim changed = SettingsGuard.FindChangesWhileOff()
            Assert.Equal({"settings.json"}, changed.ToArray())
            Assert.Empty(SettingsGuard.Undo(changed))
            Assert.Equal("{""AutoAllowMicrosoft"":false}", File.ReadAllText(F("settings.json")))
            Assert.Empty(SettingsGuard.FindChangesWhileOff())
        End Sub

        <Fact>
        Public Sub DeleteWhileOff_IsFound_AndUndone()
            OwnSave("exe-identities.json", "[1]")
            File.Delete(F("exe-identities.json"))
            Dim changed = SettingsGuard.FindChangesWhileOff()
            Assert.Equal({"exe-identities.json"}, changed.ToArray())
            Assert.Empty(SettingsGuard.Undo(changed))
            Assert.Equal("[1]", File.ReadAllText(F("exe-identities.json")))
        End Sub

        <Fact>
        Public Sub CopyAlsoChanged_CannotUndo()
            OwnSave("settings.json", "{""A"":1}")
            File.WriteAllText(F("settings.json"), "{""A"":9}")
            File.WriteAllText(Path.Combine(_dir, "protected", "settings.json"), "{""A"":9}")
            Dim changed = SettingsGuard.FindChangesWhileOff()
            Assert.Equal({"settings.json"}, SettingsGuard.Undo(changed).ToArray())
        End Sub

        <Fact>
        Public Sub Accept_KeepsTheChange()
            OwnSave("settings.json", "{""A"":1}")
            File.WriteAllText(F("settings.json"), "{""A"":2}")
            SettingsGuard.Accept(SettingsGuard.FindChangesWhileOff())
            Assert.Empty(SettingsGuard.FindChangesWhileOff())
        End Sub

        <Fact>
        Public Sub Running_ChangeByAnotherProgram_IsPutBack()
            OwnSave("settings.json", "{""A"":1}")
            Dim got As New List(Of String)
            SettingsGuard.StartWatching(Sub(n, restored)
                                            SyncLock got
                                                got.Add(n & ":" & restored)
                                            End SyncLock
                                        End Sub)
            File.WriteAllText(F("settings.json"), "{""A"":666}")
            Dim deadline = DateTime.UtcNow.AddSeconds(10)
            While DateTime.UtcNow < deadline AndAlso File.ReadAllText(F("settings.json")) <> "{""A"":1}"
                Thread.Sleep(100)
            End While
            Assert.Equal("{""A"":1}", File.ReadAllText(F("settings.json")))
            Thread.Sleep(300)
            SyncLock got
                Assert.Contains("settings.json:True", got)
            End SyncLock
        End Sub

        <Fact>
        Public Sub Running_OwnWrite_IsNotPutBack()
            OwnSave("settings.json", "{""A"":1}")
            Dim alerts As Integer = 0
            SettingsGuard.StartWatching(Sub(n, r) Interlocked.Increment(alerts))
            OwnSave("settings.json", "{""A"":2}")
            Thread.Sleep(2000)
            Assert.Equal("{""A"":2}", File.ReadAllText(F("settings.json")))
            Assert.Equal(0, alerts)
        End Sub

        <Fact>
        Public Sub Compare_IgnoresNeverRecorded()
            Dim saved As New Dictionary(Of String, String) From {{"a", Nothing}, {"b", "x"}}
            Dim cur As New Dictionary(Of String, String) From {{"a", "y"}, {"b", "x"}}
            Assert.Empty(SettingsGuard.Compare(saved, cur))
        End Sub
    End Class
End Namespace
