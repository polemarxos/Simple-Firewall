Imports System.IO
Imports Xunit

Namespace SimpleFirewall.Tests

    Public Class RiskyToolsTests
        Implements IDisposable

        Private ReadOnly _win As String = Path.Combine(Path.GetTempPath(), "sfw-win-" & Guid.NewGuid().ToString("N"))

        Public Sub Dispose() Implements IDisposable.Dispose
            Try
                Directory.Delete(_win, True)
            Catch
            End Try
        End Sub

        Private Sub Touch(ParamArray parts As String())
            Dim f As String = Path.Combine({_win}.Concat(parts).ToArray())
            Directory.CreateDirectory(Path.GetDirectoryName(f))
            File.WriteAllText(f, "")
        End Sub

        <Fact>
        Public Sub FindsOnlyToolsThatExist_InBothSystemFolders()
            Touch("System32", "certutil.exe")
            Touch("SysWOW64", "certutil.exe")
            Touch("System32", "WindowsPowerShell", "v1.0", "powershell.exe")
            Touch("Microsoft.NET", "Framework64", "v4.0.30319", "msbuild.exe")
            Dim found = RiskyTools.Find(_win)
            Assert.Equal(4, found.Count)
            Assert.Equal(2, found.Where(Function(t) t.Path.EndsWith("certutil.exe")).Count())
            Assert.All(found, Sub(t) Assert.True(t.Suggested))
        End Sub

        <Fact>
        Public Sub ToolsPeopleUseOnPurpose_StartUnticked()
            Touch("System32", "curl.exe")
            Touch("System32", "OpenSSH", "ssh.exe")
            Touch("System32", "msiexec.exe")
            Dim found = RiskyTools.Find(_win)
            Assert.Equal(3, found.Count)
            Assert.All(found, Sub(t) Assert.False(t.Suggested))
        End Sub

        <Fact>
        Public Sub EmptyWindowsFolder_FindsNothing()
            Directory.CreateDirectory(_win)
            Assert.Empty(RiskyTools.Find(_win))
        End Sub
    End Class
End Namespace
