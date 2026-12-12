Imports System.Linq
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
        Public Language As String = ""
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
        Public ForgetRememberedApps As Boolean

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
        Private ReadOnly cboLanguage As New ComboBox()
        Private Shared ReadOnly LanguageCodes As String() = {"", "en", "el"}
        Private ReadOnly cboTimeout As New ComboBox()
        Private ReadOnly cboTimeoutAction As New ComboBox()

        Private Shared ReadOnly TimeoutValues As Integer() = New Integer() {0, 15, 30, 60, 120}

        Public Sub New(startupEnabled As Boolean, settings As AppSettings)
            AutoScaleDimensions = New SizeF(96.0F, 96.0F)
            AutoScaleMode = AutoScaleMode.Dpi
            Text = Tr("Settings")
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
            Dim btnOk As New Button() With {.Text = Tr("Save"), .Location = New Point(388, 13), .Width = 100}
            UiTheme.StyleButton(btnOk, ButtonKind.Primary)
            Dim btnCancel As New Button() With {.Text = Tr("Cancel"), .Location = New Point(496, 13), .Width = 100}
            UiTheme.StyleButton(btnCancel, ButtonKind.Neutral)
            Dim btnLog As New Button() With {.Text = Tr("Open log folder"), .Location = New Point(20, 13), .Width = 160}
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
            pnl.Controls.Add(MakeHeader(Tr("General"), y))
            y += 34

            _startupNote = AddOption(pnl, chkStartup, Tr("Start Simple Firewall when I sign in to Windows"),
                                     startupEnabled OrElse settings.BlockUntilStart, Tr(StartupNoteText), y)
            AddOption(pnl, chkRestart, Tr("Restart Simple Firewall if something else closes it"), settings.RestartIfClosed,
                      Tr("If Task Manager or another program ends it, it starts again and tells you."), y)
            AddHandler chkStartup.CheckedChanged, Sub() chkRestart.Enabled = chkStartup.Checked
            chkRestart.Enabled = chkStartup.Checked

            pnl.Controls.Add(MakeLabel(Tr("Theme"), y))
            cboTheme.DropDownStyle = ComboBoxStyle.DropDownList
            cboTheme.Items.AddRange({Tr("Follow Windows"), Tr("Light"), Tr("Dark")})
            cboTheme.SelectedIndex = Math.Max(0, Math.Min(2, settings.Theme))
            cboTheme.Location = New Point(22, y + 22)
            cboTheme.Width = 200
            pnl.Controls.Add(cboTheme)

            ' languages are shown in their own language, so anyone can find theirs
            Dim lblLang As Label = MakeLabel(Tr("Language"), y)
            lblLang.Left = 240
            pnl.Controls.Add(lblLang)
            cboLanguage.DropDownStyle = ComboBoxStyle.DropDownList
            cboLanguage.Items.AddRange({Tr("Same as Windows"), "English", "Ελληνικά"})
            cboLanguage.SelectedIndex = Math.Max(0, Array.IndexOf(LanguageCodes, If(settings.Language, "")))
            cboLanguage.Location = New Point(240, y + 22)
            cboLanguage.Width = 200
            pnl.Controls.Add(cboLanguage)
            y += 62

            AddOption(pnl, chkTrack, Tr("Track data usage per app"), settings.TrackUsage,
                      Tr("Shows how much each app downloads and uploads (Data usage tab)."), y)
            AddOption(pnl, chkMonitor, Tr("Record connection history"), settings.MonitorConnections,
                      Tr("Keeps a list of connections in the Connections tab and saves it to a file."), y)

            ' ----- popups -----
            y += 6
            pnl.Controls.Add(MakeHeader(Tr("Popups"), y))
            y += 34
            pnl.Controls.Add(MakeLabel(Tr("If I don't answer a popup"), y))
            cboTimeout.DropDownStyle = ComboBoxStyle.DropDownList
            cboTimeout.Items.AddRange({Tr("Wait until I answer"), Tr("After 15 seconds"), Tr("After 30 seconds"), Tr("After 1 minute"), Tr("After 2 minutes")})
            Dim idx As Integer = Array.IndexOf(TimeoutValues, settings.PromptTimeoutSeconds)
            cboTimeout.SelectedIndex = If(idx < 0, 0, idx)
            cboTimeout.Location = New Point(22, y + 22)
            cboTimeout.Width = 200
            pnl.Controls.Add(cboTimeout)

            cboTimeoutAction.DropDownStyle = ComboBoxStyle.DropDownList
            cboTimeoutAction.Items.AddRange({Tr("Block for 1 hour"), Tr("Allow for 1 hour"), Tr("Ask me again later")})
            cboTimeoutAction.SelectedIndex = Math.Max(0, Math.Min(2, settings.TimeoutAction))
            cboTimeoutAction.Location = New Point(240, y + 22)
            cboTimeoutAction.Width = 200
            pnl.Controls.Add(cboTimeoutAction)
            y += 66

            AddOption(pnl, chkAutoMs, Tr("Auto-allow Microsoft-signed apps"), settings.AutoAllowMicrosoft,
                      Tr("Windows' own programs go online without a popup. Risky tools still ask."), y)
            Dim remembered As Integer = If(settings.RememberedMicrosoftApps Is Nothing, 0, settings.RememberedMicrosoftApps.Count)
            If remembered > 0 Then
                ' Microsoft-signed apps you allowed from a changing folder (e.g. Visual Studio's downloader in Temp)
                Dim btnForget As New Button() With {.Text = Tr("Forget remembered apps ({0})", remembered),
                                                   .Location = New Point(42, y - 8), .AutoSize = True,
                                                   .AutoSizeMode = AutoSizeMode.GrowAndShrink, .MinimumSize = New Size(200, 0)}
                UiTheme.StyleButton(btnForget, ButtonKind.Neutral)
                Dim names = settings.RememberedMicrosoftApps.Select(Function(k) k.Split("|"c)(0))
                Dim tip As New ToolTip()
                tip.SetToolTip(btnForget, Tr("Microsoft apps you allowed that run from Temp or AppData:") & vbCrLf & String.Join(vbCrLf, names))
                AddHandler btnForget.Click, Sub()
                                                ForgetRememberedApps = True
                                                btnForget.Enabled = False
                                                btnForget.Text = Tr("Will be forgotten when you press OK")
                                            End Sub
                pnl.Controls.Add(btnForget)
                y += 34
            End If

            ' ----- updates -----
            y += 6
            pnl.Controls.Add(MakeHeader(Tr("Updates"), y))
            y += 34
            AddOption(pnl, chkAutoCheck, Tr("Check for updates automatically"), settings.AutoCheckUpdates,
                      Tr("Checks GitHub when the app starts and every few hours."), y)
            AddOption(pnl, chkAutoInstall, Tr("Install updates automatically, without asking"), settings.AutoInstallUpdates,
                      Tr("Only signed, verified updates. The app restarts to update."), y)
            pnl.Controls.Add(MakeNote(Tr("Version {0} - {1}", Updater.CurrentVersion().ToString(3), SelfCheck.Describe()), y, 22))
            y += 28
            Dim btnCheckNow As New Button() With {.Text = Tr("Check now"), .Location = New Point(42, y), .Width = 130}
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
            pnl.Controls.Add(MakeHeader(Tr("Protection"), y))
            y += 34
            AddOption(pnl, chkLockdown, Tr("Lockdown: block all traffic while Simple Firewall isn't running"), settings.BlockUntilStart,
                      Tr("Covers startup, crashes and shutdown. Needs Start with Windows."), y)
            AddHandler chkLockdown.CheckedChanged, AddressOf OnLockdownChanged

            Dim lblWarn As New Label() With {
                .Text = Tr("If the app can't start, you'll have no internet. To fix it, start Simple Firewall, or run as administrator:") &
                        vbCrLf & Tr("netsh advfirewall firewall delete rule name=""VBFW Lockdown (Outbound)"""),
                .Tag = "warn", .Location = New Point(42, y - 4), .Size = New Size(540, 58),
                .Padding = New Padding(8, 6, 8, 6), .Font = New Font("Segoe UI", 8.5F)
            }
            pnl.Controls.Add(lblWarn)
            y += 66

            AddOption(pnl, chkAlerts, Tr("Alert me when other programs change the firewall"), settings.AlertOnFirewallChanges,
                      Tr("Warns you if something turns the firewall off or edits its rules."), y)
            AddOption(pnl, chkSelfHeal, Tr("Undo rule changes made by other programs"), settings.SelfHealRules,
                      Tr("Puts back rules another program deleted or changed."), y)
            AddOption(pnl, chkAskUnsigned, Tr("Ask again when an allowed unsigned app changes"), settings.AskWhenUnsignedAppChanges,
                      Tr("Signed apps updated by the same publisher never ask."), y)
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
            Language = LanguageCodes(Math.Max(0, cboLanguage.SelectedIndex))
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
                Tr("Always on while Lockdown (below) is on, because Lockdown needs it."),
                Tr(StartupNoteText))
        End Sub
    End Class
End Namespace
