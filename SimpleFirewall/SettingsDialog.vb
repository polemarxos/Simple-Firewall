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
        Private Const StartupNoteText As String = "Starts in the tray, without a UAC prompt."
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

            _startupNote = AddOption(pnl, chkStartup, "Start Simple Firewall when I sign in to Windows",
                                     startupEnabled OrElse settings.BlockUntilStart, StartupNoteText, y)
            AddOption(pnl, chkRestart, "Restart Simple Firewall if something else closes it", settings.RestartIfClosed,
                      "If Task Manager or another program ends it, it starts again and tells you.", y)
            AddHandler chkStartup.CheckedChanged, Sub() chkRestart.Enabled = chkStartup.Checked
            chkRestart.Enabled = chkStartup.Checked

            pnl.Controls.Add(MakeLabel("Theme", y))
            cboTheme.DropDownStyle = ComboBoxStyle.DropDownList
            cboTheme.Items.AddRange({"Follow Windows", "Light", "Dark"})
            cboTheme.SelectedIndex = Math.Max(0, Math.Min(2, settings.Theme))
            cboTheme.Location = New Point(22, y + 22)
            cboTheme.Width = 200
            pnl.Controls.Add(cboTheme)
            y += 62

            AddOption(pnl, chkTrack, "Track data usage per app", settings.TrackUsage,
                      "Shows how much each app downloads and uploads (Data usage tab).", y)
            AddOption(pnl, chkMonitor, "Record connection history", settings.MonitorConnections,
                      "Keeps a list of connections in the Connections tab and saves it to a file.", y)

            ' ----- popups -----
            y += 6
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

            AddOption(pnl, chkAutoMs, "Auto-allow Microsoft-signed apps", settings.AutoAllowMicrosoft,
                      "Windows' own programs go online without a popup. Risky tools still ask.", y)

            ' ----- updates -----
            y += 6
            pnl.Controls.Add(MakeHeader("Updates", y))
            y += 34
            AddOption(pnl, chkAutoCheck, "Check for updates automatically", settings.AutoCheckUpdates,
                      "Checks GitHub when the app starts and every few hours.", y)
            AddOption(pnl, chkAutoInstall, "Install updates automatically, without asking", settings.AutoInstallUpdates,
                      "Only signed, verified updates. The app restarts to update.", y)
            pnl.Controls.Add(MakeNote("Version " & Updater.CurrentVersion().ToString(3) & " - " & SelfCheck.Describe(), y, 22))
            y += 28
            Dim btnCheckNow As New Button() With {.Text = "Check now", .Location = New Point(42, y), .Width = 130}
            UiTheme.StyleButton(btnCheckNow, ButtonKind.Neutral)
            AddHandler btnCheckNow.Click, Sub()
                                              CheckNowRequested = True
                                              SaveFields()
                                              DialogResult = DialogResult.OK
                                              Close()
                                          End Sub
            pnl.Controls.Add(btnCheckNow)
            y += 52

            ' ----- protection -----
            pnl.Controls.Add(MakeHeader("Protection", y))
            y += 34
            AddOption(pnl, chkLockdown, "Lockdown: block all traffic while Simple Firewall isn't running", settings.BlockUntilStart,
                      "Covers startup, crashes and shutdown. Needs Start with Windows.", y)
            AddHandler chkLockdown.CheckedChanged, AddressOf OnLockdownChanged

            Dim lblWarn As New Label() With {
                .Text = "If the app can't start, you'll have no internet. To fix it, start Simple Firewall, or run as administrator:" &
                        vbCrLf & "netsh advfirewall firewall delete rule name=""VBFW Lockdown (Outbound)""",
                .Tag = "warn", .Location = New Point(42, y - 4), .Size = New Size(540, 52),
                .Padding = New Padding(8, 6, 8, 6), .Font = New Font("Segoe UI", 8.5F)
            }
            pnl.Controls.Add(lblWarn)
            y += 60

            AddOption(pnl, chkAlerts, "Alert me when other programs change the firewall", settings.AlertOnFirewallChanges,
                      "Warns you if something turns the firewall off or edits its rules.", y)
            AddOption(pnl, chkSelfHeal, "Undo rule changes made by other programs", settings.SelfHealRules,
                      "Puts back rules another program deleted or changed.", y)
            AddOption(pnl, chkAskUnsigned, "Ask again when an allowed unsigned app changes", settings.AskWhenUnsignedAppChanges,
                      "Signed apps updated by the same publisher never ask.", y)
            y += 10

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

        ' A setting: bold checkbox with one short line under it. Moves y down.
        Private Shared Function AddOption(pnl As Panel, chk As CheckBox, text As String, checked As Boolean, note As String, ByRef y As Integer) As Label
            chk.Text = text
            chk.Font = New Font("Segoe UI Semibold", 9.5F)
            chk.AutoSize = True
            chk.Location = New Point(22, y)
            chk.Checked = checked
            pnl.Controls.Add(chk)
            Dim lbl As Label = MakeNote(note, y + 24, 22)
            pnl.Controls.Add(lbl)
            y += 56
            Return lbl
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
                "Always on while Lockdown (below) is on, because Lockdown needs it.",
                StartupNoteText)
        End Sub
    End Class
End Namespace
