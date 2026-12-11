Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Drawing
Imports System.IO
Imports System.Windows.Forms

Namespace SimpleFirewall

    ''' <summary>Lists the automatic rule backups; "Restore" closes with OK and <see cref="SelectedFile"/> set.</summary>
    Public Class BackupsDialog
        Inherits Form

        Public SelectedFile As String = ""

        Private ReadOnly _fw As FirewallManager
        Private ReadOnly lv As New ListView()
        Private ReadOnly btnRestore As New Button()
        Private ReadOnly lblInfo As New Label()

        Public Sub New(fw As FirewallManager)
            _fw = fw
            AutoScaleDimensions = New SizeF(96.0F, 96.0F)
            AutoScaleMode = AutoScaleMode.Dpi
            Text = "Rule backups"
            Icon = UiTheme.AppIcon()
            Font = New Font("Segoe UI", 9.0F)
            Tag = "card"
            MaximizeBox = True
            MinimizeBox = False
            ShowInTaskbar = False
            StartPosition = FormStartPosition.CenterParent
            ClientSize = New Size(720, 500)
            MinimumSize = New Size(560, 360)

            Dim lblTitle As New Label() With {.Text = "Rule backups", .Font = New Font("Segoe UI Semibold", 13.0F),
                                              .AutoSize = True, .Location = New Point(20, 14)}
            Dim lblSub As New Label() With {
                .Text = "Your rules are saved once a day and before imports, deletions, removing missing apps, restores and updates." &
                        vbCrLf & $"The newest {RuleBackups.KeepCount} different backups are kept. Temporary rules are not included.",
                .Tag = "muted", .AutoSize = True, .Location = New Point(22, 44)}

            lv.View = View.Details
            lv.FullRowSelect = True
            lv.MultiSelect = False
            lv.HideSelection = False
            lv.BorderStyle = BorderStyle.FixedSingle
            lv.Location = New Point(20, 90)
            lv.Size = New Size(680, 330)
            lv.Anchor = AnchorStyles.Top Or AnchorStyles.Bottom Or AnchorStyles.Left Or AnchorStyles.Right
            lv.Columns.Add("Date", 170)
            lv.Columns.Add("Reason", 260)
            lv.Columns.Add("Rules", 80)
            AddHandler lv.SelectedIndexChanged, Sub() btnRestore.Enabled = (lv.SelectedItems.Count = 1)
            AddHandler lv.DoubleClick, Sub() DoRestore()

            lblInfo.Tag = "muted"
            lblInfo.AutoSize = True
            lblInfo.Location = New Point(22, 432)
            lblInfo.Anchor = AnchorStyles.Bottom Or AnchorStyles.Left

            Dim btnNow As New Button() With {.Text = "Back up now", .Width = 120, .Location = New Point(20, 452), .Anchor = AnchorStyles.Bottom Or AnchorStyles.Left}
            UiTheme.StyleButton(btnNow, ButtonKind.Neutral)
            AddHandler btnNow.Click, AddressOf OnBackupNow
            Dim btnFolder As New Button() With {.Text = "Open folder", .Width = 110, .Location = New Point(150, 452), .Anchor = AnchorStyles.Bottom Or AnchorStyles.Left}
            UiTheme.StyleButton(btnFolder, ButtonKind.Neutral)
            AddHandler btnFolder.Click, AddressOf OnOpenFolder

            btnRestore.Text = "Restore..."
            btnRestore.Width = 120
            btnRestore.Location = New Point(470, 452)
            btnRestore.Anchor = AnchorStyles.Bottom Or AnchorStyles.Right
            btnRestore.Enabled = False
            UiTheme.StyleButton(btnRestore, ButtonKind.Primary)
            AddHandler btnRestore.Click, Sub() DoRestore()
            Dim btnClose As New Button() With {.Text = "Close", .Width = 100, .Location = New Point(600, 452), .Anchor = AnchorStyles.Bottom Or AnchorStyles.Right}
            UiTheme.StyleButton(btnClose, ButtonKind.Neutral)
            AddHandler btnClose.Click, Sub()
                                           DialogResult = DialogResult.Cancel
                                           Close()
                                       End Sub
            CancelButton = btnClose

            Controls.AddRange({lblTitle, lblSub, lv, lblInfo, btnNow, btnFolder, btnRestore, btnClose})
            LoadList()
            UiTheme.Apply(Me)
        End Sub

        Private Sub LoadList()
            Dim entries As List(Of BackupEntry) = RuleBackups.List(RuleBackups.Folder())
            RuleBackups.LoadCounts(entries)
            lv.BeginUpdate()
            lv.Items.Clear()
            For Each b In entries
                Dim item As New ListViewItem(b.Created.ToString("ddd dd MMM yyyy  HH:mm")) With {.Tag = b}
                item.SubItems.Add(b.ReasonText)
                item.SubItems.Add(If(b.RuleCount >= 0, b.RuleCount.ToString(), "unreadable"))
                lv.Items.Add(item)
            Next
            lv.EndUpdate()
            lblInfo.Text = If(entries.Count = 0, "No backups yet. One is made automatically before the first risky change.",
                              $"{entries.Count} backup(s)")
            btnRestore.Enabled = False
        End Sub

        Private Sub OnBackupNow(sender As Object, e As EventArgs)
            Dim f As String = RuleBackups.TryCreate(_fw, "manual")
            LoadList()
            lblInfo.Text = If(f IsNot Nothing, "Backup made.", "Nothing new to back up: the newest backup already has exactly these rules (or there are no rules).")
        End Sub

        Private Sub OnOpenFolder(sender As Object, e As EventArgs)
            Try
                Directory.CreateDirectory(RuleBackups.Folder())
                Process.Start(SysPaths.Explorer(), """" & RuleBackups.Folder() & """")
            Catch ex As Exception
                Log.Write("Could not open the backups folder", ex)
            End Try
        End Sub

        Private Sub DoRestore()
            If lv.SelectedItems.Count <> 1 Then Return
            Dim b As BackupEntry = DirectCast(lv.SelectedItems(0).Tag, BackupEntry)
            If b.RuleCount < 0 Then
                MessageBox.Show(Me, "This backup file can't be read.", "Restore", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Return
            End If
            If MessageBox.Show(Me,
                    $"Replace your current rules with the {b.RuleCount} rule(s) of {b.Created:dd MMM yyyy HH:mm}?" & vbCrLf & vbCrLf &
                    "Your current rules are backed up first, so you can go back. Temporary rules are kept." & vbCrLf &
                    "Rules for programs that are no longer on this PC are skipped.",
                    "Restore rules", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
            SelectedFile = b.FilePath
            DialogResult = DialogResult.OK
            Close()
        End Sub

        Protected Overrides Sub OnShown(e As EventArgs)
            MyBase.OnShown(e)
            UiTheme.FitToScreen(Me)
        End Sub
    End Class
End Namespace
