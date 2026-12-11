Imports Xunit

Namespace SimpleFirewall.Tests

    Public Class RuleNameTests

        ''' <summary>Writes a Windows path with this OS's separator, so the tests also pass on Linux.</summary>
        Friend Shared Function W(winPath As String) As String
            Return winPath.Replace("\"c, IO.Path.DirectorySeparatorChar)
        End Function

        <Fact>
        Public Sub StableHash_IsTheSameInEveryRun()
            ' fixed expected values: String.GetHashCode() would differ between runs and fail this
            Assert.Equal(2166136261UI, FirewallManager.StableHash(""))
            Assert.Equal(3826002220UI, FirewallManager.StableHash("a"))
        End Sub

        <Fact>
        Public Sub StableHash_IgnoresCase()
            Assert.Equal(FirewallManager.StableHash("C:\Program Files\App\app.exe"),
                         FirewallManager.StableHash("c:\program files\app\APP.EXE"))
        End Sub

        <Fact>
        Public Sub BuildName_DependsOnDirectionActionAndPath()
            Dim p As String = W("C:\Apps\tool.exe")
            Dim names = {FirewallManager.BuildName(p, True, True), FirewallManager.BuildName(p, True, False),
                         FirewallManager.BuildName(p, False, True), FirewallManager.BuildName(p, False, False),
                         FirewallManager.BuildName(W("D:\Other\tool.exe"), False, False)}
            Assert.Equal(names.Length, names.Distinct().Count())
            Assert.StartsWith("VBFW - tool.exe [Out, Block] (", names(3))
        End Sub

        <Fact>
        Public Sub BuildName_IsRepeatable()
            Assert.Equal(FirewallManager.BuildName(W("C:\x\y.exe"), False, True), FirewallManager.BuildName(W("C:\x\y.exe"), False, True))
            Assert.Equal(FirewallManager.BuildPackageName("Microsoft.App_8wekyb3d8bbwe", True, False),
                         FirewallManager.BuildPackageName("Microsoft.App_8wekyb3d8bbwe", True, False))
        End Sub

        <Fact>
        Public Sub ServiceName_HasNoHash()
            Assert.Equal("VBFW - service Dnscache [In, Allow]", FirewallManager.BuildServiceName("Dnscache", True, True))
        End Sub

        <Fact>
        Public Sub RuleId_DoesNotChangeWhenTheActionChanges()
            Dim r As New RuleInfo With {.Name = "n", .Program = "C:\a.exe", .Direction = "Outbound", .Action = "Allow", .IsOurs = True}
            Dim before As String = r.Id
            r.Action = "Block"
            Assert.Equal(before, r.Id)
        End Sub

        <Fact>
        Public Sub DisplayName_ForProgramServiceAndStoreApp()
            Assert.Equal("a.exe", New RuleInfo With {.Program = W("C:\x\a.exe")}.DisplayName)
            Assert.Equal("Service: Dnscache", New RuleInfo With {.ServiceName = "Dnscache"}.DisplayName)
            Assert.Equal("Store app: Microsoft.App", New RuleInfo With {.PackageFamily = "Microsoft.App_8wekyb3d8bbwe"}.DisplayName)
        End Sub

        <Fact>
        Public Sub ExpiresText()
            Assert.Equal("-", New RuleInfo().ExpiresText)
            Assert.Equal("Until exit", New RuleInfo With {.SessionOnly = True}.ExpiresText)
            Assert.Equal("expired", New RuleInfo With {.ExpiresAt = DateTime.Now.AddMinutes(-1)}.ExpiresText)
            Assert.StartsWith("3h ", New RuleInfo With {.ExpiresAt = DateTime.Now.AddHours(3).AddMinutes(30)}.ExpiresText)
            Assert.StartsWith("2d ", New RuleInfo With {.ExpiresAt = DateTime.Now.AddDays(2).AddHours(1)}.ExpiresText)
        End Sub

        <Fact>
        Public Sub Durations()
            Dim exp As DateTime? = Nothing
            Dim session As Boolean
            DurationHelper.Resolve(RuleDuration.Always, exp, session)
            Assert.False(exp.HasValue) : Assert.False(session)
            DurationHelper.Resolve(RuleDuration.UntilExit, exp, session)
            Assert.False(exp.HasValue) : Assert.True(session)
            DurationHelper.Resolve(RuleDuration.Hour1, exp, session)
            Assert.InRange((exp.Value - DateTime.Now).TotalMinutes, 59, 61)
        End Sub
    End Class
End Namespace
