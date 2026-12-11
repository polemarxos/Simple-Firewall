Imports System.Collections.Generic
Imports Xunit

Namespace SimpleFirewall.Tests

    Public Class AppEntryTests

        Private Shared Function R(program As String, dir As String, action As String, Optional enabled As Boolean = True) As RuleInfo
            Return New RuleInfo With {.Name = program & dir & action, .Program = RuleNameTests.W(program), .Direction = dir, .Action = action,
                                      .Enabled = enabled, .IsOurs = True}
        End Function

        <Fact>
        Public Sub OneRowPerApp_WithSeparateDirections()
            Dim rules = {R("C:\a\chrome.exe", "Inbound", "Allow"), R("C:\a\chrome.exe", "Outbound", "Block")}
            Dim list = AppEntry.Build(rules, New HashSet(Of String), 0, True)
            Assert.Single(list)
            Assert.Equal("Allow", list(0).State(True))
            Assert.Equal("Block", list(0).State(False))
        End Sub

        <Fact>
        Public Sub MixedAndMissingStates()
            Dim rules = {R("C:\a\x.exe", "Outbound", "Allow"), New RuleInfo With {.Name = "other", .Program = RuleNameTests.W("C:\a\x.exe"), .Direction = "Outbound", .Action = "Block", .Enabled = False}}
            Dim e = AppEntry.Build(rules, New HashSet(Of String), 0, True)(0)
            Assert.Equal("Mixed", e.State(False))
            Assert.Equal("", e.State(True))
            Assert.Equal("Mixed", e.EnabledState())
        End Sub

        <Fact>
        Public Sub SameProgramInSeveralFolders_IsGrouped()
            Dim rules = {R("C:\t1\backgrounddownload.exe", "Outbound", "Allow"),
                         R("C:\t2\backgrounddownload.exe", "Outbound", "Allow"),
                         R("C:\a\other.exe", "Outbound", "Allow")}
            Dim list = AppEntry.Build(rules, New HashSet(Of String), 0, True)
            Assert.Equal(2, list.Count)
            Dim grp = list.Single(Function(x) x.IsGroup)
            Assert.Equal("2 locations", grp.PathText)
            Assert.Equal(2, grp.Children.Count)
            Assert.All(grp.Children, Sub(c) Assert.True(c.IsChild))
        End Sub

        <Fact>
        Public Sub Flatten_ShowsChildrenOnlyWhenExpanded()
            Dim rules = {R("C:\t1\b.exe", "Outbound", "Allow"), R("C:\t2\b.exe", "Outbound", "Allow")}
            Dim collapsed = AppEntry.Build(rules, New HashSet(Of String), 0, True)
            Assert.Single(AppEntry.Flatten(collapsed))
            Dim expanded = AppEntry.Build(rules, New HashSet(Of String) From {collapsed(0).Key}, 0, True)
            Assert.Equal(3, AppEntry.Flatten(expanded).Count)
        End Sub

        <Fact>
        Public Sub PathsAreMatchedWithoutCase()
            Dim rules = {R("C:\A\x.exe", "Inbound", "Allow"), R("c:\a\X.EXE", "Outbound", "Allow")}
            Assert.Single(AppEntry.Build(rules, New HashSet(Of String), 0, True))
        End Sub
    End Class
End Namespace
