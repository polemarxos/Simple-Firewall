Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Threading.Tasks
Imports System.Windows.Forms

Namespace SimpleFirewall

    ''' <summary>Dialog for adding a rule for a program, a Windows service or a Store app.</summary>
    Public Class AddRuleDialog
        Inherits Form

        ' results (fields, not properties)
        Public Kind As Integer              ' 0 = program, 1 = service, 2 = store app
        Public ProgramPath As String = ""
        Public ServiceName As String = ""
        Public PackageFamily As String = ""
        Public ApplyIncoming As Boolean
        Public ApplyOutgoing As Boolean
        Public AllowIt As Boolean
        Public Duration As RuleDuration = RuleDuration.Always

        Private ReadOnly rbProgram As New RadioButton()
        Private ReadOnly rbService As New RadioButton()
        Private ReadOnly rbStore As New RadioButton()
        Private ReadOnly txtProgram As New TextBox()
        Private ReadOnly btnBrowse As New Button()
        Private ReadOnly cboService As New ComboBox()
        Private ReadOnly cboStore As New ComboBox()
        Private ReadOnly lblStoreStatus As New Label()
        Private ReadOnly cboDirection As New ComboBox()
        Private ReadOnly cboDuration As New ComboBox()
        Private ReadOnly rbAllow As New RadioButton()
        Private ReadOnly rbBlock As New RadioButton()
        Private _storeLoaded As Boolean

        Public Sub New()
            AutoScaleDimensions = New SizeF(96.0F, 96.0F)
            AutoScaleMode = AutoScaleMode.Dpi
            Text = Tr("Add application rule")
            Icon = UiTheme.AppIcon()
            Font = New Font("Segoe UI", 9.0F)
            Tag = "card"
            FormBorderStyle = FormBorderStyle.FixedDialog
            MaximizeBox = False
            MinimizeBox = False
            ShowInTaskbar = False
            StartPosition = FormStartPosition.CenterParent
            ClientSize = New Size(560, 410)

            Dim lblTitle As New Label() With {.Text = Tr("Add rule"), .Font = New Font("Segoe UI Semibold", 13.0F), .AutoSize = True, .Location = New Point(20, 16)}
            Dim lblSub As New Label() With {.Text = Tr("Choose what the rule applies to and whether it may connect."), .Tag = "muted", .AutoSize = True, .Location = New Point(22, 46)}

            ' ----- target type -----
            rbProgram.Text = Tr("Program (.exe)")
            rbProgram.AutoSize = True
            rbProgram.Location = New Point(22, 84)
            rbProgram.Checked = True
            rbService.Text = Tr("Windows service")
            rbService.AutoSize = True
            rbService.Location = New Point(170, 84)
            rbStore.Text = Tr("Microsoft Store app")
            rbStore.AutoSize = True
            rbStore.Location = New Point(332, 84)
            AddHandler rbProgram.CheckedChanged, Sub() UpdateTargetUi()
            AddHandler rbService.CheckedChanged, Sub() UpdateTargetUi()
            AddHandler rbStore.CheckedChanged, AddressOf OnStoreChecked

            ' ----- target controls (all share the same row) -----
            txtProgram.Location = New Point(22, 118)
            txtProgram.Width = 410
            btnBrowse.Text = Tr("Browse...")
            btnBrowse.Location = New Point(440, 116)
            btnBrowse.Width = 98
            UiTheme.StyleButton(btnBrowse, ButtonKind.Neutral)
            btnBrowse.Height = 27
            AddHandler btnBrowse.Click, AddressOf OnBrowse

            cboService.DropDownStyle = ComboBoxStyle.DropDown
            cboService.AutoCompleteMode = AutoCompleteMode.SuggestAppend
            cboService.AutoCompleteSource = AutoCompleteSource.ListItems
            cboService.Location = New Point(22, 118)
            cboService.Width = 516
            cboService.Visible = False
            For Each s In AppIdentity.InstalledServices()
                cboService.Items.Add(s)
            Next

            cboStore.DropDownStyle = ComboBoxStyle.DropDown
            cboStore.AutoCompleteMode = AutoCompleteMode.SuggestAppend
            cboStore.AutoCompleteSource = AutoCompleteSource.ListItems
            cboStore.Location = New Point(22, 118)
            cboStore.Width = 516
            cboStore.Visible = False
            lblStoreStatus.Location = New Point(22, 148)
            lblStoreStatus.Size = New Size(516, 20)
            lblStoreStatus.Tag = "muted"
            lblStoreStatus.Visible = False

            ' ----- direction / action / duration -----
            Dim lblDir As New Label() With {.Text = Tr("Direction"), .AutoSize = True, .Location = New Point(22, 190), .Font = New Font("Segoe UI Semibold", 9.0F)}
            cboDirection.DropDownStyle = ComboBoxStyle.DropDownList
            cboDirection.Items.AddRange({Tr("Incoming and outgoing"), Tr("Incoming only"), Tr("Outgoing only")})
            cboDirection.SelectedIndex = 0
            cboDirection.Location = New Point(22, 212)
            cboDirection.Width = 240

            Dim lblAct As New Label() With {.Text = Tr("Action"), .AutoSize = True, .Location = New Point(300, 190), .Font = New Font("Segoe UI Semibold", 9.0F)}
            rbAllow.Text = Tr("Allow")
            rbAllow.Tag = "allow"
            rbAllow.AutoSize = True
            rbAllow.Location = New Point(302, 214)
            rbBlock.Text = Tr("Block")
            rbBlock.Tag = "block"
            rbBlock.AutoSize = True
            rbBlock.Location = New Point(390, 214)
            rbBlock.Checked = True

            Dim lblDur As New Label() With {.Text = Tr("Duration"), .AutoSize = True, .Location = New Point(22, 260), .Font = New Font("Segoe UI Semibold", 9.0F)}
            cboDuration.DropDownStyle = ComboBoxStyle.DropDownList
            cboDuration.Items.AddRange(DurationHelper.Labels.Select(Function(l) CObj(Tr(l))).ToArray())
            cboDuration.SelectedIndex = 0
            cboDuration.Location = New Point(22, 282)
            cboDuration.Width = 240

            Dim btnOk As New Button() With {.Text = Tr("Add rule"), .Location = New Point(304, 352), .Width = 136}
            UiTheme.StyleButton(btnOk, ButtonKind.Primary)
            Dim btnCancel As New Button() With {.Text = Tr("Cancel"), .Location = New Point(448, 352), .Width = 92}
            UiTheme.StyleButton(btnCancel, ButtonKind.Neutral)
            AddHandler btnOk.Click, AddressOf OnOk
            AddHandler btnCancel.Click, Sub()
                                            DialogResult = DialogResult.Cancel
                                            Close()
                                        End Sub
            AcceptButton = btnOk
            CancelButton = btnCancel

            Controls.AddRange({lblTitle, lblSub, rbProgram, rbService, rbStore, txtProgram, btnBrowse, cboService, cboStore, lblStoreStatus,
                               lblDir, cboDirection, lblAct, rbAllow, rbBlock, lblDur, cboDuration, btnOk, btnCancel})
            UiTheme.Apply(Me)
        End Sub

        Protected Overrides Sub OnShown(e As EventArgs)
            MyBase.OnShown(e)
            UiTheme.FitToScreen(Me)
        End Sub

        Private Sub UpdateTargetUi()
            txtProgram.Visible = rbProgram.Checked
            btnBrowse.Visible = rbProgram.Checked
            cboService.Visible = rbService.Checked
            cboStore.Visible = rbStore.Checked
            lblStoreStatus.Visible = rbStore.Checked
        End Sub

        Private Sub OnStoreChecked(sender As Object, e As EventArgs)
            UpdateTargetUi()
            If Not rbStore.Checked OrElse _storeLoaded Then Return
            _storeLoaded = True
            lblStoreStatus.Text = Tr("Loading installed apps...")
            Task.Run(Sub()
                         Dim apps = AppIdentity.InstalledStoreApps()
                         Try
                             BeginInvoke(Sub()
                                             For Each a In apps
                                                 cboStore.Items.Add(a)
                                             Next
                                             lblStoreStatus.Text = Tr("{0} apps found. Type to search.", apps.Count)
                                         End Sub)
                         Catch
                         End Try
                     End Sub)
        End Sub

        Private Sub OnBrowse(sender As Object, e As EventArgs)
            Using dlg As New OpenFileDialog()
                dlg.Filter = "Applications (*.exe)|*.exe|All files (*.*)|*.*"
                dlg.Title = Tr("Select a program")
                If dlg.ShowDialog(Me) = DialogResult.OK Then txtProgram.Text = dlg.FileName
            End Using
        End Sub

        Private Sub OnOk(sender As Object, e As EventArgs)
            If rbProgram.Checked Then
                Dim p As String = txtProgram.Text.Trim().Trim(""""c)
                If p = "" OrElse Not File.Exists(p) Then
                    MessageBox.Show(Me, Tr("Please choose an existing program file."), "Add rule", MessageBoxButtons.OK, MessageBoxIcon.Information)
                    Return
                End If
                Kind = 0
                ProgramPath = p
            ElseIf rbService.Checked Then
                Dim svc = TryCast(cboService.SelectedItem, ServiceEntry)
                Dim name As String = If(svc IsNot Nothing, svc.Name, cboService.Text.Trim())
                If name = "" Then
                    MessageBox.Show(Me, Tr("Please choose a service."), "Add rule", MessageBoxButtons.OK, MessageBoxIcon.Information)
                    Return
                End If
                Kind = 1
                ServiceName = name
            Else
                Dim app = TryCast(cboStore.SelectedItem, StoreApp)
                If app Is Nothing Then
                    MessageBox.Show(Me, Tr("Please choose a Store app from the list."), "Add rule", MessageBoxButtons.OK, MessageBoxIcon.Information)
                    Return
                End If
                Kind = 2
                PackageFamily = app.Family
            End If

            ApplyIncoming = (cboDirection.SelectedIndex <> 2)
            ApplyOutgoing = (cboDirection.SelectedIndex <> 1)
            AllowIt = rbAllow.Checked
            Duration = CType(cboDuration.SelectedIndex, RuleDuration)
            DialogResult = DialogResult.OK
            Close()
        End Sub
    End Class
End Namespace
