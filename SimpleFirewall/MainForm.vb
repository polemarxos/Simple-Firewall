Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports System.Linq
Imports System.Media
Imports System.Threading.Tasks
Imports System.Windows.Forms

Namespace SimpleFirewall

    Public Class MainForm
        Inherits Form

        Private ReadOnly _fw As New FirewallManager()
        Private ReadOnly _monitor As New ConnectionMonitor()
        Private ReadOnly _settings As AppSettings = AppSettings.Load()
        Private ReadOnly _usage As New UsageTracker()

        ' rule data
        Private _rules As New List(Of RuleInfo)
        Private _entries As New List(Of AppEntry)
        Private _flat As New List(Of AppEntry)
        Private ReadOnly _expandedGroups As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Private _sortCol As Integer = 0
        Private _sortAsc As Boolean = True
        Private _flash As String = ""

        ' popup queue state
        Private ReadOnly _pending As New HashSet(Of String)
        Private ReadOnly _ignored As New HashSet(Of String)
        Private _known As New HashSet(Of String)
        Private _toast As ToastForm
        Private ReadOnly _exeGuard As New ExeGuard()
        Private ReadOnly _selfPath As String = Environment.ProcessPath
        Private ReadOnly _selfPid As Integer = Environment.ProcessId
        Private _selfBlocked As Boolean          ' set when this exe failed the self check or another process used its path
        Private ReadOnly _burst As New List(Of ConnectionInfo)
        Private ReadOnly _burstTimer As New System.Windows.Forms.Timer() With {.Interval = 1500}
        Private ReadOnly _autoNames As New List(Of String)
        Private ReadOnly _autoTimer As New System.Windows.Forms.Timer() With {.Interval = 4000}
        Private ReadOnly _updateFlash As New System.Windows.Forms.Timer() With {.Interval = 500}
        Private _updateFlashTicks As Integer

        ' strict mode state
        Private _strictActive As Boolean
        Private _prevOutbound As Integer()
        Private _lastMode As Integer = 0
        Private _changingMode As Boolean
        Private _restoringMode As Boolean

        Private _exiting As Boolean
        Private ReadOnly _fwWatcher As New FirewallWatcher()
        Private ReadOnly _alerts As New List(Of String)
        Private ReadOnly _alertTimer As New System.Windows.Forms.Timer() With {.Interval = 2500}
        Private _alertNeedsRefresh As Boolean
        Private _updating As Boolean
        Private _updateBusy As Boolean
        Private _installing As Boolean
        Private _update As UpdateInfo
        Private ReadOnly _updateTimer As New System.Windows.Forms.Timer() With {.Interval = 20000}
        Private ReadOnly lblUpdate As New ToolStripStatusLabel()
        Private _startHidden As Boolean
        Private ReadOnly _tray As New NotifyIcon()
        Private ReadOnly _expireTimer As New System.Windows.Forms.Timer() With {.Interval = 30000}

        ' pages
        Private ReadOnly _nav As New NavBar()
        Private ReadOnly _pageRules As New Panel()
        Private ReadOnly _connections As New ConnectionsPage()
        Private ReadOnly _usagePage As New UsagePage()
        Private ReadOnly _lanPage As New LanPage()

        ' header
        Private ReadOnly pillStatus As New PillLabel()
        Private ReadOnly btnFwToggle As New Button()
        Private ReadOnly btnSettings As New Button()
        Private ReadOnly btnAbout As New Button()
        ' popup mode
        Private ReadOnly cboMode As New ComboBox()
        ' filters
        Private ReadOnly txtSearch As New TextBox()
        Private ReadOnly cboDirFilter As New ComboBox()
        Private ReadOnly cboActFilter As New ComboBox()
        Private ReadOnly chkAll As New CheckBox()
        Private ReadOnly btnAddRule As New Button()
        ' list + actions
        Private ReadOnly lv As New BufferedListView()
        Private _iconRepaint As Integer
        Private ReadOnly btnAllowSel As New Button()
        Private ReadOnly btnBlockSel As New Button()
        Private ReadOnly btnToggleSel As New Button()
        Private ReadOnly btnDelete As New Button()
        Private ReadOnly btnCleanup As New Button()
        Private ReadOnly btnImport As New Button()
        Private ReadOnly btnExport As New Button()
        Private ReadOnly btnBackups As New Button()
        Private ReadOnly btnRefresh As New Button()
        ' status bar
        Private ReadOnly lblCount As New ToolStripStatusLabel()
        Private ReadOnly lblModeStatus As New ToolStripStatusLabel()

        Public Sub New(Optional startHidden As Boolean = False)
            _startHidden = startHidden
            UiTheme.SetMode(CType(_settings.Theme, ThemeMode))

            AutoScaleDimensions = New SizeF(96.0F, 96.0F)
            AutoScaleMode = AutoScaleMode.Dpi
            Text = Tr("Simple Firewall")
            Icon = UiTheme.AppIcon()
            Font = New Font("Segoe UI", 9.0F)
            Width = 1180
            Height = 760
            MinimumSize = New Size(1100, 600)        ' room for the filters and both buttons on the right
            StartPosition = FormStartPosition.CenterScreen
            KeyPreview = True

            BuildUi()
            BuildTray()
            ' Simple Firewall's own exe is never listed and only allowed by its hidden rule (not for "dotnet run" builds)
            If Not Updater.IsDevBuild() Then FirewallManager.OwnExe = _selfPath
            AddHandler _monitor.ConnectionSeen, AddressOf OnConnectionSeen
            AddHandler _monitor.ConnectionLogged, Sub(s, info)
                                                      _connections.AddEntry(info)
                                                      If String.Equals(info.Path, _selfPath, StringComparison.OrdinalIgnoreCase) Then
                                                          ' only this running app may use its own exe's network access
                                                          If info.Pid <> 0 AndAlso info.Pid <> _selfPid Then OnSelfPathMisused(info.Pid)
                                                      Else
                                                          _exeGuard.Observe(info.Path)  ' allowed program replaced?
                                                      End If
                                                  End Sub
            AddHandler _exeGuard.Changed, AddressOf OnExeChanged
            _exeGuard.AskForUnsigned = _settings.AskWhenUnsignedAppChanges
            AddHandler _connections.RuleRequested, AddressOf OnRuleRequested
            AddHandler _connections.MonitoringToggleRequested, AddressOf OnMonitoringToggle
            AddHandler KeyDown, AddressOf OnFormKeyDown
            AddHandler _expireTimer.Tick, AddressOf OnExpireTick
            AddHandler _burstTimer.Tick, AddressOf OnBurstTimer
            AddHandler _autoTimer.Tick, AddressOf OnAutoTimer
            AddHandler _updateTimer.Tick, AddressOf OnUpdateTick
            AddHandler _fwWatcher.Changed, AddressOf OnFirewallChanged
            AddHandler _alertTimer.Tick, AddressOf OnAlertTimer
            InitLan()
            ' icons are read in the background: repaint the lists once a batch is in
            IconCache.Loaded = Sub()
                                   If Interlocked.Exchange(_iconRepaint, 1) = 1 Then Return
                                   Try
                                       If IsDisposed OrElse Not IsHandleCreated Then Return
                                       BeginInvoke(Sub()
                                                       Interlocked.Exchange(_iconRepaint, 0)
                                                       If Not Visible OrElse WindowState = FormWindowState.Minimized Then Return
                                                       lv.Invalidate()
                                                       _connections.Invalidate(True)
                                                       _usagePage.Invalidate(True)
                                                   End Sub)
                                   Catch ex As InvalidOperationException
                                       Interlocked.Exchange(_iconRepaint, 0)
                                   End Try
                               End Sub

            ApplyTheme()

            ' temporary rules from the last session ("until Simple Firewall closes") are gone now
            Try
                _fw.RemoveExpired(True, True)
            Catch ex As Exception
                Log.Write("Cleaning up temporary rules failed", ex)
            End Try
            RuleBackups.DailyIfDue(_fw)
            EnsureSelfRule()
            StartSelfCheck(15000)

            ' the guard service (lockdown and/or the watchdog): make sure it is installed and running, then watch it
            ApplyGuardSettings()
            WatchGuardService()
            SettingsGuard.StartWatching(AddressOf OnSettingsTampered)
            AddHandler Microsoft.Win32.SystemEvents.SessionEnding, Sub() _sessionEnding = True

            RefreshAll()
            RestorePopupMode()
            UpdateMonitorState()
            UpdateModeStatus()
            If _settings.TrackUsage Then _usage.Start()
            UpdateUsagePage()
            _expireTimer.Start()
            StartFirewallWatcher()
            If _settings.AutoCheckUpdates Then _updateTimer.Start()      ' first check 20 seconds after startup
            ShowWatchdogNotice()
            RefreshIconCacheOnce()
            If Updater.TakeUpdateFailure() Then
                ' shown a moment later, when the window / tray icon is up
                Dim t As New System.Windows.Forms.Timer() With {.Interval = 3000}
                AddHandler t.Tick, Sub()
                                       t.Stop()
                                       t.Dispose()
                                       ShowProblem(Tr("The last update could not be installed because SimpleFirewall.exe was in use (for example by an antivirus scan). You are still on version {0}. Please try the update again.",
                                                      Updater.CurrentVersion().ToString(3)))
                                   End Sub
                t.Start()
            End If
        End Sub

        ' =====================================================================
        '  UI construction
        ' =====================================================================

        Private Sub BuildUi()
            BuildRulesPage()

            _connections.Visible = False
            _usagePage.Visible = False
            _lanPage.Visible = False

            ' ---------- Status bar ----------
            Dim ss As New ClickThroughStatusStrip() With {.SizingGrip = False}
            lblCount.Text = ""
            ' update notice: a bold orange badge that flashes for a few seconds, so it can't be missed
            lblUpdate.Visible = False
            lblUpdate.Font = New Font("Segoe UI Semibold", 9.0F)
            lblUpdate.Padding = New Padding(8, 0, 8, 0)
            lblUpdate.Margin = New Padding(4, 2, 4, 2)
            AddHandler lblUpdate.Click, AddressOf OnUpdateLabelClick
            AddHandler lblUpdate.MouseEnter, Sub() ss.Cursor = Cursors.Hand
            AddHandler lblUpdate.MouseLeave, Sub() ss.Cursor = Cursors.Default
            AddHandler _updateFlash.Tick, AddressOf OnUpdateFlash
            StyleUpdateLabel(True)
            ss.Items.AddRange({lblCount, New ToolStripStatusLabel() With {.Spring = True}, lblUpdate, lblModeStatus})

            ' ---------- Nav ----------
            _nav.SetItems(Tr("Rules"), Tr("Connections"), Tr("Data usage"), Tr("LAN"))
            AddHandler _nav.SelectedChanged, Sub() ShowPage(_nav.SelectedIndex)

            ' ---------- Header ----------
            Dim pnlHeader As New Panel() With {.Dock = DockStyle.Top, .Height = 80, .Tag = "header"}
            Dim lblTitle As New Label() With {
                .Text = Tr("Simple Firewall"), .ForeColor = Color.White, .Font = New Font("Segoe UI Semibold", 18.0F),
                .AutoSize = True, .Location = New Point(20, 10), .BackColor = Color.Transparent, .Tag = "keep"
            }
            Dim lblSub As New Label() With {
                .Text = Tr("Application firewall for Windows 11"), .ForeColor = Color.FromArgb(156, 163, 175),
                .AutoSize = True, .Location = New Point(23, 48), .BackColor = Color.Transparent, .Tag = "keep"
            }
            Dim pnlRight As New FlowLayoutPanel() With {
                .Dock = DockStyle.Right, .AutoSize = True, .WrapContents = False,
                .Padding = New Padding(0, 24, 20, 0), .BackColor = Color.Transparent, .Tag = "keep"
            }
            pillStatus.Size = New Size(170, 32)
            pillStatus.Margin = New Padding(0, 0, 12, 0)
            btnFwToggle.Width = 150
            UiTheme.StyleButton(btnFwToggle, ButtonKind.Header)
            btnFwToggle.Height = 32
            btnFwToggle.Margin = New Padding(0)
            AddHandler btnFwToggle.Click, AddressOf OnToggleFirewall
            btnSettings.Text = Tr("Settings")
            btnSettings.Width = 100
            UiTheme.StyleButton(btnSettings, ButtonKind.Header)
            btnSettings.Height = 32
            btnSettings.Margin = New Padding(8, 0, 0, 0)
            AddHandler btnSettings.Click, AddressOf OnSettings
            btnAbout.Text = Tr("About")
            btnAbout.Width = 80
            UiTheme.StyleButton(btnAbout, ButtonKind.Header)
            btnAbout.Height = 32
            btnAbout.Margin = New Padding(8, 0, 0, 0)
            AddHandler btnAbout.Click, Sub() ShowAbout()
            pnlRight.Controls.AddRange({pillStatus, btnFwToggle, btnSettings, btnAbout})
            pnlHeader.Controls.AddRange({pnlRight, lblTitle, lblSub})

            ' Dock order: Fill pages first, outermost (top/bottom) last
            Controls.Add(_pageRules)
            Controls.Add(_connections)
            Controls.Add(_usagePage)
            Controls.Add(_lanPage)
            Controls.Add(ss)
            Controls.Add(_nav)
            Controls.Add(pnlHeader)
        End Sub

        Private Sub BuildRulesPage()
            _pageRules.Dock = DockStyle.Fill

            ' ---------- Rule list ----------
            Dim pnlContent As New Panel() With {.Dock = DockStyle.Fill, .Padding = New Padding(20, 0, 20, 8)}
            lv.Dock = DockStyle.Fill
            lv.View = View.Details
            lv.FullRowSelect = True
            lv.MultiSelect = True
            lv.HideSelection = False
            lv.BorderStyle = BorderStyle.FixedSingle
            lv.OwnerDraw = True
            lv.SmallImageList = New ImageList() With {.ImageSize = New Size(1, UiTheme.Px(Me, 38))}
            lv.Columns.Add(Tr("Application"), 280)
            lv.Columns.Add(Tr("Path"), 340)
            lv.Columns.Add(Tr("Incoming"), 100)
            lv.Columns.Add(Tr("Outgoing"), 100)
            lv.Columns.Add(Tr("Status"), 100)
            lv.Columns.Add(Tr("Expires"), 100)
            AddHandler lv.DrawColumnHeader, Sub(s, e) ListPainter.DrawHeader(e, _sortCol, _sortAsc)
            AddHandler lv.DrawItem, Sub(s, e)
                                    End Sub
            AddHandler lv.DrawSubItem, AddressOf OnDrawSubItem
            AddHandler lv.ColumnClick, AddressOf OnColumnClick
            AddHandler lv.SizeChanged, Sub() FitPathColumn()
            AddHandler lv.MouseDown, AddressOf OnListMouseDown
            AddHandler lv.MouseDoubleClick, AddressOf OnListDoubleClick
            AddHandler lv.KeyDown, Sub(s, e)
                                       If e.KeyCode = Keys.Delete Then OnDelete(Nothing, EventArgs.Empty)
                                   End Sub
            lv.ContextMenuStrip = BuildContextMenu()
            pnlContent.Controls.Add(lv)

            ' ---------- Bottom action bar ----------
            Dim pnlActions As New Panel() With {.Dock = DockStyle.Bottom, .Height = 62}
            Dim flow As New FlowLayoutPanel() With {.Dock = DockStyle.Fill, .Padding = New Padding(20, 12, 0, 0), .WrapContents = False}
            btnAllowSel.Text = Tr("Allow selected")
            btnAllowSel.Width = 130
            UiTheme.StyleButton(btnAllowSel, ButtonKind.Success)
            btnBlockSel.Text = Tr("Block selected")
            btnBlockSel.Width = 130
            UiTheme.StyleButton(btnBlockSel, ButtonKind.Danger)
            btnToggleSel.Text = Tr("Enable / Disable")
            btnToggleSel.Width = 130
            UiTheme.StyleButton(btnToggleSel, ButtonKind.Neutral)
            btnDelete.Text = Tr("Delete")
            btnDelete.Width = 90
            UiTheme.StyleButton(btnDelete, ButtonKind.DangerOutline)
            AddHandler btnAllowSel.Click, Sub() SetActionForSelected(True)
            AddHandler btnBlockSel.Click, Sub() SetActionForSelected(False)
            AddHandler btnToggleSel.Click, AddressOf OnToggleRule
            AddHandler btnDelete.Click, AddressOf OnDelete
            btnCleanup.Text = Tr("Remove missing apps")
            btnCleanup.Width = 170
            UiTheme.StyleButton(btnCleanup, ButtonKind.Neutral)
            AddHandler btnCleanup.Click, AddressOf OnRemoveMissing
            flow.Controls.AddRange({btnAllowSel, btnBlockSel, btnToggleSel, btnDelete, btnCleanup})

            Dim flowRight As New FlowLayoutPanel() With {.Dock = DockStyle.Right, .AutoSize = True, .WrapContents = False, .Padding = New Padding(0, 12, 20, 0)}
            btnImport.Text = Tr("Import...")
            btnImport.Width = 100
            UiTheme.StyleButton(btnImport, ButtonKind.Neutral)
            btnExport.Text = Tr("Export...")
            btnExport.Width = 100
            UiTheme.StyleButton(btnExport, ButtonKind.Neutral)
            AddHandler btnImport.Click, AddressOf OnImport
            AddHandler btnExport.Click, AddressOf OnExport
            btnRefresh.Text = Tr("Refresh")
            btnRefresh.Width = 90
            UiTheme.StyleButton(btnRefresh, ButtonKind.Neutral)
            AddHandler btnRefresh.Click, Sub() RefreshFromWindows()
            btnBackups.Text = Tr("Backups...")
            btnBackups.Width = 100
            UiTheme.StyleButton(btnBackups, ButtonKind.Neutral)
            AddHandler btnBackups.Click, AddressOf OnBackups
            flowRight.Controls.AddRange({btnRefresh, btnBackups, btnImport, btnExport})
            pnlActions.Controls.Add(flow)
            pnlActions.Controls.Add(flowRight)

            ' ---------- Filter bar ----------
            Dim pnlFilters As New Panel() With {.Dock = DockStyle.Top, .Height = 58}
            txtSearch.PlaceholderText = Tr("Search applications or paths...")
            txtSearch.Location = New Point(20, 17)
            txtSearch.Width = 270
            AddHandler txtSearch.TextChanged, Sub() ApplyFilter()
            cboDirFilter.DropDownStyle = ComboBoxStyle.DropDownList
            cboDirFilter.Items.AddRange({Tr("All directions"), Tr("Incoming"), Tr("Outgoing")})
            cboDirFilter.SelectedIndex = 0
            cboDirFilter.Location = New Point(302, 17)
            cboDirFilter.Width = 140
            AddHandler cboDirFilter.SelectedIndexChanged, Sub() ApplyFilter()
            cboActFilter.DropDownStyle = ComboBoxStyle.DropDownList
            cboActFilter.Items.AddRange({Tr("All actions"), Tr("Allow"), Tr("Block")})
            cboActFilter.SelectedIndex = 0
            cboActFilter.Location = New Point(454, 17)
            cboActFilter.Width = 120
            AddHandler cboActFilter.SelectedIndexChanged, Sub() ApplyFilter()
            chkAll.Text = Tr("Include system rules")
            chkAll.AutoSize = True
            chkAll.Location = New Point(590, 19)
            AddHandler chkAll.CheckedChanged, Sub() LoadRules()

            Dim pnlAddHost As New Panel() With {.Dock = DockStyle.Right, .Width = 190, .Padding = New Padding(0, 11, 20, 11)}
            btnAddRule.Text = Tr("+  Add rule")
            btnAddRule.Dock = DockStyle.Fill
            UiTheme.StyleButton(btnAddRule, ButtonKind.Primary)
            AddHandler btnAddRule.Click, AddressOf OnAddRule
            pnlAddHost.Controls.Add(btnAddRule)
            ' "Block risky tools..." sits left of "+ Add rule" (the control added last docks outermost)
            Dim pnlRiskyHost As New Panel() With {.Dock = DockStyle.Right, .Width = 170, .Padding = New Padding(0, 11, 10, 11)}
            Dim btnRisky As New Button() With {.Text = Tr("Block risky tools..."), .Dock = DockStyle.Fill}
            UiTheme.StyleButton(btnRisky, ButtonKind.Neutral)
            AddHandler btnRisky.Click, AddressOf OnBlockRiskyTools
            pnlRiskyHost.Controls.Add(btnRisky)
            pnlFilters.Controls.AddRange({txtSearch, cboDirFilter, cboActFilter, chkAll, pnlRiskyHost, pnlAddHost})

            ' ---------- Popup-mode card ----------
            Dim pnlMode As New Panel() With {.Dock = DockStyle.Top, .Height = 66, .Tag = "card"}
            AddHandler pnlMode.Paint, Sub(s, e)
                                          Using pen As New Pen(UiTheme.Border)
                                              e.Graphics.DrawLine(pen, 0, pnlMode.Height - 1, pnlMode.Width, pnlMode.Height - 1)
                                          End Using
                                      End Sub
            Dim lblModeTitle As New Label() With {.Text = Tr("Connection popups"), .Font = New Font("Segoe UI Semibold", 10.0F), .AutoSize = True, .Location = New Point(20, 13)}
            Dim lblModeSub As New Label() With {.Text = Tr("Get asked before new apps connect"), .AutoSize = True, .Location = New Point(21, 36), .Tag = "muted"}
            cboMode.DropDownStyle = ComboBoxStyle.DropDownList
            cboMode.Items.AddRange({Tr("Notify  -  allow by default, ask about each new app"),
                                    Tr("Strict  -  block by default, ask about each new app")})
            cboMode.SelectedIndex = 0
            cboMode.Location = New Point(260, 20)
            cboMode.Width = 400
            AddHandler cboMode.SelectedIndexChanged, AddressOf OnModeChanged
            pnlMode.Controls.AddRange({lblModeTitle, lblModeSub, cboMode})

            _pageRules.Controls.Add(pnlContent)
            _pageRules.Controls.Add(pnlActions)
            _pageRules.Controls.Add(pnlFilters)
            _pageRules.Controls.Add(pnlMode)
        End Sub

        Private Function BuildContextMenu() As ContextMenuStrip
            Dim ctx As New ContextMenuStrip()
            ctx.Items.Add(Tr("Allow"), Nothing, Sub() SetActionForSelected(True))
            ctx.Items.Add(Tr("Block"), Nothing, Sub() SetActionForSelected(False))
            ctx.Items.Add(Tr("Switch Allow / Block"), Nothing, Sub() SwitchSelected())
            ctx.Items.Add(New ToolStripSeparator())
            ctx.Items.Add(Tr("Incoming: allow"), Nothing, Sub() SetDirection(True, True))
            ctx.Items.Add(Tr("Incoming: block"), Nothing, Sub() SetDirection(True, False))
            ctx.Items.Add(Tr("Outgoing: allow"), Nothing, Sub() SetDirection(False, True))
            ctx.Items.Add(Tr("Outgoing: block"), Nothing, Sub() SetDirection(False, False))
            ctx.Items.Add(New ToolStripSeparator())
            ctx.Items.Add(Tr("Allow for 1 hour"), Nothing, Sub() SetActionTemporary(True))
            ctx.Items.Add(Tr("Block for 1 hour"), Nothing, Sub() SetActionTemporary(False))
            ctx.Items.Add(Tr("Make permanent"), Nothing, Sub() MakePermanent())
            ctx.Items.Add(New ToolStripSeparator())
            ctx.Items.Add(Tr("Enable / Disable"), Nothing, Sub() OnToggleRule(Nothing, EventArgs.Empty))
            ctx.Items.Add(Tr("Open file location"), Nothing, Sub() OpenFileLocation())
            ctx.Items.Add(Tr("Copy path"), Nothing, Sub() CopyPath())
            ctx.Items.Add(New ToolStripSeparator())
            ctx.Items.Add(Tr("Delete"), Nothing, Sub() OnDelete(Nothing, EventArgs.Empty))
            AddHandler ctx.Opening, Sub(s, e)
                                        e.Cancel = (lv.SelectedItems.Count = 0)
                                    End Sub
            Return ctx
        End Function

        Private _trayFirewallItem As ToolStripMenuItem
        Private _trayPanicItem As ToolStripMenuItem
        Private _panic As Boolean

        Private Sub BuildTray()
            Dim menu As New ContextMenuStrip()
            menu.Items.Add(Tr("Open Simple Firewall"), Nothing, Sub() ShowMainWindow())
            _trayFirewallItem = New ToolStripMenuItem(Tr("Turn firewall off"), Nothing, Sub() OnToggleFirewall(Nothing, EventArgs.Empty))
            menu.Items.Add(_trayFirewallItem)
            _trayPanicItem = New ToolStripMenuItem(Tr("Block all internet now"), Nothing, Sub() TogglePanic())
            menu.Items.Add(_trayPanicItem)
            menu.Items.Add(New ToolStripSeparator())
            menu.Items.Add(Tr("Check for updates"), Nothing, Sub() CheckForUpdates(True))
            menu.Items.Add(Tr("About"), Nothing, Sub()
                                                 ShowMainWindow()
                                                 ShowAbout()
                                             End Sub)
            menu.Items.Add(Tr("Exit"), Nothing, Sub()
                                                _exiting = True
                                                Close()
                                            End Sub)
            _tray.Icon = UiTheme.TrayIcon()
            _tray.Text = Tr("Simple Firewall")
            _tray.ContextMenuStrip = menu
            _tray.Visible = True
            AddHandler _tray.DoubleClick, Sub() ShowMainWindow()
        End Sub

        Private _aboutOpen As Boolean
        Private Sub ShowAbout()
            If _aboutOpen Then Return
            _aboutOpen = True
            Try
                Using dlg As New AboutDialog()
                    dlg.ShowDialog(Me)
                End Using
            Finally
                _aboutOpen = False
            End Try
        End Sub

        Private Sub ShowMainWindow()
            Show()
            WindowState = FormWindowState.Normal
            Activate()
            StartUpdateFlash()
        End Sub

        ' ---- update badge in the status bar ----
        Private Sub StyleUpdateLabel(bright As Boolean)
            If bright Then
                lblUpdate.BackColor = Color.FromArgb(232, 89, 12)     ' orange, white text
                lblUpdate.ForeColor = Color.White
            Else
                lblUpdate.BackColor = Color.FromArgb(255, 196, 0)     ' yellow, black text
                lblUpdate.ForeColor = Color.Black
            End If
        End Sub

        ''' <summary>Flashes the update badge for about 15 seconds (when found and each time the window is opened), then it stays orange.</summary>
        Private Sub StartUpdateFlash()
            If Not lblUpdate.Visible Then Return
            _updateFlashTicks = 0
            _updateFlash.Start()
        End Sub

        Private Sub OnUpdateFlash(sender As Object, e As EventArgs)
            _updateFlashTicks += 1
            If _updateFlashTicks >= 30 OrElse Not lblUpdate.Visible OrElse Not Visible Then
                _updateFlash.Stop()
                StyleUpdateLabel(True)
                Return
            End If
            StyleUpdateLabel(_updateFlashTicks Mod 2 = 0)
        End Sub

        Private Sub ShowPage(index As Integer)
            _pageRules.Visible = (index = 0)
            _connections.Visible = (index = 1)
            _usagePage.Visible = (index = 2)
            _lanPage.Visible = (index = 3)
            If index = 2 Then _usagePage.RefreshData()
            If index = 3 Then RefreshLanPage()
        End Sub

        Private Sub ApplyTheme()
            UiTheme.SetMode(CType(_settings.Theme, ThemeMode))
            UiTheme.Apply(Me)
            UiTheme.ApplyMenu(lv.ContextMenuStrip)
            _lanPage.ApplyMenuTheme()
            UiTheme.ApplyMenu(_tray.ContextMenuStrip)
            _connections.ApplyMenuTheme()
            If Not _updateFlash.Enabled Then StyleUpdateLabel(True)   ' the theme resets status bar colors
            lv.Invalidate()
        End Sub

        ' =====================================================================
        '  LAN tab: the devices on this network
        ' =====================================================================

        Private _lanStore As LanStore
        Private _lanNet As LanNetworkInfo
        Private _lanRec As LanNetworkRecord
        Private _lanScanning As Boolean
        Private _lanCts As Threading.CancellationTokenSource
        Private _lanLastScan As DateTime?
        Private _lanNotPrivate As Boolean
        Private _lanNoNetwork As Boolean
        Private _lanScanAnyway As Boolean
        Private _lanBlocked As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Private _lanCheckingPorts As String = ""
        Private _lanSeenSinceSave As Boolean
        Private _lanNextScan As DateTime = DateTime.MaxValue
        Private ReadOnly _lanTimer As New System.Windows.Forms.Timer() With {.Interval = 15000}
        Private ReadOnly _lanNames As New Concurrent.ConcurrentDictionary(Of String, String)()
        Private Const LanScanMinutes As Integer = 10

        Private Sub InitLan()
            AddHandler _lanPage.WatchToggled, AddressOf OnLanWatchToggled
            AddHandler _lanPage.AlertsToggled, Sub(isOn)
                                                   _settings.LanAlertNewDevices = isOn
                                                   _settings.Save()
                                               End Sub
            AddHandler _lanPage.ScanRequested, Sub() StartLanScan()
            AddHandler _lanPage.RenameRequested, AddressOf OnLanRename
            AddHandler _lanPage.BlockRequested, AddressOf OnLanBlock
            AddHandler _lanPage.ForgetRequested, AddressOf OnLanForget
            AddHandler _lanPage.PortsRequested, AddressOf OnLanPorts
            AddHandler _lanPage.ScanAnywayToggled, AddressOf OnLanScanAnyway
            AddHandler _lanTimer.Tick, Sub() If _settings.LanWatchEnabled AndAlso DateTime.Now >= _lanNextScan Then StartLanScan()
            ' a new network (Wi-Fi changed, cable plugged in): scan it soon. Runs on a background thread: only sets a time.
            AddHandler Net.NetworkInformation.NetworkChange.NetworkAddressChanged,
                Sub() If _settings.LanWatchEnabled Then _lanNextScan = DateTime.Now.AddSeconds(15)
            HostResolver.LanNameFor = Function(ip)
                                          Dim n As String = Nothing
                                          Return If(_lanNames.TryGetValue(ip, n), n, Nothing)
                                      End Function
            _lanTimer.Start()
            If _settings.LanWatchEnabled Then _lanNextScan = DateTime.Now.AddSeconds(5)
            RefreshLanPage()
        End Sub

        Private Sub LoadLanStore()
            If _lanStore IsNot Nothing Then Return
            _lanStore = LanStore.Load()
            _lanBlocked = _fw.BlockedDevices()
        End Sub

        Private Sub OnLanWatchToggled(isOn As Boolean)
            _settings.LanWatchEnabled = isOn
            _settings.Save()
            If isOn Then
                Log.Write("LAN watch turned on")
                _lanNextScan = DateTime.Now
                StartLanScan()
            Else
                Log.Write("LAN watch turned off")
                _lanCts?.Cancel()
                _lanNextScan = DateTime.MaxValue
                If _lanSeenSinceSave AndAlso _lanStore IsNot Nothing Then _lanStore.Save()
                _lanSeenSinceSave = False
                _lanNames.Clear()
            End If
            RefreshLanPage()
        End Sub

        ''' <summary>One scan of the current network (only if it's set to Private in Windows).</summary>
        Private Async Sub StartLanScan()
            If _lanScanning OrElse Not _settings.LanWatchEnabled Then Return
            _lanScanning = True
            _lanNextScan = DateTime.Now.AddMinutes(LanScanMinutes)
            RefreshLanPage()
            Try
                LoadLanStore()
                Dim net = Await Task.Run(Function() LanScanner.CurrentNetwork())
                _lanNoNetwork = (net Is Nothing)
                If net Is Nothing Then
                    _lanNet = Nothing
                    _lanRec = Nothing
                    Return
                End If
                Dim profile = Await Task.Run(Function() LanScanner.NetworkProfile(net))
                Dim netName As String = If(profile.Name <> "", profile.Name, net.AdapterName)
                _lanNet = net
                _lanRec = _lanStore.GetNetwork(net.Key, netName)
                _lanNotPrivate = (profile.Category <> 1)
                _lanScanAnyway = _lanNotPrivate AndAlso _settings.LanScanAnyway.Contains(net.Key)
                If _lanNotPrivate AndAlso Not _lanScanAnyway Then
                    Log.Write($"LAN: network {netName} is not Private in Windows (category {profile.Category}), not scanned")
                    Return
                End If

                _lanCts = New Threading.CancellationTokenSource()
                Dim scanned = Await LanScanner.ScanAsync(net, _lanRec.Devices, _lanCts.Token)
                If Not _settings.LanWatchEnabled Then Return
                Dim res = LanWatch.Merge(_lanRec, scanned, DateTime.Now)
                _lanLastScan = DateTime.Now

                ' a blocked device got a new address from the router: its rules follow it
                For Each d In _lanRec.Devices
                    Dim blockedIp As String = Nothing
                    If d.Online AndAlso _lanBlocked.TryGetValue(d.Mac, blockedIp) AndAlso blockedIp <> d.Ip AndAlso d.Ip <> "" Then
                        _fw.MoveDeviceBlock(d.Mac, d.Ip)
                        _lanBlocked(d.Mac) = d.Ip
                        Log.Write("Blocked device " & d.Mac & " moved from " & blockedIp & " to " & d.Ip & ": rules updated")
                    End If
                Next

                If res.Changed Then
                    _lanStore.Save()
                    _lanSeenSinceSave = False
                Else
                    _lanSeenSinceSave = True                 ' "last seen" only: saved when the app closes
                End If
                UpdateLanNames()
                If res.NewDevices.Count > 0 Then ReportNewDevices(res.NewDevices)
            Catch ex As OperationCanceledException
            Catch ex As Exception
                Log.Write("LAN scan failed", ex)
            Finally
                _lanScanning = False
                RefreshLanPage()
            End Try
        End Sub

        Private Sub UpdateLanNames()
            _lanNames.Clear()
            If _lanRec Is Nothing OrElse Not _settings.LanWatchEnabled Then Return
            For Each d In _lanRec.Devices
                If d.Online AndAlso d.Ip <> "" AndAlso Not d.IsThisPc Then _lanNames(d.Ip) = d.DisplayName
            Next
        End Sub

        Private Sub ReportNewDevices(devices As List(Of LanDevice))
            For Each d In devices
                Log.Write($"New device on the network: {d.DisplayName} ({d.Ip}, {d.Mac}{If(d.Vendor <> "", ", " & d.Vendor, "")})")
            Next
            If Not _settings.LanAlertNewDevices Then Return
            Dim text As String
            If devices.Count = 1 Then
                text = Tr("New device on your network: {0} ({1}). See the LAN tab.", devices(0).DisplayName, devices(0).Ip)
            Else
                text = Tr("{0} new devices on your network: {1}. See the LAN tab.", devices.Count,
                          String.Join(", ", devices.Take(3).Select(Function(d) d.DisplayName)) & If(devices.Count > 3, "...", ""))
            End If
            NativeTray.ShowBalloon(_tray, Tr("Simple Firewall - LAN"), text, True)
        End Sub

        Private Sub RefreshLanPage()
            If _lanNet IsNot Nothing AndAlso _lanRec IsNot Nothing Then
                For Each d In _lanRec.Devices
                    d.IsRouter = (_lanNet.Gateway IsNot Nothing AndAlso d.Ip = _lanNet.Gateway.ToString())
                    d.IsThisPc = String.Equals(d.Mac, _lanNet.LocalMac, StringComparison.OrdinalIgnoreCase)
                    If d.IsRouter OrElse d.IsThisPc Then d.Kind = LanWatch.GuessKind(d)
                Next
            End If
            _lanPage.SetState(New LanPageState With {
                .WatchOn = _settings.LanWatchEnabled, .AlertsOn = _settings.LanAlertNewDevices, .Scanning = _lanScanning,
                .NoNetwork = _lanNoNetwork, .NotPrivate = _lanNotPrivate,
                .NetworkName = If(_lanRec?.Name, ""), .Cidr = If(_lanNet?.Cidr, ""), .LastScan = _lanLastScan,
                .Devices = If(_lanRec Is Nothing, New List(Of LanDevice)(), New List(Of LanDevice)(_lanRec.Devices)),
                .Blocked = New Dictionary(Of String, String)(_lanBlocked, StringComparer.OrdinalIgnoreCase),
                .CheckingPortsMac = _lanCheckingPorts, .ScanAnyway = _lanScanAnyway})
        End Sub

        ''' <summary>A network that Windows has as Public, which you said is yours: scan it anyway (remembered by router).</summary>
        Private Sub OnLanScanAnyway(scan As Boolean)
            If _lanNet Is Nothing OrElse _lanNet.Key = "" Then Return
            Dim netName As String = If(_lanRec?.Name, "")
            If scan Then
                If Not _settings.LanScanAnyway.Contains(_lanNet.Key) Then _settings.LanScanAnyway.Add(_lanNet.Key)
                Log.Write($"LAN: scanning ""{netName}"" although it is not Private (your choice)")
            Else
                _settings.LanScanAnyway.Remove(_lanNet.Key)
                _lanScanAnyway = False
                Log.Write($"LAN: stopped scanning ""{netName}""")
            End If
            _settings.Save()
            RefreshLanPage()
            If scan Then StartLanScan()
        End Sub

        Private Sub OnLanRename(d As LanDevice, name As String)
            d.CustomName = name
            _lanStore?.Save()
            UpdateLanNames()
            RefreshLanPage()
        End Sub

        Private Sub OnLanBlock(d As LanDevice, block As Boolean)
            Try
                If block Then
                    _fw.BlockDevice(d.Mac, d.Ip, d.DisplayName)
                    _lanBlocked(d.Mac) = d.Ip
                    Log.Write($"Blocked device {d.DisplayName} ({d.Ip}, {d.Mac}) from this PC")
                    _flash = Tr("{0} is blocked from this PC", d.DisplayName)
                Else
                    _fw.UnblockDevice(d.Mac)
                    _lanBlocked.Remove(d.Mac)
                    Log.Write($"Unblocked device {d.DisplayName} ({d.Ip}, {d.Mac})")
                    _flash = Tr("{0} is no longer blocked", d.DisplayName)
                End If
            Catch ex As Exception
                Log.Write("Could not change the block of " & d.Mac, ex)
                ShowProblem(Tr("Could not change the device rule: {0}", ex.Message))
            End Try
            RefreshLanPage()
        End Sub

        Private Sub OnLanForget(d As LanDevice)
            If _lanBlocked.ContainsKey(d.Mac) Then OnLanBlock(d, False)
            _lanRec?.Devices.Remove(d)
            _lanStore?.Save()
            UpdateLanNames()
            RefreshLanPage()
        End Sub

        Private Async Sub OnLanPorts(d As LanDevice)
            If _lanCheckingPorts <> "" OrElse d.Ip = "" Then Return
            _lanCheckingPorts = d.Mac
            RefreshLanPage()
            Try
                Using cts As New Threading.CancellationTokenSource(TimeSpan.FromSeconds(30))
                    d.OpenPorts = Await LanScanner.CheckPortsAsync(d.Ip, cts.Token)
                End Using
                d.PortsChecked = DateTime.Now
                d.Kind = LanWatch.GuessKind(d)
                _lanStore?.Save()
            Catch ex As Exception
                Log.Write("Service check failed for " & d.Ip, ex)
            Finally
                _lanCheckingPorts = ""
                RefreshLanPage()
            End Try
        End Sub

        Private Sub ShowProblem(message As String)
            If Visible Then
                MessageBox.Show(Me, message, Tr("Simple Firewall"), MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Else
                NativeTray.ShowBalloon(_tray, Tr("Simple Firewall"), message, True)
            End If
        End Sub

        Private Sub RefreshFromWindows()
            _fw.InvalidateCache()
            RefreshAll()
        End Sub

        ' a second instance broadcasts this message: bring the window forward
        Protected Overrides Sub WndProc(ByRef m As Message)
            If m.Msg = Program.ShowMeMessage Then
                ShowMainWindow()
                Return
            End If
            MyBase.WndProc(m)
        End Sub

        Private Sub OnFormKeyDown(sender As Object, e As KeyEventArgs)
            If e.KeyCode = Keys.F5 Then
                RefreshFromWindows()
                e.Handled = True
                Return
            End If
            If e.Control AndAlso e.KeyCode = Keys.F Then
                If _nav.SelectedIndex = 0 Then txtSearch.Focus()
                e.Handled = True
            End If
        End Sub

        ' Start minimised to the tray (used when launched at sign-in with --tray)
        Protected Overrides Sub SetVisibleCore(value As Boolean)
            If _startHidden AndAlso Not IsHandleCreated Then
                CreateHandle()   ' needed so BeginInvoke works while hidden
                _startHidden = False
                value = False
            End If
            MyBase.SetVisibleCore(value)
        End Sub

        Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
            If Not _exiting AndAlso e.CloseReason = CloseReason.UserClosing Then
                ' keep running in the tray so popups continue to work
                e.Cancel = True
                Hide()
                NativeTray.ShowBalloon(_tray, Tr("Simple Firewall"), Tr("Still running in the tray. Right-click the icon to exit."))
                Return
            End If

            If _exiting AndAlso Not _updating AndAlso e.CloseReason = CloseReason.UserClosing AndAlso _settings.BlockUntilStart Then
                If MessageBox.Show(Me, Tr("Lockdown is enabled: if you exit, ALL network traffic will be blocked until Simple Firewall is started again.") &
                                   vbCrLf & vbCrLf & Tr("Exit anyway?"), Tr("Exit Simple Firewall"),
                                   MessageBoxButtons.YesNo, MessageBoxIcon.Warning) <> DialogResult.Yes Then
                    _exiting = False
                    e.Cancel = True
                    Return
                End If
            End If

            ' closing on purpose (Exit, update, Windows shutting down): tell the watchdog not to restart us.
            ' Anything else (Task Manager, taskkill, a crash) leaves no note, so the guard starts the app again.
            If _exiting OrElse e.CloseReason = CloseReason.WindowsShutDown Then
                Try
                    IO.File.WriteAllText(GuardConfig.CleanExitMarker(), DateTime.Now.ToString("o"))
                Catch ex As Exception
                    Log.Write("Could not write the clean-exit note", ex)
                End Try
            End If

            Try
                _expireTimer.Stop()
                _alertTimer.Stop()
                _fwWatcher.Dispose()
                _updateTimer.Stop()
                _burstTimer.Stop()
                _autoTimer.Stop()
                If _toast IsNot Nothing AndAlso Not _toast.IsDisposed Then _toast.Close()
                _monitor.Dispose()
                RestoreOutbound()
                _connections.Shutdown()
                _usage.Dispose()
                _lanTimer.Stop()
                _lanCts?.Cancel()
                If _lanSeenSinceSave AndAlso _lanStore IsNot Nothing Then _lanStore.Save()     ' "last seen" times, once
                _exeGuard.Flush()
                _fw.RemoveExpired(True, True)   ' "until Simple Firewall closes" rules
            Catch ex As Exception
                Log.Write("Shutdown cleanup failed", ex)
            End Try

            ' lockdown: keep everything blocked while the app is not running (not while updating: the new version starts in seconds)
            If _settings.BlockUntilStart AndAlso Not _updating Then
                Try
                    _fw.SetLockdown(True)
                Catch
                End Try
            End If

            _tray.Visible = False
            _tray.Dispose()
            MyBase.OnFormClosing(e)
        End Sub

        ' =====================================================================
        '  Rules list drawing
        ' =====================================================================

        Private Sub FitPathColumn()
            Dim others As Integer = 0
            For i As Integer = 0 To lv.Columns.Count - 1
                If i <> 1 Then others += lv.Columns(i).Width
            Next
            lv.Columns(1).Width = Math.Max(160, lv.ClientSize.Width - others)
        End Sub

        Private Sub OnDrawSubItem(sender As Object, e As DrawListViewSubItemEventArgs)
            Dim g = e.Graphics
            Dim r = e.Bounds
            If e.ColumnIndex = 0 Then r = New Rectangle(r.X, r.Y, lv.Columns(0).Width, r.Height)

            Dim entry = TryCast(e.Item.Tag, AppEntry)
            ListPainter.DrawCellBack(g, r, e.Item.Selected, e.ItemIndex)
            If entry Is Nothing Then Return

            Dim state As String = entry.EnabledState()
            Dim fore As Color = If(state = "Disabled", UiTheme.TextMuted, UiTheme.TextPrimary)
            Select Case e.ColumnIndex
                Case 0
                    Dim x As Integer = r.X + 10 + If(entry.IsChild, UiTheme.Px(Me, 26), 0)
                    Dim chev As Integer = UiTheme.Px(Me, 20)
                    Dim sz As Integer = UiTheme.Px(Me, 22)
                    If entry.IsGroup Then
                        ListPainter.DrawCellText(g, If(entry.Expanded, ChrW(&H25BE), ChrW(&H25B8)).ToString(),
                                                 New Rectangle(x, r.Y, chev, r.Height), UiTheme.TextMuted, True, 0)
                    End If
                    Dim iconProgram As String = If(entry.IsGroup AndAlso entry.Children.Count > 0, entry.Children(0).Program, entry.Program)
                    g.DrawImage(IconCache.ForList(iconProgram, sz), x + chev, r.Y + (r.Height - sz) \ 2, sz, sz)
                    Dim title As String = If(entry.IsGroup, entry.Name & "  (" & entry.Children.Count & ")", entry.Name)
                    ListPainter.DrawCellText(g, title, r, fore, Not entry.IsChild, (x - r.X) + chev + sz + 8)
                Case 1
                    ListPainter.DrawCellText(g, entry.PathText, r, UiTheme.TextMuted)
                Case 2
                    DrawState(g, r, entry, True)
                Case 3
                    DrawState(g, r, entry, False)
                Case 4
                    Dim dot As Color = If(state = "Enabled", UiTheme.Green, If(state = "Mixed", UiTheme.Warn, Color.FromArgb(156, 163, 175)))
                    ListPainter.DrawDotText(Me, g, r, Tr(state), dot, fore)
                Case 5
                    Dim t As String = entry.ExpiresText()
                    ListPainter.DrawCellText(g, t, r, If(t = "-", UiTheme.TextMuted, fore))
            End Select
        End Sub

        ' one badge per direction: Allow / Block / Mixed (several rules that disagree) / a dash when there is no rule
        Private Sub DrawState(g As Graphics, r As Rectangle, entry As AppEntry, inbound As Boolean)
            Dim st As String = entry.State(inbound)
            If st = "" Then
                ListPainter.DrawCellText(g, ChrW(&H2014).ToString(), r, UiTheme.TextMuted)
            ElseIf entry.AllDisabled(inbound) Then
                ListPainter.DrawBadge(Me, g, r, st, UiTheme.HeaderBg, UiTheme.TextMuted)
            ElseIf st = "Allow" Then
                ListPainter.DrawBadge(Me, g, r, Tr("Allow"), UiTheme.AllowBadgeBack, UiTheme.AllowBadgeFore)
            ElseIf st = "Block" Then
                ListPainter.DrawBadge(Me, g, r, Tr("Block"), UiTheme.BlockBadgeBack, UiTheme.BlockBadgeFore)
            Else
                ListPainter.DrawBadge(Me, g, r, Tr("Mixed"), UiTheme.MixedBadgeBack, UiTheme.MixedBadgeFore)
            End If
        End Sub

        Private Sub OnColumnClick(sender As Object, e As ColumnClickEventArgs)
            If e.Column = _sortCol Then
                _sortAsc = Not _sortAsc
            Else
                _sortCol = e.Column
                _sortAsc = True
            End If
            ApplyFilter()
            lv.Invalidate()
        End Sub

        ' =====================================================================
        '  Data
        ' =====================================================================

        Private Sub RefreshAll()
            UpdateStatus()
            LoadRules()
            RefreshKnown()
        End Sub

        Private Sub RefreshKnown()
            Try
                _known = New HashSet(Of String)()
                Dim allowedPrograms As New List(Of String)
                For Each r In _fw.GetRules(False)
                    Dim k As String = r.KnownKey
                    If k <> "" Then _known.Add(k)
                    If r.IsOurs AndAlso r.Enabled AndAlso r.Action = "Allow" AndAlso r.Program <> "" Then allowedPrograms.Add(r.Program)
                Next
                _exeGuard.SetAllowed(allowedPrograms)
                ' what our rules should look like, used to undo changes by other programs (not taken while such a change waits)
                If Not _externalChange Then _expectedRules = FirewallManager.BuildExportFile(_fw.GetRules(False))
            Catch ex As Exception
                Log.Write("Could not read the known rules", ex)
            End Try
        End Sub

        ' ---------- panic: block all internet now ----------

        ' Uses the lockdown rules (block everything in and out). The switch is kept in the admin-only folder, so the
        ' block survives killing or restarting the app; the guard re-arms it while the app is not running.
        Private Sub TogglePanic()
            Try
                If GuardConfig.PanicOn() Then
                    GuardConfig.SetPanic(False)
                    _fw.SetLockdown(False)
                    Log.Write("Panic: internet restored")
                    NativeTray.ShowBalloon(_tray, Tr("Simple Firewall"), Tr("Internet restored."))
                Else
                    GuardConfig.SetPanic(True)
                    _fw.SetLockdown(True)
                    Log.Write("Panic: all internet blocked")
                    NativeTray.ShowBalloon(_tray, Tr("Simple Firewall"), Tr("All internet is blocked. Use Restore internet in the tray menu to undo."), True)
                End If
            Catch ex As Exception
                Log.Write("Panic button failed", ex)
                MessageBox.Show(If(Visible, Me, Nothing), ex.Message, Tr("Simple Firewall"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
            UpdateStatus()
        End Sub

        ' ---------- the app watches the guard service (no polling: Windows tells us when its process ends) ----------

        Private _guardProc As Process
        Private _sessionEnding As Boolean

        ''' <summary>Another program changed or deleted a settings file while the app runs (background thread).</summary>
        Private Sub OnSettingsTampered(name As String, restored As Boolean)
            Try
                BeginInvoke(Sub()
                                Dim what As String = SettingsGuard.FriendlyName(name)
                                Dim msg As String = If(restored,
                                    Tr("Another program changed or deleted {0}. Simple Firewall put it back.", what),
                                    Tr("Another program keeps changing {0}. Simple Firewall stopped putting it back. Scan your PC for malware.", what))
                                NativeTray.ShowBalloon(_tray, Tr("Simple Firewall"), msg, True)
                                _flash = msg
                            End Sub)
            Catch ex As InvalidOperationException
            End Try
        End Sub

        Private Sub WatchGuardService()
            If _guardProc IsNot Nothing OrElse Not (GuardConfig.LockdownEnabled() OrElse GuardConfig.WatchdogEnabled()) Then Return
            Dim pid As Integer = NativeTray.ServiceProcessId(GuardConfig.ServiceName)
            If pid = 0 Then Return
            Try
                Dim p As Process = Process.GetProcessById(pid)
                p.EnableRaisingEvents = True
                AddHandler p.Exited, Sub()
                                         Try
                                             If Not IsDisposed AndAlso IsHandleCreated Then BeginInvoke(Sub() HandleGuardServiceGone())
                                         Catch ex As InvalidOperationException
                                         End Try
                                     End Sub
                _guardProc = p
            Catch ex As Exception
                Log.Write("Could not watch the guard service", ex)
            End Try
        End Sub

        Private Sub HandleGuardServiceGone()
            _guardProc?.Dispose()
            _guardProc = Nothing
            If _exiting OrElse _sessionEnding OrElse Not (GuardConfig.LockdownEnabled() OrElse GuardConfig.WatchdogEnabled()) Then Return
            Dim gone As DateTime = DateTime.Now
            ' Windows restarts a crashed or killed service after 5 seconds; a service that was stopped stays stopped
            Dim t As New System.Windows.Forms.Timer() With {.Interval = 7000}
            AddHandler t.Tick, Sub()
                                   t.Stop()
                                   t.Dispose()
                                   If _exiting OrElse _sessionEnding Then Return
                                   If NativeTray.ServiceProcessId(GuardConfig.ServiceName) = 0 Then
                                       Try
                                           StartupManager.EnsureGuardInstalled()
                                       Catch ex As Exception
                                           Log.Write("Could not start the guard service again", ex)
                                       End Try
                                   End If
                                   Log.Write("SECURITY ALERT: the guard service was stopped or ended by another program; it was started again")
                                   ShowProblem(Tr("The Simple Firewall background service was stopped by another program at {0:HH:mm}. It was started again.", gone) &
                                               vbCrLf & vbCrLf & Tr("If you didn't do this yourself, something on this PC tried to switch off your protection."))
                                   WatchGuardService()
                               End Sub
            t.Start()
        End Sub

        ' Windows keeps old program icons in a cache (notifications, Start menu, taskbar). After an update - also of the
        ' standalone exe, which has no installer to do it - ask Windows once to refresh it, so a new icon appears.
        Private Sub RefreshIconCacheOnce()
            Dim v As String = Updater.CurrentVersion().ToString(3)
            If _settings.IconCacheRefreshedFor = v OrElse Updater.IsDevBuild() Then Return
            _settings.IconCacheRefreshedFor = v
            _settings.Save()
            Try
                Dim tool As String = SysPaths.System32("ie4uinit.exe")
                If IO.File.Exists(tool) Then
                    Process.Start(New ProcessStartInfo(tool, "-show") With {.UseShellExecute = False, .CreateNoWindow = True})?.Dispose()
                End If
            Catch ex As Exception
                Log.Write("Could not refresh the Windows icon cache", ex)
            End Try
        End Sub

        ' ---------- guard service: lockdown and watchdog ----------

        Private Sub ApplyGuardSettings()
            Try
                If _settings.BlockUntilStart AndAlso Not GuardConfig.LockdownEnabled() Then GuardConfig.SetLockdownEnabled(True)
                Dim wantWatchdog As Boolean = _settings.RestartIfClosed AndAlso Not Updater.IsDevBuild() AndAlso
                                              StartupManager.IsSafeLocation() AndAlso StartupManager.IsStartupEnabled()
                If wantWatchdog <> GuardConfig.WatchdogEnabled() Then
                    If wantWatchdog Then StartupManager.EnableWatchdog() Else StartupManager.DisableWatchdog()
                End If
                If _settings.BlockUntilStart OrElse wantWatchdog Then StartupManager.EnsureGuardInstalled()
            Catch ex As Exception
                Log.Write("Guard service check failed", ex)
            End Try
        End Sub

        ' The watchdog restarted us: something ended the app without Exit (Task Manager, taskkill, a crash). Say so.
        Private Sub ShowWatchdogNotice()
            Try
                IO.File.Delete(GuardConfig.CleanExitMarker())       ' we are running again: a later disappearance is not on purpose
            Catch
            End Try
            ' the guard writes its note right after starting us, so look a few seconds later
            Dim t As New System.Windows.Forms.Timer() With {.Interval = 5000}
            AddHandler t.Tick, Sub()
                                   t.Stop()
                                   t.Dispose()
                                   Dim times As String()
                                   Try
                                       Dim note As String = GuardConfig.RestartedMarker()
                                       If Not IO.File.Exists(note) Then Return
                                       times = IO.File.ReadAllLines(note).Where(Function(l) l.Trim() <> "").ToArray()
                                       IO.File.Delete(note)
                                   Catch ex As Exception
                                       Log.Write("Could not read the watchdog note", ex)
                                       Return
                                   End Try
                                   If times.Length = 0 Then Return
                                   Dim last As DateTime
                                   Dim whenText As String = If(DateTime.TryParse(times.Last(), Nothing, Globalization.DateTimeStyles.RoundtripKind, last),
                                                               Tr("{0:HH:mm} on {0:d MMM}", last), Tr("a moment ago"))
                                   Dim more As String = If(times.Length > 1, Tr(" (this happened {0} times)", times.Length), "")
                                   Log.Write($"SECURITY ALERT: Simple Firewall was closed without Exit and restarted by the guard{more}")
                                   ShowProblem(Tr("Simple Firewall was closed by another program (or crashed) at {0} and was started again{1}.", whenText, more) &
                                               vbCrLf & vbCrLf & Tr("If you didn't close it yourself, something on this PC tried to stop your firewall."))
                               End Sub
            t.Start()
        End Sub

        ' ---------- Simple Firewall's own internet access ----------

        ''' <summary>Simple Firewall always allows itself (hidden rule), unless this copy failed its checks.</summary>
        Private Sub EnsureSelfRule()
            If _selfBlocked OrElse Updater.IsDevBuild() Then Return     ' never allow dotnet.exe or a bin\ folder build
            Try
                _fw.EnsureSelfRule(_selfPath)
            Catch ex As Exception
                Log.Write("Could not create Simple Firewall's own rule", ex)
            End Try
        End Sub

        Private Sub StartSelfCheck(delayMs As Integer)
            Task.Run(Async Function()
                         Await Task.Delay(delayMs)
                         Dim r As SelfCheckResult = Await SelfCheck.RunAsync()
                         Try
                             If Not IsDisposed AndAlso IsHandleCreated Then BeginInvoke(Sub() AfterSelfCheck(r))
                         Catch ex As InvalidOperationException
                         End Try
                     End Function)
        End Sub

        Private Sub AfterSelfCheck(r As SelfCheckResult)
            Log.Write("Self check: " & SelfCheck.Result.ToString())      ' the log stays in English
            If r <> SelfCheckResult.Modified Then Return
            _selfBlocked = True
            Try
                _fw.RemoveSelfRule()
            Catch ex As Exception
                Log.Write("Could not remove Simple Firewall's own rule", ex)
            End Try
            Log.Write("SECURITY ALERT: this SimpleFirewall.exe does not match the official release " & Updater.CurrentVersion().ToString(3))
            ShowProblem(Tr("This copy of SimpleFirewall.exe is not the official version {0} published on GitHub (its SHA-256 is different). It may have been modified.", Updater.CurrentVersion().ToString(3)) &
                        vbCrLf & vbCrLf & Tr("Simple Firewall no longer allows itself to go online. Please download it again from {0}", Updater.ReleasesPage))
        End Sub

        Private _selfMisuseReported As Boolean

        Private Sub OnSelfPathMisused(pid As Integer)
            Try
                If IsDisposed OrElse Not IsHandleCreated Then Return
                BeginInvoke(Sub() HandleSelfPathMisused(pid))
            Catch ex As InvalidOperationException
            End Try
        End Sub

        ''' <summary>
        ''' A different process connected from SimpleFirewall.exe's own path. The app allows only one copy of itself and its
        ''' guard service never goes online, so the file there was probably replaced: stop allowing that path.
        ''' </summary>
        Private Sub HandleSelfPathMisused(pid As Integer)
            If _selfMisuseReported Then Return
            _selfMisuseReported = True
            _selfBlocked = True
            Try
                _fw.RemoveSelfRule()
            Catch ex As Exception
                Log.Write("Could not remove Simple Firewall's own rule", ex)
            End Try
            Log.Write($"SECURITY ALERT: process {pid} connected from Simple Firewall's own path {_selfPath}")
            ShowProblem(Tr("Another program (process {0}) ran from Simple Firewall's own file location and went online:", pid) & vbCrLf &
                        _selfPath & vbCrLf & vbCrLf &
                        Tr("Simple Firewall stopped allowing that file. Check the folder, scan your PC, and reinstall Simple Firewall from GitHub."))
        End Sub

        ' ---------- undo changes other programs make to our rules ----------

        Private _expectedRules As RuleExportFile
        Private _externalChange As Boolean

        ''' <summary>
        ''' Another program added, changed or deleted rules in our group: make our permanent rules exactly what they were
        ''' (a backup is taken first). Returns how many rules differed (0 = nothing to do or turned off).
        ''' </summary>
        Private Function HealRules() As Integer
            If Not _settings.SelfHealRules OrElse _expectedRules Is Nothing Then Return 0
            Try
                Dim current As RuleExportFile = FirewallManager.BuildExportFile(_fw.GetRules(False, True))
                Dim diff As Integer = FirewallManager.CountDifferences(_expectedRules, current)
                If diff = 0 Then Return 0
                RuleBackups.TryCreate(_fw, "self-heal")
                _fw.RemoveOurPermanentRules()
                Dim res As ImportResult = _fw.ImportData(_expectedRules)
                Log.Write($"Self-heal: {diff} rule(s) differed; restored {res.Added}, skipped {res.SkippedMissing}, failed {res.Failed}")
                Return diff
            Catch ex As Exception
                Log.Write("Self-heal failed", ex)
                Return 0
            End Try
        End Function

        ' ---------- an allowed program file was replaced ----------

        Private Sub OnExeChanged(sender As Object, c As ExeChange)
            Try
                If IsDisposed OrElse Not IsHandleCreated Then Return
                BeginInvoke(Sub() HandleExeChanged(c))
            Catch ex As InvalidOperationException
            End Try
        End Sub

        ''' <summary>Blocks the changed program (its Allow rules become Block) and asks whether to allow the new file.</summary>
        Private Sub HandleExeChanged(c As ExeChange)
            Dim name As String = Path.GetFileName(c.Path)
            Dim blocked As New List(Of Boolean)
            Try
                For Each r In _fw.GetRules(False, True)
                    If r.IsOurs AndAlso r.Action = "Allow" AndAlso r.Program.Equals(c.Path, StringComparison.OrdinalIgnoreCase) Then
                        _fw.ChangeAction(r, False)
                        Dim isIn As Boolean = (r.Direction = "Inbound")
                        If Not blocked.Contains(isIn) Then blocked.Add(isIn)
                    End If
                Next
            Catch ex As Exception
                Log.Write("Could not block the changed program " & c.Path, ex)
            End Try
            _flash = Tr("{0} changed ({1}) - blocked until you allow it", name, c.Reason)
            RefreshAll()

            ' one popup for the program: its answer applies to every direction that was blocked here
            Dim both As Boolean = blocked.Contains(True) AndAlso blocked.Contains(False)
            Dim info As New ConnectionInfo With {.Path = c.Path, .Inbound = (blocked.Count = 1 AndAlso blocked(0)), .Protocol = "",
                                                 .RemoteAddress = "", .RemotePort = "", .BlockedDirections = blocked,
                                                 .Note = If(both, Tr("Blocked (incoming and outgoing): this file {0}. Allow the new file?", c.Reason),
                                                            Tr("Blocked: this file {0}. Allow the new file?", c.Reason))}
            If blocked.Count > 0 Then
                Log.Write($"Blocked the changed program {c.Path} ({If(both, "incoming and outgoing", If(blocked(0), "incoming", "outgoing"))}) until you answer")
            End If
            If _pending.Contains(info.Key) Then Return
            _pending.Add(info.Key)
            UpdateTrayIcon()
            QueueForToast(info)
        End Sub

        Private Sub UpdateStatus()
            Try
                Dim isOn As Boolean = _fw.IsFirewallEnabled()
                _firewallOn = isOn
                _panic = GuardConfig.PanicOn()
                pillStatus.Text = If(_panic, Tr("Internet BLOCKED"), If(isOn, Tr("Firewall ON"), Tr("Firewall OFF")))
                pillStatus.PillColor = If(isOn AndAlso Not _panic, UiTheme.Green, UiTheme.Red)
                If _trayPanicItem IsNot Nothing Then _trayPanicItem.Text = If(_panic, Tr("Restore internet"), Tr("Block all internet now"))
                btnFwToggle.Text = If(isOn, Tr("Turn off"), Tr("Turn on"))
                If _trayFirewallItem IsNot Nothing Then _trayFirewallItem.Text = If(isOn, Tr("Turn firewall off"), Tr("Turn firewall on"))
            Catch
                pillStatus.Text = Tr("Unknown")
                pillStatus.PillColor = Color.Gray
            End Try
            UpdateTrayIcon()
        End Sub

        Private _firewallOn As Boolean = True
        Private _trayState As String = ""

        ''' <summary>Tray icon shows the state: grey with a red slash when the firewall is off, an amber dot while a popup waits, a green up arrow when an update is available.</summary>
        Private Sub UpdateTrayIcon()
            ' most important first: all internet blocked, firewall off, popup waiting, update available
            Dim state As String = If(_panic, "tray-blocked.ico", If(Not _firewallOn, "tray-off.ico",
                                  If(_pending.Count > 0, "tray-alert.ico", If(_update IsNot Nothing, "tray-update.ico", "app.ico"))))
            If state = _trayState Then Return
            _trayState = state
            _tray.Icon = UiTheme.TrayIcon(state)
        End Sub

        Private Sub UpdateModeStatus()
            Dim mode As String = If(cboMode.SelectedIndex = 1, Tr("strict mode"), Tr("notify mode"))
            lblModeStatus.Text = Tr("Popups: {0}   |   Lockdown: {1}", mode, If(_settings.BlockUntilStart, "on", "off"))
        End Sub

        Private Sub LoadRules()
            Try
                Cursor = Cursors.WaitCursor
                _rules = _fw.GetRules(chkAll.Checked)
            Catch ex As Exception
                MessageBox.Show(Me, ex.Message, Tr("Error loading rules"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                _rules = New List(Of RuleInfo)
            Finally
                Cursor = Cursors.Default
            End Try
            ApplyFilter()
        End Sub

        Private Function Matches(r As RuleInfo, query As String) As Boolean
            If query <> "" Then
                If r.DisplayName.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 AndAlso
                   r.PathText.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 Then Return False
            End If
            If cboDirFilter.SelectedIndex = 1 AndAlso r.Direction <> "Inbound" Then Return False
            If cboDirFilter.SelectedIndex = 2 AndAlso r.Direction <> "Outbound" Then Return False
            If cboActFilter.SelectedIndex = 1 AndAlso r.Action <> "Allow" Then Return False
            If cboActFilter.SelectedIndex = 2 AndAlso r.Action <> "Block" Then Return False
            Return True
        End Function

        Private Function SelectedKeys() As HashSet(Of String)
            Return New HashSet(Of String)(
                lv.SelectedItems.Cast(Of ListViewItem)().Select(Function(i) DirectCast(i.Tag, AppEntry).Key),
                StringComparer.OrdinalIgnoreCase)
        End Function

        ' rules -> one row per application (+ group rows for the same program in several folders)
        Private Sub ApplyFilter()
            Dim keep As HashSet(Of String) = SelectedKeys()
            Dim q As String = txtSearch.Text.Trim()

            Dim matching As List(Of RuleInfo) = _rules.Where(Function(r) Matches(r, q)).ToList()
            _entries = AppEntry.Build(matching, _expandedGroups, _sortCol, _sortAsc)
            If q <> "" Then
                For Each en In _entries
                    If en.IsGroup Then en.Expanded = True       ' while searching, show what matched
                Next
            End If
            PopulateList(keep)
        End Sub

        Private Sub PopulateList(Optional keep As HashSet(Of String) = Nothing)
            If keep Is Nothing Then keep = SelectedKeys()
            _flat = AppEntry.Flatten(_entries)

            ' keep the scroll position: remember which row is at the top (by key, rows can move) and show it there again
            Dim topKey As String = Nothing
            Dim topIndex As Integer = -1
            Try
                If lv.TopItem IsNot Nothing Then
                    topIndex = lv.TopItem.Index
                    topKey = TryCast(lv.TopItem.Tag, AppEntry)?.Key
                End If
            Catch
            End Try

            lv.BeginUpdate()
            Try
                lv.Items.Clear()
                For Each en In _flat
                    Dim item As New ListViewItem(en.Name) With {.Tag = en}
                    item.SubItems.Add(en.PathText)
                    item.SubItems.Add(en.State(True))
                    item.SubItems.Add(en.State(False))
                    item.SubItems.Add(en.EnabledState())
                    item.SubItems.Add(en.ExpiresText())
                    lv.Items.Add(item)
                    If keep.Contains(en.Key) Then item.Selected = True
                Next
            Finally
                lv.EndUpdate()
            End Try
            If lv.Items.Count > 0 AndAlso topIndex > 0 Then
                Dim target As Integer = -1
                If topKey IsNot Nothing Then target = _flat.FindIndex(Function(x) x.Key = topKey)
                If target < 0 Then target = Math.Min(topIndex, lv.Items.Count - 1)
                Try
                    lv.TopItem = lv.Items(target)
                Catch
                End Try
            End If
            IconCache.Preload(_flat.Select(Function(en) If(en.IsGroup AndAlso en.Children.Count > 0, en.Children(0).Program, en.Program)))
            FitPathColumn()
            UpdateCountLabel()
        End Sub

        Private Sub UpdateCountLabel()
            Dim leaves As List(Of AppEntry) = _entries.SelectMany(Function(en) en.Leaves()).ToList()
            Dim shown As List(Of RuleInfo) = leaves.SelectMany(Function(l) l.AllRules()).ToList()
            Dim allowCount As Integer = shown.Where(Function(r) r.Action = "Allow").Count()
            Dim msg As String = Tr("{0} applications   |   {1} of {2} rules   |   {3} allow   |   {4} block   |   Double-click an Incoming / Outgoing cell to switch it", leaves.Count, shown.Count, _rules.Count, allowCount, shown.Count - allowCount)
            If _flash <> "" Then msg = _flash & "   |   " & msg
            _flash = ""
            lblCount.Text = msg
        End Sub

        ' every application (not group header) that is selected, or inside a selected group
        Private Function SelectedLeaves() As List(Of AppEntry)
            Dim result As New List(Of AppEntry)
            For Each item As ListViewItem In lv.SelectedItems
                Dim en = TryCast(item.Tag, AppEntry)
                If en Is Nothing Then Continue For
                For Each leaf In en.Leaves()
                    If Not result.Contains(leaf) Then result.Add(leaf)
                Next
            Next
            Return result
        End Function

        Private Function SelectedRules() As List(Of RuleInfo)
            Return SelectedLeaves().SelectMany(Function(l) l.AllRules()).Distinct().ToList()
        End Function

        ' ---------- mouse: expand/collapse groups, switch one direction ----------

        Private Function ColumnAt(x As Integer) As Integer
            Dim edge As Integer = 0
            For i As Integer = 0 To lv.Columns.Count - 1
                edge += lv.Columns(i).Width
                If x < edge Then Return i
            Next
            Return -1
        End Function

        Private Sub ToggleGroup(entry As AppEntry)
            If _expandedGroups.Contains(entry.Key) Then _expandedGroups.Remove(entry.Key) Else _expandedGroups.Add(entry.Key)
            entry.Expanded = _expandedGroups.Contains(entry.Key)
            PopulateList()
        End Sub

        Private Sub OnListMouseDown(sender As Object, e As MouseEventArgs)
            If e.Button <> MouseButtons.Left OrElse e.Clicks > 1 Then Return
            Dim item As ListViewItem = lv.GetItemAt(e.X, e.Y)
            If item Is Nothing Then Return
            Dim entry = TryCast(item.Tag, AppEntry)
            If entry IsNot Nothing AndAlso entry.IsGroup AndAlso e.X < UiTheme.Px(Me, 34) Then ToggleGroup(entry)   ' the arrow
        End Sub

        Private Sub OnListDoubleClick(sender As Object, e As MouseEventArgs)
            Dim item As ListViewItem = lv.GetItemAt(e.X, e.Y)
            If item Is Nothing Then Return
            Dim entry = TryCast(item.Tag, AppEntry)
            If entry Is Nothing Then Return

            If entry.IsGroup Then
                If e.X >= UiTheme.Px(Me, 34) Then ToggleGroup(entry)    ' (a click on the arrow was already handled)
                Return
            End If
            Select Case ColumnAt(e.X)
                Case 2 : SwitchDirection(entry, True)
                Case 3 : SwitchDirection(entry, False)
                Case Else : SwitchSelected()
            End Select
        End Sub

        ' Allow <-> Block for one direction of one application
        Private Sub SwitchDirection(entry As AppEntry, inbound As Boolean)
            Dim rs As List(Of RuleInfo) = entry.DirRules(inbound)
            If rs.Count = 0 Then
                lblCount.Text = Tr(If(inbound, "{0} has no incoming rule yet - right-click it to add one.", "{0} has no outgoing rule yet - right-click it to add one."), entry.Name)
                Return
            End If
            Dim allow As Boolean = (entry.State(inbound) <> "Allow")
            Try
                For Each r In rs
                    _fw.ChangeAction(r, allow)
                Next
                _flash = Tr("{0}: {1} set to {2}", entry.Name, Tr(If(inbound, "incoming", "outgoing")), Tr(If(allow, "Allow", "Block")))
            Catch ex As Exception
                Log.Write("Could not switch a rule", ex)
                MessageBox.Show(Me, ex.Message, Tr("Could not change rule"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
            LoadRules()
        End Sub

        ' right-click menu: set incoming or outgoing of the selected applications (creates the rule if there is none)
        Private Sub SetDirection(inbound As Boolean, allow As Boolean)
            Dim leaves As List(Of AppEntry) = SelectedLeaves()
            If leaves.Count = 0 Then Return
            Dim done As Integer = 0
            Dim failed As Integer = 0
            For Each en In leaves
                Try
                    Dim rs As List(Of RuleInfo) = en.DirRules(inbound)
                    If rs.Count > 0 Then
                        For Each r In rs
                            _fw.ChangeAction(r, allow)
                        Next
                        done += 1
                    ElseIf en.Program <> "" Then
                        _fw.AddRule(en.Program, inbound, allow)
                        done += 1
                    ElseIf en.ServiceName <> "" Then
                        _fw.AddServiceRule(en.ServiceName, inbound, allow)
                        done += 1
                    ElseIf en.PackageFamily <> "" Then
                        _fw.AddPackageRule(en.PackageFamily, inbound, allow)
                        done += 1
                    End If
                Catch ex As Exception
                    failed += 1
                    Log.Write("Could not set the " & If(inbound, "incoming", "outgoing") & " rule of " & en.Name, ex)
                End Try
            Next
            _flash = Tr("{0} application(s): {1} set to {2}", done, Tr(If(inbound, "incoming", "outgoing")), Tr(If(allow, "Allow", "Block"))) & If(failed > 0, Tr(" ({0} failed)", failed), "")
            LoadRules()
            RefreshKnown()
        End Sub

        ' =====================================================================
        '  Rule actions
        ' =====================================================================

        Private Sub SetActionForSelected(allow As Boolean)
            Dim sel = SelectedRules()
            If sel.Count = 0 Then Return
            Try
                For Each r In sel
                    _fw.ChangeAction(r, allow)
                Next
                _flash = Tr("{0} rule(s) set to {1}", sel.Count, Tr(If(allow, "Allow", "Block")))
            Catch ex As Exception
                MessageBox.Show(Me, ex.Message, Tr("Could not change rule"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
            LoadRules()
        End Sub

        Private Sub SwitchSelected()
            Dim sel = SelectedRules()
            If sel.Count = 0 Then Return
            Try
                For Each r In sel
                    _fw.ChangeAction(r, r.Action <> "Allow")
                Next
                _flash = Tr("Switched {0} rule(s)", sel.Count)
            Catch ex As Exception
                MessageBox.Show(Me, ex.Message, Tr("Could not change rule"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
            LoadRules()
        End Sub

        Private Sub SetActionTemporary(allow As Boolean)
            Dim sel = SelectedRules()
            If sel.Count = 0 Then Return
            If sel.Any(Function(r) Not r.IsOurs) Then
                MessageBox.Show(Me, Tr("Only rules created by Simple Firewall can be temporary. Untick 'Include system rules' or select other rules."),
                                Tr("Simple Firewall"), MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If
            Try
                For Each r In sel
                    _fw.SetExpiry(r, DateTime.Now.AddHours(1), False)   ' first: the rule still has its old name here
                    _fw.ChangeAction(r, allow)
                Next
                _flash = Tr("{0} rule(s) set to {1} for 1 hour", sel.Count, Tr(If(allow, "Allow", "Block")))
            Catch ex As Exception
                MessageBox.Show(Me, ex.Message, Tr("Could not change rule"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
            LoadRules()
        End Sub

        Private Sub MakePermanent()
            Dim sel = SelectedRules().Where(Function(r) r.IsOurs AndAlso (r.SessionOnly OrElse r.ExpiresAt.HasValue)).ToList()
            If sel.Count = 0 Then Return
            Try
                For Each r In sel
                    _fw.SetExpiry(r, Nothing, False)
                Next
                _flash = Tr("{0} rule(s) are now permanent", sel.Count)
            Catch ex As Exception
                MessageBox.Show(Me, ex.Message, Tr("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
            LoadRules()
        End Sub

        Private Sub OnToggleRule(sender As Object, e As EventArgs)
            Dim sel = SelectedRules()
            If sel.Count = 0 Then Return
            Try
                Dim enable As Boolean = sel.Any(Function(r) Not r.Enabled)     ' if anything is off, turn all on; else turn all off
                For Each r In sel
                    If r.Enabled <> enable Then _fw.SetRuleEnabled(r, enable)
                Next
            Catch ex As Exception
                MessageBox.Show(Me, ex.Message, Tr("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
            LoadRules()
        End Sub

        Private Sub OnDelete(sender As Object, e As EventArgs)
            Dim sel = SelectedRules()
            If sel.Count = 0 Then Return

            Dim text As String = $"Delete {sel.Count} rule(s)?"
            If sel.Any(Function(r) Not r.IsOurs) Then
                text &= vbCrLf & vbCrLf & Tr("Some of the selected rules were NOT created by Simple Firewall (system rules).")
            End If
            If MessageBox.Show(Me, text, Tr("Confirm delete"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return

            If sel.Any(Function(r) r.IsOurs) Then RuleBackups.TryCreate(_fw, "delete")
            Try
                For Each r In sel
                    _fw.RemoveRule(r.Name)
                Next
                _ignored.Clear()
                _monitor.ResetSeen() ' apps without rules will prompt again
                _flash = Tr("Deleted {0} rule(s)", sel.Count)
                RefreshAll()
            Catch ex As Exception
                MessageBox.Show(Me, ex.Message, Tr("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
        End Sub

        Private Sub OpenFileLocation()
            Dim sel = SelectedRules()
            If sel.Count = 0 OrElse sel(0).Program = "" Then Return
            Try
                Dim p As String = Environment.ExpandEnvironmentVariables(sel(0).Program)
                If File.Exists(p) Then Process.Start(SysPaths.Explorer(), "/select,""" & p & """")
            Catch
            End Try
        End Sub

        Private Sub CopyPath()
            Dim sel = SelectedRules()
            If sel.Count = 0 OrElse sel(0).Program = "" Then Return
            Try
                Clipboard.SetText(sel(0).Program)
            Catch
            End Try
        End Sub

        Private Sub OnAddRule(sender As Object, e As EventArgs)
            Using dlg As New AddRuleDialog()
                If dlg.ShowDialog(Me) <> DialogResult.OK Then Return

                Dim expires As DateTime? = Nothing
                Dim session As Boolean = False
                DurationHelper.Resolve(dlg.Duration, expires, session)

                Try
                    Dim directions As New List(Of Boolean)
                    If dlg.ApplyIncoming Then directions.Add(True)
                    If dlg.ApplyOutgoing Then directions.Add(False)
                    For Each inbound In directions
                        Select Case dlg.Kind
                            Case 0 : _fw.AddRule(dlg.ProgramPath, inbound, dlg.AllowIt, expires, session)
                            Case 1 : _fw.AddServiceRule(dlg.ServiceName, inbound, dlg.AllowIt, expires, session)
                            Case Else : _fw.AddPackageRule(dlg.PackageFamily, inbound, dlg.AllowIt, expires, session)
                        End Select
                    Next
                    _flash = Tr("Rule added")
                    RefreshAll()
                Catch ex As Exception
                    MessageBox.Show(Me, ex.Message, Tr("Could not add rule"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                End Try
            End Using
        End Sub

        Private Sub OnToggleFirewall(sender As Object, e As EventArgs)
            Try
                Dim turnOn As Boolean = Not _fw.IsFirewallEnabled()
                ' from the tray the window may be hidden: then the question gets no owner window (else it could hide behind)
                Dim owner As IWin32Window = If(Visible, Me, Nothing)
                If Not turnOn AndAlso MessageBox.Show(owner, Tr("Turning the firewall off leaves your PC unprotected. Continue?"),
                        Tr("Turn the firewall off"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) <> DialogResult.Yes Then Return
                _fw.SetFirewallEnabled(turnOn)
                UpdateStatus()
                If Not Visible Then NativeTray.ShowBalloon(_tray, Tr("Simple Firewall"), If(turnOn, Tr("The firewall is on."), Tr("The firewall is OFF.")), Not turnOn)
            Catch ex As Exception
                MessageBox.Show(If(Visible, Me, Nothing), ex.Message, Tr("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
        End Sub

        ' ---------- risky Windows tools ----------

        Private Sub OnBlockRiskyTools(sender As Object, e As EventArgs)
            Dim tools As List(Of RiskyTool) = RiskyTools.Find(Environment.GetFolderPath(Environment.SpecialFolder.Windows))
            Dim blocked As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            For Each r In _fw.GetRules(False)
                If r.IsOurs AndAlso r.Direction = "Outbound" AndAlso r.Action = "Block" AndAlso r.Program <> "" Then blocked.Add(r.Program)
            Next
            Dim chosen As List(Of String)
            Using dlg As New RiskyToolsDialog(tools, blocked)
                If dlg.ShowDialog(Me) <> DialogResult.OK OrElse dlg.Selected.Count = 0 Then Return
                chosen = dlg.Selected
            End Using
            RuleBackups.TryCreate(_fw, "risky-tools")
            Dim done As Integer = 0
            For Each p In chosen
                Try
                    _fw.AddRule(p, False, False)
                    done += 1
                Catch ex As Exception
                    Log.Write("Could not block " & p, ex)
                End Try
            Next
            _flash = Tr("Blocked internet access for {0} Windows tool(s)", done)
            RefreshAll()
        End Sub

        ' ---------- backups ----------

        Private Sub OnBackups(sender As Object, e As EventArgs)
            Dim file As String
            Using dlg As New BackupsDialog(_fw)
                If dlg.ShowDialog(Me) <> DialogResult.OK OrElse dlg.SelectedFile = "" Then Return
                file = dlg.SelectedFile
            End Using
            Try
                Cursor = Cursors.WaitCursor
                Dim res As ImportResult = RuleBackups.Restore(_fw, file)
                Cursor = Cursors.Default
                Dim msg As String = $"Restored {res.Added} rule(s)."
                If res.SkippedMissing > 0 Then msg &= vbCrLf & Tr("{0} skipped because the program is no longer on this PC.", res.SkippedMissing)
                If res.Failed > 0 Then msg &= vbCrLf & Tr("{0} could not be created.", res.Failed)
                msg &= vbCrLf & vbCrLf & Tr("Your previous rules were backed up first (Backups -> ""Before restoring a backup"").")
                MessageBox.Show(Me, msg, Tr("Restore rules"), MessageBoxButtons.OK, MessageBoxIcon.Information)
            Catch ex As Exception
                Cursor = Cursors.Default
                Log.Write("Restoring a backup failed", ex)
                MessageBox.Show(Me, ex.Message, Tr("Restore failed"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
            _ignored.Clear()
            _monitor.ResetSeen()
            RefreshAll()
        End Sub

        ' ---------- import / export ----------

        Private Sub OnExport(sender As Object, e As EventArgs)
            Using dlg As New SaveFileDialog()
                dlg.Filter = "Simple Firewall rules (*.json)|*.json"
                dlg.FileName = "simplefirewall-rules.json"
                If dlg.ShowDialog(Me) <> DialogResult.OK Then Return
                Try
                    Dim n As Integer = _fw.ExportRules(dlg.FileName, _fw.GetRules(False))
                    MessageBox.Show(Me, Tr("Exported {0} permanent rule(s).", n), Tr("Export rules"), MessageBoxButtons.OK, MessageBoxIcon.Information)
                Catch ex As Exception
                    MessageBox.Show(Me, ex.Message, Tr("Export failed"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                End Try
            End Using
        End Sub

        Private Sub OnImport(sender As Object, e As EventArgs)
            Using dlg As New OpenFileDialog()
                dlg.Filter = "Simple Firewall rules (*.json)|*.json|All files (*.*)|*.*"
                If dlg.ShowDialog(Me) <> DialogResult.OK Then Return
                Try
                    FirewallManager.ReadExportFile(dlg.FileName)   ' not a rules file: stop before backing up
                    RuleBackups.TryCreate(_fw, "import")
                    Dim res As ImportResult = _fw.ImportRules(dlg.FileName)
                    Dim msg As String = $"Imported {res.Added} rule(s)."
                    If res.SkippedMissing > 0 Then msg &= vbCrLf & Tr("{0} skipped because the program was not found on this PC.", res.SkippedMissing)
                    If res.Failed > 0 Then msg &= vbCrLf & Tr("{0} could not be created.", res.Failed)
                    MessageBox.Show(Me, msg, Tr("Import rules"), MessageBoxButtons.OK, MessageBoxIcon.Information)
                    _monitor.ResetSeen()
                    RefreshAll()
                Catch ex As Exception
                    MessageBox.Show(Me, ex.Message, Tr("Import failed"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                End Try
            End Using
        End Sub

        ' ---------- temporary-rule expiry ----------

        Private _nextDailyCheck As DateTime = DateTime.Now.AddHours(1)

        Private Sub OnExpireTick(sender As Object, e As EventArgs)
            ' the app can stay in the tray for days: check hourly whether the daily rule backup is due
            WatchGuardService()          ' does nothing while it is already watched
            If DateTime.Now >= _nextDailyCheck Then
                _nextDailyCheck = DateTime.Now.AddHours(1)
                RuleBackups.DailyIfDue(_fw)
            End If
            Try
                Dim n As Integer = _fw.RemoveExpired(False)
                If n > 0 Then
                    _ignored.Clear()
                    _monitor.ResetSeen()
                    RefreshKnown()
                    _flash = Tr("{0} temporary rule(s) expired", n)
                    LoadRules()
                ElseIf Visible Then
                    lv.Invalidate()   ' refresh the "time left" column
                End If
                _usage.Maintain()
            Catch ex As Exception
                Log.Write("Expiry check failed", ex)
            End Try
        End Sub

        ' =====================================================================
        '  Settings
        ' =====================================================================

        Private Sub OnSettings(sender As Object, e As EventArgs)
            Dim startupNow As Boolean = False
            Try
                startupNow = StartupManager.IsStartupEnabled()
            Catch
            End Try

            Using dlg As New SettingsDialog(startupNow, _settings)
                If dlg.ShowDialog(Me) <> DialogResult.OK Then Return
                Try
                    If dlg.StartWithWindows Then StartupManager.EnableStartup() Else StartupManager.DisableStartup()

                    If dlg.BlockUntilStart Then
                        StartupManager.EnableBootArm()
                    Else
                        StartupManager.DisableBootArm()
                        If Not GuardConfig.PanicOn() Then _fw.RemoveLockdownRules()
                    End If
                    _settings.RestartIfClosed = dlg.RestartIfClosed
                    If dlg.RestartIfClosed AndAlso dlg.StartWithWindows Then StartupManager.EnableWatchdog() Else StartupManager.DisableWatchdog()
                    WatchGuardService()

                    _settings.BlockUntilStart = dlg.BlockUntilStart
                    _settings.Theme = dlg.ThemeIndex
                    If dlg.Language <> If(_settings.Language, "") Then
                        _settings.Language = dlg.Language
                        Dim was As String = Lang.Current
                        Lang.Init(dlg.Language)
                        Dim changed As Boolean = (Lang.Current <> was)
                        Lang.Current = was                     ' the open windows keep their language until the restart
                        If changed Then MessageBox.Show(Me, Tr("The new language is used the next time Simple Firewall starts."),
                                                        Tr("Language"), MessageBoxButtons.OK, MessageBoxIcon.Information)
                    End If
                    _settings.TrackUsage = dlg.TrackUsage
                    _settings.MonitorConnections = dlg.MonitorConnections
                    _settings.PromptTimeoutSeconds = dlg.TimeoutSeconds
                    _settings.TimeoutAction = dlg.TimeoutAction
                    _settings.AutoAllowMicrosoft = dlg.AutoAllowMicrosoft
                    _settings.AutoCheckUpdates = dlg.AutoCheckUpdates
                    _settings.AutoInstallUpdates = dlg.AutoInstallUpdates
                    _settings.AlertOnFirewallChanges = dlg.AlertOnFirewallChanges
                    _settings.AskWhenUnsignedAppChanges = dlg.AskWhenUnsignedAppChanges
                    _settings.SelfHealRules = dlg.SelfHealRules
                    If dlg.ForgetRememberedApps Then _settings.RememberedMicrosoftApps.Clear()
                    _exeGuard.AskForUnsigned = _settings.AskWhenUnsignedAppChanges
                    _settings.Save()

                    ApplyTheme()
                    If _settings.TrackUsage Then _usage.Start() Else _usage.Stop()
                    UpdateUsagePage()
                    UpdateMonitorState()
                    UpdateModeStatus()
                    _flash = Tr("Settings saved")
                    ApplyFilter()
                    If _settings.AutoCheckUpdates Then _updateTimer.Start() Else _updateTimer.Stop()
                    If _settings.AlertOnFirewallChanges OrElse _settings.SelfHealRules Then StartFirewallWatcher() Else _fwWatcher.Stop()
                    If dlg.CheckNowRequested Then CheckForUpdates(True)
                Catch ex As Exception
                    MessageBox.Show(Me, ex.Message, Tr("Could not save settings"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                End Try
            End Using
        End Sub

        Private Sub UpdateUsagePage()
            Dim status As String = ""
            If Not _settings.TrackUsage Then
                status = Tr("Data usage tracking is off. Turn it on in Settings to record new traffic.")
            ElseIf Not _usage.IsRunning Then
                status = Tr("Data usage tracking could not start: ") & _usage.LastError
            End If
            _usagePage.SetTracker(_usage, status)
        End Sub

        ' =====================================================================
        '  Monitoring + popup mode
        ' =====================================================================

        Private Sub UpdateMonitorState()
            ' popups are always on, so the monitor always runs; "Recording" only decides whether connections are listed and saved
            Try
                If Not _monitor.IsRunning Then _monitor.Start()
            Catch ex As Exception
                Log.Write("Could not start connection monitoring", ex)
                ShowProblem(Tr("Could not start connection monitoring: ") & ex.Message)
            End Try
            _connections.SetRecording(_settings.MonitorConnections)
        End Sub

        Private Sub OnMonitoringToggle(sender As Object, e As EventArgs)
            _settings.MonitorConnections = Not _settings.MonitorConnections
            _settings.Save()
            UpdateMonitorState()
        End Sub

        ' cboMode: index 0 = Notify, index 1 = Strict   (settings: PopupMode 1 = Notify, 2 = Strict)
        Private Sub RestorePopupMode()
            Dim idx As Integer = Math.Max(0, Math.Min(1, _settings.PopupMode - 1))
            _restoringMode = True
            Try
                If cboMode.SelectedIndex <> idx Then
                    cboMode.SelectedIndex = idx          ' raises OnModeChanged
                Else
                    OnModeChanged(cboMode, EventArgs.Empty)
                End If
            Finally
                _restoringMode = False
            End Try
        End Sub

        Private Sub OnModeChanged(sender As Object, e As EventArgs)
            If _changingMode Then Return
            Dim newMode As Integer = cboMode.SelectedIndex
            Try
                If newMode = 0 Then
                    RestoreOutbound()                    ' leaving strict mode: back to the original outbound default
                    RefreshKnown()
                    _monitor.ResetSeen()
                    _tray.Text = Tr("Simple Firewall - notify mode")
                Else
                    If Not _restoringMode AndAlso MessageBox.Show(Me,
                        Tr("Strict mode blocks ALL outgoing connections that don't have an allow rule.") & vbCrLf & vbCrLf &
                        Tr("Your internet may stop working until you allow the apps you use - including svchost.exe (needed for DNS and Windows services) and your browser.") & " " &
                        Tr("The first connection attempt of each app will fail; it works after you click Allow.") & vbCrLf & vbCrLf &
                        Tr("Tip: run Notify mode for a while first, so your everyday apps already have rules.") & vbCrLf & vbCrLf &
                        Tr("Continue?"), Tr("Enable strict mode"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) <> DialogResult.Yes Then
                        SetModeSilently(_lastMode)
                        Return
                    End If
                    RefreshKnown()
                    If Not _strictActive Then
                        _prevOutbound = _fw.GetDefaultOutbound()
                        ' if a previous session crashed in strict mode, don't remember "block" as the original
                        If _prevOutbound.All(Function(v) v = 0) Then _prevOutbound = New Integer() {1, 1, 1}
                        _fw.SetDefaultOutboundBlocked(True)
                        _strictActive = True
                    End If
                    _monitor.ResetSeen()
                    _tray.Text = Tr("Simple Firewall - strict mode")
                End If
                _lastMode = newMode
                _settings.PopupMode = newMode + 1
                _settings.Save()
                UpdateMonitorState()
            Catch ex As Exception
                Log.Write("Could not change the popup mode", ex)
                MessageBox.Show(Me, ex.Message, Tr("Could not change mode"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                SetModeSilently(0)
                _lastMode = 0
                UpdateMonitorState()
            End Try
            UpdateModeStatus()
        End Sub

        Private Sub SetModeSilently(index As Integer)
            _changingMode = True
            cboMode.SelectedIndex = index
            _changingMode = False
            UpdateModeStatus()
        End Sub

        Private Sub RestoreOutbound()
            If _strictActive Then
                _fw.RestoreDefaultOutbound(_prevOutbound)
                _strictActive = False
            End If
        End Sub

        ' ---------- quick rule from the Connections tab ----------

        Private Sub OnRuleRequested(sender As Object, e As RuleRequestEventArgs)
            If e.Path.EndsWith("\svchost.exe", StringComparison.OrdinalIgnoreCase) Then
                If MessageBox.Show(Me, Tr("svchost.exe hosts many Windows services. A rule for it affects all of them.") & vbCrLf & vbCrLf & Tr("Continue?"),
                                   Tr("Simple Firewall"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) <> DialogResult.Yes Then Return
            End If
            Try
                _fw.AddRule(e.Path, e.Inbound, e.Allow)
                _known.Add(ConnectionMonitor.MakeKey(e.Path, e.Inbound))
                _flash = $"{Path.GetFileName(e.Path)}: {If(e.Allow, "allowed", "blocked")}"
                LoadRules()
            Catch ex As Exception
                MessageBox.Show(Me, ex.Message, Tr("Could not create rule"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
        End Sub

        ' ---------- popups (grouped toast) ----------

        ' Called on a thread-pool thread by the monitor
        Private Sub OnConnectionSeen(sender As Object, info As ConnectionInfo)
            Try
                If IsDisposed OrElse Not IsHandleCreated Then Return
                BeginInvoke(Sub() Enqueue(info))
            Catch ex As InvalidOperationException
            End Try
        End Sub

        Private Sub Enqueue(info As ConnectionInfo)
            If String.Equals(info.Path, _selfPath, StringComparison.OrdinalIgnoreCase) Then Return   ' never ask about ourselves
            Dim key As String = info.Key
            If info.IsCovered(_known) OrElse _ignored.Contains(key) OrElse _pending.Contains(key) Then
                If info.Inbound Then
                    Log.Write($"Incoming connection to {info.Path} not asked about: " &
                              If(info.IsCovered(_known), "covered by your rule " & DescribeCoveringRule(info), If(_ignored.Contains(key), "you chose Later", "a popup for it is open")))
                End If
                Return
            End If
            If info.Inbound Then Log.Write($"Asking about incoming connection: {info.Path} from {info.RemoteAddress}:{info.RemotePort} ({info.Protocol}){If(info.Blocked, ", blocked by Windows", "")}")
            _pending.Add(key)
            UpdateTrayIcon()

            ' Microsoft-signed apps (and ones you allowed before from a changing folder): check the signature in the
            ' background first, then allow silently or ask
            If Not info.Inbound AndAlso (_settings.AutoAllowMicrosoft OrElse
                                         FileTrust.MayBeRemembered(info.Path, _settings.RememberedMicrosoftApps)) Then
                Task.Run(Sub()
                             Dim tr As TrustResult = Nothing
                             Try
                                 tr = FileTrust.Verify(info.Path)
                             Catch ex As Exception
                                 Log.Write("Signature check failed", ex)
                             End Try
                             Try
                                 BeginInvoke(Sub() AfterTrust(info, tr))
                             Catch ex As InvalidOperationException
                             End Try
                         End Sub)
            Else
                QueueForToast(info)
            End If
        End Sub

        ''' <summary>For the log: "Block, expires 23 Dec 20:48" etc. of our rule for this program and direction.</summary>
        Private Function DescribeCoveringRule(info As ConnectionInfo) As String
            Try
                Dim r = _fw.GetRules(False).FirstOrDefault(Function(x) x.KnownKey = info.PathKey OrElse
                                                                         (info.IsStorePackage AndAlso x.KnownKey = ConnectionMonitor.MakePackageKey(info.PackageFamily, info.Inbound)))
                If r Is Nothing Then Return "(service rule)"
                Dim expiry As String = If(r.SessionOnly, ", until restart",
                                          If(r.ExpiresAt.HasValue, ", expires " & r.ExpiresAt.Value.ToLocalTime().ToString("d MMM HH:mm", Globalization.CultureInfo.InvariantCulture), ""))
                Dim text As String = "(" & r.Action & If(r.Enabled, "", ", disabled") & expiry & ")"
                If info.Blocked AndAlso r.Action = "Allow" AndAlso r.Enabled Then
                    ' Windows blocked it although our rule allows it: a Block rule of Windows or another program wins
                    Dim dirName As String = If(info.Inbound, "Inbound", "Outbound")
                    Dim others As List(Of String) = _fw.GetRules(True).
                        Where(Function(x) Not x.IsOurs AndAlso x.Enabled AndAlso x.Action = "Block" AndAlso x.Direction = dirName AndAlso
                                          String.Equals(x.Program, info.Path, StringComparison.OrdinalIgnoreCase)).
                        Select(Function(x) ChrW(34) & x.Name & ChrW(34)).Distinct().ToList()
                    text &= If(others.Count > 0, ", but Windows blocked it because of the other rule " & String.Join(", ", others),
                               ", but Windows blocked it (our rule may have just changed, or another program's rule blocks it)")
                End If
                Return text
            Catch
                Return ""
            End Try
        End Function

        Private Sub AfterTrust(info As ConnectionInfo, tr As TrustResult)
            If info.IsCovered(_known) Then
                _pending.Remove(info.Key)
                UpdateTrayIcon()
                Return
            End If
            If _settings.AutoAllowMicrosoft AndAlso FileTrust.CanAutoAllow(info.Path, tr) Then
                AutoAllow(info, False)
            ElseIf FileTrust.IsRemembered(info.Path, tr, _settings.RememberedMicrosoftApps) Then
                ' allowed before: this copy runs from another folder (often a new Temp folder each time), so its rule
                ' expires after a day instead of piling up
                AutoAllow(info, Not FileTrust.IsProtectedLocation(info.Path, FileTrust.ProtectedRoots()))
            Else
                If FileTrust.MayBeRemembered(info.Path, _settings.RememberedMicrosoftApps) Then
                    If Not File.Exists(info.Path) Then
                        ' a remembered app's copy that was deleted before it could be checked: nothing to allow or block
                        Log.Write("Remembered name, but " & info.Path & " was already deleted: not asking")
                        _pending.Remove(info.Key)
                        UpdateTrayIcon()
                        Return
                    End If
                    Log.Write("Remembered name but no match for " & info.Path & " (key " & FileTrust.RememberKey(info.Path, tr) &
                              ", signature " & If(tr Is Nothing, "?", tr.Status) & ")")
                End If
                QueueForToast(info)
            End If
        End Sub

        ' ---- grouping: requests that arrive within ~1.5 s share one toast; later ones join the open toast ----
        Private Sub QueueForToast(info As ConnectionInfo)
            If _toast IsNot Nothing AndAlso Not _toast.IsDisposed Then
                _toast.AddRequest(info)
                Return
            End If
            _burst.Add(info)
            If Not _burstTimer.Enabled Then _burstTimer.Start()
        End Sub

        Private Sub OnBurstTimer(sender As Object, e As EventArgs)
            _burstTimer.Stop()
            If _burst.Count = 0 Then Return
            Dim items As List(Of ConnectionInfo) = _burst.ToList()
            _burst.Clear()

            If _toast IsNot Nothing AndAlso Not _toast.IsDisposed Then
                For Each info In items
                    _toast.AddRequest(info)
                Next
                Return
            End If

            SystemSounds.Asterisk.Play()
            _toast = New ToastForm(_settings.PromptTimeoutSeconds, _settings.TimeoutAction)
            AddHandler _toast.Decided, AddressOf OnToastDecided
            AddHandler _toast.FormClosed, AddressOf OnToastClosed
            For Each info In items
                _toast.AddRequest(info)
            Next
            _toast.Show()      ' non-modal and without taking the keyboard focus
        End Sub

        Private Sub OnToastDecided(sender As Object, d As ToastDecision)
            ApplyDecision(d.Info, d)
            _pending.Remove(d.Info.Key)
            UpdateTrayIcon()
        End Sub

        Private Sub OnToastClosed(sender As Object, e As FormClosedEventArgs)
            Dim t = TryCast(sender, ToastForm)
            If t IsNot Nothing Then
                For Each info In t.Remaining()      ' closed without an answer = "decide later"
                    _ignored.Add(info.Key)
                    _pending.Remove(info.Key)
                    UpdateTrayIcon()
                Next
            End If
            If Object.ReferenceEquals(t, _toast) Then _toast = Nothing
        End Sub

        Private Sub ApplyDecision(info As ConnectionInfo, d As ToastDecision)
            ' a changed program is already blocked: no answer keeps it blocked (never allowed by a timeout)
            If info.Note <> "" AndAlso d.TimedOut Then Return
            If d.Decision = PromptDecision.Ignore Then
                _ignored.Add(info.Key)
                Return
            End If

            Dim allow As Boolean = (d.Decision = PromptDecision.Allow)
            Dim duration As RuleDuration = d.Duration
            If d.TimedOut Then duration = RuleDuration.Hour1   ' automatic decisions expire, so you get asked again

            Dim expires As DateTime? = Nothing
            Dim session As Boolean = False
            DurationHelper.Resolve(duration, expires, session)

            ' before creating the rule: if the program is already gone (Temp copies often are), the rule can't be made,
            ' but the answer should still be remembered
            If allow AndAlso Not d.TimedOut AndAlso duration = RuleDuration.Always AndAlso Not info.Inbound Then
                RememberMicrosoftApp(info)
            End If

            If Not info.IsStorePackage AndAlso d.ChosenServices.Count = 0 AndAlso Not File.Exists(info.Path) Then
                ' nothing to make a rule for: the next copy runs from a new path and is checked again then
                Log.Write("No rule for " & info.Path & ": the program no longer exists")
                _flash = $"{info.DisplayName}: {If(allow, "allowed", "blocked")} ({Tr("program already closed")})"
                Return
            End If

            Try
                Dim directions As List(Of Boolean) = info.DecisionDirections(d.ApplyBoth)

                For Each inbound In directions
                    If info.IsStorePackage Then
                        Try
                            _fw.AddPackageRule(info.PackageFamily, inbound, allow, expires, session)
                            _known.Add(ConnectionMonitor.MakePackageKey(info.PackageFamily, inbound))
                        Catch ex As Exception
                            Log.Write("Package rule failed, using the path rule only", ex)
                        End Try
                        _fw.AddRule(info.Path, inbound, allow, expires, session)
                        _known.Add(ConnectionMonitor.MakeKey(info.Path, inbound))
                    ElseIf d.ChosenServices.Count > 0 Then
                        For Each svc In d.ChosenServices
                            _fw.AddServiceRule(svc, inbound, allow, expires, session)
                            _known.Add(ConnectionMonitor.MakeServiceKey(svc, inbound))
                        Next
                    Else
                        _fw.AddRule(info.Path, inbound, allow, expires, session)
                        _known.Add(ConnectionMonitor.MakeKey(info.Path, inbound))
                    End If
                Next
                _flash = $"{info.DisplayName}: {If(allow, "allowed", "blocked")}{If(d.TimedOut, " (no answer)", "")}"
                LoadRules()
            Catch ex As Exception
                Log.Write("Could not create a rule from the toast", ex)
                ShowProblem(Tr("Could not create rule: ") & ex.Message)
            End Try
        End Sub

        ''' <summary>
        ''' You allowed a Microsoft-signed app that runs outside Windows / Program Files (for example a copy in Temp):
        ''' remember it, so later copies with the same name and a valid Microsoft signature are allowed without asking.
        ''' </summary>
        Private Sub RememberMicrosoftApp(info As ConnectionInfo)
            If FileTrust.IsProtectedLocation(info.Path, FileTrust.ProtectedRoots()) Then Return  ' its normal rule covers it
            Dim programPath As String = info.Path
            Task.Run(Sub()
                         Dim key As String = ""
                         Try
                             ' the check made when the popup appeared; a fresh one only if there was none (and the file is still there)
                             Dim tr As TrustResult = If(FileTrust.LastKnown(programPath),
                                                        If(File.Exists(programPath), FileTrust.Verify(programPath), Nothing))
                             key = FileTrust.RememberKey(programPath, tr)
                             If key = "" AndAlso tr IsNot Nothing AndAlso tr.IsMicrosoft Then
                                 Log.Write("Not remembered (a risky tool, or no file name): " & programPath)
                             End If
                         Catch ex As Exception
                             Log.Write("Could not check " & programPath, ex)
                         End Try
                         If key = "" Then Return
                         Try
                             BeginInvoke(Sub()
                                             If _settings.RememberedMicrosoftApps.Contains(key) Then Return
                                             _settings.RememberedMicrosoftApps.Add(key)
                                             _settings.Save()
                                             Log.Write("Remembered Microsoft-signed app " & key & " (allowed from " & programPath & ")")
                                         End Sub)
                         Catch ex As InvalidOperationException
                         End Try
                     End Sub)
        End Sub

        ' ---- auto-allow Microsoft-signed apps (outgoing only) ----
        Private Sub AutoAllow(info As ConnectionInfo, temporary As Boolean)
            Dim expires As DateTime? = If(temporary, DateTime.Now.AddHours(24), CType(Nothing, DateTime?))
            Try
                If info.Services.Count > 0 Then
                    ' svchost: allow only the services that run in this process
                    For Each svc In info.Services
                        _fw.AddServiceRule(svc, False, True)
                        _known.Add(ConnectionMonitor.MakeServiceKey(svc, False))
                    Next
                Else
                    If info.IsStorePackage Then
                        Try
                            _fw.AddPackageRule(info.PackageFamily, False, True)
                            _known.Add(ConnectionMonitor.MakePackageKey(info.PackageFamily, False))
                        Catch ex As Exception
                            Log.Write("Package rule failed during auto-allow", ex)
                        End Try
                    End If
                    _fw.AddRule(info.Path, False, True, expires)
                    _known.Add(ConnectionMonitor.MakeKey(info.Path, False))
                End If
                _autoNames.Add(info.DisplayName)
                _autoTimer.Stop()
                _autoTimer.Start()       ' one summary notification after the burst is over
            Catch ex As Exception
                If Not File.Exists(info.Path) AndAlso info.Services.Count = 0 Then
                    ' already verified and allowed, but the program closed and was deleted (Temp copies): nothing to do
                    Log.Write("Auto-allowed " & info.Path & ", but it was already deleted: no rule needed")
                ElseIf FirewallManager.IsAppDataError(ex) Then
                    ' your settings already allow this app; asking you wouldn't help, Windows would refuse your Allow
                    ' the same way. It's tried again at its next connection.
                    Log.Write("Auto-allow: Windows Firewall refused the rule for " & info.Path & ", will try again next time (not asking)", ex)
                Else
                    Log.Write("Auto-allow failed for " & info.Path, ex)
                    QueueForToast(info)      ' fall back to asking
                    Return
                End If
            End Try
            _pending.Remove(info.Key)
            UpdateTrayIcon()
        End Sub

        Private Sub OnAutoTimer(sender As Object, e As EventArgs)
            _autoTimer.Stop()
            If _autoNames.Count = 0 Then Return
            Dim names As List(Of String) = _autoNames.Distinct().ToList()
            _autoNames.Clear()
            Dim shown As String = String.Join(", ", names.Take(4)) & If(names.Count > 4, Tr(" and {0} more", names.Count - 4), "")
            NativeTray.ShowBalloon(_tray, Tr("Simple Firewall"), Tr("Allowed {0} Microsoft-signed app(s): {1}", names.Count, shown))
            _flash = Tr("Auto-allowed {0} Microsoft-signed app(s)", names.Count)
            LoadRules()
        End Sub

        ' =====================================================================
        '  Remove rules of applications that are no longer installed
        ' =====================================================================

        Private Sub OnRemoveMissing(sender As Object, e As EventArgs)
            Dim missing As List(Of RuleInfo)
            Try
                Cursor = Cursors.WaitCursor
                missing = _fw.GetMissingAppRules(chkAll.Checked)
            Catch ex As Exception
                Log.Write("Searching for missing apps failed", ex)
                MessageBox.Show(Me, ex.Message, Tr("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                Return
            Finally
                Cursor = Cursors.Default
            End Try

            If missing.Count = 0 Then
                MessageBox.Show(Me, Tr("No rules for applications that are no longer installed were found.") &
                                If(chkAll.Checked, "", vbCrLf & vbCrLf & Tr("(Only rules created by Simple Firewall were checked. Tick ""Include system rules"" to check all rules.)")),
                                Tr("Remove missing apps"), MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If

            Using dlg As New MissingAppsDialog(missing)
                If dlg.ShowDialog(Me) <> DialogResult.OK Then Return
                If dlg.Selected.Any(Function(r) r.IsOurs) Then RuleBackups.TryCreate(_fw, "remove-missing")
                Dim removed As Integer = 0
                For Each r In dlg.Selected
                    Try
                        _fw.RemoveRule(r.Name)
                        removed += 1
                    Catch ex As Exception
                        Log.Write("Could not remove rule " & r.Name, ex)
                    End Try
                Next
                _ignored.Clear()
                _monitor.ResetSeen()
                _flash = Tr("Removed {0} rule(s) of missing applications", removed)
                RefreshAll()
            End Using
        End Sub

        ' =====================================================================
        '  Tamper alerts: other programs changing the firewall
        ' =====================================================================

        Private Sub StartFirewallWatcher()
            If Not _settings.AlertOnFirewallChanges AndAlso Not _settings.SelfHealRules Then Return
            Try
                _fwWatcher.Start()
            Catch ex As Exception
                Log.Write("Could not watch the firewall log", ex)
            End Try
        End Sub

        ' called on a thread-pool thread
        Private Sub OnFirewallChanged(sender As Object, c As FirewallChange)
            Try
                If IsDisposed OrElse Not IsHandleCreated Then Return
                BeginInvoke(Sub() HandleFirewallChange(c))
            Catch ex As InvalidOperationException
            End Try
        End Sub

        Private Sub HandleFirewallChange(c As FirewallChange)
            ' changes made through our own code right now (the event may not name the program)
            If c.ModifyingApplication = "" AndAlso (DateTime.UtcNow - _fw.LastOwnChangeUtc).TotalSeconds < 3 Then Return

            Dim who As String = If(c.ModifyingApplication <> "", Path.GetFileName(c.ModifyingApplication), Tr("another program"))
            Select Case c.EventId
                Case 2004, 2005, 2006
                    If c.RuleName.StartsWith("VBFW", StringComparison.OrdinalIgnoreCase) Then
                        _externalChange = True
                        Dim verb As String = If(c.EventId = 2004, "added", If(c.EventId = 2005, "changed", "deleted"))
                        QueueAlert(Tr("{0} {1} the rule ""{2}"", which Simple Firewall manages.", who, verb, c.RuleName))
                        _alertNeedsRefresh = True
                    End If
                Case 2033
                    _externalChange = True
                    QueueAlert(Tr("{0} deleted ALL Windows Firewall rules.", who))
                    _alertNeedsRefresh = True
                Case Else
                    ' a setting changed: look at what it is now
                    If Not _settings.AlertOnFirewallChanges Then Return
                    Try
                        If Not _fw.IsFirewallEnabled() Then
                            QueueAlert(Tr("The Windows Firewall is now OFF (changed by {0}).", who))
                        ElseIf _strictActive AndAlso _fw.GetDefaultOutbound().Any(Function(v) v = 1) Then
                            QueueAlert(Tr("Strict mode is on, but the default outbound action was changed by {0}.", who))
                        End If
                    Catch ex As Exception
                        Log.Write("Could not check the firewall state after a change", ex)
                    End Try
            End Select
        End Sub

        Private Sub QueueAlert(message As String)
            _alerts.Add(message)
            Log.Write("SECURITY ALERT: " & message)
            _alertTimer.Stop()
            _alertTimer.Start()        ' one notification for a burst of changes
        End Sub

        Private Sub OnAlertTimer(sender As Object, e As EventArgs)
            _alertTimer.Stop()
            If _alerts.Count = 0 Then Return
            Dim text As String = If(_alerts.Count = 1, _alerts(0), Tr("{0} firewall changes by other programs. First: {1}", _alerts.Count, _alerts(0)))
            _alerts.Clear()
            EnsureSelfRule()          ' in case our own rule was deleted or changed too
            If _externalChange Then
                _externalChange = False
                Dim healed As Integer = HealRules()
                If healed > 0 Then
                    text = Tr("Put back the Simple Firewall rules that another program changed. ") & text &
                           Tr(" (Settings: turn off ""Undo rule changes made by other programs"" if you made this change yourself.)")
                ElseIf Not _settings.AlertOnFirewallChanges Then
                    _alertNeedsRefresh = False         ' alerts are off and nothing had to be put back: just refresh
                    RefreshFromWindows()
                    Return
                End If
            End If
            If text.Length > 250 Then text = text.Substring(0, 247) & "..."
            NativeTray.ShowBalloon(_tray, Tr("Simple Firewall - security alert"), text, True)
            _flash = text
            If _alertNeedsRefresh Then
                _alertNeedsRefresh = False
                RefreshFromWindows()
            Else
                ApplyFilter()
            End If
            UpdateStatus()
        End Sub

        ' =====================================================================
        '  Updates (GitHub releases)
        ' =====================================================================

        Private Sub OnUpdateTick(sender As Object, e As EventArgs)
            _updateTimer.Interval = 6 * 60 * 60 * 1000       ' then every 6 hours
            If SelfCheck.Result = SelfCheckResult.Unknown Then StartSelfCheck(0)   ' was offline at startup
            If _settings.AutoCheckUpdates Then CheckForUpdates(False)
        End Sub

        Private Async Sub CheckForUpdates(manual As Boolean)
            If _updateBusy Then Return
            _updateBusy = True
            Try
                Dim info As UpdateInfo = Nothing
                Dim failure As String = ""
                Try
                    info = Await Updater.GetLatestAsync()
                Catch ex As Exception
                    failure = ex.Message
                    Log.Write("Update check failed", ex)
                End Try

                If failure <> "" Then
                    If manual Then MessageBox.Show(Me, Tr("Could not check for updates:") & vbCrLf & failure, Tr("Updates"), MessageBoxButtons.OK, MessageBoxIcon.Warning)
                    Return
                End If

                If info Is Nothing OrElse info.Version <= Updater.CurrentVersion() Then
                    _update = Nothing
                    lblUpdate.Visible = False
                    UpdateTrayIcon()
                    If manual Then
                        MessageBox.Show(Me, Tr("You are up to date (version {0}).", Updater.CurrentVersion().ToString(3)), Tr("Updates"),
                                        MessageBoxButtons.OK, MessageBoxIcon.Information)
                    End If
                    Return
                End If

                _update = info
                UpdateTrayIcon()
                lblUpdate.Text = Tr("Update available: v{0} - click to install", info.Version.ToString(3))
                Dim wasVisible As Boolean = lblUpdate.Visible
                lblUpdate.Visible = True
                If Not wasVisible Then StartUpdateFlash()
                If _settings.LastNotifiedVersion <> info.Version.ToString() Then
                    _settings.LastNotifiedVersion = info.Version.ToString()
                    _settings.Save()
                    NativeTray.ShowBalloon(_tray, Tr("Simple Firewall"), Tr("Version {0} is available.", info.Version.ToString(3)))
                End If

                If manual Then
                    _updateBusy = False
                    Await InstallUpdateAsync(False)
                ElseIf _settings.AutoInstallUpdates Then
                    _updateBusy = False
                    Await InstallUpdateAsync(True)
                End If
            Finally
                _updateBusy = False
            End Try
        End Sub

        Private Async Sub OnUpdateLabelClick(sender As Object, e As EventArgs)
            If _installing Then Return                     ' already downloading / installing: the label shows progress
            ' a check may be running in the background (every few hours): wait for it instead of ignoring the click
            Dim waited As Integer = 0
            While _updateBusy AndAlso waited < 70000
                Await Task.Delay(250)
                waited += 250
            End While
            If _updateBusy Then
                MessageBox.Show(Me, Tr("The update check is taking too long. Try again in a minute."), Tr("Updates"),
                                MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If
            If _update Is Nothing Then
                CheckForUpdates(True)                      ' nothing known (yet): check now, it offers to install
                Return
            End If
            Await InstallUpdateAsync(False)
        End Sub

        Private Async Function InstallUpdateAsync(auto As Boolean) As Task
            Dim info As UpdateInfo = _update
            If info Is Nothing OrElse _updateBusy OrElse _installing Then Return
            _updateBusy = True
            _installing = True
            Dim label As String = lblUpdate.Text
            Try
                If Updater.IsDevBuild() Then
                    If Not auto AndAlso MessageBox.Show(Me, Tr("This is a development build, which does not update itself. Open the releases page?"),
                                                        Tr("Updates"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then
                        Process.Start(New ProcessStartInfo(If(info.PageUrl <> "", info.PageUrl, Updater.ReleasesPage)) With {.UseShellExecute = True})
                    End If
                    Return
                End If

                If Not auto Then
                    Dim notes As String = Updater.SimpleNotes(info.Notes)
                    If MessageBox.Show(Me,
                        Tr("Version {0} is available (you have {1}).", info.Version.ToString(3), Updater.CurrentVersion().ToString(3)) &
                        If(notes <> "", vbCrLf & vbCrLf & Tr("What's new:") & vbCrLf & notes, "") & vbCrLf & vbCrLf &
                        Tr("Download and install it now? Simple Firewall will restart."),
                        Tr("Update Simple Firewall"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
                End If

                Dim prepared As PreparedUpdate = Nothing
                Try
                    lblUpdate.Text = Tr("Downloading update... 0%")
                    prepared = Await Updater.PrepareAsync(info, Sub(p) lblUpdate.Text = Tr("Downloading update... {0}%", p))
                Catch ex As Exception
                    Log.Write("Update download failed", ex)
                    lblUpdate.Text = label
                    If auto Then
                        NativeTray.ShowBalloon(_tray, Tr("Simple Firewall"), Tr("The update could not be downloaded: ") & ex.Message, True)
                    Else
                        MessageBox.Show(Me, ex.Message, Tr("Update failed"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                    End If
                    Return
                End Try

                If Not prepared.Verified Then
                    lblUpdate.Text = label
                    If auto Then
                        NativeTray.ShowBalloon(_tray, Tr("Simple Firewall"), Tr("An update is available, but this release has no published checksum, so it was not installed automatically. Click the update label to install it manually."), True)
                        Return
                    End If
                    If MessageBox.Show(Me, Tr("This release does not publish a SHA-256 checksum, so the download could not be verified.") & vbCrLf & vbCrLf & Tr("Install it anyway?"),
                                       Tr("Unverified update"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) <> DialogResult.Yes Then Return
                End If

                lblUpdate.Text = Tr("Installing update...")
                Try
                    RuleBackups.TryCreate(_fw, "update")
                    Updater.Recheck(prepared)           ' the file must still be exactly the one that was checked
                    _updating = True                    ' exit without the lockdown prompt
                    If prepared.UseInstaller Then Updater.LaunchInstaller(prepared.FilePath) Else Updater.LaunchPortableSwap(prepared.FilePath)
                    _exiting = True
                    Close()
                Catch ex As Exception
                    _updating = False
                    _exiting = False
                    Log.Write("Starting the update failed", ex)
                    lblUpdate.Text = label
                    MessageBox.Show(Me, ex.Message, Tr("Update failed"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                End Try
            Finally
                _updateBusy = False
                _installing = False
            End Try
        End Function

    End Class
End Namespace
