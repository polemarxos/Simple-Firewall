Imports System.IO
Imports System.Text.Json

Namespace SimpleFirewall

    ''' <summary>Small JSON settings file stored in %AppData%\SimpleFirewall.</summary>
    Public Class AppSettings
        Public Property BlockUntilStart As Boolean = False
        Public Property PopupMode As Integer = 1            ' 1 = notify, 2 = strict
        Public Property Theme As Integer = 0                ' 0 = follow Windows, 1 = light, 2 = dark
        Public Property TrackUsage As Boolean = True        ' per-app data usage (ETW)
        Public Property MonitorConnections As Boolean = False ' record connection history
        Public Property PromptTimeoutSeconds As Integer = 0 ' 0 = wait forever
        Public Property TimeoutAction As Integer = 0        ' 0 = block, 1 = allow, 2 = decide later
        Public Property AutoAllowMicrosoft As Boolean = False ' auto-allow outgoing connections of Microsoft-signed apps
        Public Property AutoCheckUpdates As Boolean = True
        Public Property AutoInstallUpdates As Boolean = False ' download and install without asking (needs a published checksum)
        Public Property LastNotifiedVersion As String = ""

        Public Shared Function DataFolder() As String
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleFirewall")
        End Function

        Private Shared Function FilePath() As String
            Return Path.Combine(DataFolder(), "settings.json")
        End Function

        Public Shared Function Load() As AppSettings
            Try
                Dim f = FilePath()
                If File.Exists(f) Then
                    Dim s = JsonSerializer.Deserialize(Of AppSettings)(File.ReadAllText(f))
                    If s IsNot Nothing Then
                        If s.PopupMode < 1 OrElse s.PopupMode > 2 Then s.PopupMode = 1   ' older versions had an "Off" mode
                        Return s
                    End If
                End If
            Catch
            End Try
            Return New AppSettings()
        End Function

        Public Sub Save()
            Try
                Directory.CreateDirectory(DataFolder())
                File.WriteAllText(FilePath(), JsonSerializer.Serialize(Me, New JsonSerializerOptions() With {.WriteIndented = True}))
            Catch
            End Try
        End Sub
    End Class
End Namespace
