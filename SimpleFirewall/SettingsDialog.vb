Imports System.Diagnostics
Imports System.Drawing
Imports System.Windows.Forms

Namespace SimpleFirewall

    Public Class SettingsDialog
        Inherits Form

        ' results (fields, not properties)
        Public StartWithWindows As Boolean
        Public RestartIfClosed As Boolean
        Public BlockUntilStart As Boolean
        Public ThemeIndex As Integer
        Public TrackUsage As Boolean
        Public MonitorConnections As Boolean
        Public TimeoutSeconds As Integer
        Public TimeoutAction As Integer
        Public AutoAllowMicrosoft As Boolean
        Public AutoCheckUpdates As Boolean
        Public AutoInstallUpdates As Boolean
        Public CheckNowRequested As Boolean
        Public AlertOnFirewallChanges As Boolean
        Public AskWhenUnsignedAppChanges As Boolean
        Public SelfHealRules As Boolean

        Private ReadOnly chkStartup As New CheckBox()
        Private ReadOnly chkRestart As New CheckBox()
        Private ReadOnly chkLockdown As New CheckBox()
        Private _startupNote As Label
        Private Const StartupNoteText As String = "Runs minimised in the tray with administrator rights (a scheduled task, so no UAC prompt at sign-in)."
        Private ReadOnly chkTrack As New CheckBox()
        Private ReadOnly chkMonitor As New CheckBox()
        Private ReadOnly chkAutoMs As New CheckBox()
        Private ReadOnly chkAutoCheck As New CheckBox()
        Private ReadOnly chkAlerts As New CheckBox()
        Private ReadOnly chkSelfHeal As New CheckBox()
        Private ReadOnly chkAskUnsigned As New CheckBox()
        Private ReadOnly chkAutoInstall As New CheckBox()
        Private ReadOnly cboTheme As New ComboBox()
        Private ReadOnly cboTimeout As New ComboBox()
        Private ReadOnly cboTimeoutAction As New ComboBox()

        Private Shared ReadOnly TimeoutValues As Integer() = New Integer() {0, 15, 30, 60, 120}

        Public Sub New(startupEnabled As Boolean, settings As AppSettings)
            AutoScaleDimensions = New SizeF(96.0F, 96.0F)
            AutoScaleMode = AutoScaleMode.Dpi
            Text = "Settings"
            Icon = UiTheme.AppIcon()
            Font = New Font("Segoe UI", 9.0F)
            Tag = "card"
            FormBorderStyle = FormBorderStyle.FixedDialog
            MaximizeBox = False
            MinimizeBox = False
            ShowInTaskbar = False
            StartPosition = FormStartPosition.CenterParent
            ClientSize = New Size(620, 680)

            ' buttons stay visible at the bottom, the rest scrolls if the screen is small
            Dim pnlButtons As New Panel() With {.Dock = DockStyle.Bottom, .Height = 62, .Tag = "card"}
            Dim btnOk As New Button() With {.Text = "Save", .Location = New Point(388, 13), .Width = 100}
            UiTheme.StyleButton(btnOk, ButtonKind.Primary)
            Dim btnCancel As New Button() With {.Text = "Cancel", .Location = New Point(496, 13), .Width = 100}
            UiTheme.StyleButton(btnCancel, ButtonKind.Neutral)
            Dim btnLog As New Button() With {.Text = "Open log folder", .Location = New Point(20, 13), .Width = 140}
            UiTheme.StyleButton(btnLog, ButtonKind.Neutral)
            AddHandler btnLog.Click, Sub()
                                         Try
                                             IO.Directory.CreateDirectory(Log.LogFolder())
                                             Process.Start(New ProcessStartInfo(SysPaths.Explorer(), Chr(34) & Log.LogFolder() & Chr(34)))
                                         Catch
                                         End Try
                                     End Sub
            pnlButtons.Controls.AddRange({btnLog, btnOk, btnCancel})

            Dim pnl As New Panel() With {.Dock = DockStyle.Fill, .AutoScroll = True, .Tag = "card"}

            Dim y As Integer = 14
            pnl.Controls.Add(MakeHeader("General", y))
            y += 34

            ' ----- start with Windows -----
            chkStartup.Text = "Start Simple Firewall when I sign in to Windows"
            chkStartup.Font = New Font("Segoe UI Semibold", 9.5F)
            chkStartup.AutoSize = True
            chkStartup.Location = New Point(22, y)
            chkStartup.Checked = startupEnabled OrElse settings.BlockUntilStart
            pnl.Controls.Add(chkStartup)
            _startupNote = MakeNote(StartupNoteText, y + 24, 40)
            pnl.Controls.Add(_startupNote)
            y += 70

            chkRestart.Text = "Restart Simple Firewall if something else closes it"
            chkRestart.Font = New Font("Segoe UI Semibold", 9.5F)
            chkRestart.AutoSize = True
            chkRestart.Location = New Point(22, y)
            chkRestart.Checked = settings.RestartIfClosed
            pnl.Controls.Add(chkRestart)
            pnl.Controls.Add(MakeNote("If it is ended from Task Manager, by another program or by a crash, a small background service starts it " &
                                      "again within a few seconds and you are told. Exit from the tray menu is not affected. Needs ""Start with Windows"".", y + 24, 40))
            AddHandler chkStartup.CheckedChanged, Sub() chkRestart.Enabled = chkStartup.Checked
            chkRestart.Enabled = chkStartup.Checked
            y += 70

            ' ----- theme -----
            pnl.Controls.Add(MakeLabel("Theme", y))
            cboTheme.DropDownStyle = ComboBoxStyle.DropDownList
            cboTheme.Items.AddRange({"Follow Windows", "Light", "Dark"})
            cboTheme.SelectedIndex = Math.Max(0, Math.Min(2, settings.Theme))
            cboTheme.Location = New Point(22, y + 22)
            cboTheme.Width = 200
            pnl.Controls.Add(cboTheme)
            y += 62

            ' ----- usage + history -----
            chkTrack.Text = "Track data usage per app"
            chkTrack.Font = New Font("Segoe UI Semibold", 9.5F)
            chkTrack.AutoSize = True
            chkTrack.Location = New Point(22, y)
            chkTrack.Checked = settings.TrackUsage
            pnl.Controls.Add(chkTrack)
            pnl.Controls.Add(MakeNote("Uses Windows kernel network tracing to count bytes sent and received by each program (Data usage tab).", y + 24, 40))
            y += 70

            chkMonitor.Text = "Record connection history"
            chkMonitor.Font = New Font("Segoe UI Semibold", 9.5F)
            chkMonitor.AutoSize = True
            chkMonitor.Location = New Point(22, y)
            chkMonitor.Checked = settings.MonitorConnections
            pnl.Controls.Add(chkMonitor)
            pnl.Controls.Add(MakeNote("Lists new connections in the Connections tab and saves them to connections.csv. Off by default; nothing is saved while it is off.", y + 24, 40))
            y += 76

            ' ----- popups -----
            pnl.Controls.Add(MakeHeader("Popups", y))
            y += 34
            pnl.Controls.Add(MakeLabel("If I don't answer a popup", y))
            cboTimeout.DropDownStyle = ComboBoxStyle.DropDownList
            cboTimeout.Items.AddRange({"Wait until I answer", "After 15 seconds", "After 30 seconds", "After 1 minute", "After 2 minutes"})
            Dim idx As Integer = Array.IndexOf(TimeoutValues, settings.PromptTimeoutSeconds)
            cboTimeout.SelectedIndex = If(idx < 0, 0, idx)
            cboTimeout.Location = New Point(22, y + 22)
            cboTimeout.Width = 200
            pnl.Controls.Add(cboTimeout)

            cboTimeoutAction.DropDownStyle = ComboBoxStyle.DropDownList
            cboTimeoutAction.Items.AddRange({"Block for 1 hour", "Allow for 1 hour", "Ask me again later"})
            cboTimeoutAction.SelectedIndex = Math.Max(0, Math.Min(2, settings.TimeoutAction))
            cboTimeoutAction.Location = New Point(240, y + 22)
            cboTimeoutAction.Width = 200
            pnl.Controls.Add(cboTimeoutAction)
            y += 66

            chkAutoMs.Text = "Auto-allow outgoing connections of Microsoft-signed apps"
            chkAutoMs.Font = New Font("Segoe UI Semibold", 9.5F)
            chkAutoMs.AutoSize = True
            chkAutoMs.Location = New Point(22, y)
            chkAutoMs.Checked = settings.AutoAllowMicrosoft
            pnl.Controls.Add(chkAutoMs)
            pnl.Controls.Add(MakeNote("The signature is verified first. Incoming connections and tools that malware often abuses " &
                                      "(PowerShell, cmd, certutil, rundll32, ...) still ask. Makes Strict mode usable out of the box.", y + 24, 56))
            y += 88

            ' ----- updates -----
            pnl.Controls.Add(MakeHeader("Updates", y))
            y += 34
            chkAutoCheck.Text = "Check for updates automatically"
            chkAutoCheck.Font = New Font("Segoe UI Semibold", 9.5F)
            chkAutoCheck.AutoSize = True
            chkAutoCheck.Location = New Point(22, y)
            chkAutoCheck.Checked = settings.AutoCheckUpdates
            pnl.Controls.Add(chkAutoCheck)
            pnl.Controls.Add(MakeNote("Looks at the GitHub releases of " & Updater.Repo & " at startup and every few hours. You are told when a new version exists.", y + 24, 40))
            y += 70
            chkAutoInstall.Text = "Install updates automatically, without asking"
            chkAutoInstall.Font = New Font("Segoe UI Semibold", 9.5F)
            chkAutoInstall.AutoSize = True
            chkAutoInstall.Location = New Point(22, y)
            chkAutoInstall.Checked = settings.AutoInstallUpdates
            pnl.Controls.Add(chkAutoInstall)
            pnl.Controls.Add(MakeNote("Only installs a download whose SHA-256 matches the checksum published with the release. The program restarts to update.", y + 24, 40))
            y += 70
            Dim btnCheckNow As New Button() With {.Text = "Check now", .Location = New Point(42, y), .Width = 130}
            UiTheme.StyleButton(btnCheckNow, ButtonKind.Neutral)
            AddHandler btnCheckNow.Click, Sub()
                                              CheckNowRequested = True
                                              SaveFields()
                                              DialogResult = DialogResult.OK
                                              Close()
                                          End Sub
            pnl.Controls.Add(btnCheckNow)
            pnl.Controls.Add(MakeNote("Current version: " & Updater.CurrentVersion().ToString(3) & " - " & SelfCheck.Describe(), y + 6, 24))
            y += 58

            ' ----- lockdown -----
            pnl.Controls.Add(MakeHeader("Protection", y))
            y += 34
            chkLockdown.Text = "Block all network traffic until Simple Firewall has started"
            chkLockdown.Font = New Font("Segoe UI Semibold", 9.5F)
            chkLockdown.AutoSize = True
            chkLockdown.Location = New Point(22, y)
            chkLockdown.Checked = settings.BlockUntilStart
            AddHandler chkLockdown.CheckedChanged, AddressOf OnLockdownChanged
            pnl.Controls.Add(chkLockdown)
            pnl.Controls.Add(MakeNote("Adds two block-everything rules that stay active whenever this app is not running (after boot, after it is closed, at shutdown). " &
                                  "The app lifts them as soon as it starts. Needs 'Start with Windows'.", y + 24, 56))
            y += 86

            Dim lblWarn As New Label() With {
                .Text = "Warning: if the app cannot start (deleted, moved, crashing) you will have no network access. To recover, start the app manually or run in an administrator terminal:" &
                        vbCrLf & "netsh advfirewall firewall delete rule name=""VBFW Lockdown (Outbound)""" &
                        vbCrLf & "netsh advfirewall firewall delete rule name=""VBFW Lockdown (Inbound)""",
                .Tag = "warn", .Location = New Point(42, y), .Size = New Size(540, 92),
                .Padding = New Padding(8, 6, 8, 6), .Font = New Font("Segoe UI", 8.5F)
            }
            pnl.Controls.Add(lblWarn)
            y += 104

            chkAlerts.Text = "Alert me when other programs change firewall rules or settings"
            chkAlerts.Font = New Font("Segoe UI Semibold", 9.5F)
            chkAlerts.AutoSize = True
            chkAlerts.Location = New Point(22, y)
            chkAlerts.Checked = settings.AlertOnFirewallChanges
            pnl.Controls.Add(chkAlerts)
            pnl.Controls.Add(MakeNote("Watches the Windows Firewall log. You are warned if something else turns the firewall off, deletes all rules, or edits rules that Simple Firewall manages.", y + 24, 40))
            y += 76

            chkSelfHeal.Text = "Undo rule changes made by other programs"
            chkSelfHeal.Font = New Font("Segoe UI Semibold", 9.5F)
            chkSelfHeal.AutoSize = True
            chkSelfHeal.Location = New Point(22, y)
            chkSelfHeal.Checked = settings.SelfHealRules
            pnl.Controls.Add(chkSelfHeal)
            pnl.Controls.Add(MakeNote("If another program deletes or changes the rules Simple Firewall manages, they are put back (a backup is made first). " &
                                      "Turn this off if you edit these rules yourself in Windows Firewall settings.", y + 24, 40))
            y += 76

            chkAskUnsigned.Text = "Ask again when an allowed unsigned program changes"
            chkAskUnsigned.Font = New Font("Segoe UI Semibold", 9.5F)
            chkAskUnsigned.AutoSize = True
            chkAskUnsigned.Location = New Point(22, y)
            chkAskUnsigned.Checked = settings.AskWhenUnsignedAppChanges
            pnl.Controls.Add(chkAskUnsigned)
            pnl.Controls.Add(MakeNote("Allowed programs are watched: an update signed by the same publisher is accepted silently; a different publisher " &
                                      "or a missing or broken signature is always blocked and asked about. Unsigned programs can't be told apart from a replaced file, so they are asked about when this is on.", y + 24, 56))
            y += 92

            pnl.Controls.Add(MakeNote("Program used for startup: " & StartupManager.LaunchTarget(), y, 34))
            y += 44

            AddHandler btnOk.Click, Sub()
                                        SaveFields()
                                        DialogResult = DialogResult.OK
                                        Close()
                                    End Sub
            AddHandler btnCancel.Click, Sub()
                                            DialogResult = DialogResult.Cancel
                                            Close()
                                        End Sub
            AcceptButton = btnOk
            CancelButton = btnCancel

            UpdateStartupLock(settings.BlockUntilStart)
            Controls.Add(pnl)
            Controls.Add(pnlButtons)
            UiTheme.Apply(Me)
        End Sub

        Private Sub SaveFields()
            StartWithWindows = chkStartup.Checked
            RestartIfClosed = chkRestart.Checked
            BlockUntilStart = chkLockdown.Checked
            ThemeIndex = cboTheme.SelectedIndex
            TrackUsage = chkTrack.Checked
            MonitorConnections = chkMonitor.Checked
            TimeoutSeconds = TimeoutValues(cboTimeout.SelectedIndex)
            TimeoutAction = cboTimeoutAction.SelectedIndex
            AutoAllowMicrosoft = chkAutoMs.Checked
            AutoCheckUpdates = chkAutoCheck.Checked
            AutoInstallUpdates = chkAutoInstall.Checked
            AlertOnFirewallChanges = chkAlerts.Checked
            SelfHealRules = chkSelfHeal.Checked
            AskWhenUnsignedAppChanges = chkAskUnsigned.Checked
        End Sub

        Private Shared Function MakeHeader(text As String, y As Integer) As Label
            Return New Label() With {.Text = text, .Font = New Font("Segoe UI Semibold", 12.0F), .AutoSize = True, .Location = New Point(20, y)}
        End Function

        Private Shared Function MakeLabel(text As String, y As Integer) As Label
            Return New Label() With {.Text = text, .AutoSize = True, .Location = New Point(22, y), .Font = New Font("Segoe UI Semibold", 9.0F)}
        End Function

        Private Shared Function MakeNote(text As String, y As Integer, height As Integer) As Label
            Return New Label() With {.Text = text, .Tag = "muted", .Location = New Point(42, y), .Size = New Size(540, height), .AutoEllipsis = False}
        End Function

        Protected Overrides Sub OnShown(e As EventArgs)
            MyBase.OnShown(e)
            UiTheme.FitToScreen(Me)
        End Sub

        Private Sub OnLockdownChanged(sender As Object, e As EventArgs)
            If chkLockdown.Checked Then chkStartup.Checked = True
            UpdateStartupLock(chkLockdown.Checked)
        End Sub

        ''' <summary>Lockdown needs the app to start at sign-in, so the box is locked on then - and the note says why.</summary>
        Private Sub UpdateStartupLock(lockdownOn As Boolean)
            chkStartup.Enabled = Not lockdownOn
            _startupNote.Text = If(lockdownOn,
                StartupNoteText & " Locked on while Lockdown (below) is on, because Lockdown needs it.",
                StartupNoteText)
        End Sub
    End Class
End Namespace
