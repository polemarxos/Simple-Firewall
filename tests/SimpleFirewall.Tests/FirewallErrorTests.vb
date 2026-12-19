Imports System.Runtime.InteropServices
Imports Xunit

Namespace SimpleFirewall.Tests

    Public Class FirewallErrorTests

        <Theory>
        <InlineData(&H80071130)>   ' Fast Cache data not found
        <InlineData(&H80071134)>   ' Fast Cache ... reboot required
        Public Sub FastCacheErrors_AreRecognised(hr As Integer)
            Assert.True(FirewallManager.IsAppDataError(New COMException("x", hr)))
            Dim arg As New ArgumentException("Fast Cache data not found.")
            arg.HResult = hr
            Assert.True(FirewallManager.IsAppDataError(arg))
        End Sub

        <Theory>
        <InlineData(&H80070005)>   ' access denied
        <InlineData(&H80070057)>   ' invalid argument
        Public Sub OtherErrors_AreNot(hr As Integer)
            Assert.False(FirewallManager.IsAppDataError(New COMException("x", hr)))
        End Sub
    End Class
End Namespace
