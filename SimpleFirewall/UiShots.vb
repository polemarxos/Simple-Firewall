Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Windows.Forms

Namespace SimpleFirewall

    ''' <summary>
    ''' "--ui-shot folder": draws the LAN tab with made-up devices (dark/light, English/Greek) and saves PNGs, so the
    ''' layout can be checked on a build machine without a network or a firewall. Touches nothing else.
    ''' </summary>
    Public Module UiShots

        Private Function Demo() As LanPageState
            Dim now = DateTime.Now
            Dim d = Function(mac As String, ip As String, kind As String, online As Boolean) New LanDevice With {
                .Mac = mac, .Ip = ip, .Kind = kind, .Online = online, .FirstSeen = now.AddDays(-20), .LastSeen = If(online, now, now.AddHours(-5))}
            Dim router = d("98:DE:D0:11:22:33", "192.168.1.1", "router", True)
            router.Vendor = "TP-Link" : router.UpnpName = "Archer AX55" : router.UpnpMaker = "TP-Link" : router.UpnpModel = "Archer AX55 1.0"
            router.IsRouter = True : router.Ttl = 64
            Dim pc = d("F0:D5:BF:44:55:66", "192.168.1.10", "thispc", True)
            pc.Vendor = "Intel Corporate" : pc.NetbiosName = "DESKTOP-MSI" : pc.IsThisPc = True
            Dim tv = d("8C:79:F5:12:34:56", "192.168.1.30", "tv", True)
            tv.Vendor = "Samsung" : tv.UpnpName = "[TV] Living room" : tv.UpnpMaker = "Samsung Electronics" : tv.UpnpModel = "QE55Q80A"
            tv.UpnpType = "urn:schemas-upnp-org:device:MediaRenderer:1" : tv.Server = "Linux/4.1 UPnP/1.0 Samsung/1.0" : tv.Ttl = 64
            tv.OpenPorts = New List(Of Integer) From {8008, 8080} : tv.PortsChecked = now.AddMinutes(-3)
            Dim phone = d("DA:A1:19:7C:00:01", "192.168.1.21", "phone", True)
            phone.MdnsName = "Marias-iPhone" : phone.CustomName = "Maria's phone" : phone.Ttl = 64
            Dim phone2 = d("CA:12:33:9A:00:02", "192.168.1.24", "phone", True)
            phone2.HostName = "redmi-note-13.lan" : phone2.Ttl = 64
            Dim printer = d("64:EB:8C:01:02:03", "192.168.1.40", "printer", True)
            printer.Vendor = "Seiko Epson" : printer.MdnsName = "EPSON-ET-2850" : printer.Ttl = 64
            Dim nas = d("00:11:32:AA:BB:CC", "192.168.1.50", "nas", True)
            nas.Vendor = "Synology" : nas.UpnpName = "DiskStation" : nas.UpnpModel = "DS220+" : nas.Ttl = 64
            Dim plug = d("A4:CF:12:00:11:22", "192.168.1.61", "smarthome", True)
            plug.Vendor = "Espressif" : plug.HostName = "shelly-plug-s.lan"
            Dim cam = d("BC:51:FE:00:00:09", "192.168.1.70", "camera", True)
            cam.Vendor = "Hangzhou Hikvision" : cam.HostName = "garage-cam.lan"
            Dim tablet = d("E2:44:01:7F:00:05", "192.168.1.27", "phone", False)
            tablet.MdnsName = "Nikos-iPad"
            Dim s As New LanPageState With {.WatchOn = True, .AlertsOn = True, .NetworkName = "Home WiFi", .Cidr = "192.168.1.0/24",
                                            .LastScan = now.AddMinutes(-2),
                                            .Devices = New List(Of LanDevice) From {router, pc, tv, phone, phone2, printer, nas, plug, cam, tablet}}
            s.Blocked("BC:51:FE:00:00:09") = "192.168.1.70"
            Return s
        End Function

        Public Sub Render(folder As String)
            Directory.CreateDirectory(folder)
            Application.EnableVisualStyles()
            Application.SetCompatibleTextRenderingDefault(False)
            For Each language In {"en", "el"}
                For Each mode In {ThemeMode.Dark, ThemeMode.Light}
                    Lang.Init(language)
                    UiTheme.SetMode(mode)
                    For Each shotKind In {"list", "intro", "public"}
                        Dim watchOn As Boolean = (shotKind <> "intro")
                        Dim name As String = $"lan-{language}-{If(mode = ThemeMode.Dark, "dark", "light")}-{shotKind}"
                        Using f As New Form() With {.ClientSize = New Size(1020, 640), .StartPosition = FormStartPosition.Manual,
                                                    .Location = New Point(0, 0), .FormBorderStyle = FormBorderStyle.None, .TopMost = True,
                                                    .AutoScaleDimensions = New SizeF(96.0F, 96.0F), .AutoScaleMode = AutoScaleMode.Dpi,
                                                    .Font = New Font("Segoe UI", 9.0F), .ShowInTaskbar = False}
                            Dim page As New LanPage()
                            f.Controls.Add(page)
                            Dim st = Demo()
                            st.WatchOn = watchOn
                            If shotKind = "public" Then
                                st.NotPrivate = True
                                st.NetworkName = "Network 2"
                                st.Devices.Clear()
                                st.LastScan = Nothing
                            End If
                            page.SetState(st)
                            page.SelectDevice("8C:79:F5:12:34:56")
                            UiTheme.Apply(f)
                            f.Show()
                            For i = 1 To 20
                                Application.DoEvents()
                                Threading.Thread.Sleep(25)
                            Next
                            Using bmp As New Bitmap(f.Width, f.Height)
                                f.DrawToBitmap(bmp, New Rectangle(0, 0, f.Width, f.Height))
                                bmp.Save(Path.Combine(folder, name & "-draw.png"), ImageFormat.Png)
                            End Using
                            Try
                                Using bmp As New Bitmap(f.Width, f.Height), g = Graphics.FromImage(bmp)
                                    g.CopyFromScreen(f.Location, Point.Empty, f.Size)
                                    bmp.Save(Path.Combine(folder, name & ".png"), ImageFormat.Png)
                                End Using
                            Catch ex As Exception
                                File.WriteAllText(Path.Combine(folder, name & "-screen-error.txt"), ex.ToString())
                            End Try
                            f.Close()
                        End Using
                    Next
                Next
            Next
        End Sub
    End Module
End Namespace
