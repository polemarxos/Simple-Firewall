Imports System.IO
Imports System.Text.RegularExpressions
Imports Xunit

Namespace SimpleFirewall.Tests

    Public Class LanguageTests

        ' texts that are the same in every language (commands)
        Private Shared ReadOnly SameEverywhere As String() = {"netsh advfirewall firewall delete rule name=""VBFW Lockdown (Outbound)"""}

        Private Shared Function SourceFolder() As String
            Dim d As New DirectoryInfo(AppContext.BaseDirectory)
            While d IsNot Nothing AndAlso Not File.Exists(Path.Combine(d.FullName, "SimpleFirewall", "Lang.Greek.vb"))
                d = d.Parent
            End While
            Assert.NotNull(d)
            Return Path.Combine(d.FullName, "SimpleFirewall")
        End Function

        <Fact>
        Public Sub EveryText_HasAGreekTranslation()
            Dim missing As New List(Of String)
            For Each f In Directory.GetFiles(SourceFolder(), "*.vb")
                If f.EndsWith("Lang.Greek.vb") Then Continue For
                For Each m As Match In Regex.Matches(File.ReadAllText(f), "\bTr\(""((?:[^""]|"""")*)""")
                    Dim key As String = m.Groups(1).Value.Replace("""""", """")
                    If Not Lang.GreekTable().ContainsKey(key) AndAlso Not SameEverywhere.Contains(key) Then missing.Add(Path.GetFileName(f) & ": " & key)
                Next
            Next
            Assert.True(missing.Count = 0, "No Greek text for:" & Environment.NewLine & String.Join(Environment.NewLine, missing.Distinct()))
        End Sub

        <Fact>
        Public Sub GreekTexts_KeepThePlaceholders()
            Dim ph = Function(s As String) String.Join(",", Regex.Matches(s, "\{\d+[^}]*\}").Select(Function(m) m.Value).OrderBy(Function(x) x))
            For Each kv In Lang.GreekTable()
                Assert.True(ph(kv.Key) = ph(kv.Value), "Placeholders differ: " & kv.Key)
            Next
        End Sub

        <Fact>
        Public Sub Tr_SwitchesLanguage()
            Dim before As String = Lang.Current
            Try
                Lang.Init("el")
                Assert.Equal("Ρυθμίσεις", Lang.Tr("Settings"))
                Assert.Equal("Βρέθηκαν 5 εφαρμογές. Πληκτρολογήστε για αναζήτηση.", Lang.Tr("{0} apps found. Type to search.", 5))
                Assert.Equal("text without translation", Lang.Tr("text without translation"))
                Lang.Init("en")
                Assert.Equal("Settings", Lang.Tr("Settings"))
                Assert.Equal("5 apps found. Type to search.", Lang.Tr("{0} apps found. Type to search.", 5))
            Finally
                Lang.Current = before
            End Try
        End Sub
    End Class
End Namespace
