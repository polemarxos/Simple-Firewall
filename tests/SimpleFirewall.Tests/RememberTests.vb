Imports System.Collections.Generic
Imports System.IO
Imports Xunit

Namespace SimpleFirewall.Tests

Public Class RememberTests

    Private Shared Function Ms(original As String, Optional internalName As String = "") As TrustResult
        Return New TrustResult With {.Status = "Valid", .IsMicrosoft = True, .OriginalName = original, .InternalName = internalName}
    End Function

    Private Shared Function TempCopy(folder As String, name As String) As String
        Return Path.Combine(Path.GetTempPath(), folder, name)
    End Function

    <Fact>
    Public Sub NewTempFolder_SameApp_IsRemembered()
        Dim key = FileTrust.RememberKey(TempCopy("abc12.x1y", "BackgroundDownload.exe"), Ms("BackgroundDownload.exe"))
        Assert.Equal("backgrounddownload.exe|backgrounddownload.exe", key)
        Dim list As New List(Of String) From {key}
        Dim nextRun = TempCopy("zzq88.k3m", "BackgroundDownload.exe")
        Assert.True(FileTrust.MayBeRemembered(nextRun, list))
        Assert.True(FileTrust.IsRemembered(nextRun, Ms("BackgroundDownload.exe"), list))
    End Sub

    <Fact>
    Public Sub NotMicrosoftSigned_IsNotRemembered()
        Dim list As New List(Of String) From {"backgrounddownload.exe|backgrounddownload.exe"}
        Dim other As New TrustResult With {.Status = "Valid", .IsMicrosoft = False, .OriginalName = "BackgroundDownload.exe"}
        Assert.False(FileTrust.IsRemembered(TempCopy("a", "BackgroundDownload.exe"), other, list))
        Assert.False(FileTrust.IsRemembered(TempCopy("a", "BackgroundDownload.exe"), Nothing, list))
    End Sub

    <Fact>
    Public Sub RenamedFile_DoesNotMatch()
        ' another Microsoft program renamed to the remembered name
        Dim list As New List(Of String) From {"backgrounddownload.exe|backgrounddownload.exe"}
        Assert.False(FileTrust.IsRemembered(TempCopy("a", "BackgroundDownload.exe"), Ms("Teams.exe"), list))
    End Sub

    <Theory>
    <InlineData("certutil.exe", "CertUtil.exe")>
    <InlineData("BackgroundDownload.exe", "rundll32.exe")>
    Public Sub RiskyTools_AreNeverRemembered(fileName As String, original As String)
        Assert.Equal("", FileTrust.RememberKey(TempCopy("a", fileName), Ms(original)))
    End Sub
    <Fact>
    Public Sub LastKnown_SurvivesDeletedFile()
        Dim dir = Path.Combine(Path.GetTempPath(), "sfw-lk-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(dir)
        Dim exe = Path.Combine(dir, "BackgroundDownload.exe")
        File.WriteAllBytes(exe, {1, 2, 3})
        Dim first = FileTrust.Verify(exe)            ' unsigned here, but the check is on record
        File.Delete(exe)
        Directory.Delete(dir)
        Assert.Same(first, FileTrust.LastKnown(exe))
        Assert.Same(first, FileTrust.LastKnown(exe.ToUpperInvariant()))
        Assert.Null(FileTrust.LastKnown(Path.Combine(dir, "other.exe")))
    End Sub
End Class
End Namespace
