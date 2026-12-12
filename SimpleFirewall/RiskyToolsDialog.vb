Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms

Namespace SimpleFirewall

    ''' <summary>Lists the risky Windows tools found on this PC; the ticked ones get an outgoing Block rule.</summary>
    Public Class RiskyToolsDialog
        Inherits Form

        Public Selected As New List(Of String)()

        Private ReadOnly lv As New ListView()
        Private ReadOnly btnBlock As New Button()
        Private _loading As Boolean = True

        Public Sub New(tools As List(Of RiskyTool), alreadyBlocked As HashSet(Of String))
            AutoScaleDimensions = New SizeF(96.0F, 96.0F)
            AutoScaleMode = AutoScaleMode.Dpi
            Text = Tr("Block risky Windows tools")
            Icon = UiTheme.AppIcon()
            Font = New Font("Segoe UI", 9.0F)
            Tag = "card"
            MaximizeBox = True
            MinimizeBox = False
            ShowInTaskbar = False
            StartPosition = FormStartPosition.CenterParent
            ClientSize = New Size(900, 540)
            MinimumSize = New Size(700, 400)

            Dim lblTitle As New Label() With {.Text = Tr("Block internet access for risky Windows tools"), .Font = New Font("Segoe UI Semibold", 13.0F),
                                              .AutoSize = True, .Location = New Point(20, 14)}
            Dim lblSub As New Label() With {
                .Text = Tr("These tools come with Windows and are signed by Microsoft, which is why malware likes to use them to download") & vbCrLf &
                        Tr("and run its code. Most people never need them to go online. Untick any you use yourself."),
                .Tag = "muted", .AutoSize = True, .Location = New Point(22, 44)}

            lv.View = View.Details
            lv.CheckBoxes = True
            lv.FullRowSelect = True
            lv.HideSelection = False
            lv.BorderStyle = BorderStyle.FixedSingle
            lv.Location = New Point(20, 90)
            lv.Size = New Size(860, 370)
            lv.Anchor = AnchorStyles.Top Or AnchorStyles.Bottom Or AnchorStyles.Left Or AnchorStyles.Right
            lv.Columns.Add(Tr("Tool"), 150)
            lv.Columns.Add(Tr("Why it's risky"), 330)
            lv.Columns.Add(Tr("Path"), 360)
            For Each t In tools
                Dim blocked As Boolean = alreadyBlocked.Contains(t.Path)
                Dim item As New ListViewItem(IO.Path.GetFileName(t.Path)) With {.Tag = t.Path, .Checked = t.Suggested AndAlso Not blocked}
                item.SubItems.Add(If(blocked, Tr("already blocked"), t.Why))
                item.SubItems.Add(t.Path)
                If blocked Then item.ForeColor = UiTheme.TextMuted
                lv.Items.Add(item)
            Next
            AddHandler lv.ItemChecked, Sub() UpdateButton()

            btnBlock.Width = 200
            btnBlock.Location = New Point(560, 486)
            btnBlock.Anchor = AnchorStyles.Bottom Or AnchorStyles.Right
            UiTheme.StyleButton(btnBlock, ButtonKind.Danger)
            Dim btnCancel As New Button() With {.Text = Tr("Cancel"), .Width = 100, .Location = New Point(780, 486), .Anchor = AnchorStyles.Bottom Or AnchorStyles.Right}
            UiTheme.StyleButton(btnCancel, ButtonKind.Neutral)
            AddHandler btnBlock.Click, Sub()
                                           Selected = lv.CheckedItems.Cast(Of ListViewItem)().Select(Function(i) CStr(i.Tag)).ToList()
                                           DialogResult = DialogResult.OK
                                           Close()
                                       End Sub
            AddHandler btnCancel.Click, Sub()
                                            DialogResult = DialogResult.Cancel
                                            Close()
                                        End Sub
            CancelButton = btnCancel

            Dim lblNote As New Label() With {.Text = Tr("You can allow any of them again later in the Rules list."), .Tag = "muted", .AutoSize = True,
                                              .Location = New Point(22, 470), .Anchor = AnchorStyles.Bottom Or AnchorStyles.Left}

            Controls.AddRange({lblTitle, lblSub, lv, lblNote, btnBlock, btnCancel})
            _loading = False
            UpdateButton()
            UiTheme.Apply(Me)
        End Sub

        Private Sub UpdateButton()
            If _loading Then Return
            Dim n As Integer = lv.CheckedItems.Count
            btnBlock.Text = Tr("Block {0} tool(s)", n)
            btnBlock.Enabled = (n > 0)
        End Sub

        Protected Overrides Sub OnShown(e As EventArgs)
            MyBase.OnShown(e)
            UiTheme.FitToScreen(Me)
        End Sub
    End Class
End Namespace
