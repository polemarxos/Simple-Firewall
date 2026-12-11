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

        <Fact>
        Public Sub ConnectionKeys_IgnoreCase()
            Assert.Equal(ConnectionMonitor.MakeKey("C:\A.exe", True), ConnectionMonitor.MakeKey("c:\a.EXE", True))
            Assert.NotEqual(ConnectionMonitor.MakeKey("C:\a.exe", True), ConnectionMonitor.MakeKey("C:\a.exe", False))
        End Sub
    End Class
End Namespace
