Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Linq
Imports System.Net
Imports System.Windows.Forms

Namespace SimpleFirewall

    ''' <summary>What the LAN tab shows; MainForm fills it after each scan.</summary>
    Public Class LanPageState
        Public Property WatchOn As Boolean
        Public Property AlertsOn As Boolean = True
        Public Property Scanning As Boolean
        Public Property NoNetwork As Boolean
        Public Property NotPrivate As Boolean
        Public Property NetworkName As String = ""
        Public Property Cidr As String = ""
        Public Property LastScan As DateTime?
        Public Property Devices As List(Of LanDevice) = New List(Of LanDevice)()
        Public Property Blocked As Dictionary(Of String, String) = New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Public Property CheckingPortsMac As String = ""
        Public Property ScanAnyway As Boolean          ' a Public network you chose to scan anyway
    End Class

    ''' <summary>LAN tab: the devices on your network, their details, and blocking one from this PC.</summary>
    Public Class LanPage
        Inherits Panel

        Public Event WatchToggled As Action(Of Boolean)
        Public Event AlertsToggled As Action(Of Boolean)
        Public Event ScanRequested As Action
        Public Event RenameRequested As Action(Of LanDevice, String)
        Public Event BlockRequested As Action(Of LanDevice, Boolean)
        Public Event ForgetRequested As Action(Of LanDevice)
        Public Event PortsRequested As Action(Of LanDevice)
        Public Event ScanAnywayToggled As Action(Of Boolean)

        Private _state As New LanPageState()
        Private _selectedMac As String = ""
        Private _sortCol As Integer = -1
        Private _sortAsc As Boolean = True
        Private _quiet As Boolean
        Private _optionsBar As FlowLayoutPanel

        ' top bar
        Private ReadOnly lblSummary As New Label()
        Private ReadOnly chkOffline As New CheckBox()
        Private ReadOnly chkAlerts As New CheckBox()
        Private ReadOnly btnScan As New Button()
        Private ReadOnly btnWatch As New Button()
        Private ReadOnly lblNotice As New Label()
        Private ReadOnly lnkNetwork As New LinkLabel()
        Private ReadOnly lnkAnyway As New LinkLabel()
        Private ReadOnly flowLinks As New FlowLayoutPanel()

        ' intro (watch off)
        Private ReadOnly pnlIntro As New Panel()
        Private ReadOnly btnTurnOn As New Button()

        ' list + details
        Private ReadOnly pnlBody As New Panel()
        Private ReadOnly lv As New BufferedListView()
        Private ReadOnly pnlDetails As New Panel()
        Private ReadOnly lblDName As New Label()
        Private ReadOnly lblDKind As New Label()
        Private ReadOnly tblInfo As New TableLayoutPanel()
        Private ReadOnly btnRename As New Button()
        Private ReadOnly btnPorts As New Button()
        Private ReadOnly btnBlock As New Button()
        Private ReadOnly btnForget As New Button()
        Private ReadOnly btnCopy As New Button()

        Public Sub New()
            Dock = DockStyle.Fill
            BuildUi()
            SetState(_state)
        End Sub

        ' =====================================================================
        '  UI
        ' =====================================================================

        Private Sub BuildUi()
            ' ---------- top bar ----------
            Dim pnlTop As New Panel() With {.Dock = DockStyle.Top, .Height = 58}
            lblSummary.Dock = DockStyle.Fill
            lblSummary.AutoEllipsis = True
            lblSummary.TextAlign = ContentAlignment.MiddleLeft
            lblSummary.Padding = New Padding(20, 0, 8, 0)
            lblSummary.Font = New Font("Segoe UI Semibold", 9.5F)
            Dim flow As New FlowLayoutPanel() With {.Dock = DockStyle.Right, .AutoSize = True, .WrapContents = False,
                                                     .Padding = New Padding(0, 13, 20, 0), .FlowDirection = FlowDirection.LeftToRight}
            Dim pnlOptions As New FlowLayoutPanel() With {.Dock = DockStyle.Top, .Height = 30, .WrapContents = False,
                                                          .Padding = New Padding(16, 0, 0, 0), .FlowDirection = FlowDirection.LeftToRight}
            _optionsBar = pnlOptions
            chkOffline.Text = Tr("Show offline")
            chkOffline.AutoSize = True
            chkOffline.Checked = True
            chkOffline.Margin = New Padding(0, 7, 14, 0)
            AddHandler chkOffline.CheckedChanged, Sub() FillList()
            chkAlerts.Text = Tr("Alert me about new devices")
            chkAlerts.AutoSize = True
            chkAlerts.Margin = New Padding(0, 7, 14, 0)
            AddHandler chkAlerts.CheckedChanged, Sub() If Not _quiet Then RaiseEvent AlertsToggled(chkAlerts.Checked)
            btnScan.Text = Tr("Scan now")
            btnScan.Size = New Size(110, 32)
            btnScan.Margin = New Padding(0, 0, 8, 0)
            UiTheme.StyleButton(btnScan, ButtonKind.Primary)
            AddHandler btnScan.Click, Sub() RaiseEvent ScanRequested()
            btnWatch.Text = Tr("Turn off")
            btnWatch.AutoSize = True
            btnWatch.AutoSizeMode = AutoSizeMode.GrowAndShrink
            btnWatch.MinimumSize = New Size(96, 32)
            btnWatch.Padding = New Padding(10, 0, 10, 0)
            btnWatch.Margin = New Padding(0)
            UiTheme.StyleButton(btnWatch, ButtonKind.Neutral)
            AddHandler btnWatch.Click, Sub() RaiseEvent WatchToggled(False)
            chkOffline.Margin = New Padding(0, 4, 18, 0)
            chkAlerts.Margin = New Padding(0, 4, 18, 0)
            flow.Controls.AddRange({btnScan, btnWatch})
            pnlOptions.Controls.AddRange({chkOffline, chkAlerts})
            pnlTop.Controls.Add(lblSummary)
            pnlTop.Controls.Add(flow)

            lblNotice.Dock = DockStyle.Top
            lblNotice.Height = 30
            lblNotice.Tag = "block"
            lblNotice.Padding = New Padding(20, 0, 0, 0)
            lblNotice.TextAlign = ContentAlignment.MiddleLeft
            lnkNetwork.Text = Tr("Open network settings")
            lnkNetwork.AutoSize = True
            lnkNetwork.Margin = New Padding(0, 7, 18, 0)
            AddHandler lnkNetwork.LinkClicked, Sub() OpenNetworkSettings()
            lnkAnyway.AutoSize = True
            lnkAnyway.Margin = New Padding(0, 7, 18, 0)
            AddHandler lnkAnyway.LinkClicked, Sub() RaiseEvent ScanAnywayToggled(Not _state.ScanAnyway)
            flowLinks.Dock = DockStyle.Right
            flowLinks.AutoSize = True
            flowLinks.WrapContents = False
            flowLinks.BackColor = Color.Transparent
            flowLinks.Controls.AddRange({lnkAnyway, lnkNetwork})
            lblNotice.Controls.Add(flowLinks)

            ' ---------- intro ----------
            pnlIntro.Dock = DockStyle.Fill
            Dim card As New Panel() With {.Size = New Size(620, 270), .Tag = "card"}
            Dim lblTitle As New Label() With {.Text = Tr("See every device on your network"), .Font = New Font("Segoe UI Semibold", 15.0F),
                                              .AutoSize = True, .Location = New Point(28, 24)}
            Dim lblText As New Label() With {
                .Text = "•  " & Tr("Phones, PCs, TVs, printers, cameras and smart devices, with their maker, model and name") & vbCrLf &
                        "•  " & Tr("A notification when a new device joins your network") & vbCrLf &
                        "•  " & Tr("Block a device from this PC with one click") & vbCrLf & vbCrLf &
                        Tr("Scans only run on networks set to Private in Windows (your home network), about every 10 minutes. Nothing leaves your network."),
                .Location = New Point(30, 70), .Size = New Size(560, 120), .Tag = "muted"}
            btnTurnOn.Text = Tr("Turn on LAN watch")
            btnTurnOn.Size = New Size(240, 38)
            btnTurnOn.Location = New Point(28, 206)
            UiTheme.StyleButton(btnTurnOn, ButtonKind.Primary)
            AddHandler btnTurnOn.Click, Sub() RaiseEvent WatchToggled(True)
            card.Controls.AddRange({lblTitle, lblText, btnTurnOn})
            pnlIntro.Controls.Add(card)
            AddHandler pnlIntro.Resize, Sub() card.Location = New Point(Math.Max(20, (pnlIntro.Width - card.Width) \ 2), Math.Max(20, (pnlIntro.Height - card.Height) \ 3))

            ' ---------- list ----------
            pnlBody.Dock = DockStyle.Fill
            pnlBody.Padding = New Padding(20, 6, 20, 12)
            lv.Dock = DockStyle.Fill
            lv.View = View.Details
            lv.FullRowSelect = True
            lv.MultiSelect = False
            lv.HideSelection = False
            lv.BorderStyle = BorderStyle.FixedSingle
            lv.OwnerDraw = True
            lv.SmallImageList = New ImageList() With {.ImageSize = New Size(1, UiTheme.Px(Me, 34))}
            lv.Columns.Add(Tr("Device"), 230)
            lv.Columns.Add(Tr("Type"), 140)
            lv.Columns.Add(Tr("IP address"), 110)
            lv.Columns.Add(Tr("Maker"), 150)
            lv.Columns.Add(Tr("Seen"), 120)
            AddHandler lv.DrawColumnHeader, Sub(s, e) ListPainter.DrawHeader(e, _sortCol, _sortAsc)
            AddHandler lv.DrawItem, Sub(s, e)
                                    End Sub
            AddHandler lv.DrawSubItem, AddressOf OnDrawSubItem
            AddHandler lv.ColumnClick, AddressOf OnColumnClick
            AddHandler lv.SelectedIndexChanged, AddressOf OnSelected
            AddHandler lv.SizeChanged, Sub() FitColumns()
            AddHandler lv.MouseDoubleClick, Sub() If Selected() IsNot Nothing Then AskRename(Selected())
            lv.ContextMenuStrip = BuildMenu()

            ' ---------- details ----------
            pnlDetails.Dock = DockStyle.Right
            pnlDetails.Width = 330
            pnlDetails.Padding = New Padding(16, 0, 0, 0)
            Dim card2 As New Panel() With {.Dock = DockStyle.Fill, .Tag = "card", .Padding = New Padding(16, 14, 16, 12)}
            lblDName.Dock = DockStyle.Top
            lblDName.Height = 30
            lblDName.Font = New Font("Segoe UI Semibold", 12.5F)
            lblDName.AutoEllipsis = True
            lblDKind.Dock = DockStyle.Top
            lblDKind.Height = 24
            lblDKind.Tag = "muted"
            tblInfo.Dock = DockStyle.Fill
            tblInfo.ColumnCount = 2
            tblInfo.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 112))
            tblInfo.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
            tblInfo.AutoScroll = True
            Dim pnlButtons As New TableLayoutPanel() With {.Dock = DockStyle.Bottom, .Height = 120, .ColumnCount = 2, .RowCount = 3}
            pnlButtons.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 50))
            pnlButtons.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 50))
            For Each b In {btnRename, btnPorts, btnBlock, btnForget, btnCopy}
                b.Dock = DockStyle.Fill
                b.Margin = New Padding(0, 4, 6, 0)
            Next
            btnRename.Text = Tr("Rename...")
            btnPorts.Text = Tr("Check services")
            btnCopy.Text = Tr("Copy details")
            btnForget.Text = Tr("Forget")
            UiTheme.StyleButton(btnRename, ButtonKind.Neutral)
            UiTheme.StyleButton(btnPorts, ButtonKind.Neutral)
            UiTheme.StyleButton(btnCopy, ButtonKind.Neutral)
            UiTheme.StyleButton(btnForget, ButtonKind.DangerOutline)
            AddHandler btnRename.Click, Sub() If Selected() IsNot Nothing Then AskRename(Selected())
            AddHandler btnPorts.Click, Sub() If Selected() IsNot Nothing Then RaiseEvent PortsRequested(Selected())
            AddHandler btnBlock.Click, Sub() ToggleBlock()
            AddHandler btnForget.Click, Sub() AskForget()
            AddHandler btnCopy.Click, Sub() CopyDetails()
            pnlButtons.Controls.Add(btnRename, 0, 0)
            pnlButtons.Controls.Add(btnPorts, 1, 0)
            pnlButtons.Controls.Add(btnBlock, 0, 1)
            pnlButtons.SetColumnSpan(btnBlock, 2)
            pnlButtons.Controls.Add(btnCopy, 0, 2)
            pnlButtons.Controls.Add(btnForget, 1, 2)
            card2.Controls.Add(tblInfo)
            card2.Controls.Add(pnlButtons)
            card2.Controls.Add(lblDKind)
            card2.Controls.Add(lblDName)
            pnlDetails.Controls.Add(card2)

            pnlBody.Controls.Add(lv)
            pnlBody.Controls.Add(pnlDetails)

            Controls.Add(pnlBody)
            Controls.Add(pnlIntro)
            Controls.Add(lblNotice)
            Controls.Add(pnlOptions)
            Controls.Add(pnlTop)
        End Sub

        ' columns share the list's width (no sideways scrolling), each with a minimum
        Private ReadOnly _colWeights As Integer() = {220, 140, 100, 140, 130}
        Private ReadOnly _colMins As Integer() = {150, 110, 100, 90, 90}

        Private Sub FitColumns()
            Dim avail As Integer = lv.ClientSize.Width - 2
            If avail <= 0 OrElse lv.Columns.Count <> _colWeights.Length Then Return
            Dim total As Integer = _colWeights.Sum()
            Dim used As Integer = 0
            lv.BeginUpdate()
            For i = 0 To _colWeights.Length - 1
                Dim w As Integer = Math.Max(UiTheme.Px(Me, _colMins(i)), CInt(avail * _colWeights(i) / total))
                If i = _colWeights.Length - 1 Then w = Math.Max(UiTheme.Px(Me, _colMins(i)), avail - used)
                lv.Columns(i).Width = w
                used += w
            Next
            lv.EndUpdate()
        End Sub

        Private Function BuildMenu() As ContextMenuStrip
            Dim m As New ContextMenuStrip()
            m.Items.Add(Tr("Rename..."), Nothing, Sub() If Selected() IsNot Nothing Then AskRename(Selected()))
            m.Items.Add(Tr("Check services"), Nothing, Sub() If Selected() IsNot Nothing Then RaiseEvent PortsRequested(Selected()))
            m.Items.Add(Tr("Block from this PC"), Nothing, Sub() ToggleBlock())
            m.Items.Add(New ToolStripSeparator())
            m.Items.Add(Tr("Copy IP address"), Nothing, Sub() If Selected() IsNot Nothing Then CopyText(Selected().Ip))
            m.Items.Add(Tr("Copy MAC address"), Nothing, Sub() If Selected() IsNot Nothing Then CopyText(Selected().Mac))
            m.Items.Add(Tr("Copy details"), Nothing, Sub() CopyDetails())
            m.Items.Add(New ToolStripSeparator())
            m.Items.Add(Tr("Forget"), Nothing, Sub() AskForget())
            AddHandler m.Opening, Sub(s, e)
                                      Dim d = Selected()
                                      If d Is Nothing Then
                                          e.Cancel = True
                                          Return
                                      End If
                                      m.Items(2).Text = If(IsBlocked(d), Tr("Unblock"), Tr("Block from this PC"))
                                      m.Items(2).Enabled = CanBlock(d)
                                  End Sub
            Return m
        End Function

        Public Sub SelectDevice(mac As String)
            _selectedMac = mac
            FillList()
        End Sub

        Public Sub ApplyMenuTheme()
            UiTheme.ApplyMenu(lv.ContextMenuStrip)
        End Sub

        ' =====================================================================
        '  Data
        ' =====================================================================

        Public Sub SetState(state As LanPageState)
            _state = If(state, New LanPageState())
            _quiet = True
            chkAlerts.Checked = _state.AlertsOn
            _quiet = False

            pnlIntro.Visible = Not _state.WatchOn
            pnlBody.Visible = _state.WatchOn
            btnScan.Visible = _state.WatchOn
            _optionsBar.Visible = _state.WatchOn
            btnScan.Enabled = _state.WatchOn AndAlso Not _state.Scanning AndAlso Not _state.NoNetwork
            btnScan.Text = If(_state.Scanning, Tr("Scanning..."), Tr("Scan now"))
            btnWatch.Visible = _state.WatchOn
            chkAlerts.Visible = _state.WatchOn
            chkOffline.Visible = _state.WatchOn

            ' summary line
            If Not _state.WatchOn Then
                lblSummary.Text = Tr("LAN watch is off")
            Else
                Dim online = _state.Devices.Where(Function(d) d.Online).Count()
                Dim parts As New List(Of String)
                If _state.NetworkName <> "" Then parts.Add(_state.NetworkName)
                If _state.Cidr <> "" Then parts.Add(_state.Cidr)
                parts.Add(Tr("{0} of {1} devices online", online, _state.Devices.Count))
                If _state.LastScan.HasValue Then parts.Add(Tr("last scan {0}", _state.LastScan.Value.ToString("HH:mm")))
                lblSummary.Text = String.Join("   ·   ", parts)
            End If

            ' notice
            flowLinks.Visible = False
            If _state.WatchOn AndAlso _state.NoNetwork Then
                lblNotice.Text = Tr("Not connected to a home network right now.")
                lblNotice.Visible = True
            ElseIf _state.WatchOn AndAlso _state.ScanAnyway Then
                lblNotice.Text = Tr("This network is set to Public in Windows. It's scanned because you chose to.")
                lnkAnyway.Text = Tr("Stop scanning it")
                lblNotice.Visible = True
                flowLinks.Visible = True
            ElseIf _state.WatchOn AndAlso _state.NotPrivate Then
                lblNotice.Text = Tr("This network is set to Public in Windows, so it isn't scanned.")
                lnkAnyway.Text = Tr("Scan this network anyway")
                lblNotice.Visible = True
                flowLinks.Visible = True
            Else
                lblNotice.Visible = False
            End If

            FillList()
        End Sub

        Private Function ShowRow(d As LanDevice) As Boolean
            Return chkOffline.Checked OrElse d.Online
        End Function

        Private Sub FillList()
            Dim rows = _state.Devices.Where(AddressOf ShowRow).ToList()
            rows = Sort(rows)
            lv.BeginUpdate()
            Try
                lv.Items.Clear()
                Dim sel As ListViewItem = Nothing
                For Each d In rows
                    Dim it As New ListViewItem(d.DisplayName) With {.Tag = d}
                    For i = 1 To 4
                        it.SubItems.Add("")
                    Next
                    lv.Items.Add(it)
                    If String.Equals(d.Mac, _selectedMac, StringComparison.OrdinalIgnoreCase) Then sel = it
                Next
                If sel Is Nothing AndAlso lv.Items.Count > 0 Then sel = lv.Items(0)
                If sel IsNot Nothing Then
                    sel.Selected = True
                    _selectedMac = DirectCast(sel.Tag, LanDevice).Mac
                End If
            Finally
                lv.EndUpdate()
            End Try
            ShowDetails()
        End Sub

        Private Shared Function IpKey(ip As String) As Long
            Dim a As IPAddress = Nothing
            If Not IPAddress.TryParse(ip, a) Then Return Long.MaxValue
            Dim b = a.GetAddressBytes()
            If b.Length <> 4 Then Return Long.MaxValue
            Return (CLng(b(0)) << 24) Or (CLng(b(1)) << 16) Or (CLng(b(2)) << 8) Or b(3)
        End Function

        Private Function Sort(rows As List(Of LanDevice)) As List(Of LanDevice)
            Dim ordered As IOrderedEnumerable(Of LanDevice)
            Select Case _sortCol
                Case 0 : ordered = If(_sortAsc, rows.OrderBy(Function(d) d.DisplayName, StringComparer.CurrentCultureIgnoreCase), rows.OrderByDescending(Function(d) d.DisplayName, StringComparer.CurrentCultureIgnoreCase))
                Case 1 : ordered = If(_sortAsc, rows.OrderBy(Function(d) LanWatch.KindText(d.Kind)), rows.OrderByDescending(Function(d) LanWatch.KindText(d.Kind)))
                Case 3 : ordered = If(_sortAsc, rows.OrderBy(Function(d) d.Vendor), rows.OrderByDescending(Function(d) d.Vendor))
                Case 4 : ordered = If(_sortAsc, rows.OrderByDescending(Function(d) d.LastSeen), rows.OrderBy(Function(d) d.LastSeen))
                Case 2 : ordered = If(_sortAsc, rows.OrderBy(Function(d) IpKey(d.Ip)), rows.OrderByDescending(Function(d) IpKey(d.Ip)))
                Case Else
                    ' online first, then router, this PC, and the rest by address
                    Return rows.OrderByDescending(Function(d) d.Online).ThenByDescending(Function(d) d.IsRouter).
                                ThenByDescending(Function(d) d.IsThisPc).ThenBy(Function(d) IpKey(d.Ip)).ToList()
            End Select
            Return ordered.ToList()
        End Function

        Private Sub OnColumnClick(sender As Object, e As ColumnClickEventArgs)
            If _sortCol = e.Column Then
                _sortAsc = Not _sortAsc
            Else
                _sortCol = e.Column
                _sortAsc = True
            End If
            FillList()
        End Sub

        Private Function Selected() As LanDevice
            If lv.SelectedItems.Count = 0 Then Return Nothing
            Return TryCast(lv.SelectedItems(0).Tag, LanDevice)
        End Function

        Private Sub OnSelected(sender As Object, e As EventArgs)
            Dim d = Selected()
            If d IsNot Nothing Then _selectedMac = d.Mac
            ShowDetails()
        End Sub

        Private Function IsBlocked(d As LanDevice) As Boolean
            Return d IsNot Nothing AndAlso _state.Blocked.ContainsKey(d.Mac)
        End Function

        Private Shared Function CanBlock(d As LanDevice) As Boolean
            Return d IsNot Nothing AndAlso Not d.IsRouter AndAlso Not d.IsThisPc AndAlso d.Ip <> ""
        End Function

        ''' <summary>"now", "5 min ago", "3 h ago", "12 Dec 14:05".</summary>
        Public Shared Function Ago(t As DateTime, online As Boolean) As String
            If online Then Return Tr("Online now")
            If t = DateTime.MinValue Then Return ""
            Dim span = DateTime.Now - t
            If span.TotalMinutes < 1 Then Return Tr("just now")
            If span.TotalMinutes < 60 Then Return Tr("{0} min ago", CInt(span.TotalMinutes))
            If span.TotalHours < 24 Then Return Tr("{0} h ago", CInt(Math.Floor(span.TotalHours)))
            Return t.ToString("d MMM HH:mm")
        End Function

        ' ---------- details ----------

        Private Sub ShowDetails()
            Dim d = Selected()
            tblInfo.SuspendLayout()
            tblInfo.Controls.Clear()
            tblInfo.RowStyles.Clear()
            tblInfo.RowCount = 0
            For Each b In {btnRename, btnPorts, btnBlock, btnForget, btnCopy}
                b.Enabled = d IsNot Nothing
            Next
            If d Is Nothing Then
                lblDName.Text = If(_state.Scanning, Tr("Scanning..."), Tr("No devices yet"))
                lblDKind.Text = ""
                btnBlock.Text = Tr("Block from this PC")
                UiTheme.StyleButton(btnBlock, ButtonKind.DangerOutline)
                tblInfo.ResumeLayout()
                Return
            End If

            lblDName.Text = d.DisplayName
            lblDKind.Text = LanWatch.KindText(d.Kind) & If(IsBlocked(d), "   ·   " & Tr("Blocked from this PC"), "")

            AddInfo(Tr("Status"), Ago(d.LastSeen, d.Online))
            AddInfo(Tr("IP address"), d.Ip)
            AddInfo(Tr("MAC address"), d.Mac & If(d.IsRandomMac, "  (" & Tr("private address") & ")", ""))
            AddInfo(Tr("Maker"), If(d.Vendor <> "", d.Vendor, If(d.IsRandomMac, Tr("hidden (private address)"), Tr("unknown"))))
            If d.UpnpMaker <> "" OrElse d.UpnpModel <> "" Then AddInfo(Tr("Model"), String.Join(" ", {d.UpnpMaker, d.UpnpModel}.Where(Function(x) x <> "")))
            If d.CustomName <> "" Then AddInfo(Tr("Your name"), d.CustomName)
            If d.UpnpName <> "" Then AddInfo(Tr("Device name"), d.UpnpName)
            If d.MdnsName <> "" Then AddInfo(Tr("Bonjour name"), d.MdnsName)
            If d.NetbiosName <> "" Then AddInfo(Tr("Windows name"), d.NetbiosName)
            If d.HostName <> "" Then AddInfo(Tr("Network name"), d.HostName)
            Dim sys As String = LanWatch.SystemGuess(d.Ttl)
            If d.IsThisPc Then sys = Tr("Windows")
            If sys <> "" Then AddInfo(Tr("System"), sys & If(d.IsThisPc, "", "  (" & Tr("guess") & ")"))
            If d.Server <> "" Then AddInfo(Tr("Software"), d.Server)
            Dim services As String
            If String.Equals(_state.CheckingPortsMac, d.Mac, StringComparison.OrdinalIgnoreCase) Then
                services = Tr("checking...")
            ElseIf Not d.PortsChecked.HasValue Then
                services = Tr("not checked yet")
            ElseIf d.OpenPorts.Count = 0 Then
                services = Tr("none of the common ones")
            Else
                services = String.Join(vbCrLf, d.OpenPorts.Select(Function(p) p & "  " & LanScanner.PortName(p)))
            End If
            AddInfo(Tr("Services"), services)
            If d.FirstSeen <> DateTime.MinValue Then AddInfo(Tr("First seen"), d.FirstSeen.ToString("d MMM yyyy HH:mm"))
            tblInfo.ResumeLayout()

            btnBlock.Enabled = CanBlock(d)
            btnBlock.Text = If(IsBlocked(d), Tr("Unblock"), Tr("Block from this PC"))
            UiTheme.StyleButton(btnBlock, If(IsBlocked(d), ButtonKind.Neutral, ButtonKind.DangerOutline))
            btnPorts.Enabled = Not d.IsThisPc AndAlso d.Online AndAlso _state.CheckingPortsMac = ""
            btnForget.Enabled = Not d.IsThisPc AndAlso Not d.IsRouter
        End Sub

        Private Sub AddInfo(label As String, value As String)
            Dim row As Integer = tblInfo.RowCount
            tblInfo.RowCount += 1
            tblInfo.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            Dim l As New Label() With {.Text = label, .AutoSize = True, .Tag = "muted", .Margin = New Padding(0, 4, 4, 4),
                                       .ForeColor = UiTheme.TextMuted}
            Dim v As New Label() With {.Text = value, .AutoSize = True, .MaximumSize = New Size(190, 0), .Margin = New Padding(0, 4, 0, 4),
                                       .ForeColor = UiTheme.TextPrimary}
            tblInfo.Controls.Add(l, 0, row)
            tblInfo.Controls.Add(v, 1, row)
        End Sub

        ' ---------- actions ----------

        Private Sub ToggleBlock()
            Dim d = Selected()
            If Not CanBlock(d) Then Return
            If IsBlocked(d) Then
                RaiseEvent BlockRequested(d, False)
                Return
            End If
            If MessageBox.Show(Me, Tr("Block {0} ({1}) from this PC?", d.DisplayName, d.Ip) & vbCrLf & vbCrLf &
                               Tr("This PC stops all traffic to and from it, in both directions. The device stays on your network and can still use the internet."),
                               Tr("Block device"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then
                RaiseEvent BlockRequested(d, True)
            End If
        End Sub

        Private Sub AskForget()
            Dim d = Selected()
            If d Is Nothing OrElse d.IsThisPc OrElse d.IsRouter Then Return
            Dim msg As String = Tr("Forget {0}? It will be listed again (as a new device) if it comes back.", d.DisplayName)
            If IsBlocked(d) Then msg &= vbCrLf & vbCrLf & Tr("Its block is removed too.")
            If MessageBox.Show(Me, msg, Tr("Forget device"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then
                RaiseEvent ForgetRequested(d)
            End If
        End Sub

        Private Sub AskRename(d As LanDevice)
            Using dlg As New Form() With {.Text = Tr("Rename device"), .FormBorderStyle = FormBorderStyle.FixedDialog, .MaximizeBox = False,
                                          .MinimizeBox = False, .ShowInTaskbar = False, .StartPosition = FormStartPosition.CenterParent,
                                          .ClientSize = New Size(400, 140), .Font = New Font("Segoe UI", 9.0F), .Tag = "card",
                                          .AutoScaleDimensions = New SizeF(96.0F, 96.0F), .AutoScaleMode = AutoScaleMode.Dpi}
                Dim lbl As New Label() With {.Text = Tr("Your name for this device (empty = use the one it announces):"), .Location = New Point(16, 16), .Size = New Size(370, 20)}
                Dim txt As New TextBox() With {.Text = d.CustomName, .Location = New Point(16, 42), .Width = 368, .MaxLength = 60}
                Dim ok As New Button() With {.Text = "OK", .Location = New Point(204, 92), .Size = New Size(86, 32), .DialogResult = DialogResult.OK}
                Dim cancel As New Button() With {.Text = Tr("Cancel"), .Location = New Point(298, 92), .Size = New Size(86, 32), .DialogResult = DialogResult.Cancel}
                UiTheme.StyleButton(ok, ButtonKind.Primary)
                UiTheme.StyleButton(cancel, ButtonKind.Neutral)
                dlg.Controls.AddRange({lbl, txt, ok, cancel})
                dlg.AcceptButton = ok
                dlg.CancelButton = cancel
                UiTheme.Apply(dlg)
                If dlg.ShowDialog(Me) = DialogResult.OK Then RaiseEvent RenameRequested(d, LanWatch.CleanName(txt.Text))
            End Using
        End Sub

        Private Sub CopyDetails()
            Dim d = Selected()
            If d Is Nothing Then Return
            Dim lines As New List(Of String) From {d.DisplayName, LanWatch.KindText(d.Kind)}
            For i = 0 To tblInfo.RowCount - 1
                Dim l = tblInfo.GetControlFromPosition(0, i)
                Dim v = tblInfo.GetControlFromPosition(1, i)
                If l IsNot Nothing AndAlso v IsNot Nothing Then lines.Add(l.Text & ": " & v.Text.Replace(vbCrLf, ", "))
            Next
            CopyText(String.Join(vbCrLf, lines))
        End Sub

        Private Shared Sub CopyText(t As String)
            Try
                If Not String.IsNullOrEmpty(t) Then Clipboard.SetText(t)
            Catch
            End Try
        End Sub

        Private Shared Sub OpenNetworkSettings()
            Try
                System.Diagnostics.Process.Start(New System.Diagnostics.ProcessStartInfo("explorer.exe", "ms-settings:network-status") With {.UseShellExecute = False})
            Catch
            End Try
        End Sub

        ' ---------- drawing ----------

        Private Sub OnDrawSubItem(sender As Object, e As DrawListViewSubItemEventArgs)
            Dim d = TryCast(e.Item.Tag, LanDevice)
            Dim g = e.Graphics
            Dim r = e.Bounds
            If e.ColumnIndex = 0 Then r = New Rectangle(r.X, r.Y, lv.Columns(0).Width, r.Height)
            ListPainter.DrawCellBack(g, r, e.Item.Selected, e.ItemIndex)
            If d Is Nothing Then Return
            Dim muted As Color = UiTheme.TextMuted
            Select Case e.ColumnIndex
                Case 0
                    Dim sz As Integer = UiTheme.Px(Me, 10)
                    Dim dot As New Rectangle(r.X + 12, r.Y + (r.Height - sz) \ 2, sz, sz)
                    Dim c As Color = If(IsBlocked(d), UiTheme.Red, If(d.Online, UiTheme.Green, UiTheme.Border))
                    g.SmoothingMode = SmoothingMode.AntiAlias
                    Using b As New SolidBrush(c)
                        g.FillEllipse(b, dot)
                    End Using
                    g.SmoothingMode = SmoothingMode.Default
                    ListPainter.DrawCellText(g, d.DisplayName, r, If(d.Online, UiTheme.TextPrimary, muted), True, 12 + sz + 10)
                Case 1
                    ListPainter.DrawCellText(g, LanWatch.KindText(d.Kind), r, If(d.Online, UiTheme.TextPrimary, muted))
                Case 2
                    ListPainter.DrawCellText(g, d.Ip, r, If(d.Online, UiTheme.TextPrimary, muted))
                Case 3
                    ListPainter.DrawCellText(g, If(d.Vendor <> "", d.Vendor, If(d.IsRandomMac, Tr("private address"), "")), r, muted)
                Case 4
                    If IsBlocked(d) Then
                        ListPainter.DrawCellText(g, Tr("Blocked"), r, UiTheme.Red, True)
                    Else
                        ListPainter.DrawCellText(g, Ago(d.LastSeen, d.Online), r, If(d.Online, UiTheme.Green, muted))
                    End If
            End Select
        End Sub
    End Class
End Namespace
