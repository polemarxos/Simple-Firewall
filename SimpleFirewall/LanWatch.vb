Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Net
Imports System.Text
Imports System.Text.Json
Imports System.Text.Json.Serialization

Namespace SimpleFirewall

    ''' <summary>One device seen on the local network, keyed by its MAC address.</summary>
    Public Class LanDevice
        Public Property Mac As String = ""            ' AA:BB:CC:DD:EE:FF
        Public Property Ip As String = ""
        Public Property Vendor As String = ""         ' from the MAC prefix (IEEE list)
        Public Property CustomName As String = ""     ' your own name for it
        Public Property HostName As String = ""       ' reverse DNS (usually from the router)
        Public Property NetbiosName As String = ""    ' Windows name
        Public Property MdnsName As String = ""       ' Bonjour / mDNS name (Apple, Android, printers, ...)
        Public Property UpnpName As String = ""       ' UPnP "friendly name"
        Public Property UpnpMaker As String = ""
        Public Property UpnpModel As String = ""
        Public Property UpnpType As String = ""       ' urn:schemas-upnp-org:device:MediaRenderer:1 ...
        Public Property Server As String = ""         ' SSDP SERVER header, e.g. "Linux/4.9 UPnP/1.0 ..."
        Public Property Ttl As Integer                ' from the ping reply, for the system guess
        Public Property Kind As String = "unknown"
        Public Property FirstSeen As DateTime
        Public Property LastSeen As DateTime
        Public Property OpenPorts As List(Of Integer) = New List(Of Integer)()
        Public Property PortsChecked As DateTime?

        <JsonIgnore> Public Property Online As Boolean
        <JsonIgnore> Public Property IsRouter As Boolean
        <JsonIgnore> Public Property IsThisPc As Boolean

        ''' <summary>Phones and newer PCs use a made-up MAC per network ("private address"): the maker can't be known.</summary>
        <JsonIgnore> Public ReadOnly Property IsRandomMac As Boolean
            Get
                Return LanWatch.IsRandomMac(Mac)
            End Get
        End Property

        ''' <summary>The best name we have: yours, then what the device calls itself, then the maker, then the address.</summary>
        <JsonIgnore> Public ReadOnly Property DisplayName As String
            Get
                For Each n In {CustomName, UpnpName, MdnsName, NetbiosName, LanWatch.ShortHostName(HostName)}
                    If Not String.IsNullOrWhiteSpace(n) Then Return n.Trim()
                Next
                If IsThisPc Then Return Environment.MachineName
                If Vendor <> "" Then Return Vendor
                Return Ip
            End Get
        End Property

        ''' <summary>The name the device announces (not yours), used to recognise a phone after it changes its private MAC.</summary>
        <JsonIgnore> Public ReadOnly Property OwnName As String
            Get
                For Each n In {MdnsName, NetbiosName, LanWatch.ShortHostName(HostName), UpnpName}
                    If Not String.IsNullOrWhiteSpace(n) Then Return n.Trim()
                Next
                Return ""
            End Get
        End Property
    End Class

    ''' <summary>The devices seen on one network (one router).</summary>
    Public Class LanNetworkRecord
        Public Property Name As String = ""
        Public Property Baselined As Boolean          ' first full scan done: from now on new devices are reported
        Public Property Devices As List(Of LanDevice) = New List(Of LanDevice)()
    End Class

    ''' <summary>The network this PC is on right now.</summary>
    Public Class LanNetworkInfo
        Public Property AdapterId As String = ""
        Public Property AdapterName As String = ""
        Public Property LocalIp As IPAddress
        Public Property Mask As IPAddress
        Public Property Gateway As IPAddress
        Public Property LocalMac As String = ""
        Public Property GatewayMac As String = ""
        Public Property IsWireless As Boolean
        ''' <summary>One list of devices per router, so a laptop's home and work networks don't mix.</summary>
        Public ReadOnly Property Key As String
            Get
                Return If(GatewayMac <> "", GatewayMac, If(Gateway Is Nothing, "", Gateway.ToString()))
            End Get
        End Property
        Public ReadOnly Property Cidr As String
            Get
                If LocalIp Is Nothing OrElse Mask Is Nothing Then Return ""
                Return LanWatch.NetworkAddress(LocalIp, Mask).ToString() & "/" & LanWatch.PrefixLength(Mask)
            End Get
        End Property
    End Class

    ''' <summary>Pure logic for the LAN tab (tested): MAC handling, makers, names, device type, merging scan results.</summary>
    Public Module LanWatch

        ' ---------------- MAC addresses and makers ----------------

        Public Function NormalizeMac(mac As String) As String
            If mac Is Nothing Then Return ""
            Dim hex As New StringBuilder()
            For Each c In mac.ToUpperInvariant()
                If Uri.IsHexDigit(c) Then hex.Append(c)
            Next
            If hex.Length <> 12 Then Return ""
            Dim s As String = hex.ToString()
            If s = "000000000000" OrElse s = "FFFFFFFFFFFF" Then Return ""
            Return String.Join(":", Enumerable.Range(0, 6).Select(Function(i) s.Substring(i * 2, 2)))
        End Function

        ''' <summary>The "locally administered" bit: set on private / random addresses (phones, Windows random hardware addresses).</summary>
        Public Function IsRandomMac(mac As String) As Boolean
            Dim m As String = NormalizeMac(mac)
            If m = "" Then Return False
            Return (Convert.ToInt32(m.Substring(0, 2), 16) And &H2) <> 0
        End Function

        Private _oui As Dictionary(Of String, String)
        Private ReadOnly _ouiLock As New Object()

        ''' <summary>Loads the maker list (embedded oui.txt.gz, about 40,000 entries) on first use.</summary>
        Friend Sub LoadVendors(Optional source As Stream = Nothing)
            SyncLock _ouiLock
                If _oui IsNot Nothing AndAlso source Is Nothing Then Return
                Dim d As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
                Try
                    Dim s As Stream = If(source, GetType(LanWatch).Assembly.GetManifestResourceStream("oui.txt.gz"))
                    If s IsNot Nothing Then
                        Using gz As New GZipStream(s, CompressionMode.Decompress), r As New StreamReader(gz, Encoding.UTF8)
                            Dim line As String = r.ReadLine()
                            While line IsNot Nothing
                                Dim tab As Integer = line.IndexOf(ChrW(9))
                                If tab = 6 Then d(line.Substring(0, 6)) = line.Substring(7)
                                line = r.ReadLine()
                            End While
                        End Using
                    End If
                Catch ex As Exception
                    Log.Write("Could not load the device maker list", ex)
                End Try
                _oui = d
            End SyncLock
        End Sub

        Public Function VendorFor(mac As String) As String
            Dim m As String = NormalizeMac(mac)
            If m = "" OrElse IsRandomMac(m) Then Return ""
            LoadVendors()
            Dim v As String = Nothing
            Return If(_oui.TryGetValue(m.Replace(":", "").Substring(0, 6), v), v, "")
        End Function

        ' ---------------- names ----------------

        ''' <summary>"desktop-abc.lan" -> "desktop-abc"; IP-looking names are dropped.</summary>
        Public Function ShortHostName(host As String) As String
            If String.IsNullOrWhiteSpace(host) Then Return ""
            Dim h As String = host.Trim().TrimEnd("."c)
            Dim ip As IPAddress = Nothing
            If IPAddress.TryParse(h, ip) Then Return ""
            Dim dot As Integer = h.IndexOf("."c)
            If dot > 0 Then h = h.Substring(0, dot)
            Return h
        End Function

        ''' <summary>Text from other devices goes into the UI and the log: printable, single line, at most 80 characters.</summary>
        Public Function CleanName(s As String) As String
            If String.IsNullOrEmpty(s) Then Return ""
            Dim sb As New StringBuilder()
            For Each c In s
                If Char.IsControl(c) OrElse Char.GetUnicodeCategory(c) = Globalization.UnicodeCategory.Format Then
                    sb.Append(" "c)
                Else
                    sb.Append(c)
                End If
                If sb.Length >= 80 Then Exit For
            Next
            Return String.Join(" ", sb.ToString().Split(New Char() {" "c}, StringSplitOptions.RemoveEmptyEntries))
        End Function

        ' ---------------- the network ----------------

        Public Function PrefixLength(mask As IPAddress) As Integer
            Dim n As Integer = 0
            For Each b In mask.GetAddressBytes()
                Dim v As Integer = b
                While v <> 0
                    n += v And 1
                    v >>= 1
                End While
            Next
            Return n
        End Function

        Public Function NetworkAddress(ip As IPAddress, mask As IPAddress) As IPAddress
            Dim a = ip.GetAddressBytes()
            Dim m = mask.GetAddressBytes()
            Dim r(3) As Byte
            For i = 0 To 3
                r(i) = CByte(a(i) And m(i))
            Next
            Return New IPAddress(r)
        End Function

        Public Function IsPrivate(ip As IPAddress) As Boolean
            If ip Is Nothing OrElse ip.AddressFamily <> Sockets.AddressFamily.InterNetwork Then Return False
            Dim b = ip.GetAddressBytes()
            Return b(0) = 10 OrElse (b(0) = 172 AndAlso b(1) >= 16 AndAlso b(1) <= 31) OrElse (b(0) = 192 AndAlso b(1) = 168)
        End Function

        ''' <summary>
        ''' The addresses to check: every host of the network, but at most a /22 (1,022 addresses); a bigger network
        ''' is limited to the /24 around this PC, so a scan stays a few seconds of light traffic.
        ''' </summary>
        Public Function HostsToScan(localIp As IPAddress, mask As IPAddress) As List(Of IPAddress)
            Dim prefix As Integer = PrefixLength(mask)
            If prefix < 22 Then
                prefix = 24
                mask = New IPAddress(New Byte() {255, 255, 255, 0})
            End If
            Dim res As New List(Of IPAddress)
            If prefix > 30 Then Return res
            Dim net = NetworkAddress(localIp, mask).GetAddressBytes()
            Dim baseNum As UInteger = (CUInt(net(0)) << 24) Or (CUInt(net(1)) << 16) Or (CUInt(net(2)) << 8) Or net(3)
            Dim count As UInteger = (1UI << (32 - prefix))
            For i As UInteger = 1 To count - 2UI                 ' skip the network and broadcast addresses
                Dim n As UInteger = baseNum + i
                Dim ip As New IPAddress(New Byte() {CByte(n >> 24), CByte((n >> 16) And 255UI), CByte((n >> 8) And 255UI), CByte(n And 255UI)})
                If Not ip.Equals(localIp) Then res.Add(ip)
            Next
            Return res
        End Function

        ' ---------------- what kind of device ----------------

        Private Function Has(text As String, ParamArray words As String()) As Boolean
            If String.IsNullOrEmpty(text) Then Return False
            For Each w In words
                If text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
            Next
            Return False
        End Function

        ''' <summary>A best guess from what the device told us. Keys: thispc, router, pc, phone, tv, printer, nas, console, camera, media, smarthome, unknown.</summary>
        Public Function GuessKind(d As LanDevice) As String
            If d.IsThisPc Then Return "thispc"
            If d.IsRouter OrElse Has(d.UpnpType, "InternetGatewayDevice", "WLANAccessPoint") Then Return "router"

            Dim names As String = String.Join(" ", d.CustomName, d.UpnpName, d.MdnsName, d.NetbiosName, d.HostName, d.UpnpModel, d.UpnpMaker)
            Dim v As String = d.Vendor
            Dim ports = If(d.OpenPorts, New List(Of Integer)())

            If Has(d.UpnpType, "Printer") OrElse Has(names, "printer", "laserjet", "officejet", "deskjet", "pixma", "ecotank") OrElse
               Has(v, "Seiko Epson", "Brother", "Canon", "Kyocera", "Lexmark", "Xerox", "Ricoh", "Konica") OrElse
               ports.Contains(631) OrElse ports.Contains(9100) Then Return "printer"
            If Has(v, "Synology", "QNAP", "Asustor", "Western Digital", "Buffalo") OrElse Has(names, "diskstation", "nas-", "-nas", "mycloud") Then Return "nas"
            If Has(v, "Nintendo", "Sony Interactive") OrElse Has(names, "xbox", "playstation", "ps4", "ps5", "nintendo") Then Return "console"
            If Has(v, "Hikvision", "Dahua", "Reolink", "Axis", "Amcrest", "Ezviz", "Hangzhou") OrElse Has(names, "camera", "ipcam", "cam-") OrElse
               ports.Contains(554) Then Return "camera"
            If Has(d.UpnpType, "MediaRenderer", "tvdevice") OrElse Has(names, " tv", "tv ", "-tv", "_tv", "bravia", "webos", "tizen", "androidtv", "smarttv", "[tv]") Then Return "tv"
            If Has(v, "Sonos", "Bose", "Roku") OrElse Has(names, "chromecast", "google-home", "google-nest", "nest-", "sonos", "amazon-echo", "echo-", "homepod", "appletv", "apple tv", "shield-tv") OrElse
               ports.Contains(8008) OrElse ports.Contains(8009) Then Return "media"
            If Has(v, "Espressif", "Tuya", "Shelly", "Telink", "ITEAD", "Philips Lighting", "Signify", "Xiaomi Communications") AndAlso
               Not Has(names, "redmi", "xiaomi-", "poco", "mi-") Then Return "smarthome"
            If Has(names, "iphone", "ipad", "android", "galaxy", "pixel", "redmi", "poco", "oneplus", "huawei", "honor", "oppo", "realme", "phone", "tablet") Then Return "phone"
            If Has(names, "desktop-", "laptop-", "macbook", "imac", "mac-mini", "macmini", "pc-", "-pc", "workstation") OrElse
               d.NetbiosName <> "" OrElse ports.Contains(3389) OrElse ports.Contains(445) OrElse
               Has(v, "Raspberry Pi", "Intel", "Micro-Star", "ASUSTek", "Gigabyte", "Dell", "Lenovo") Then Return "pc"
            If d.IsRandomMac AndAlso d.Ttl > 0 AndAlso d.Ttl <= 64 Then Return "phone"
            If Has(v, "Apple") AndAlso d.Ttl > 0 AndAlso d.Ttl <= 64 Then Return "phone"
            Return "unknown"
        End Function

        Public Function KindText(kind As String) As String
            Select Case kind
                Case "thispc" : Return Tr("This PC")
                Case "router" : Return Tr("Router")
                Case "pc" : Return Tr("Computer")
                Case "phone" : Return Tr("Phone or tablet")
                Case "tv" : Return Tr("TV")
                Case "printer" : Return Tr("Printer")
                Case "nas" : Return Tr("Network storage")
                Case "console" : Return Tr("Game console")
                Case "camera" : Return Tr("Camera")
                Case "media" : Return Tr("Media player / speaker")
                Case "smarthome" : Return Tr("Smart home device")
                Case Else : Return Tr("Unknown")
            End Select
        End Function

        ''' <summary>The system, guessed from the starting TTL of the ping reply.</summary>
        Public Function SystemGuess(ttl As Integer) As String
            If ttl <= 0 Then Return ""
            If ttl <= 64 Then Return Tr("Linux, Android, iPhone or Mac")
            If ttl <= 128 Then Return Tr("Windows")
            Return Tr("Network equipment")
        End Function

        ' ---------------- merging a scan into the saved list ----------------

        ''' <summary>What changed after a scan.</summary>
        Public Class MergeResult
            Public Property NewDevices As New List(Of LanDevice)
            Public Property Changed As Boolean            ' something worth saving (not only "last seen")
        End Class

        ''' <summary>
        ''' Puts a scan into the saved list. A device is matched by MAC; a phone that switched to a new private MAC is
        ''' recognised by the name it announces. New devices are reported only after the first scan of this network.
        ''' </summary>
        Public Function Merge(rec As LanNetworkRecord, scanned As IEnumerable(Of LanDevice), now As DateTime) As MergeResult
            Dim res As New MergeResult()
            Dim byMac = rec.Devices.ToDictionary(Function(x) x.Mac, StringComparer.OrdinalIgnoreCase)
            For Each d In rec.Devices
                d.Online = False
            Next
            For Each s In scanned
                If s.Mac = "" Then Continue For
                Dim known As LanDevice = Nothing
                If Not byMac.TryGetValue(s.Mac, known) AndAlso s.IsRandomMac AndAlso s.OwnName <> "" Then
                    ' same phone, new private address: follow it instead of reporting a "new" device
                    known = rec.Devices.FirstOrDefault(Function(x) x.IsRandomMac AndAlso
                                                                  String.Equals(x.OwnName, s.OwnName, StringComparison.OrdinalIgnoreCase) AndAlso
                                                                  Not scanned.Any(Function(o) o IsNot s AndAlso String.Equals(o.Mac, x.Mac, StringComparison.OrdinalIgnoreCase)))
                    If known IsNot Nothing Then
                        byMac.Remove(known.Mac)
                        known.Mac = s.Mac
                        byMac(s.Mac) = known
                        res.Changed = True
                    End If
                End If
                If known Is Nothing Then
                    s.FirstSeen = now
                    s.LastSeen = now
                    s.Online = True
                    s.Kind = GuessKind(s)
                    rec.Devices.Add(s)
                    byMac(s.Mac) = s
                    res.Changed = True
                    If rec.Baselined AndAlso Not s.IsThisPc Then res.NewDevices.Add(s)
                    Continue For
                End If
                If MergeInto(known, s) Then res.Changed = True
                known.LastSeen = now
                known.Online = True
            Next
            If Not rec.Baselined Then
                rec.Baselined = True
                res.Changed = True
            End If
            Return res
        End Function

        ''' <summary>Copies what the scan learned; keeps what it didn't find this time. True if anything changed.</summary>
        Private Function MergeInto(known As LanDevice, s As LanDevice) As Boolean
            Dim changed As Boolean = False
            Dim take = Sub(getter As Func(Of LanDevice, String), setter As Action(Of LanDevice, String))
                           Dim nv As String = getter(s)
                           If Not String.IsNullOrEmpty(nv) AndAlso nv <> getter(known) Then
                               setter(known, nv)
                               changed = True
                           End If
                       End Sub
            take(Function(x) x.Ip, Sub(x, v) x.Ip = v)
            take(Function(x) x.Vendor, Sub(x, v) x.Vendor = v)
            take(Function(x) x.HostName, Sub(x, v) x.HostName = v)
            take(Function(x) x.NetbiosName, Sub(x, v) x.NetbiosName = v)
            take(Function(x) x.MdnsName, Sub(x, v) x.MdnsName = v)
            take(Function(x) x.UpnpName, Sub(x, v) x.UpnpName = v)
            take(Function(x) x.UpnpMaker, Sub(x, v) x.UpnpMaker = v)
            take(Function(x) x.UpnpModel, Sub(x, v) x.UpnpModel = v)
            take(Function(x) x.UpnpType, Sub(x, v) x.UpnpType = v)
            take(Function(x) x.Server, Sub(x, v) x.Server = v)
            If s.Ttl > 0 AndAlso s.Ttl <> known.Ttl Then known.Ttl = s.Ttl      ' not saved for this alone
            known.IsRouter = s.IsRouter
            known.IsThisPc = s.IsThisPc
            Dim kind As String = GuessKind(known)
            If kind <> known.Kind Then
                known.Kind = kind
                changed = True
            End If
            Return changed
        End Function
    End Module

    ''' <summary>
    ''' %ProgramData%\SimpleFirewall\lan-devices.json. Written only when a device is new or its details change (not
    ''' for "last seen" alone), plus once when the app closes.
    ''' </summary>
    Public Class LanStore
        Public Property Networks As Dictionary(Of String, LanNetworkRecord) = New Dictionary(Of String, LanNetworkRecord)(StringComparer.OrdinalIgnoreCase)

        <JsonIgnore> Public Shared FileOverride As String = Nothing      ' tests

        Public Shared Function FilePath() As String
            Return If(FileOverride, Path.Combine(SecureStore.Folder(), "lan-devices.json"))
        End Function

        Public Shared Function Load() As LanStore
            Try
                Dim f As String = FilePath()
                If File.Exists(f) Then
                    Dim s = JsonSerializer.Deserialize(Of LanStore)(File.ReadAllText(f))
                    If s IsNot Nothing AndAlso s.Networks IsNot Nothing Then
                        Dim fixedUp As New Dictionary(Of String, LanNetworkRecord)(s.Networks, StringComparer.OrdinalIgnoreCase)
                        s.Networks = fixedUp
                        For Each r In s.Networks.Values
                            If r.Devices Is Nothing Then r.Devices = New List(Of LanDevice)()
                            r.Devices.RemoveAll(Function(d) d Is Nothing OrElse LanWatch.NormalizeMac(d.Mac) = "")
                            For Each d In r.Devices
                                If d.OpenPorts Is Nothing Then d.OpenPorts = New List(Of Integer)()
                            Next
                        Next
                        Return s
                    End If
                End If
            Catch ex As Exception
                Log.Write("Could not read the LAN device list", ex)
            End Try
            Return New LanStore()
        End Function

        Public Sub Save()
            Try
                If FileOverride Is Nothing Then SecureStore.Ensure()
                Dim f As String = FilePath()
                Directory.CreateDirectory(Path.GetDirectoryName(f))
                Dim tmp As String = f & ".tmp"
                File.WriteAllText(tmp, JsonSerializer.Serialize(Me))
                File.Move(tmp, f, True)
            Catch ex As Exception
                Log.Write("Could not save the LAN device list", ex)
            End Try
        End Sub

        Public Function GetNetwork(key As String, name As String) As LanNetworkRecord
            Dim r As LanNetworkRecord = Nothing
            If Not Networks.TryGetValue(key, r) Then
                r = New LanNetworkRecord With {.Name = name}
                Networks(key) = r
            ElseIf name <> "" Then
                r.Name = name
            End If
            Return r
        End Function
    End Class
End Namespace
