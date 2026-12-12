Option Strict Off

Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Threading.Tasks
Imports System.Windows.Forms

Namespace SimpleFirewall

    Public Enum PromptDecision
        Ignore
        Allow
        Block
    End Enum

    ''' <summary>One entry of the "Apply to" list for svchost.exe (Windows services).</summary>
    Public Class ApplyChoice
        Public Text As String
        Public Kind As Integer          ' 0 = all listed services, 1 = one service, 2 = whole program (path rule)
        Public Service As String
        Public Overrides Function ToString() As String
            Return Text
        End Function
    End Class

    ''' <summary>What the user decided for one request.</summary>
    Public Class ToastDecision
        Public Info As ConnectionInfo
        Public Decision As PromptDecision
        Public Duration As RuleDuration = RuleDuration.Always
        Public ApplyBoth As Boolean
        Public ChosenServices As New List(Of String)()
        Public UsePathRule As Boolean
        Public TimedOut As Boolean
    End Class

    ''' <summary>One application waiting for a decision (a row inside the toast).</summary>
    Public Class RequestRow
        Inherits Panel

        Public ReadOnly Info As ConnectionInfo
        Public Event Decided As EventHandler(Of ToastDecision)
        Public Event LayoutChanged As EventHandler

        Private ReadOnly lblName As New Label()
        Private ReadOnly lblWhat As New Label()
        Private ReadOnly lblTrust As New Label()
        Private ReadOnly lnkMore As New LinkLabel()
        Private ReadOnly btnAllow As New Button()
        Private ReadOnly btnBlock As New Button()
        Private ReadOnly pnlMore As New Panel()
        Private ReadOnly lblDetail As New Label()
        Private ReadOnly lblHash As New Label()
        Private ReadOnly lnkCopy As New LinkLabel()
        Private ReadOnly lnkVt As New LinkLabel()
        Private ReadOnly cboDuration As New ComboBox()
        Private ReadOnly chkBoth As New CheckBox()
        Private ReadOnly cboApply As New ComboBox()
        Private _expanded As Boolean
        Private _collapsedH As Integer
        Private _moreH As Integer
        Private _sha As String = ""

        Private Function P(n As Integer) As Integer
            Return UiTheme.Px(Me, n)
        End Function

        Public Sub New(info As ConnectionInfo, rowWidth As Integer)
            Me.Info = info
            Width = rowWidth
            Tag = "card"
            _collapsedH = P(102)

            Dim pic As New PictureBox() With {.Location = New Point(P(14), P(14)), .Size = New Size(P(36), P(36)), .SizeMode = PictureBoxSizeMode.Zoom}
            pic.Image = IconCache.ForPath(info.Path)

            lblName.Text = info.DisplayName & If(info.IsStorePackage, Tr("  (Store app)"), "")
            lblName.Font = New Font("Segoe UI Semibold", 10.5F)
            lblName.Location = New Point(P(60), P(10))
            Dim bw As Integer = P(If(Lang.IsGreek, 96, 84))          ' Greek button texts are longer
            lblName.Size = New Size(rowWidth - P(60) - bw * 2 - P(22), P(24))
            lblName.AutoEllipsis = True

            btnAllow.Text = Tr("Allow")
            btnAllow.Size = New Size(bw, P(30))
            btnAllow.Location = New Point(rowWidth - P(14) - bw * 2 - P(8), P(10))
            UiTheme.StyleButton(btnAllow, ButtonKind.Success)
            btnAllow.Height = P(30)
            btnBlock.Text = Tr("Block")
            btnBlock.Size = New Size(bw, P(30))
            btnBlock.Location = New Point(rowWidth - P(14) - bw, P(10))
            UiTheme.StyleButton(btnBlock, ButtonKind.Danger)
            btnBlock.Height = P(30)
            AddHandler btnAllow.Click, Sub() Decide(PromptDecision.Allow, False)
            AddHandler btnBlock.Click, Sub() Decide(PromptDecision.Block, False)

            Dim arrow As String = If(info.Inbound, ChrW(&H2193), ChrW(&H2191))
            lblWhat.Text = If(info.Inbound, Tr("wants to accept an incoming connection"), Tr("wants to connect")) &
                           $"   {arrow} {info.RemoteAddress}:{info.RemotePort} ({info.Protocol})"
            lblWhat.Tag = "muted"
            If info.Note <> "" Then                     ' e.g. "changed: no longer signed" - shown in red
                lblWhat.Text = ChrW(&H26A0) & "  " & info.Note
                lblWhat.Tag = "keep"
                lblWhat.ForeColor = UiTheme.Red
            End If
            lblWhat.Location = New Point(P(60), P(36))
            lblWhat.Size = New Size(rowWidth - P(74), P(20))
            lblWhat.AutoEllipsis = True

            lblTrust.Tag = "keep"
            lblTrust.Text = Tr("Checking publisher and signature...")
            lblTrust.Location = New Point(P(60), P(58))
            lblTrust.Size = New Size(rowWidth - P(74), P(20))
            lblTrust.AutoEllipsis = True
            lblTrust.ForeColor = UiTheme.TextMuted

            lnkMore.Text = Tr("More options ") & ChrW(&H25BE)
            lnkMore.AutoSize = True
            lnkMore.Location = New Point(P(60), P(80))
            AddHandler lnkMore.LinkClicked, Sub() ToggleMore()

            BuildMorePanel(rowWidth)

            Controls.AddRange({pic, lblName, btnAllow, btnBlock, lblWhat, lblTrust, lnkMore, pnlMore})
            Height = _collapsedH

            ' quick facts now, signature + hash when the background check finishes
            Dim cached = FileTrust.TryGetCached(info.Path)
            If cached IsNot Nothing Then
                ShowTrust(cached)
            Else
                ShowQuick(FileTrust.Quick(info.Path))
                Dim path As String = info.Path
                Task.Run(Sub()
                             Dim t As TrustResult = Nothing
                             Try
                                 t = FileTrust.Verify(path)
                             Catch ex As Exception
                                 Log.Write("Trust check failed", ex)
                             End Try
                             Try
                                 BeginInvoke(Sub()
                                                 If t IsNot Nothing AndAlso Not IsDisposed Then ShowTrust(t)
                                             End Sub)
                             Catch
                             End Try
                         End Sub)
            End If
        End Sub

        Private Sub BuildMorePanel(rowWidth As Integer)
            pnlMore.Location = New Point(0, _collapsedH)
            pnlMore.Width = rowWidth
            pnlMore.Visible = False
            pnlMore.Tag = "card"

            lblDetail.Tag = "muted"
            lblDetail.Font = New Font("Segoe UI", 8.5F)
            lblDetail.Location = New Point(P(60), P(2))
            lblDetail.Size = New Size(rowWidth - P(74), P(36))
            lblDetail.Text = Info.Path

            lblHash.Tag = "muted"
            lblHash.Font = New Font("Consolas", 8.5F)
            lblHash.Location = New Point(P(60), P(42))
            lblHash.Size = New Size(rowWidth - P(60) - P(150), P(18))
            lblHash.Text = Tr("SHA-256: ...")

            lnkCopy.Text = Tr("Copy")
            lnkCopy.AutoSize = True
            lnkCopy.Location = New Point(rowWidth - P(140), P(42))
            AddHandler lnkCopy.LinkClicked, Sub()
                                                If _sha <> "" Then
                                                    Try
                                                        Clipboard.SetText(_sha)
                                                    Catch
                                                    End Try
                                                End If
                                            End Sub
            lnkVt.Text = "VirusTotal"
            lnkVt.AutoSize = True
            lnkVt.Location = New Point(rowWidth - P(94), P(42))
            AddHandler lnkVt.LinkClicked, Sub()
                                              If _sha <> "" Then
                                                  Try
                                                      Process.Start(New ProcessStartInfo("https://www.virustotal.com/gui/file/" & _sha) With {.UseShellExecute = True})
                                                  Catch
                                                  End Try
                                              End If
                                          End Sub

            Dim lblRemember As New Label() With {.Text = Tr("Remember my choice"), .AutoSize = True, .Location = New Point(P(60), P(68)), .Font = New Font("Segoe UI Semibold", 9.0F)}
            cboDuration.DropDownStyle = ComboBoxStyle.DropDownList
            cboDuration.Items.AddRange(DurationHelper.Labels.Select(Function(l) CObj(Tr(l))).ToArray())
            cboDuration.SelectedIndex = 0
            cboDuration.Location = New Point(P(60), P(90))
            cboDuration.Width = P(190)

            chkBoth.Text = Tr("Incoming and outgoing")
            chkBoth.AutoSize = True
            chkBoth.Location = New Point(P(266), P(92))

            Dim h As Integer = P(122)
            Dim extra As New List(Of Control) From {lblDetail, lblHash, lnkCopy, lnkVt, lblRemember, cboDuration, chkBoth}

            If info_HasServices() Then
                Dim lblApply As New Label() With {.Text = Tr("Apply to"), .AutoSize = True, .Location = New Point(P(60), P(122)), .Font = New Font("Segoe UI Semibold", 9.0F)}
                cboApply.DropDownStyle = ComboBoxStyle.DropDownList
                cboApply.Location = New Point(P(60), P(144))
                cboApply.Width = rowWidth - P(74)
                If Info.Services.Count > 1 Then
                    cboApply.Items.Add(New ApplyChoice With {.Text = Tr("All {0} services in this process", Info.Services.Count), .Kind = 0})
                End If
                For Each s In Info.Services
                    cboApply.Items.Add(New ApplyChoice With {.Text = Tr("Only the service ""{0}""", s), .Kind = 1, .Service = s})
                Next
                cboApply.Items.Add(New ApplyChoice With {.Text = Tr("Everything run by {0} (all Windows services)", Path.GetFileName(Info.Path)), .Kind = 2})
                cboApply.SelectedIndex = 0
                extra.Add(lblApply)
                extra.Add(cboApply)
                h = P(180)
            End If

            pnlMore.Controls.AddRange(extra.ToArray())
            _moreH = h
            pnlMore.Height = h
        End Sub

        Private Function info_HasServices() As Boolean
            Return Info.Services.Count > 0
        End Function

        Private Sub ToggleMore()
            _expanded = Not _expanded
            pnlMore.Visible = _expanded
            Height = If(_expanded, _collapsedH + _moreH, _collapsedH)
            lnkMore.Text = If(_expanded, Tr("Fewer options ") & ChrW(&H25B4), Tr("More options ") & ChrW(&H25BE))
            RaiseEvent LayoutChanged(Me, EventArgs.Empty)
        End Sub

        ' ---------- trust info ----------

        Private Sub ShowQuick(t As TrustResult)
            Dim parts As New List(Of String)
            If t.Description <> "" Then parts.Add(t.Description)
            If t.Company <> "" Then parts.Add(t.Company)
            If t.Version <> "" Then parts.Add("v" & t.Version)
            lblDetail.Text = Info.Path & If(parts.Count > 0, vbCrLf & String.Join("  -  ", parts), "")
        End Sub

        Private Sub ShowTrust(t As TrustResult)
            ShowQuick(t)
            Dim text As String
            Dim color As Color
            Select Case t.Status
                Case "Valid"
                    If t.IsMicrosoft AndAlso FileTrust.RememberKey(Info.Path, t) <> "" AndAlso
                       Not FileTrust.IsProtectedLocation(Info.Path, FileTrust.ProtectedRoots()) Then
                        ' e.g. Visual Studio's downloader, which runs from a new Temp folder each time
                        text = ChrW(&H2713) & "  " & Tr("Microsoft, verified - Allow once and it won't ask again")
                    ElseIf t.IsMicrosoft Then
                        text = ChrW(&H2713) & "  " & Tr("Microsoft Corporation - verified signature")
                    Else
                        text = ChrW(&H2713) & "  " & Tr("Signed by {0} - valid signature", If(t.Publisher <> "", t.Publisher, Tr("(unknown)")))
                    End If
                    color = UiTheme.AllowBadgeFore
                Case "NotSigned"
                    text = ChrW(&H26A0) & "  " & Tr("Not digitally signed - the publisher cannot be verified")
                    color = UiTheme.Warn
                Case "Invalid"
                    text = ChrW(&H2717) & "  " & Tr("Signature is invalid or not trusted ({0})", t.RawStatus)
                    color = UiTheme.Red
                Case Else
                    text = Tr("Could not verify the signature")
                    color = UiTheme.TextMuted
            End Select
            lblTrust.Text = text
            lblTrust.ForeColor = color

            _sha = t.Sha256
            lblHash.Text = If(_sha <> "", Tr("SHA-256: ") & _sha.Substring(0, 32) & "...", Tr("SHA-256: (not available)"))
        End Sub

        ' ---------- decisions ----------

        Public Function BuildDecision(d As PromptDecision, timedOut As Boolean) As ToastDecision
            Dim r As New ToastDecision() With {
                .Info = Info, .Decision = d, .TimedOut = timedOut,
                .Duration = CType(cboDuration.SelectedIndex, RuleDuration), .ApplyBoth = chkBoth.Checked
            }
            If Info.Services.Count > 0 AndAlso cboApply.SelectedItem IsNot Nothing Then
                Dim choice = DirectCast(cboApply.SelectedItem, ApplyChoice)
                Select Case choice.Kind
                    Case 0 : r.ChosenServices.AddRange(Info.Services)
                    Case 1 : r.ChosenServices.Add(choice.Service)
                    Case Else : r.UsePathRule = True
                End Select
            End If
            Return r
        End Function

        Public Sub Decide(d As PromptDecision, timedOut As Boolean)
            RaiseEvent Decided(Me, BuildDecision(d, timedOut))
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            MyBase.OnPaint(e)
            Using pen As New Pen(UiTheme.Border)
                e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1)
            End Using
        End Sub
    End Class

    ''' <summary>
    ''' Non-modal notification in the bottom-right corner (does not steal focus, does not block the app).
    ''' Several new apps that appear at about the same time share ONE toast, each with its own Allow / Block.
    ''' </summary>
    Public Class ToastForm
        Inherits Form

        Public Event Decided As EventHandler(Of ToastDecision)

        Private ReadOnly _rows As New List(Of RequestRow)
        Private ReadOnly flow As New FlowLayoutPanel()
        Private ReadOnly lblTitle As New Label()
        Private ReadOnly lblCountdown As New Label()
        Private ReadOnly btnAllowAll As New Button()
        Private ReadOnly btnBlockAll As New Button()
        Private ReadOnly pnlHeader As New Panel()
        Private ReadOnly pnlFooter As New Panel()
        Private ReadOnly _timer As New System.Windows.Forms.Timer() With {.Interval = 1000}
        Private ReadOnly _timeoutSeconds As Integer
        Private ReadOnly _timeoutAction As Integer
        Private _remaining As Integer
        Private ReadOnly _width As Integer

        Private Function P(n As Integer) As Integer
            Return UiTheme.Px(Me, n)
        End Function

        Protected Overrides ReadOnly Property ShowWithoutActivation As Boolean
            Get
                Return True
            End Get
        End Property

        Protected Overrides ReadOnly Property CreateParams As CreateParams
            Get
                Dim cp As CreateParams = MyBase.CreateParams
                cp.ExStyle = cp.ExStyle Or &H80      ' WS_EX_TOOLWINDOW: no taskbar button, no Alt+Tab entry
                Return cp
            End Get
        End Property

        Public Sub New(timeoutSeconds As Integer, timeoutAction As Integer)
            _timeoutSeconds = timeoutSeconds
            _timeoutAction = timeoutAction
            _remaining = timeoutSeconds

            AutoScaleMode = AutoScaleMode.None       ' sizes are scaled by hand (rows are added after the form is shown)
            FormBorderStyle = FormBorderStyle.None
            ShowInTaskbar = False
            TopMost = True
            DoubleBuffered = True
            StartPosition = FormStartPosition.Manual
            Icon = UiTheme.AppIcon()
            Text = Tr("Simple Firewall")
            Font = New Font("Segoe UI", 9.0F)
            Tag = "card"
            _width = P(540)
            ClientSize = New Size(_width, P(150))

            ' ----- header -----
            pnlHeader.Dock = DockStyle.Top
            pnlHeader.Height = P(46)
            pnlHeader.Tag = "card"
            lblTitle.Font = New Font("Segoe UI Semibold", 11.0F)
            lblTitle.Location = New Point(P(14), P(12))
            lblTitle.AutoSize = True
            Dim btnClose As New Button() With {.Text = ChrW(&H2715), .Size = New Size(P(40), P(32)), .Location = New Point(_width - P(46), P(7))}
            btnClose.FlatStyle = FlatStyle.Flat
            btnClose.FlatAppearance.BorderSize = 0
            btnClose.BackColor = UiTheme.CardBg
            btnClose.ForeColor = UiTheme.TextMuted
            btnClose.Cursor = Cursors.Hand
            AddHandler btnClose.Click, Sub() Close()     ' unanswered requests become "decide later"
            pnlHeader.Controls.AddRange({lblTitle, btnClose})

            ' ----- footer -----
            pnlFooter.Dock = DockStyle.Bottom
            pnlFooter.Height = P(52)
            pnlFooter.Tag = "card"
            lblCountdown.Tag = "muted"
            lblCountdown.Location = New Point(P(14), P(17))
            Dim fw As Integer = P(If(Lang.IsGreek, 124, 110))
            lblCountdown.Size = New Size(_width - P(14) - fw * 2 - P(8) - P(20), P(20))
            lblCountdown.AutoEllipsis = True
            btnBlockAll.Text = Tr("Block all")
            btnBlockAll.Size = New Size(fw, P(34))
            btnBlockAll.Location = New Point(_width - P(14) - fw, P(9))
            UiTheme.StyleButton(btnBlockAll, ButtonKind.Danger)
            btnBlockAll.Height = P(34)
            btnAllowAll.Text = Tr("Allow all")
            btnAllowAll.Size = New Size(fw, P(34))
            btnAllowAll.Location = New Point(_width - P(14) - fw * 2 - P(8), P(9))
            UiTheme.StyleButton(btnAllowAll, ButtonKind.Success)
            btnAllowAll.Height = P(34)
            AddHandler btnAllowAll.Click, Sub() DecideAll(PromptDecision.Allow)
            AddHandler btnBlockAll.Click, Sub() DecideAll(PromptDecision.Block)
            pnlFooter.Controls.AddRange({lblCountdown, btnAllowAll, btnBlockAll})

            ' ----- rows -----
            flow.Dock = DockStyle.Fill
            flow.FlowDirection = FlowDirection.TopDown
            flow.WrapContents = False
            flow.AutoScroll = True
            flow.Tag = "card"
            flow.Padding = New Padding(0)

            Controls.Add(flow)
            Controls.Add(pnlFooter)
            Controls.Add(pnlHeader)

            AddHandler _timer.Tick, AddressOf OnTick
            UiTheme.Apply(Me)
            btnClose.BackColor = UiTheme.CardBg
            btnClose.ForeColor = UiTheme.TextMuted
            UpdateHeader()
        End Sub

        Private Function RowWidth() As Integer
            Return _width - P(2) - SystemInformation.VerticalScrollBarWidth
        End Function

        ''' <summary>Adds a request. Called again while the toast is open, so bursts end up in the same window.</summary>
        Public Sub AddRequest(info As ConnectionInfo)
            Dim row As New RequestRow(info, RowWidth())
            row.Margin = New Padding(0)
            AddHandler row.Decided, AddressOf OnRowDecided
            AddHandler row.LayoutChanged, Sub() RecalcSize()
            _rows.Add(row)
            flow.Controls.Add(row)
            UiTheme.Apply(row)
            _remaining = _timeoutSeconds          ' a new request gives you the full time again
            If _timeoutSeconds > 0 Then _timer.Start()
            UpdateHeader()
            RecalcSize()
        End Sub

        Public Function Remaining() As List(Of ConnectionInfo)
            Return _rows.Select(Function(r) r.Info).ToList()
        End Function

        Private Sub UpdateHeader()
            lblTitle.Text = If(_rows.Count <= 1, Tr("Connection request"), Tr("{0} connection requests", _rows.Count))
            btnAllowAll.Visible = (_rows.Count > 1)
            btnBlockAll.Visible = (_rows.Count > 1)
            UpdateCountdownText()
        End Sub

        Private Sub UpdateCountdownText()
            If _timeoutSeconds <= 0 Then
                lblCountdown.Text = ""
                Return
            End If
            Select Case _timeoutAction
                Case 0 : lblCountdown.Text = Tr("No answer: blocking for 1 hour in {0}s", _remaining)
                Case 1 : lblCountdown.Text = Tr("No answer: allowing for 1 hour in {0}s", _remaining)
                Case Else : lblCountdown.Text = Tr("No answer: asking again later in {0}s", _remaining)
            End Select
        End Sub

        Private Sub RecalcSize()
            Dim wa As Rectangle = Screen.PrimaryScreen.WorkingArea
            Dim rowsH As Integer = _rows.Sum(Function(r) r.Height)
            Dim wanted As Integer = pnlHeader.Height + pnlFooter.Height + rowsH + P(2)
            Dim h As Integer = Math.Min(wanted, CInt(wa.Height * 0.75))
            ClientSize = New Size(_width, h)
            Left = wa.Right - Width - P(16)
            Top = wa.Bottom - Height - P(16)     ' grows upwards from the corner
        End Sub

        ' ---------- decisions ----------

        Private Sub OnRowDecided(sender As Object, d As ToastDecision)
            Dim row = DirectCast(sender, RequestRow)
            _rows.Remove(row)
            flow.Controls.Remove(row)
            row.Dispose()
            UpdateHeader()
            RecalcSize()
            RaiseEvent Decided(Me, d)
            If _rows.Count = 0 Then Close()
        End Sub

        Private Sub DecideAll(d As PromptDecision)
            For Each row In _rows.ToList()
                row.Decide(d, False)
            Next
        End Sub

        Private Sub OnTick(sender As Object, e As EventArgs)
            If _timeoutSeconds <= 0 Then
                _timer.Stop()
                Return
            End If
            If Bounds.Contains(Cursor.Position) Then
                lblCountdown.Text = Tr("Paused while the pointer is over this window")
                Return
            End If

            _remaining -= 1
            If _remaining > 0 Then
                UpdateCountdownText()
                Return
            End If

            _timer.Stop()
            Select Case _timeoutAction
                Case 0
                    For Each row In _rows.ToList()
                        row.Decide(PromptDecision.Block, True)
                    Next
                Case 1
                    For Each row In _rows.ToList()
                        row.Decide(PromptDecision.Allow, True)
                    Next
                Case Else
                    Close()      ' "decide later": the remaining requests are asked again next time
            End Select
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            MyBase.OnPaint(e)
            Using pen As New Pen(UiTheme.Border)
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1)
            End Using
        End Sub

        Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
            _timer.Stop()
            MyBase.OnFormClosed(e)
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then _timer.Dispose()
            MyBase.Dispose(disposing)
        End Sub
    End Class
End Namespace
