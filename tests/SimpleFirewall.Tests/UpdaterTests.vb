Imports System.Text.Json
Imports Xunit

Namespace SimpleFirewall.Tests

    Public Class UpdaterTests

        <Fact>
        Public Sub SimpleNotes_NewReleaseText()
            Dim body = "- New icon for the [tray](https://x)" & vbLf & "- **Faster** `usage.json`" & vbLf & vbLf & "---" & vbLf & vbLf &
                       "**Download:** `SimpleFirewall-Setup-2.1.4.exe` (installer)"
            Assert.Equal("• New icon for the tray" & vbCrLf & "• Faster usage.json", Updater.SimpleNotes(body))
        End Sub

        <Fact>
        Public Sub SimpleNotes_OldReleaseText_DropsDownloadAndChangelogLinks()
            Dim body = "**Download:** `SimpleFirewall-Setup-2.1.3.exe` (installer, recommended) or `SimpleFirewall-win-x64.zip` (standalone)." & vbLf &
                       "Installed copies update themselves from Settings > Updates." & vbLf & vbLf &
                       "**Full Changelog**: https://github.com/polemarxos/Simple-Firewall/compare/2.1.2...2.1.3"
            Assert.Equal("", Updater.SimpleNotes(body))
        End Sub

        <Fact>
        Public Sub SimpleNotes_JoinsWrappedLines_AndSkipsHeadings()
            Dim body = "## What's Changed" & vbLf & "- first line" & vbLf & "  continues here" & vbLf & "- second"
            Assert.Equal("• first line continues here" & vbCrLf & "• second", Updater.SimpleNotes(body))
        End Sub

        <Fact>
        Public Sub SimpleNotes_IsShortened()
            Dim body = String.Join(vbLf, Enumerable.Range(1, 30).Select(Function(i) "- item " & i))
            Dim lines = Updater.SimpleNotes(body, 5).Split(vbCrLf)
            Assert.Equal(6, lines.Length)
            Assert.Equal("...", lines(5))
        End Sub

        <Fact>
        Public Sub SimpleNotes_Empty()
            Assert.Equal("", Updater.SimpleNotes(Nothing))
            Assert.Equal("", Updater.SimpleNotes("   "))
        End Sub

        Private Const Sums As String =
            "1111111111111111111111111111111111111111111111111111111111111111  SimpleFirewall-win-x64.zip" & vbCrLf &
            "2222222222222222222222222222222222222222222222222222222222222222  SimpleFirewall-Setup-2.4.2.exe" & vbCrLf &
            "ABCDEFABCDEFABCDEFABCDEFABCDEFABCDEFABCDEFABCDEFABCDEFABCDEFABCD  SimpleFirewall.exe" & vbCrLf

        <Fact>
        Public Sub HashFromSums_FindsTheExe()
            Assert.Equal("abcdefabcdefabcdefabcdefabcdefabcdefabcdefabcdefabcdefabcdefabcd", Updater.HashFromSums(Sums, "SimpleFirewall.exe"))
            Assert.Equal("1111111111111111111111111111111111111111111111111111111111111111", Updater.HashFromSums(Sums, "simplefirewall-win-x64.zip"))
        End Sub

        <Fact>
        Public Sub HashFromSums_OlderReleasesWithoutTheExe()
            Assert.Equal("", Updater.HashFromSums("1111111111111111111111111111111111111111111111111111111111111111  SimpleFirewall-win-x64.zip", "SimpleFirewall.exe"))
            Assert.Equal("", Updater.HashFromSums("", "SimpleFirewall.exe"))
            Assert.Equal("", Updater.HashFromSums("not a checksum  SimpleFirewall.exe", "SimpleFirewall.exe"))
        End Sub

        <Fact>
        Public Sub SelfCheck_Compare()
            Assert.Equal(SelfCheckResult.Official, SelfCheck.Compare("abcd", "ABCD"))
            Assert.Equal(SelfCheckResult.Modified, SelfCheck.Compare("abcd", "abce"))
            Assert.Equal(SelfCheckResult.Unknown, SelfCheck.Compare("abcd", ""))       ' release without an exe checksum, or offline
            Assert.Equal(SelfCheckResult.Unknown, SelfCheck.Compare("", "abcd"))
        End Sub

        Private Shared Function Release(json As String) As UpdateInfo
            Using doc = JsonDocument.Parse(json)
                Return Updater.ParseRelease(doc.RootElement)
            End Using
        End Function

        <Fact>
        Public Sub ParseRelease_TagsWithAndWithoutV()
            Assert.Equal(New Version(2, 1, 3, 0), Release("{""tag_name"":""2.1.3""}").Version)
            Assert.Equal(New Version(2, 2, 0, 0), Release("{""tag_name"":""v2.2.0""}").Version)
            Assert.Equal(New Version(2, 2, 0, 0), Release("{""tag_name"":""v2.2.0-beta1""}").Version)
            Assert.Null(Release("{""tag_name"":""latest""}"))
        End Sub

        <Fact>
        Public Sub ParseRelease_VersionsCompareAsNumbers()
            Assert.True(Release("{""tag_name"":""2.1.10""}").Version > Release("{""tag_name"":""2.1.9""}").Version)
        End Sub

        <Fact>
        Public Sub ParseRelease_FindsAssetsAndDigests_OnlyFromGithub()
            Dim info = Release("{""tag_name"":""2.1.5"",""assets"":[" &
                "{""name"":""SimpleFirewall-Setup-2.1.5.exe"",""browser_download_url"":""https://github.com/o/r/releases/download/2.1.5/SimpleFirewall-Setup-2.1.5.exe"",""digest"":""sha256:ABCDEF""}," &
                "{""name"":""SimpleFirewall-win-x64.zip"",""browser_download_url"":""https://evil.example.com/SimpleFirewall-win-x64.zip""}," &
                "{""name"":""SHA256SUMS.txt"",""browser_download_url"":""https://github.com/o/r/releases/download/2.1.5/SHA256SUMS.txt""}]}")
            Assert.Equal("SimpleFirewall-Setup-2.1.5.exe", info.InstallerName)
            Assert.Equal("abcdef", info.InstallerSha256)
            Assert.Equal("", info.ZipUrl)                 ' not on github.com: ignored
            Assert.EndsWith("SHA256SUMS.txt", info.SumsUrl)
        End Sub
        <Fact>
        Public Sub WebRelease_BuildsTheReleaseLinks()
            Dim info = Updater.WebRelease("2.13.1")
            Assert.Equal(New Version(2, 13, 1, 0), info.Version)
            Assert.Equal("https://github.com/polemarxos/Simple-Firewall/releases/download/2.13.1/SimpleFirewall-Setup-2.13.1.exe", info.InstallerUrl)
            Assert.Equal("SimpleFirewall-Setup-2.13.1.exe", info.InstallerName)
            Assert.EndsWith("/2.13.1/SimpleFirewall-win-x64.zip", info.ZipUrl)
            Assert.EndsWith("/2.13.1/SHA256SUMS.txt", info.SumsUrl)
            Assert.EndsWith("/2.13.1/SHA256SUMS.txt.sig", info.SigUrl)
            Assert.Equal("", info.InstallerSha256)       ' only the signed checksums decide
            Assert.Null(Updater.WebRelease("latest"))
        End Sub

        <Fact>
        Public Sub ChangelogSection_PicksTheVersion()
            Dim log = "# Changelog" & vbLf & vbLf & "## 2.13.1" & vbLf & vbLf & "- Fix A" & vbLf & "- Fix B" & vbLf & vbLf &
                      "## 2.13.0" & vbLf & vbLf & "- Older"
            Assert.Equal("- Fix A" & vbLf & "- Fix B", Updater.ChangelogSection(log, New Version(2, 13, 1, 0)))
            Assert.Equal("- Older", Updater.ChangelogSection(log, New Version(2, 13, 0, 0)))
            Assert.Equal("", Updater.ChangelogSection(log, New Version(9, 9, 9, 0)))
        End Sub
    End Class
End Namespace
