Imports System.IO
Imports Xunit

Namespace SimpleFirewall.Tests

    Public Class RenamedToolTests

        <Theory>
        <InlineData("update.exe", "CertUtil.exe", "")>          ' certutil renamed: the original name inside the file gives it away
        <InlineData("x.exe", "", "certutil")>                   ' internal name without ".exe"
        <InlineData("helper.exe", "mshta.exe.mui", "")>
        <InlineData("POWERSHELL.EXE", "", "")>
        Public Sub RiskyTools_AreRecognised_EvenWhenRenamed(fileName As String, original As String, internalName As String)
            Assert.True(FileTrust.IsAbusable(fileName, original, internalName))
        End Sub

        <Theory>
        <InlineData("chrome.exe", "chrome.exe", "chrome")>
        <InlineData("explorer.exe", "EXPLORER.EXE.MUI", "explorer")>
        <InlineData("app.exe", "", "")>
        Public Sub NormalPrograms_AreNotRisky(fileName As String, original As String, internalName As String)
            Assert.False(FileTrust.IsAbusable(fileName, original, internalName))
        End Sub

        Private Shared ReadOnly Root As String = Path.Combine(Path.GetTempPath(), "sfw-root", "Windows")
        Private Shared ReadOnly Roots As String() = {Root}

        Private Shared Function InRoot(ParamArray parts As String()) As String
            Return Path.Combine({Root}.Concat(parts).ToArray())
        End Function

        <Fact>
        Public Sub WindowsFolder_IsProtected()
            Assert.True(FileTrust.IsProtectedLocation(InRoot("System32", "svchost.exe"), Roots))
        End Sub

        <Fact>
        Public Sub WritablePlacesInsideWindows_AreNot()
            Assert.False(FileTrust.IsProtectedLocation(InRoot("Temp", "certutil.exe"), Roots))
            Assert.False(FileTrust.IsProtectedLocation(InRoot("Tasks", "a.exe"), Roots))
            Assert.False(FileTrust.IsProtectedLocation(InRoot("System32", "spool", "drivers", "color", "a.exe"), Roots))
        End Sub

        <Fact>
        Public Sub OtherFolders_AreNot()
            Assert.False(FileTrust.IsProtectedLocation(Path.Combine(Path.GetTempPath(), "sfw-root", "Users", "me", "Downloads", "x.exe"), Roots))
            ' same beginning, different folder
            Assert.False(FileTrust.IsProtectedLocation(Root & "Evil" & Path.DirectorySeparatorChar & "x.exe", Roots))
            ' ..\ tricks are resolved first
            Assert.False(FileTrust.IsProtectedLocation(InRoot("System32", "..", "..", "Users", "x.exe"), Roots))
        End Sub

        <Fact>
        Public Sub AutoAllow_NeedsMicrosoftSignature()
            Dim notMs As New TrustResult With {.Status = "Valid", .IsMicrosoft = False}
            Assert.False(FileTrust.CanAutoAllow("C:\Windows\System32\x.exe", notMs))
            Assert.False(FileTrust.CanAutoAllow("C:\Windows\System32\x.exe", Nothing))
        End Sub
    End Class

    Public Class ExeChangeTests

        Private Shared Function Old(status As String, publisher As String, Optional sha As String = "aaa") As ExeRecord
            Return New ExeRecord With {.Path = "C:\Users\me\AppData\Local\App\app.exe", .Status = status, .Publisher = publisher, .Sha256 = sha, .FileVersion = "1.0"}
        End Function

        Private Shared Function Now_(status As String, publisher As String, Optional sha As String = "bbb", Optional original As String = "app.exe") As TrustResult
            Return New TrustResult With {.Status = status, .Publisher = publisher, .Sha256 = sha, .OriginalName = original}
        End Function

        Private Shared Function D(o As ExeRecord, n As TrustResult, Optional askUnsigned As Boolean = True) As ExeVerdict
            Dim reason As String = ""
            Return ExeGuard.Decide(o, n, askUnsigned, reason)
        End Function

        <Fact>
        Public Sub SameFile_IsUnchanged()
            Assert.Equal(ExeVerdict.Unchanged, D(Old("Valid", "Discord Inc."), Now_("Valid", "Discord Inc.", "AAA")))
        End Sub

        <Fact>
        Public Sub UpdateFromSamePublisher_IsAcceptedSilently()
            Assert.Equal(ExeVerdict.AcceptedUpdate, D(Old("Valid", "Google LLC"), Now_("Valid", "google llc")))
        End Sub

        <Fact>
        Public Sub DifferentPublisher_IsSuspicious()
            Dim reason As String = ""
            Assert.Equal(ExeVerdict.Suspicious, ExeGuard.Decide(Old("Valid", "Google LLC"), Now_("Valid", "Some Other Ltd"), True, reason))
            Assert.Contains("Some Other Ltd", reason)
        End Sub

        <Fact>
        Public Sub LostOrBrokenSignature_IsSuspicious_EvenWhenNotAskingForUnsigned()
            Assert.Equal(ExeVerdict.Suspicious, D(Old("Valid", "Google LLC"), Now_("NotSigned", ""), False))
            Assert.Equal(ExeVerdict.Suspicious, D(Old("Valid", "Google LLC"), Now_("Invalid", ""), False))
        End Sub

        <Fact>
        Public Sub ChangedUnsignedProgram_AsksOnlyWhenTheSettingIsOn()
            Assert.Equal(ExeVerdict.Suspicious, D(Old("NotSigned", ""), Now_("NotSigned", ""), True))
            Assert.Equal(ExeVerdict.AcceptedUpdate, D(Old("NotSigned", ""), Now_("NotSigned", ""), False))
        End Sub

        <Fact>
        Public Sub WindowsToolCopiedOverAnAllowedProgram_IsAlwaysSuspicious()
            Dim reason As String = ""
            Dim v = ExeGuard.Decide(Old("NotSigned", ""), Now_("Valid", "Microsoft Windows", original:="CertUtil.exe"), False, reason)
            Assert.Equal(ExeVerdict.Suspicious, v)
            Assert.Contains("CertUtil.exe", reason)
        End Sub

        <Fact>
        Public Sub HugeUnsignedFiles_WithoutHash_AreNotFlagged()
            Assert.Equal(ExeVerdict.AcceptedUpdate, D(Old("NotSigned", "", ""), Now_("NotSigned", "", ""), True))
        End Sub
    End Class

    Public Class SelfHealTests

        Private Shared Function Rules(ParamArray items As String()) As RuleExportFile
            Dim f As New RuleExportFile()
            For Each it In items
                Dim p = it.Split("|"c)
                f.Rules.Add(New RuleExportItem With {.Program = p(0), .Direction = p(1), .Action = p(2)})
            Next
            Return f
        End Function

        <Fact>
        Public Sub SameRules_NoDifference()
            Assert.Equal(0, FirewallManager.CountDifferences(Rules("C:\a.exe|Outbound|Allow"), Rules("c:\A.EXE|Outbound|Allow")))
        End Sub

        <Fact>
        Public Sub DeletedChangedAndAddedRules_AreCounted()
            Dim expected = Rules("C:\a.exe|Outbound|Allow", "C:\b.exe|Outbound|Block")
            Assert.Equal(1, FirewallManager.CountDifferences(expected, Rules("C:\a.exe|Outbound|Allow")))                           ' deleted
            Assert.Equal(2, FirewallManager.CountDifferences(expected, Rules("C:\a.exe|Outbound|Allow", "C:\b.exe|Outbound|Allow"))) ' Block -> Allow
            Assert.Equal(1, FirewallManager.CountDifferences(expected, Rules("C:\a.exe|Outbound|Allow", "C:\b.exe|Outbound|Block", "C:\evil.exe|Outbound|Allow"))) ' added
        End Sub

        <Fact>
        Public Sub MissingFieldsInAFile_DoNotCrash()
            Dim f As New RuleExportFile()
            f.Rules.Add(New RuleExportItem With {.Program = Nothing, .ServiceName = Nothing, .PackageFamily = Nothing})
            Assert.Equal(1, FirewallManager.CountDifferences(f, New RuleExportFile()))
        End Sub
    End Class
End Namespace

Namespace SimpleFirewall.Tests
    Public Class OwnExeTests
        <Fact>
        Public Sub OwnExe_IsRecognised_IgnoringCase()
            Dim before As String = FirewallManager.OwnExe
            Try
                FirewallManager.OwnExe = "C:\Program Files\SimpleFirewall\SimpleFirewall.exe"
                Assert.True(FirewallManager.IsOwnExe("c:\program files\simplefirewall\simplefirewall.exe"))
                Assert.False(FirewallManager.IsOwnExe("C:\Program Files\Other\SimpleFirewall.exe"))
                Assert.False(FirewallManager.IsOwnExe(""))
                FirewallManager.OwnExe = ""
                Assert.False(FirewallManager.IsOwnExe("C:\Program Files\SimpleFirewall\SimpleFirewall.exe"))  ' not set: nothing hidden
            Finally
                FirewallManager.OwnExe = before
            End Try
        End Sub
    End Class
End Namespace
