Imports Xunit

Namespace SimpleFirewall.Tests

    Public Class CsvTests

        <Theory>
        <InlineData("plain")>
        <InlineData("with,comma")>
        <InlineData("with ""quotes""")>
        <InlineData("")>
        Public Sub QuoteThenParse_GivesTheSameText(text As String)
            Dim line As String = CsvUtil.Quote(text) & "," & CsvUtil.Quote("next")
            Dim parts = CsvUtil.ParseLine(line)
            Assert.Equal(2, parts.Count)
            Assert.Equal(text, parts(0))
            Assert.Equal("next", parts(1))
        End Sub

        <Theory>
        <InlineData("\Device\Mup\server\share\tools\app.exe", "\\server\share\tools\app.exe")>
        <InlineData("\device\mup\nas\games\game.exe", "\\nas\games\game.exe")>
        <InlineData("\Device\LanmanRedirector\;Z:000000000001a2b3\server\share\app.exe", "\\server\share\app.exe")>
        Public Sub NetworkPaths_BecomeUnc(devicePath As String, expected As String)
            Assert.Equal(expected, ConnectionMonitor.NetworkPathToUnc(devicePath))
        End Sub

        <Theory>
        <InlineData("\Device\HarddiskVolume3\Windows\a.exe")>
        <InlineData("\Device\Mup\server")>
        <InlineData("\Device\Mup\server\share")>
        <InlineData("")>
        Public Sub NotNetworkFiles_AreLeftAlone(devicePath As String)
            Assert.Null(ConnectionMonitor.NetworkPathToUnc(devicePath))
        End Sub

        <Fact>
        Public Sub ConnectionKeys_IgnoreCase()
            Assert.Equal(ConnectionMonitor.MakeKey("C:\A.exe", True), ConnectionMonitor.MakeKey("c:\a.EXE", True))
            Assert.NotEqual(ConnectionMonitor.MakeKey("C:\a.exe", True), ConnectionMonitor.MakeKey("C:\a.exe", False))
        End Sub
    End Class
End Namespace
