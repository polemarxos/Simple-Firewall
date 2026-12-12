Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms

Namespace SimpleFirewall

    ''' <summary>Per-application data usage: chart + table.</summary>
    Public Class UsagePage
        Inherits Panel

        Private _tracker As UsageTracker
        Private _selectedKey As String = Nothing
        Private _rows As New List(Of UsageRow)
        Private _maxTotal As Long = 1
        Private _statusText As String = ""
        Private ReadOnly _timer As New System.Windows.Forms.Timer() With {.Interval = 2000}

        Private ReadOnly cboRange As New ComboBox()
        Private ReadOnly lblSummary As New Label()
        Private ReadOnly lblStatus As New Label()
        Private ReadOnly btnClear As New Button()
        Private ReadOnly chart As New UsageChart()
        Private ReadOnly lv As New BufferedListView()

        Public Sub New()
            Dock = DockStyle.Fill
            BuildUi()
            AddHandler _timer.Tick, Sub() If Visible Then RefreshData()
            _timer.Start()
        End Sub

        Public Sub SetTracker(tracker As UsageTracker, statusText As String)
            _tracker = tracker
            _statusText = statusText
            RefreshData()
        End Sub

        Private Sub BuildUi()
            ' ----- list (fills the rest) -----
            Dim pnlBody As New Panel() With {.Dock = DockStyle.Fill, .Padding = New Padding(20, 0, 20, 12)}
            lv.Dock = DockStyle.Fill
            lv.View = View.Details
            lv.FullRowSelect = True
            lv.MultiSelect = False
            lv.HideSelection = False
            lv.BorderStyle = BorderStyle.FixedSingle
            lv.OwnerDraw = True
            lv.SmallImageList = New ImageList() With {.ImageSize = New Size(1, UiTheme.Px(Me, 34))}
            lv.Columns.Add(Tr("Application"), 280)
            lv.Columns.Add(Tr("Downloaded"), 120)
            lv.Columns.Add(Tr("Uploaded"), 120)
            lv.Columns.Add(Tr("Total"), 120)
            lv.Columns.Add(Tr("Share"), 300)
            AddHandler lv.DrawColumnHeader, Sub(s, e) ListPainter.DrawHeader(e, -1, True)
            AddHandler lv.DrawItem, Sub(s, e)
                                    End Sub
            AddHandler lv.DrawSubItem, AddressOf OnDrawSubItem
            AddHandler lv.SelectedIndexChanged, AddressOf OnSelectionChanged
            AddHandler lv.SizeChanged, Sub() FitShareColumn()

            ' ----- chart (top of body) -----
            chart.Dock = DockStyle.Top
            chart.Height = 260
            Dim spacer As New Panel() With {.Dock = DockStyle.Top, .Height = 12}

            pnlBody.Controls.Add(lv)
            pnlBody.Controls.Add(spacer)
            pnlBody.Controls.Add(chart)

            ' ----- toolbar -----
            Dim pnlTop As New Panel() With {.Dock = DockStyle.Top, .Height = 58}
            Dim lblRange As New Label() With {.Text = Tr("Period:"), .AutoSize = True, .Location = New Point(20, 21), .Tag = "muted"}
            cboRange.DropDownStyle = ComboBoxStyle.DropDownList
            cboRange.Items.AddRange({Tr("Last hour"), Tr("Last 7 days"), Tr("Last 30 days")})
            cboRange.SelectedIndex = 0
            cboRange.Location = New Point(75, 17)
            cboRange.Width = 140
            AddHandler cboRange.SelectedIndexChanged, Sub() RefreshData()

            lblSummary.AutoSize = True
            lblSummary.Location = New Point(240, 21)
            lblSummary.Font = New Font("Segoe UI Semibold", 9.5F)

            Dim pnlRight As New Panel() With {.Dock = DockStyle.Right, .Width = 150, .Padding = New Padding(0, 11, 20, 11)}
            btnClear.Text = Tr("Clear data")
            btnClear.Dock = DockStyle.Fill
            UiTheme.StyleButton(btnClear, ButtonKind.DangerOutline)
            AddHandler btnClear.Click, AddressOf OnClear
            pnlRight.Controls.Add(btnClear)
            pnlTop.Controls.AddRange({lblRange, cboRange, lblSummary, pnlRight})

            lblStatus.Dock = DockStyle.Top
            lblStatus.Height = 24
            lblStatus.Tag = "block"
            lblStatus.Padding = New Padding(20, 0, 0, 0)
            lblStatus.TextAlign = ContentAlignment.MiddleLeft

            Controls.Add(pnlBody)
            Controls.Add(lblStatus)
            Controls.Add(pnlTop)
        End Sub

        Private Sub FitShareColumn()
            Dim others As Integer = 0
            For i As Integer = 0 To lv.Columns.Count - 2
                others += lv.Columns(i).Width
            Next
            lv.Columns(lv.Columns.Count - 1).Width = Math.Max(120, lv.ClientSize.Width - others)
        End Sub

        ' =====================================================================
        '  Data
        ' =====================================================================

        Public Sub RefreshData()
            lblStatus.Text = If(_tracker Is Nothing OrElse Not _tracker.IsRunning, _statusText, "")
            lblStatus.Visible = (lblStatus.Text <> "")
            If _tracker Is Nothing Then
                lv.Items.Clear()
                chart.SetData(Tr("Data usage"), New String() {}, New Long() {}, New Long() {}, False)
                lblSummary.Text = ""
                Return
            End If

            Dim range As Integer = cboRange.SelectedIndex
            _rows = _tracker.GetRows(range)
            Dim totalDown As Long = 0
            Dim totalUp As Long = 0
            _maxTotal = 1
            For Each r In _rows
                totalDown += r.Down
                totalUp += r.Up
                If r.Total > _maxTotal Then _maxTotal = r.Total
            Next
            lblSummary.Text = Tr("Downloaded {0}      Uploaded {1}", UiTheme.FormatBytes(totalDown), UiTheme.FormatBytes(totalUp))

            ' rebuild list, keep the selection
            lv.BeginUpdate()
            Try
                lv.Items.Clear()
                Dim allRow As New UsageRow With {.Key = Nothing, .Name = Tr("All apps"), .Down = totalDown, .Up = totalUp}
                Dim first As New ListViewItem(Tr("All apps")) With {.Tag = allRow}
                For i As Integer = 1 To 4
                    first.SubItems.Add("")
                Next
                lv.Items.Add(first)
                Dim selectedItem As ListViewItem = first
                For Each r In _rows
                    Dim item As New ListViewItem(r.Name) With {.Tag = r}
                    For i As Integer = 1 To 4
                        item.SubItems.Add("")
                    Next
                    lv.Items.Add(item)
                    If _selectedKey IsNot Nothing AndAlso r.Key.Equals(_selectedKey, StringComparison.OrdinalIgnoreCase) Then selectedItem = item
                Next
                RemoveHandler lv.SelectedIndexChanged, AddressOf OnSelectionChanged
                selectedItem.Selected = True
                AddHandler lv.SelectedIndexChanged, AddressOf OnSelectionChanged
            Finally
                lv.EndUpdate()
            End Try
            FitShareColumn()
            UpdateChart()
        End Sub

        Private Sub UpdateChart()
            If _tracker Is Nothing Then Return
            Dim labels As String() = Nothing
            Dim down As Long() = Nothing
            Dim up As Long() = Nothing
            Dim range As Integer = cboRange.SelectedIndex
            _tracker.GetSeries(_selectedKey, range, labels, down, up)
            Dim title As String = UsageTracker.DisplayName(_selectedKey) & If(range = 0, Tr("  -  traffic per minute"), Tr("  -  traffic per day"))
            chart.SetData(title, labels, down, up, range <> 0)
        End Sub

        Private Sub OnSelectionChanged(sender As Object, e As EventArgs)
            If lv.SelectedItems.Count = 0 Then Return
            Dim row = DirectCast(lv.SelectedItems(0).Tag, UsageRow)
            _selectedKey = row.Key
            UpdateChart()
        End Sub

        Private Sub OnClear(sender As Object, e As EventArgs)
            If _tracker Is Nothing Then Return
            If MessageBox.Show(Me, Tr("Delete all recorded data usage?"), Tr("Clear data usage"),
                               MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
            _tracker.Clear()
            _selectedKey = Nothing
            RefreshData()
        End Sub

        ' =====================================================================
        '  List drawing
        ' =====================================================================

        Private Sub OnDrawSubItem(sender As Object, e As DrawListViewSubItemEventArgs)
            Dim row = TryCast(e.Item.Tag, UsageRow)
            Dim g = e.Graphics
            Dim r = e.Bounds
            If e.ColumnIndex = 0 Then r = New Rectangle(r.X, r.Y, lv.Columns(0).Width, r.Height)
            ListPainter.DrawCellBack(g, r, e.Item.Selected, e.ItemIndex)
            If row Is Nothing Then Return

            Dim isAll As Boolean = (row.Key Is Nothing)
            Select Case e.ColumnIndex
                Case 0
                    Dim sz As Integer = UiTheme.Px(Me, 20)
                    g.DrawImage(If(isAll, SystemIcons.Shield.ToBitmap(), IconCache.ForPath(row.Key)), r.X + 10, r.Y + (r.Height - sz) \ 2, sz, sz)
                    ListPainter.DrawCellText(g, row.Name, r, UiTheme.TextPrimary, True, 10 + sz + 8)
                Case 1
                    ListPainter.DrawCellText(g, UiTheme.FormatBytes(row.Down), r, UiTheme.TextPrimary)
                Case 2
                    ListPainter.DrawCellText(g, UiTheme.FormatBytes(row.Up), r, UiTheme.TextPrimary)
                Case 3
                    ListPainter.DrawCellText(g, UiTheme.FormatBytes(row.Total), r, UiTheme.TextPrimary, True)
                Case 4
                    If Not isAll Then
                        Dim barH As Integer = UiTheme.Px(Me, 10)
                        Dim track As New Rectangle(r.X + 10, r.Y + (r.Height - barH) \ 2, Math.Max(10, r.Width - 24), barH)
                        g.SmoothingMode = SmoothingMode.AntiAlias
                        Using p = UiTheme.RoundedRect(track, barH \ 2), b As New SolidBrush(UiTheme.Border)
                            g.FillPath(b, p)
                        End Using
                        Dim w As Integer = Math.Max(barH, CInt(track.Width * row.Total / _maxTotal))
                        Dim fill As New Rectangle(track.X, track.Y, w, track.Height)
                        Using p = UiTheme.RoundedRect(fill, barH \ 2), b As New SolidBrush(UiTheme.Accent)
                            g.FillPath(b, p)
                        End Using
                        g.SmoothingMode = SmoothingMode.Default
                    End If
            End Select
        End Sub
    End Class
End Namespace
