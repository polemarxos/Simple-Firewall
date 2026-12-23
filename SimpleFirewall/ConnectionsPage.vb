Imports System.Collections.Concurrent
Imports System.Collections.Generic
Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Windows.Forms

Namespace SimpleFirewall

    Public Class LogEntry
        Public Time As DateTime
        Public Path As String
        Public Inbound As Boolean
        Public Protocol As String
        Public RemoteAddress As String
        Public RemotePort As String
        Public LocalPort As String
        Public Blocked As Boolean

        Public ReadOnly Property AppName As String
            Get
                Dim n As String = System.IO.Path.GetFileName(Path)
                Return If(String.IsNullOrEmpty(n), Path, n)
            End Get
        End Property
    End Class

    Public Class RuleRequestEventArgs
        Inherits EventArgs
        Public Path As String
        Public Inbound As Boolean
        Public Allow As Boolean
    End Class

    ''' <summary>Live connection viewer + persistent history (connections.csv).</summary>
    Public Class ConnectionsPage
        Inherits Panel

        Public Event RuleRequested As EventHandler(Of RuleRequestEventArgs)
        Public Event MonitoringToggleRequested As EventHandler

        Private Const MaxEntries As Integer = 5000

        Private ReadOnly _incoming As New ConcurrentQueue(Of LogEntry)
        Private ReadOnly _all As New List(Of LogEntry)
        Private _view As New List(Of LogEntry)
        Private _paused As Boolean
        Private _viewDirty As Boolean
        Private _hostDirty As Boolean
        Private _recordingOn As Boolean = False   ' recording is OFF by default
        Private ReadOnly _resolver As New HostResolver()
        Private _writer As StreamWriter
        Private ReadOnly _writeLock As New Object()
        Private _lastFlush As DateTime = DateTime.UtcNow
        Private ReadOnly _timer As New System.Windows.Forms.Timer() With {.Interval = 500}

        Private ReadOnly lv As New BufferedListView()
        Private ReadOnly txtSearch As New TextBox()
        Private ReadOnly cboResult As New ComboBox()
        Private ReadOnly cboDir As New ComboBox()
        Private ReadOnly btnPause As New Button()
        Private ReadOnly btnExport As New Button()
        Private ReadOnly btnClear As New Button()
        Private ReadOnly btnMonitor As New Button()
        Private ReadOnly lblInfo As New Label()

        Public Sub New()
            Dock = DockStyle.Fill
            BuildUi()
            LoadHistory()
            AddHandler _timer.Tick, AddressOf OnTick
            AddHandler _resolver.Resolved, Sub() _hostDirty = True
            _timer.Start()
        End Sub

        ' =====================================================================
        '  UI
        ' =====================================================================

        Private Sub BuildUi()
            ' ----- list -----
            Dim pnlList As New Panel() With {.Dock = DockStyle.Fill, .Padding = New Padding(20, 0, 20, 8)}
            lv.Dock = DockStyle.Fill
            lv.View = View.Details
            lv.VirtualMode = True
            lv.FullRowSelect = True
            lv.MultiSelect = False
            lv.HideSelection = False
            lv.BorderStyle = BorderStyle.FixedSingle
            lv.OwnerDraw = True
            lv.SmallImageList = New ImageList() With {.ImageSize = New Size(1, UiTheme.Px(Me, 32))}
            lv.Columns.Add(Tr("Time"), 110)
            lv.Columns.Add(Tr("Application"), 200)
            lv.Columns.Add(Tr("Direction"), 100)
            lv.Columns.Add(Tr("Protocol"), 80)
            lv.Columns.Add(Tr("Remote host"), 300)
            lv.Columns.Add(Tr("Address"), 150)
            lv.Columns.Add(Tr("Port"), 70)
            lv.Columns.Add(Tr("Result"), 100)
            AddHandler lv.RetrieveVirtualItem, AddressOf OnRetrieve
            AddHandler lv.DrawColumnHeader, Sub(s, e) ListPainter.DrawHeader(e, -1, True)
            AddHandler lv.DrawItem, Sub(s, e)
                                    End Sub
            AddHandler lv.DrawSubItem, AddressOf OnDrawSubItem
            AddHandler lv.SizeChanged, Sub() FitHostColumn()

            Dim ctx As New ContextMenuStrip()
            ctx.Items.Add(Tr("Allow this app"), Nothing, Sub() RequestRule(True))
            ctx.Items.Add(Tr("Block this app"), Nothing, Sub() RequestRule(False))
            ctx.Items.Add(New ToolStripSeparator())
            ctx.Items.Add(Tr("Copy address"), Nothing, Sub() CopySelected(False))
            ctx.Items.Add(Tr("Copy host name"), Nothing, Sub() CopySelected(True))
            AddHandler ctx.Opening, Sub(s, e)
                                        e.Cancel = (lv.SelectedIndices.Count = 0)
                                    End Sub
            lv.ContextMenuStrip = ctx
            pnlList.Controls.Add(lv)

            ' ----- info bar -----
            Dim pnlInfo As New Panel() With {.Dock = DockStyle.Bottom, .Height = 32}
            lblInfo.Dock = DockStyle.Fill
            lblInfo.Tag = "muted"
            lblInfo.TextAlign = ContentAlignment.MiddleLeft
            lblInfo.Padding = New Padding(20, 0, 0, 0)
            pnlInfo.Controls.Add(lblInfo)

            ' ----- toolbar -----
            Dim pnlTop As New Panel() With {.Dock = DockStyle.Top, .Height = 58}
            txtSearch.PlaceholderText = Tr("Search application, host or address...")
            txtSearch.Location = New Point(20, 17)
            txtSearch.Width = 280
            AddHandler txtSearch.TextChanged, Sub() RebuildView()

            cboResult.DropDownStyle = ComboBoxStyle.DropDownList
            cboResult.Items.AddRange({Tr("All results"), Tr("Allowed"), Tr("Blocked")})
            cboResult.SelectedIndex = 0
            cboResult.Location = New Point(312, 17)
            cboResult.Width = 120
            AddHandler cboResult.SelectedIndexChanged, Sub() RebuildView()

            cboDir.DropDownStyle = ComboBoxStyle.DropDownList
            cboDir.Items.AddRange({Tr("All directions"), Tr("Incoming"), Tr("Outgoing")})
            cboDir.SelectedIndex = 0
            cboDir.Location = New Point(444, 17)
            cboDir.Width = 130
            AddHandler cboDir.SelectedIndexChanged, Sub() RebuildView()

            Dim flow As New FlowLayoutPanel() With {
                .Dock = DockStyle.Right, .AutoSize = True, .WrapContents = False,
                .Padding = New Padding(0, 11, 20, 0)
            }
            btnPause.Text = Tr("Pause")
            btnPause.Width = 84
            UiTheme.StyleButton(btnPause, ButtonKind.Neutral)
            AddHandler btnPause.Click, AddressOf OnPause
            btnExport.Text = Tr("Export CSV")
            btnExport.Width = 116
            UiTheme.StyleButton(btnExport, ButtonKind.Neutral)
            AddHandler btnExport.Click, AddressOf OnExport
            btnClear.Text = Tr("Clear")
            btnClear.Width = 104
            UiTheme.StyleButton(btnClear, ButtonKind.DangerOutline)
            AddHandler btnClear.Click, AddressOf OnClear
            btnMonitor.Text = Tr("Recording: Off")
            btnMonitor.Width = 140
            UiTheme.StyleButton(btnMonitor, ButtonKind.Neutral)
            AddHandler btnMonitor.Click, Sub() RaiseEvent MonitoringToggleRequested(Me, EventArgs.Empty)
            flow.Controls.AddRange({btnPause, btnExport, btnClear, btnMonitor})
            pnlTop.Controls.AddRange({txtSearch, cboResult, cboDir, flow})

            Controls.Add(pnlList)
            Controls.Add(pnlInfo)
            Controls.Add(pnlTop)
        End Sub

        Private Sub FitHostColumn()
            Dim others As Integer = 0
            For i As Integer = 0 To lv.Columns.Count - 1
                If i <> 4 Then others += lv.Columns(i).Width
            Next
            lv.Columns(4).Width = Math.Max(160, lv.ClientSize.Width - others)
        End Sub

        ' Called by the main window: recording on = new connections are listed and saved to connections.csv.
        Public Sub SetRecording(enabled As Boolean)
            _recordingOn = enabled
            btnMonitor.Text = If(enabled, Tr("Recording: On"), Tr("Recording: Off"))
            UiTheme.StyleButton(btnMonitor, If(enabled, ButtonKind.Success, ButtonKind.Neutral))
            If Not enabled Then
                FlushWriter()
                Dim dropped As LogEntry = Nothing
                While _incoming.TryDequeue(dropped)
                End While
            End If
            UpdateInfo()
        End Sub

        Private Sub UpdateInfo()
            Dim state As String = If(_recordingOn,
                Tr("Recording is on: new connections are listed and saved to connections.csv."),
                Tr("Recording is off: nothing new is listed or saved. Turn it on to start recording."))
            lblInfo.Text = Tr("{0} shown of {1} entries   |   {2}", _view.Count, _all.Count, state)
        End Sub

        ' =====================================================================
        '  Data
        ' =====================================================================

        ''' <summary>Thread-safe: called from the monitor's thread.</summary>
        Public Sub AddEntry(info As ConnectionInfo)
            If Not _recordingOn Then Return          ' recording off: nothing is listed or written to connections.csv
            If _incoming.Count > 20000 Then Return
            _incoming.Enqueue(New LogEntry With {
                .Time = info.Time, .Path = info.Path, .Inbound = info.Inbound, .Protocol = info.Protocol,
                .RemoteAddress = info.RemoteAddress, .RemotePort = info.RemotePort,
                .LocalPort = info.LocalPort, .Blocked = info.Blocked})
        End Sub

        Private Sub OnTick(sender As Object, e As EventArgs)
            Dim batch As New List(Of LogEntry)
            Dim entry As LogEntry = Nothing
            While batch.Count < 2000 AndAlso _incoming.TryDequeue(entry)
                batch.Add(entry)
            End While

            If batch.Count > 0 Then
                _all.AddRange(batch)
                WriteToFile(batch)
                If Not _paused Then
                    For Each en In batch
                        If Matches(en) Then _view.Add(en)
                    Next
                    _viewDirty = True
                End If
                If _all.Count > MaxEntries + 500 Then
                    _all.RemoveRange(0, _all.Count - MaxEntries)
                    If Not _paused Then RebuildView()
                End If
            End If

            If _viewDirty Then
                _viewDirty = False
                lv.VirtualListSize = _view.Count
                lv.Invalidate()
                UpdateInfo()
            ElseIf _hostDirty Then
                _hostDirty = False
                lv.Invalidate()
            End If
        End Sub

        Private Function Matches(en As LogEntry) As Boolean
            If cboResult.SelectedIndex = 1 AndAlso en.Blocked Then Return False
            If cboResult.SelectedIndex = 2 AndAlso Not en.Blocked Then Return False
            If cboDir.SelectedIndex = 1 AndAlso Not en.Inbound Then Return False
            If cboDir.SelectedIndex = 2 AndAlso en.Inbound Then Return False
            Dim q As String = txtSearch.Text.Trim()
            If q <> "" Then
                Dim host As String = _resolver.Peek(en.RemoteAddress)
                If en.AppName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 AndAlso
                   en.RemoteAddress.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 AndAlso
                   (host Is Nothing OrElse host.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) Then Return False
            End If
            Return True
        End Function

        Private Sub RebuildView()
            _view = _all.Where(Function(en) Matches(en)).ToList()
            lv.VirtualListSize = _view.Count
            lv.Invalidate()
            UpdateInfo()
        End Sub

        Private Function EntryAt(displayIndex As Integer) As LogEntry
            Dim idx As Integer = _view.Count - 1 - displayIndex   ' newest first
            If idx < 0 OrElse idx >= _view.Count Then Return Nothing
            Return _view(idx)
        End Function

        Private Function SelectedEntry() As LogEntry
            If lv.SelectedIndices.Count = 0 Then Return Nothing
            Return EntryAt(lv.SelectedIndices(0))
        End Function

        ' =====================================================================
        '  List drawing
        ' =====================================================================

        Private Sub OnRetrieve(sender As Object, e As RetrieveVirtualItemEventArgs)
            Dim en = EntryAt(e.ItemIndex)
            Dim item As New ListViewItem(If(en Is Nothing, "", FormatTime(en.Time)))
            item.Tag = en
            For i As Integer = 1 To 7
                item.SubItems.Add("")
            Next
            e.Item = item
        End Sub

        Private Shared Function FormatTime(t As DateTime) As String
            Return If(t.Date = DateTime.Today, t.ToString("HH:mm:ss"), t.ToString("dd MMM HH:mm"))
        End Function

        Private Sub OnDrawSubItem(sender As Object, e As DrawListViewSubItemEventArgs)
            Dim en = TryCast(e.Item.Tag, LogEntry)
            Dim g = e.Graphics
            Dim r = e.Bounds
            If e.ColumnIndex = 0 Then r = New Rectangle(r.X, r.Y, lv.Columns(0).Width, r.Height)

            ListPainter.DrawCellBack(g, r, lv.SelectedIndices.Contains(e.ItemIndex), e.ItemIndex)
            If en Is Nothing Then Return

            Select Case e.ColumnIndex
                Case 0
                    ListPainter.DrawCellText(g, FormatTime(en.Time), r, UiTheme.TextMuted)
                Case 1
                    Dim sz As Integer = UiTheme.Px(Me, 20)
                    g.DrawImage(IconCache.ForList(en.Path, sz), r.X + 10, r.Y + (r.Height - sz) \ 2, sz, sz)
                    ListPainter.DrawCellText(g, en.AppName, r, UiTheme.TextPrimary, True, 10 + sz + 8)
                Case 2
                    Dim txt As String = If(en.Inbound, ChrW(&H2193) & Tr("  Incoming"), ChrW(&H2191) & Tr("  Outgoing"))
                    ListPainter.DrawCellText(g, txt, r, UiTheme.TextPrimary)
                Case 3
                    ListPainter.DrawCellText(g, en.Protocol, r, UiTheme.TextMuted)
                Case 4
                    Dim host As String = _resolver.Lookup(en.RemoteAddress)
                    Dim txt As String = If(host Is Nothing, "resolving...", If(host = "", "-", host))
                    ListPainter.DrawCellText(g, txt, r, If(host Is Nothing, UiTheme.TextMuted, UiTheme.TextPrimary))
                Case 5
                    ListPainter.DrawCellText(g, en.RemoteAddress, r, UiTheme.TextMuted)
                Case 6
                    ListPainter.DrawCellText(g, en.RemotePort, r, UiTheme.TextMuted)
                Case 7
                    If en.Blocked Then
                        ListPainter.DrawBadge(Me, g, r, Tr("Blocked"), UiTheme.BlockBadgeBack, UiTheme.BlockBadgeFore)
                    Else
                        ListPainter.DrawBadge(Me, g, r, Tr("Allowed"), UiTheme.AllowBadgeBack, UiTheme.AllowBadgeFore)
                    End If
            End Select
        End Sub

        ' =====================================================================
        '  Actions
        ' =====================================================================

        Private Sub OnPause(sender As Object, e As EventArgs)
            _paused = Not _paused
            btnPause.Text = If(_paused, Tr("Resume"), Tr("Pause"))
            If Not _paused Then RebuildView()
        End Sub

        Private Sub RequestRule(allow As Boolean)
            Dim en = SelectedEntry()
            If en Is Nothing Then Return
            RaiseEvent RuleRequested(Me, New RuleRequestEventArgs With {.Path = en.Path, .Inbound = en.Inbound, .Allow = allow})
        End Sub

        Private Sub CopySelected(host As Boolean)
            Dim en = SelectedEntry()
            If en Is Nothing Then Return
            Try
                Dim txt As String = en.RemoteAddress
                If host Then
                    Dim h = _resolver.Peek(en.RemoteAddress)
                    If Not String.IsNullOrEmpty(h) Then txt = h
                End If
                Clipboard.SetText(txt)
            Catch
            End Try
        End Sub

        Private Sub OnExport(sender As Object, e As EventArgs)
            Using dlg As New SaveFileDialog()
                dlg.Filter = Tr("CSV file") & " (*.csv)|*.csv"
                dlg.FileName = "connections-" & DateTime.Now.ToString("yyyyMMdd-HHmm") & ".csv"
                If dlg.ShowDialog(Me) <> DialogResult.OK Then Return
                Try
                    Dim sb As New StringBuilder()
                    sb.AppendLine("time,application,path,direction,protocol,remote host,remote address,remote port,local port,result")
                    For Each en In _view
                        Dim host As String = If(_resolver.Peek(en.RemoteAddress), "")
                        sb.AppendLine(String.Join(",", New String() {
                            CsvUtil.Quote(en.Time.ToString("yyyy-MM-dd HH:mm:ss")), CsvUtil.Quote(en.AppName), CsvUtil.Quote(en.Path),
                            If(en.Inbound, "Inbound", "Outbound"), en.Protocol, CsvUtil.Quote(host), CsvUtil.Quote(en.RemoteAddress),
                            en.RemotePort, en.LocalPort, If(en.Blocked, "Blocked", "Allowed")}))
                    Next
                    File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8)
                    MessageBox.Show(Me, Tr("Exported {0} entries.", _view.Count), Tr("Export"), MessageBoxButtons.OK, MessageBoxIcon.Information)
                Catch ex As Exception
                    MessageBox.Show(Me, ex.Message, Tr("Export failed"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                End Try
            End Using
        End Sub

        Private Sub OnClear(sender As Object, e As EventArgs)
            If MessageBox.Show(Me, Tr("Clear the list and delete the saved history file?"), Tr("Clear history"),
                               MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
            _all.Clear()
            _view.Clear()
            Dim dropped As LogEntry = Nothing
            While _incoming.TryDequeue(dropped)
            End While
            SyncLock _writeLock
                Try
                    If _writer IsNot Nothing Then
                        _writer.Dispose()
                        _writer = Nothing
                    End If
                    If File.Exists(HistoryPath()) Then File.Delete(HistoryPath())
                Catch
                End Try
            End SyncLock
            RebuildView()
        End Sub

        ' =====================================================================
        '  Persistence (connections.csv)
        ' =====================================================================

        Private Shared Function HistoryPath() As String
            Return Path.Combine(AppSettings.DataFolder(), "connections.csv")
        End Function

        Private Sub OpenWriter()
            Directory.CreateDirectory(AppSettings.DataFolder())
            Dim f As String = HistoryPath()
            Try
                If File.Exists(f) AndAlso New FileInfo(f).Length > 8L * 1024 * 1024 Then
                    File.Copy(f, f & ".old", True)   ' simple rotation
                    File.Delete(f)
                End If
            Catch
            End Try
            Dim isNew As Boolean = Not File.Exists(f)
            _writer = New StreamWriter(New FileStream(f, FileMode.Append, FileAccess.Write, FileShare.Read, 65536), New UTF8Encoding(False), 65536)
            _lastFlush = DateTime.UtcNow
            If isNew Then _writer.WriteLine("time,application,direction,protocol,remote,port,localport,result")
        End Sub

        Private Sub WriteToFile(batch As List(Of LogEntry))
            Try
                SyncLock _writeLock
                    If _writer Is Nothing Then OpenWriter()
                    For Each en In batch
                        _writer.WriteLine(String.Join(",", New String() {
                            CsvUtil.Quote(en.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)), CsvUtil.Quote(en.Path),
                            If(en.Inbound, "Inbound", "Outbound"), en.Protocol, CsvUtil.Quote(en.RemoteAddress),
                            en.RemotePort, en.LocalPort, If(en.Blocked, "Blocked", "Allowed")}))
                    Next
                    If (DateTime.UtcNow - _lastFlush).TotalSeconds >= 30 Then FlushWriter()      ' not after every batch: fewer disk writes
                End SyncLock
            Catch
            End Try
        End Sub

        Private Sub FlushWriter()
            Try
                SyncLock _writeLock
                    If _writer IsNot Nothing Then _writer.Flush()
                    _lastFlush = DateTime.UtcNow
                End SyncLock
            Catch
            End Try
        End Sub

        Private Sub LoadHistory()
            Try
                Dim f As String = HistoryPath()
                If File.Exists(f) Then
                    Dim lastLines As New Queue(Of String)
                    For Each line In File.ReadLines(f)
                        lastLines.Enqueue(line)
                        If lastLines.Count > 1500 Then lastLines.Dequeue()
                    Next
                    For Each line In lastLines
                        Dim fld = CsvUtil.ParseLine(line)
                        If fld.Count < 8 OrElse fld(0) = "time" Then Continue For
                        Dim t As DateTime
                        If Not DateTime.TryParse(fld(0), CultureInfo.InvariantCulture, DateTimeStyles.None, t) Then Continue For
                        _all.Add(New LogEntry With {
                            .Time = t, .Path = fld(1), .Inbound = (fld(2) = "Inbound"), .Protocol = fld(3),
                            .RemoteAddress = fld(4), .RemotePort = fld(5), .LocalPort = fld(6), .Blocked = (fld(7) = "Blocked")})
                    Next
                End If
            Catch
            End Try
            RebuildView()
        End Sub

        Public Sub ApplyMenuTheme()
            UiTheme.ApplyMenu(lv.ContextMenuStrip)
        End Sub

        Public Sub Shutdown()
            _timer.Stop()
            SyncLock _writeLock
                Try
                    If _writer IsNot Nothing Then
                        _writer.Dispose()
                        _writer = Nothing
                    End If
                Catch
                End Try
            End SyncLock
        End Sub
    End Class
End Namespace
