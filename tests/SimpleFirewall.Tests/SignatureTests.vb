Imports System.Diagnostics
Imports System.IO
Imports Xunit

Namespace SimpleFirewall.Tests

    ''' <summary>
    ''' Real WinVerifyTrust checks. They only run on Windows (the GitHub build machine); elsewhere they pass without
    ''' doing anything.
    ''' </summary>
    Public Class SignatureTests

        Private Shared Function SignedMicrosoftExe() As String
            ' the .NET host running these tests (dotnet.exe / testhost.exe) carries an embedded Microsoft signature
            Return Process.GetCurrentProcess().MainModule.FileName
        End Function

        <Fact>
        Public Sub EmbeddedMicrosoftSignature_IsValid()
            If Not OperatingSystem.IsWindows() Then Return
            Dim r = Authenticode.Check(SignedMicrosoftExe())
            Assert.Equal("Valid", r.Status)
            Assert.Contains("O=Microsoft Corporation", r.Subject)
        End Sub

        <Fact>
        Public Sub WindowsSystemFile_IsValid_EvenWhenCatalogSigned()
            If Not OperatingSystem.IsWindows() Then Return
            For Each name In {"cmd.exe", "svchost.exe", "notepad.exe"}
                Dim f As String = Path.Combine(Environment.SystemDirectory, name)
                If Not File.Exists(f) Then Continue For
                Dim r = Authenticode.Check(f)
                Assert.True(r.Status = "Valid", name & ": " & r.RawStatus)
                Assert.Contains("O=Microsoft Corporation", r.Subject)
            Next
        End Sub

        <Fact>
        Public Sub UnsignedFile_IsNotSigned()
            If Not OperatingSystem.IsWindows() Then Return
            Dim f As String = Path.Combine(Path.GetTempPath(), "sfw-unsigned-" & Guid.NewGuid().ToString("N") & ".exe")
            File.WriteAllBytes(f, New Byte() {&H4D, &H5A, 0, 0, 1, 2, 3, 4})
            Try
                Dim r = Authenticode.Check(f)
                Assert.Equal("NotSigned", r.Status)
                Assert.Equal("", r.Subject)
            Finally
                File.Delete(f)
            End Try
        End Sub

        <Fact>
        Public Sub TamperedSignedFile_IsInvalid()
            If Not OperatingSystem.IsWindows() Then Return
            Dim f As String = Path.Combine(Path.GetTempPath(), "sfw-tampered-" & Guid.NewGuid().ToString("N") & ".exe")
            Dim bytes As Byte() = File.ReadAllBytes(SignedMicrosoftExe())
            bytes(bytes.Length \ 3) = CByte(bytes(bytes.Length \ 3) Xor &HFF)    ' change one byte inside the code
            File.WriteAllBytes(f, bytes)
            Try
                Dim r = Authenticode.Check(f)
                Assert.Equal("Invalid", r.Status)
                Assert.False(r.Subject.Contains("Microsoft"), "a tampered file must not report a trusted signer")
            Finally
                File.Delete(f)
            End Try
        End Sub
    End Class
End Namespace
