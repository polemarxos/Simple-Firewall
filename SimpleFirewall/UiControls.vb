Imports System.Collections.Concurrent
Imports System.Collections.Generic
Imports System.ComponentModel
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.IO
Imports System.Threading
Imports System.Windows.Forms

Namespace SimpleFirewall

    ''' <summary>ListView with double buffering (no flicker).</summary>
    Public Class BufferedListView
        Inherits ListView
        Public Sub New()
            DoubleBuffered = True
        End Sub
    End Class

    ''' <summary>
    ''' Caches icons extracted from program files. Lists ask for an icon while they draw; reading it from the file
    ''' (a sleeping hard disk, a slow drive) would freeze the list, so lists get a placeholder at once and the real
    ''' icon is read in the background. Icons are kept ready at the size they are drawn at.
    ''' </summary>
    Public Module IconCache
        Private ReadOnly _icons As New ConcurrentDictionary(Of String, Image)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _scaled As New ConcurrentDictionary(Of String, Image)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _queued As New ConcurrentDictionary(Of String, Byte)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _work As New BlockingCollection(Of String)()
        Private _worker As Thread
        Private ReadOnly _startLock As New Object()
        Private ReadOnly _placeholder As Image = SystemIcons.Application.ToBitmap()

        ''' <summary>Called (on the background thread) when icons were read; the window repaints its lists.</summary>
        Public Property Loaded As Action

        ''' <summary>The full-size icon, read now if needed (for a popup, which shows one icon once).</summary>
        Public Function ForPath(programPath As String) As Image
            Dim key As String = NormalKey(programPath)
            Dim img As Image = Nothing
            If _icons.TryGetValue(key, img) Then Return img
            img = Extract(key)
            _icons(key) = img
            Return img
        End Function

        ''' <summary>The icon at size x size for drawing in a list: never reads a file on the calling thread.</summary>
        Public Function ForList(programPath As String, size As Integer) As Image
            Dim key As String = NormalKey(programPath)
            Dim full As Image = Nothing
            If Not _icons.TryGetValue(key, full) Then
                Enqueue(key)
                full = _placeholder
                key = "<placeholder>"
            End If
            Dim sk As String = key & "|" & size
            Dim img As Image = Nothing
            If _scaled.TryGetValue(sk, img) Then Return img
            img = Scale(full, size)
            _scaled(sk) = img
            Return img
        End Function

        ''' <summary>Starts reading these icons now, so rows scrolled into view already have them.</summary>
        Public Sub Preload(paths As IEnumerable(Of String))
            For Each p In paths
                Dim key As String = NormalKey(p)
                If Not _icons.ContainsKey(key) Then Enqueue(key)
            Next
        End Sub

        Private Function NormalKey(programPath As String) As String
            Return If(String.IsNullOrEmpty(programPath), "<generic>", programPath)
        End Function

        Private Sub Enqueue(key As String)
            If Not _queued.TryAdd(key, 0) Then Return
            SyncLock _startLock
                If _worker Is Nothing Then
                    _worker = New Thread(AddressOf Work) With {.IsBackground = True, .Name = "Icon loader", .Priority = ThreadPriority.BelowNormal}
                    _worker.SetApartmentState(ApartmentState.STA)
                    _worker.Start()
                End If
            End SyncLock
            _work.Add(key)
        End Sub

        Private Sub Work()
            For Each key In _work.GetConsumingEnumerable()
                Try
                    If Not _icons.ContainsKey(key) Then _icons(key) = Extract(key)
                Catch
                End Try
                ' tell the window only when the queue is empty, so a long list repaints once instead of per icon
                If _work.Count = 0 Then
                    Try
                        Loaded?.Invoke()
                    Catch
                    End Try
                End If
            Next
        End Sub

        Private Function Extract(key As String) As Image
            Dim img As Image = Nothing
            Try
                If key = "<generic>" Then
                    img = SystemIcons.Shield.ToBitmap()
                Else
                    Dim expanded = Environment.ExpandEnvironmentVariables(key)
                    If File.Exists(expanded) Then
                        Using ic = Icon.ExtractAssociatedIcon(expanded)
                            img = ic.ToBitmap()
                        End Using
                    End If
                End If
            Catch
            End Try
            Return If(img, SystemIcons.Application.ToBitmap())
        End Function

        ''' <summary>A smooth copy at the drawn size, made once (drawing it is then a plain copy).</summary>
        Private Function Scale(src As Image, size As Integer) As Image
            size = Math.Max(1, size)
            Dim bmp As New Bitmap(size, size, Imaging.PixelFormat.Format32bppPArgb)
            Using g = Graphics.FromImage(bmp)
                g.InterpolationMode = InterpolationMode.HighQualityBicubic
                g.PixelOffsetMode = PixelOffsetMode.HighQuality
                SyncLock src
                    g.DrawImage(src, 0, 0, size, size)
                End SyncLock
            End Using
            Return bmp
        End Function
    End Module

    ''' <summary>Shared drawing code for the owner-drawn lists.</summary>
    Public Module ListPainter
        Public ReadOnly FontBold As New Font("Segoe UI Semibold", 9.0F)
        Public ReadOnly FontNormal As New Font("Segoe UI", 9.0F)
        Public ReadOnly CellFlags As TextFormatFlags =
            TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix

        Public Sub DrawHeader(e As DrawListViewColumnHeaderEventArgs, sortCol As Integer, sortAsc As Boolean)
            Dim g = e.Graphics
            Using b As New SolidBrush(UiTheme.HeaderBg)
                g.FillRectangle(b, e.Bounds)
            End Using
            Using pen As New Pen(UiTheme.Border)
                g.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1)
            End Using
            Dim txt As String = e.Header.Text
            If e.ColumnIndex = sortCol Then txt &= "  " & If(sortAsc, ChrW(&H25B2), ChrW(&H25BC))
            TextRenderer.DrawText(g, txt, FontBold,
                                  New Rectangle(e.Bounds.X + 10, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 10), e.Bounds.Height),
                                  UiTheme.TextMuted, CellFlags)
        End Sub

        Public Sub DrawCellBack(g As Graphics, r As Rectangle, selected As Boolean, rowIndex As Integer)
            Dim bg As Color = If(selected, UiTheme.SelectionBg, If(rowIndex Mod 2 = 0, UiTheme.RowBg, UiTheme.RowAlt))
            Using b As New SolidBrush(bg)
                g.FillRectangle(b, r)
            End Using
            Using pen As New Pen(UiTheme.Border)
                g.DrawLine(pen, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1)
            End Using
        End Sub

        Public Sub DrawCellText(g As Graphics, text As String, r As Rectangle, color As Color, Optional bold As Boolean = False, Optional leftPad As Integer = 10)
            TextRenderer.DrawText(g, text, If(bold, FontBold, FontNormal),
                                  New Rectangle(r.X + leftPad, r.Y, Math.Max(1, r.Width - leftPad - 4), r.Height),
                                  color, CellFlags)
        End Sub

        Private ReadOnly _badgeSizes As New Dictionary(Of String, Size)()

        Public Sub DrawBadge(owner As Control, g As Graphics, cell As Rectangle, text As String, back As Color, fore As Color)
            Dim size As Size
            If Not _badgeSizes.TryGetValue(text, size) Then
                size = TextRenderer.MeasureText(text, FontBold)
                _badgeSizes(text) = size
            End If
            Dim w As Integer = size.Width + UiTheme.Px(owner, 10)
            Dim h As Integer = UiTheme.Px(owner, 24)
            Dim rect As New Rectangle(cell.X + 10, cell.Y + (cell.Height - h) \ 2, w, h)
            g.SmoothingMode = SmoothingMode.AntiAlias
            Using p = UiTheme.RoundedRect(rect, h \ 2), b As New SolidBrush(back)
                g.FillPath(b, p)
            End Using
            g.SmoothingMode = SmoothingMode.Default
            TextRenderer.DrawText(g, text, FontBold, rect, fore,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding)
        End Sub

        Public Sub DrawDotText(owner As Control, g As Graphics, r As Rectangle, text As String, dotColor As Color, textColor As Color)
            Dim dot As Integer = UiTheme.Px(owner, 8)
            g.SmoothingMode = SmoothingMode.AntiAlias
            Using b As New SolidBrush(dotColor)
                g.FillEllipse(b, r.X + 10, r.Y + (r.Height - dot) \ 2, dot, dot)
            End Using
            g.SmoothingMode = SmoothingMode.Default
            TextRenderer.DrawText(g, text, FontNormal,
                                  New Rectangle(r.X + 10 + dot + 6, r.Y, Math.Max(1, r.Width - dot - 20), r.Height),
                                  textColor, CellFlags)
        End Sub
    End Module

    ''' <summary>A small rounded "status pill" label.</summary>
    Public Class PillLabel
        Inherits Control

        Private _pill As Color = Color.Gray

        <DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
        Public Property PillColor As Color
            Get
                Return _pill
            End Get
            Set(value As Color)
                _pill = value
                Invalidate()
            End Set
        End Property

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or
                     ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or
                     ControlStyles.SupportsTransparentBackColor, True)
            BackColor = Color.Transparent
            Font = New Font("Segoe UI Semibold", 9.0F)
            Size = New Size(160, 32)
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias
            Dim r As New Rectangle(0, 0, Width - 1, Height - 1)
            Using path = UiTheme.RoundedRect(r, Height \ 2), b As New SolidBrush(_pill)
                e.Graphics.FillPath(b, path)
            End Using
            TextRenderer.DrawText(e.Graphics, Text, Font, r, Color.White,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding)
        End Sub
    End Class

    ''' <summary>Tab strip used to switch between the Rules / Connections / Data usage pages.</summary>
    Public Class NavBar
        Inherits Control

        Private ReadOnly _items As New List(Of String)
        Private ReadOnly _rects As New List(Of Rectangle)
        Private _selected As Integer = 0
        Private ReadOnly _font As New Font("Segoe UI Semibold", 10.0F)

        Public Event SelectedChanged As EventHandler

        <DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
        Public Property SelectedIndex As Integer
            Get
                Return _selected
            End Get
            Set(value As Integer)
                If value = _selected Then Return
                _selected = value
                Invalidate()
                RaiseEvent SelectedChanged(Me, EventArgs.Empty)
            End Set
        End Property

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or
                     ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
            Height = 44
            Dock = DockStyle.Top
        End Sub

        Public Sub SetItems(ParamArray names As String())
            _items.Clear()
            _items.AddRange(names)
            Invalidate()
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g = e.Graphics
            g.Clear(UiTheme.CardBg)
            _rects.Clear()
            Dim x As Integer = UiTheme.Px(Me, 14)
            For i As Integer = 0 To _items.Count - 1
                Dim sz = TextRenderer.MeasureText(_items(i), _font)
                Dim w As Integer = sz.Width + UiTheme.Px(Me, 24)
                Dim r As New Rectangle(x, 0, w, Height)
                _rects.Add(r)
                Dim sel As Boolean = (i = _selected)
                TextRenderer.DrawText(g, _items(i), _font, r, If(sel, UiTheme.Accent, UiTheme.TextMuted),
                                      TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding)
                If sel Then
                    Using b As New SolidBrush(UiTheme.Accent)
                        g.FillRectangle(b, r.X + 8, Height - 3, r.Width - 16, 3)
                    End Using
                End If
                x += w
            Next
            Using pen As New Pen(UiTheme.Border)
                g.DrawLine(pen, 0, Height - 1, Width, Height - 1)
            End Using
        End Sub

        Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
            MyBase.OnMouseDown(e)
            For i As Integer = 0 To _rects.Count - 1
                If _rects(i).Contains(e.Location) Then
                    SelectedIndex = i
                    Exit For
                End If
            Next
        End Sub

        Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
            MyBase.OnMouseMove(e)
            Dim hand As Boolean = False
            For Each r In _rects
                If r.Contains(e.Location) Then hand = True
            Next
            Cursor = If(hand, Cursors.Hand, Cursors.Default)
        End Sub
    End Class

    ''' <summary>Simple chart: download/upload per minute (lines) or per day (stacked bars).</summary>
    Public Class UsageChart
        Inherits Control

        Private _title As String = ""
        Private _labels As String() = New String() {}
        Private _down As Long() = New Long() {}
        Private _up As Long() = New Long() {}
        Private _bars As Boolean
        Private ReadOnly _fTitle As New Font("Segoe UI Semibold", 10.0F)
        Private ReadOnly _fSmall As New Font("Segoe UI", 8.0F)

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or
                     ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        End Sub

        Public Sub SetData(title As String, labels As String(), down As Long(), up As Long(), asBars As Boolean)
            _title = title
            _labels = labels
            _down = down
            _up = up
            _bars = asBars
            Invalidate()
        End Sub

        Private Shared Function NiceMax(v As Long) As Long
            If v <= 0 Then Return 1024
            Dim mag As Double = Math.Pow(10, Math.Floor(Math.Log10(v)))
            Dim n As Double = v / mag
            Dim nice As Double = If(n <= 1, 1, If(n <= 2, 2, If(n <= 5, 5, 10)))
            Return CLng(nice * mag)
        End Function

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            g.Clear(UiTheme.CardBg)

            Dim padL As Integer = UiTheme.Px(Me, 78)
            Dim padR As Integer = UiTheme.Px(Me, 18)
            Dim padT As Integer = UiTheme.Px(Me, 42)
            Dim padB As Integer = UiTheme.Px(Me, 30)
            Dim plot As New Rectangle(padL, padT, Width - padL - padR, Height - padT - padB)

            TextRenderer.DrawText(g, _title, _fTitle, New Point(UiTheme.Px(Me, 14), UiTheme.Px(Me, 10)), UiTheme.TextPrimary)
            DrawLegend(g)

            Using pen As New Pen(UiTheme.Border)
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1)
            End Using
            If plot.Width < 40 OrElse plot.Height < 40 Then Return

            Dim n As Integer = _down.Length
            Dim maxV As Long = 0
            For i As Integer = 0 To n - 1
                Dim v As Long = If(_bars, _down(i) + _up(i), Math.Max(_down(i), _up(i)))
                If v > maxV Then maxV = v
            Next
            Dim scale As Long = NiceMax(maxV)

            ' grid + y labels
            For k As Integer = 0 To 4
                Dim y As Integer = plot.Bottom - CInt(plot.Height * k / 4.0)
                Using pen As New Pen(UiTheme.Border)
                    g.DrawLine(pen, plot.Left, y, plot.Right, y)
                End Using
                TextRenderer.DrawText(g, UiTheme.FormatBytes(CLng(scale * k / 4.0)), _fSmall,
                                      New Rectangle(0, y - 8, padL - 6, 16), UiTheme.TextMuted,
                                      TextFormatFlags.Right Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding)
            Next

            If n = 0 OrElse maxV = 0 Then
                TextRenderer.DrawText(g, Tr("No traffic recorded yet"), _fSmall, plot, UiTheme.TextMuted,
                                      TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
                Return
            End If

            Dim downColor As Color = UiTheme.Accent
            Dim upColor As Color = UiTheme.Green

            If _bars Then
                Dim slot As Double = plot.Width / n
                Dim barW As Integer = Math.Max(2, CInt(slot * 0.6))
                For i As Integer = 0 To n - 1
                    Dim x As Integer = plot.Left + CInt(i * slot + (slot - barW) / 2)
                    Dim hDown As Integer = CInt(plot.Height * _down(i) / scale)
                    Dim hUp As Integer = CInt(plot.Height * _up(i) / scale)
                    Using b As New SolidBrush(downColor)
                        g.FillRectangle(b, x, plot.Bottom - hDown, barW, hDown)
                    End Using
                    Using b As New SolidBrush(upColor)
                        g.FillRectangle(b, x, plot.Bottom - hDown - hUp, barW, hUp)
                    End Using
                Next
            ElseIf n >= 2 Then
                Dim ptsDown(n - 1) As PointF
                Dim ptsUp(n - 1) As PointF
                For i As Integer = 0 To n - 1
                    Dim x As Single = plot.Left + CSng(plot.Width * i / (n - 1))
                    ptsDown(i) = New PointF(x, plot.Bottom - CSng(plot.Height * _down(i) / scale))
                    ptsUp(i) = New PointF(x, plot.Bottom - CSng(plot.Height * _up(i) / scale))
                Next
                Dim area(n + 1) As PointF
                area(0) = New PointF(plot.Left, plot.Bottom)
                For i As Integer = 0 To n - 1
                    area(i + 1) = ptsDown(i)
                Next
                area(n + 1) = New PointF(plot.Right, plot.Bottom)
                Using b As New SolidBrush(Color.FromArgb(55, downColor))
                    g.FillPolygon(b, area)
                End Using
                Using pen As New Pen(downColor, 2.0F)
                    g.DrawLines(pen, ptsDown)
                End Using
                Using pen As New Pen(upColor, 2.0F)
                    g.DrawLines(pen, ptsUp)
                End Using
            End If

            ' x labels
            Dim step_ As Integer = Math.Max(1, n \ 6)
            For i As Integer = 0 To n - 1 Step step_
                If i >= _labels.Length Then Exit For
                Dim cx As Single = If(_bars, plot.Left + CSng(plot.Width * (i + 0.5) / n), If(n > 1, plot.Left + CSng(plot.Width * i / (n - 1)), plot.Left))
                TextRenderer.DrawText(g, _labels(i), _fSmall, New Rectangle(CInt(cx) - 40, plot.Bottom + 4, 80, 18), UiTheme.TextMuted,
                                      TextFormatFlags.HorizontalCenter Or TextFormatFlags.NoPadding)
            Next
        End Sub

        Private Sub DrawLegend(g As Graphics)
            Dim x As Integer = Width - UiTheme.Px(Me, 190)
            Dim y As Integer = UiTheme.Px(Me, 14)
            Dim s As Integer = UiTheme.Px(Me, 10)
            Using b As New SolidBrush(UiTheme.Accent)
                g.FillRectangle(b, x, y, s, s)
            End Using
            TextRenderer.DrawText(g, "Download", _fSmall, New Point(x + s + 4, y - 3), UiTheme.TextMuted)
            Using b As New SolidBrush(UiTheme.Green)
                g.FillRectangle(b, x + UiTheme.Px(Me, 92), y, s, s)
            End Using
            TextRenderer.DrawText(g, "Upload", _fSmall, New Point(x + UiTheme.Px(Me, 92) + s + 4, y - 3), UiTheme.TextMuted)
        End Sub
    End Class
End Namespace
