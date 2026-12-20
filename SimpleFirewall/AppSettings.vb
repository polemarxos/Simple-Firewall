Imports System.Collections.Generic
Imports System.IO
Imports System.Text.Json

Namespace SimpleFirewall

    ''' <summary>
    ''' Settings. They are kept in %ProgramData%\SimpleFirewall (only administrators can change it) because the
    ''' elevated program trusts them: a file in the user's profile could be edited by any program running as that user.
    ''' </summary>
    Public Class AppSettings
        Public Property BlockUntilStart As Boolean = False
        Public Property IconCacheRefreshedFor As String = "" ' version for which the Windows icon cache was refreshed
        Public Property RestartIfClosed As Boolean = True ' watchdog: the guard service restarts the app if something else closes it
        Public Property PopupMode As Integer = 1            ' 1 = notify, 2 = strict
        Public Property Theme As Integer = 0                ' 0 = follow Windows, 1 = light, 2 = dark
        Public Property Language As String = ""             ' "" = same as Windows, "en", "el"
        Public Property TrackUsage As Boolean = True        ' per-app data usage (ETW)
        Public Property MonitorConnections As Boolean = False ' record connection history
        Public Property PromptTimeoutSeconds As Integer = 0 ' 0 = wait forever
        Public Property TimeoutAction As Integer = 0        ' 0 = block, 1 = allow, 2 = decide later
        Public Property AutoAllowMicrosoft As Boolean = False ' auto-allow outgoing connections of Microsoft-signed apps
        Public Property AutoCheckUpdates As Boolean = True
        Public Property AutoInstallUpdates As Boolean = False ' download and install without asking (needs a published checksum)
        Public Property LastNotifiedVersion As String = ""
        Public Property AlertOnFirewallChanges As Boolean = True ' alert when other programs change firewall rules/settings
        Public Property AskWhenUnsignedAppChanges As Boolean = True ' allowed unsigned program changed: block and ask
        Public Property SelfHealRules As Boolean = True ' put back our rules when another program deletes or changes them
        Public Property LanWatchEnabled As Boolean = False     ' LAN tab: scan the home network (off until you turn it on)
        Public Property LanAlertNewDevices As Boolean = True    ' notify when a new device joins
        Public Property LanScanAnyway As List(Of String) = New List(Of String)()   ' routers (MAC) of Public networks you chose to scan
        ''' <summary>Microsoft-signed apps you allowed that run from a changing folder (FileTrust.RememberKey).</summary>
        Public Property RememberedMicrosoftApps As List(Of String) = New List(Of String)()

        ''' <summary>User data that is only ever read as data (history, usage numbers, log): %AppData%\SimpleFirewall.</summary>
        Public Shared Function DataFolder() As String
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleFirewall")
        End Function

        Private Shared Function FilePath() As String
            Return Path.Combine(SecureStore.Folder(), "settings.json")
        End Function

        Private Shared Function LegacyFilePath() As String
            Return Path.Combine(DataFolder(), "settings.json")
        End Function

        Private Shared Sub Normalize(s As AppSettings)
            If s.PopupMode < 1 OrElse s.PopupMode > 2 Then s.PopupMode = 1   ' older versions had an "Off" mode
            If s.RememberedMicrosoftApps Is Nothing Then s.RememberedMicrosoftApps = New List(Of String)()
            If s.LanScanAnyway Is Nothing Then s.LanScanAnyway = New List(Of String)()
        End Sub

        Public Shared Function Load() As AppSettings
            Try
                SecureStore.Ensure()
                Dim f As String = FilePath()
                If File.Exists(f) Then
                    Dim s = JsonSerializer.Deserialize(Of AppSettings)(File.ReadAllText(f))
                    If s IsNot Nothing Then
                        Normalize(s)
                        Return s
                    End If
                ElseIf File.Exists(LegacyFilePath()) Then
                    ' one-time move from the old, user-writable location. The old file cannot be trusted, so the
                    ' security-sensitive options start from their safe defaults.
                    Dim old = JsonSerializer.Deserialize(Of AppSettings)(File.ReadAllText(LegacyFilePath()))
                    If old IsNot Nothing Then
                        old.AutoAllowMicrosoft = False
                        old.RememberedMicrosoftApps = New List(Of String)()
                        old.AutoInstallUpdates = False
                        old.BlockUntilStart = GuardConfig.LockdownEnabled()
                        Normalize(old)
                        old.Save()
                        Try
                            File.Delete(LegacyFilePath())
                        Catch
                        End Try
                        Return old
                    End If
                End If
            Catch ex As Exception
                Log.Write("Could not load the settings", ex)
            End Try
            Return New AppSettings()
        End Function

        Public Sub Save()
            Try
                SecureStore.Ensure()
                Dim json As String = JsonSerializer.Serialize(Me, New JsonSerializerOptions() With {.WriteIndented = True})
                SettingsGuard.OwnWrite(FilePath(), Sub() File.WriteAllText(FilePath(), json))
            Catch ex As Exception
                Log.Write("Could not save the settings", ex)
            End Try
        End Sub
    End Class
End Namespace
