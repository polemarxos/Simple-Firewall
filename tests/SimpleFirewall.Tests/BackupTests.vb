Imports System.IO
Imports Xunit

Namespace SimpleFirewall.Tests

    Public Class BackupTests
        Implements IDisposable

        Private ReadOnly _dir As String = Path.Combine(Path.GetTempPath(), "sfw-tests-" & Guid.NewGuid().ToString("N"))

        Public Sub Dispose() Implements IDisposable.Dispose
            Try
                Directory.Delete(_dir, True)
            Catch
            End Try
        End Sub

        Private Shared Function Rules(ParamArray programs As String()) As RuleExportFile
            Dim infos = programs.Select(Function(p) New RuleInfo With {.Name = p, .Program = p, .Direction = "Outbound", .Action = "Allow", .Enabled = True, .IsOurs = True})
            Return FirewallManager.BuildExportFile(infos)
        End Function

        <Fact>
        Public Sub ExportFile_KeepsOnlyOurPermanentRules_Sorted()
            Dim infos = {
                New RuleInfo With {.Program = "C:\z.exe", .Direction = "Outbound", .Action = "Allow", .IsOurs = True},
                New RuleInfo With {.Program = "C:\a.exe", .Direction = "Outbound", .Action = "Block", .IsOurs = True},
                New RuleInfo With {.Program = "C:\temp.exe", .Direction = "Outbound", .Action = "Allow", .IsOurs = True, .ExpiresAt = DateTime.Now.AddHours(1)},
                New RuleInfo With {.Program = "C:\session.exe", .Direction = "Outbound", .Action = "Allow", .IsOurs = True, .SessionOnly = True},
                New RuleInfo With {.Program = "C:\windows.exe", .Direction = "Outbound", .Action = "Allow", .IsOurs = False}}
            Dim data = FirewallManager.BuildExportFile(infos)
            Assert.Equal({"C:\a.exe", "C:\z.exe"}, data.Rules.Select(Function(x) x.Program).ToArray())
        End Sub

        <Fact>
        Public Sub SaveListAndReadBack()
            Dim f = RuleBackups.Save(_dir, Rules("C:\a.exe", "C:\b.exe"), "import", New DateTime(2026, 12, 11, 18, 30, 5))
            Assert.Equal("rules-20261211-183005-import.json", Path.GetFileName(f))
            Dim list = RuleBackups.List(_dir)
            Assert.Single(list)
            Assert.Equal("Before import", list(0).ReasonText)
            RuleBackups.LoadCounts(list)
            Assert.Equal(2, list(0).RuleCount)
            Assert.Equal(2, FirewallManager.ReadExportFile(f).Rules.Count)
        End Sub

        <Fact>
        Public Sub IdenticalRules_AreNotSavedTwice()
            Dim t As New DateTime(2026, 12, 11, 10, 0, 0)
            Assert.NotNull(RuleBackups.Save(_dir, Rules("C:\a.exe"), "daily", t))
            Assert.Null(RuleBackups.Save(_dir, Rules("C:\a.exe"), "delete", t.AddHours(1)))
            Assert.NotNull(RuleBackups.Save(_dir, Rules("C:\a.exe", "C:\b.exe"), "delete", t.AddHours(2)))
            Assert.Equal(2, RuleBackups.List(_dir).Count)
        End Sub

        <Fact>
        Public Sub NoRules_NoBackup()
            Assert.Null(RuleBackups.Save(_dir, Rules(), "daily", DateTime.Now))
        End Sub

        <Fact>
        Public Sub SameSecond_GetsTheNextFreeName()
            Dim t As New DateTime(2026, 1, 1, 12, 0, 0)
            Dim a = RuleBackups.Save(_dir, Rules("C:\a.exe"), "import", t)
            Dim b = RuleBackups.Save(_dir, Rules("C:\b.exe"), "import", t)
            Assert.NotEqual(a, b)
            Assert.Equal("C:\b.exe", FirewallManager.ReadExportFile(RuleBackups.List(_dir)(0).FilePath).Rules(0).Program)
        End Sub

        <Fact>
        Public Sub OnlyTheNewestAreKept()
            Dim t As New DateTime(2026, 1, 1)
            For i As Integer = 1 To RuleBackups.KeepCount + 5
                RuleBackups.Save(_dir, Rules("C:\app" & i & ".exe"), "daily", t.AddDays(i))
            Next
            Dim list = RuleBackups.List(_dir)
            Assert.Equal(RuleBackups.KeepCount, list.Count)
            Assert.Equal(t.AddDays(RuleBackups.KeepCount + 5), list(0).Created)
        End Sub

        <Fact>
        Public Sub OddReasons_AreCleanedUp()
            Dim f = RuleBackups.Save(_dir, Rules("C:\a.exe"), "..\..\Evil Name!", New DateTime(2026, 1, 1))
            Assert.Equal(_dir, Path.GetDirectoryName(f))
            Assert.Equal("rules-20260101-000000-evilname.json", Path.GetFileName(f))
        End Sub

        <Fact>
        Public Sub DailyIsDue_After20Hours()
            Dim t As New DateTime(2026, 1, 1, 8, 0, 0)
            Assert.True(RuleBackups.IsDailyDue(_dir, t))
            RuleBackups.Save(_dir, Rules("C:\a.exe"), "daily", t)
            Assert.False(RuleBackups.IsDailyDue(_dir, t.AddHours(19)))
            Assert.True(RuleBackups.IsDailyDue(_dir, t.AddHours(20)))
        End Sub

        <Fact>
        Public Sub NotARulesFile_IsRefused()
            Directory.CreateDirectory(_dir)
            Dim f = Path.Combine(_dir, "x.json")
            File.WriteAllText(f, "hello")
            Assert.Throws(Of InvalidDataException)(Function() FirewallManager.ReadExportFile(f))
            File.WriteAllText(f, "{}")
            Assert.Throws(Of InvalidDataException)(Function() FirewallManager.ReadExportFile(f))
        End Sub

        <Fact>
        Public Sub UnrelatedFiles_AreIgnored()
            Directory.CreateDirectory(_dir)
            File.WriteAllText(Path.Combine(_dir, "notes.json"), "{}")
            File.WriteAllText(Path.Combine(_dir, "rules-bad-name.json"), "{}")
            Assert.Empty(RuleBackups.List(_dir))
        End Sub
    End Class
End Namespace
