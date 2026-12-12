Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms

Namespace SimpleFirewall

    ''' <summary>Lists rules whose program or service no longer exists, so they can be removed.</summary>
    Public Class MissingAppsDialog
        Inherits Form

        Public Selected As New List(Of RuleInfo)()

        Private ReadOnly lv As New ListView()
        Private ReadOnly btnRemove As New Button()
        Private _loading As Boolean = True

        Public Sub New(rules As List(Of RuleInfo))
            AutoScaleDimensions = New SizeF(96.0F, 96.0F)
            AutoScaleMode = AutoScaleMode.Dpi
            Text = Tr("Remove rules of missing applications")
            Icon = UiTheme.AppIcon()
            Font = New Font("Segoe UI", 9.0F)
            Tag = "card"
            MaximizeBox = True
            MinimizeBox = False
            ShowInTaskbar = False
            StartPosition = FormStartPosition.CenterParent
            ClientSize = New Size(900, 520)
            MinimumSize = New Size(700, 380)

            Dim lblTitle As New Label() With {.Text = Tr("Rules of applications that are no longer installed"), .Font = New Font("Segoe UI Semibold", 13.0F),
                                              .AutoSize = True, .Location = New Point(20, 14)}
            Dim lblSub As New Label() With {
                .Text = Tr("The program (or Windows service) of these rules was not found on this PC. Untick any rule you want to keep."),
                .Tag = "muted", .AutoSize = True, .Location = New Point(22, 44)}

            lv.View = View.Details
            lv.CheckBoxes = True
            lv.FullRowSelect = True
            lv.HideSelection = False
            lv.BorderStyle = BorderStyle.FixedSingle
            lv.Location = New Point(20, 76)
            lv.Size = New Size(860, 360)
            lv.Anchor = AnchorStyles.Top Or AnchorStyles.Bottom Or AnchorStyles.Left Or AnchorStyles.Right
            lv.Columns.Add(Tr("Application"), 220)
            lv.Columns.Add(Tr("Path"), 400)
            lv.Columns.Add(Tr("Direction"), 80)
            lv.Columns.Add(Tr("Action"), 60)
            lv.Columns.Add(Tr("Created by"), 90)
            For Each r In rules
                Dim item As New ListViewItem(r.DisplayName) With {.Tag = r, .Checked = True}
                item.SubItems.Add(r.PathText)
                item.SubItems.Add(If(r.Direction = "Inbound", Tr("Incoming"), Tr("Outgoing")))
                item.SubItems.Add(r.Action)
                item.SubItems.Add(If(r.IsOurs, Tr("This app"), Tr("Windows / other")))
                lv.Items.Add(item)
            Next
            AddHandler lv.ItemChecked, Sub() UpdateButton()

            Dim lnkAll As New LinkLabel() With {.Text = Tr("Select all"), .AutoSize = True, .Location = New Point(22, 446), .Anchor = AnchorStyles.Bottom Or AnchorStyles.Left}
            Dim lnkNone As New LinkLabel() With {.Text = Tr("Select none"), .AutoSize = True, .Location = New Point(100, 446), .Anchor = AnchorStyles.Bottom Or AnchorStyles.Left}
            AddHandler lnkAll.LinkClicked, Sub() SetAll(True)
            AddHandler lnkNone.LinkClicked, Sub() SetAll(False)

            btnRemove.Width = 200
            btnRemove.Location = New Point(560, 466)
            btnRemove.Anchor = AnchorStyles.Bottom Or AnchorStyles.Right
            UiTheme.StyleButton(btnRemove, ButtonKind.Danger)
            Dim btnCancel As New Button() With {.Text = Tr("Cancel"), .Width = 100, .Location = New Point(780, 466), .Anchor = AnchorStyles.Bottom Or AnchorStyles.Right}
            UiTheme.StyleButton(btnCancel, ButtonKind.Neutral)
            AddHandler btnRemove.Click, Sub()
                                            Selected = lv.CheckedItems.Cast(Of ListViewItem)().Select(Function(i) DirectCast(i.Tag, RuleInfo)).ToList()
                                            DialogResult = DialogResult.OK
                                            Close()
                                        End Sub
            AddHandler btnCancel.Click, Sub()
                                            DialogResult = DialogResult.Cancel
                                            Close()
                                        End Sub
            CancelButton = btnCancel

            Controls.AddRange({lblTitle, lblSub, lv, lnkAll, lnkNone, btnRemove, btnCancel})
            _loading = False
            UpdateButton()
            UiTheme.Apply(Me)
        End Sub

        Private Sub SetAll(state As Boolean)
            _loading = True
            For Each item As ListViewItem In lv.Items
                item.Checked = state
            Next
            _loading = False
            UpdateButton()
        End Sub

        Private Sub UpdateButton()
            If _loading Then Return
            Dim n As Integer = lv.CheckedItems.Count
            btnRemove.Text = Tr("Remove {0} rule(s)", n)
            btnRemove.Enabled = (n > 0)
        End Sub

        Protected Overrides Sub OnShown(e As EventArgs)
            MyBase.OnShown(e)
            UiTheme.FitToScreen(Me)
        End Sub
    End Class
End Namespace
