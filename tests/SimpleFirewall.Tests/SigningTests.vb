Imports System.Text
Imports Xunit

Namespace SimpleFirewall.Tests

    ''' <summary>
    ''' The release job signs SHA256SUMS.txt with "openssl dgst -sha256 -sign". These values were made that way with a
    ''' throwaway test key (only its public half is here), so the tests prove the app accepts exactly that format.
    ''' </summary>
    Public Class SigningTests

        Private Const TestPublicKey As String = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE1Mr9iA4GOmusQwsfJIRi5rUioVgGdpucIKQ9mhA2AfQmWgSyJIdj457LcMG5g4Lun4NmF5vCLoiJ4mLf082hFQ=="
        Private Const TestSums As String = "NDY2ZTk2YzY0NzVlMmE4NThhMjNhZDRiMWExMThmMTE2NjM2MzE4YTUwNTg1NzYyZWVmYTc1ZDAzZjFlOTM3NCAgU2ltcGxlRmlyZXdhbGwtd2luLXg2NC56aXANCjZjYWMwNGVhYTg1OTM1ZjlhYmIwODA2MzBjOTdjOTU4ZTMzMWU5NTY4MGU5YjUxYjU5YjUxZjMxZjAyNmIzODggIFNpbXBsZUZpcmV3YWxsLmV4ZQ0K"
        Private Const TestSignature As String = "MEUCIFgbxZ6dGbVgoiFx+5UOaKeK+B/87Ty0CFDDgbPuFvBkAiEA79086hgtk7mP0H3ndicfFcNjrfaPkVkjOBiFFdPiiuY="

        <Fact>
        Public Sub OpenSslSignature_IsAccepted()
            Assert.True(Updater.VerifySumsSignature(Convert.FromBase64String(TestSums), Convert.FromBase64String(TestSignature), TestPublicKey))
        End Sub

        <Fact>
        Public Sub ChangedChecksums_AreRejected()
            Dim sums As Byte() = Convert.FromBase64String(TestSums)
            Dim text As String = Encoding.ASCII.GetString(sums).Replace("6cac04ea", "00000000")   ' someone swapped the exe's checksum
            Assert.False(Updater.VerifySumsSignature(Encoding.ASCII.GetBytes(text), Convert.FromBase64String(TestSignature), TestPublicKey))
        End Sub

        <Fact>
        Public Sub OtherKey_IsRejected()
            Using other = Security.Cryptography.ECDsa.Create(Security.Cryptography.ECCurve.NamedCurves.nistP256)
                Dim otherKey As String = Convert.ToBase64String(other.ExportSubjectPublicKeyInfo())
                Assert.False(Updater.VerifySumsSignature(Convert.FromBase64String(TestSums), Convert.FromBase64String(TestSignature), otherKey))
            End Using
        End Sub

        <Fact>
        Public Sub MissingOrBrokenSignature_IsRejected()
            Dim sums As Byte() = Convert.FromBase64String(TestSums)
            Assert.False(Updater.VerifySumsSignature(sums, Nothing, TestPublicKey))
            Assert.False(Updater.VerifySumsSignature(sums, New Byte() {}, TestPublicKey))
            Assert.False(Updater.VerifySumsSignature(sums, New Byte() {1, 2, 3}, TestPublicKey))
            Assert.False(Updater.VerifySumsSignature(sums, Convert.FromBase64String(TestSignature), "not a key"))
        End Sub

        <Fact>
        Public Sub SignedChecksums_GiveTheExeHash()
            Dim text As String = Encoding.UTF8.GetString(Convert.FromBase64String(TestSums))
            Assert.Equal("6cac04eaa85935f9abb080630c97c958e331e95680e9b51b59b51f31f026b388", Updater.HashFromSums(text, "SimpleFirewall.exe"))
        End Sub

        ' SHA256SUMS.txt and its signature exactly as published with release 2.6.1, the first signed release
        Private Const Release261Sums As String = "Nzc3Yzc2MGM3MWRkYjYxZTlhNDI2YzdhNTI5YmU3YzhkYTA2YzhhNWNmOTA4OWM3MDczY2JiMzRhMjAyODg1YiAgU2ltcGxlRmlyZXdhbGwtd2luLXg2NC56aXANCmIxOThhNzNmZjk4MWRkYjRiMzczOWU5OWE5ZmQ0MjlmYzlkODI3NzlhMjYzYmUyMDZhZjBhMTU2NmFmMzhkYmQgIFNpbXBsZUZpcmV3YWxsLVNldHVwLTIuNi4xLmV4ZQ0KZjM0MWE1MDAxZjBjN2M1ODE1ZmVmYjk5ODEzZjU2YTE5ZmJjZGMxOGQzNzc2OTM0NjViMGI5MjcyNTMzZmMyMyAgU2ltcGxlRmlyZXdhbGwuZXhlDQo="
        Private Const Release261Sig As String = "MEUCIQDIenu49G4nc2znhdubK0JIBFUNDLwQueGS4islPT0yuQIgRnqK4mBc4TweXpmVn0OqL88JAgJviE8xkevhad3bQ9I="

        <Fact>
        Public Sub RealRelease_VerifiesWithTheBuiltInKey()
            Assert.True(Updater.SigningRequired)
            Assert.True(Updater.VerifySumsSignature(Convert.FromBase64String(Release261Sums), Convert.FromBase64String(Release261Sig)))
        End Sub

        <Fact>
        Public Sub TestKeySignature_IsRejectedByTheBuiltInKey()
            Assert.False(Updater.VerifySumsSignature(Convert.FromBase64String(TestSums), Convert.FromBase64String(TestSignature)))
        End Sub

        <Fact>
        Public Sub ParseRelease_FindsTheSignature()
            Using doc = Text.Json.JsonDocument.Parse("{""tag_name"":""2.6.0"",""assets"":[{""name"":""SHA256SUMS.txt.sig"",""browser_download_url"":""https://github.com/o/r/releases/download/2.6.0/SHA256SUMS.txt.sig""}]}")
                Assert.EndsWith("SHA256SUMS.txt.sig", Updater.ParseRelease(doc.RootElement).SigUrl)
            End Using
        End Sub
    End Class
End Namespace
