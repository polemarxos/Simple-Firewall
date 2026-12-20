Imports System.Collections.Concurrent
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Net.Http
Imports System.Net.NetworkInformation
Imports System.Net.Sockets
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Xml

Namespace SimpleFirewall

    ''' <summary>
    ''' Finds the devices on the local network using only what Windows has: ARP (who answers at each address), ping
    ''' (for the system guess), reverse DNS, NetBIOS and Bonjour names, and UPnP descriptions. It only sends ordinary
    ''' requests; it never changes anything on the network. Everything other devices send back is treated as untrusted:
    ''' size limits, timeouts, no DTDs, bounds-checked parsing.
    ''' </summary>
    Public Module LanScanner

        ' ---------------- the current network ----------------

        ''' <summary>The network with the default gateway (private IPv4 only); Nothing when there isn't one.</summary>
        Public Function CurrentNetwork() As LanNetworkInfo
            Dim candidates As New List(Of LanNetworkInfo)
            For Each nic In NetworkInterface.GetAllNetworkInterfaces()
                Try
                    If nic.OperationalStatus <> OperationalStatus.Up Then Continue For
                    If nic.NetworkInterfaceType <> NetworkInterfaceType.Ethernet AndAlso
                       nic.NetworkInterfaceType <> NetworkInterfaceType.Wireless80211 AndAlso
                       nic.NetworkInterfaceType <> NetworkInterfaceType.GigabitEthernet Then Continue For
                    Dim props = nic.GetIPProperties()
                    Dim gw = props.GatewayAddresses.Select(Function(g) g.Address).
                        FirstOrDefault(Function(a) a.AddressFamily = AddressFamily.InterNetwork AndAlso Not a.Equals(IPAddress.Any))
                    If gw Is Nothing OrElse Not LanWatch.IsPrivate(gw) Then Continue For
                    Dim uni = props.UnicastAddresses.FirstOrDefault(Function(u) u.Address.AddressFamily = AddressFamily.InterNetwork AndAlso
                                                                                LanWatch.IsPrivate(u.Address) AndAlso u.IPv4Mask IsNot Nothing)
                    If uni Is Nothing Then Continue For
                    candidates.Add(New LanNetworkInfo With {
                        .AdapterId = nic.Id, .AdapterName = nic.Name, .LocalIp = uni.Address, .Mask = uni.IPv4Mask, .Gateway = gw,
                        .LocalMac = LanWatch.NormalizeMac(nic.GetPhysicalAddress().ToString()),
                        .IsWireless = (nic.NetworkInterfaceType = NetworkInterfaceType.Wireless80211)})
                Catch ex As Exception
                    Log.Write("Could not read a network adapter", ex)
                End Try
            Next
            ' a cable connection first, when both cable and Wi-Fi are up
            Dim best = candidates.OrderBy(Function(c) If(c.IsWireless, 1, 0)).FirstOrDefault()
            If best IsNot Nothing Then best.GatewayMac = ArpMac(best.Gateway)
            Return best
        End Function

        ''' <summary>What Windows calls this network and whether it's Public, Private or Domain.</summary>
        Public Class NetworkProfileInfo
            Public Property Category As Integer = -1          ' 0 public, 1 private, 2 domain, -1 unknown
            Public Property Name As String = ""
        End Class

        ''' <summary>
        ''' Windows keeps one profile per network it has seen, found by the router's MAC address:
        ''' HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList\Signatures\(Unmanaged|Managed)\* has
        ''' DefaultGatewayMac and ProfileGuid; ...\Profiles\{guid} has Category and ProfileName.
        ''' If that isn't found, the firewall's active profile is used (right when only one network is connected).
        ''' </summary>
        Public Function NetworkProfile(net As LanNetworkInfo) As NetworkProfileInfo
            Dim res As New NetworkProfileInfo()
            If net Is Nothing Then Return res
            Try
                Const root As String = "SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList"
                Using hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
                    For Each kind In {"Unmanaged", "Managed"}
                        Using sigs = hklm.OpenSubKey(root & "\Signatures\" & kind)
                            If sigs Is Nothing Then Continue For
                            For Each subName In sigs.GetSubKeyNames()
                                Using k = sigs.OpenSubKey(subName)
                                    Dim mac = TryCast(k?.GetValue("DefaultGatewayMac"), Byte())
                                    If mac Is Nothing OrElse mac.Length < 6 Then Continue For
                                    If LanWatch.NormalizeMac(BitConverter.ToString(mac, 0, 6)) <> net.GatewayMac Then Continue For
                                    Dim guid As String = CStr(k.GetValue("ProfileGuid"))
                                    If String.IsNullOrEmpty(guid) Then Continue For
                                    Using p = hklm.OpenSubKey(root & "\Profiles\" & guid)
                                        If p Is Nothing Then Continue For
                                        res.Category = CInt(p.GetValue("Category", -1))
                                        res.Name = LanWatch.CleanName(CStr(p.GetValue("ProfileName", "")))
                                        Return res
                                    End Using
                                End Using
                            Next
                        End Using
                    Next
                End Using
            Catch ex As Exception
                Log.Write("Could not read the network profile", ex)
            End Try
            ' fallback: the firewall's current profile (1 domain, 2 private, 4 public; several bits = several networks)
            Try
                Dim fw = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"))
                Dim types As Integer = CInt(fw.CurrentProfileTypes)
                If types = 2 Then res.Category = 1
                If types = 4 Then res.Category = 0
                If types = 1 Then res.Category = 2
            Catch ex As Exception
                Log.Write("Could not read the firewall profile", ex)
            End Try
            Return res
        End Function

        ' ---------------- ARP ----------------

        <DllImport("iphlpapi.dll", ExactSpelling:=True)>
        Private Function SendARP(destIp As UInteger, srcIp As UInteger, macAddr As Byte(), ByRef macLen As Integer) As Integer
        End Function

        ''' <summary>Asks "who has this address?" on the local network; the MAC of the answer, or "".</summary>
        Public Function ArpMac(ip As IPAddress) As String
            Try
                Dim mac(5) As Byte
                Dim len As Integer = 6
                Dim dest As UInteger = BitConverter.ToUInt32(ip.GetAddressBytes(), 0)
                If SendARP(dest, 0, mac, len) <> 0 OrElse len < 6 Then Return ""
                Return LanWatch.NormalizeMac(BitConverter.ToString(mac, 0, 6))
            Catch
                Return ""
            End Try
        End Function

        ' ---------------- the scan ----------------

        ''' <summary>
        ''' One full scan: ARP for every address (up to 1,022), then names and details for the ones that answered.
        ''' Light: a few hundred small packets, done in about 10-20 seconds.
        ''' </summary>
        Public Async Function ScanAsync(net As LanNetworkInfo, known As IEnumerable(Of LanDevice), ct As CancellationToken) As Task(Of List(Of LanDevice))
            Dim found As New ConcurrentDictionary(Of String, LanDevice)(StringComparer.OrdinalIgnoreCase)
            Dim queue As New ConcurrentQueue(Of IPAddress)(LanWatch.HostsToScan(net.LocalIp, net.Mask))
            ' SendARP blocks up to a few seconds for an empty address: plain threads, not the thread pool
            Dim workers As New List(Of Thread)
            For i = 1 To Math.Min(48, Math.Max(1, queue.Count))
                Dim t As New Thread(Sub()
                                        Dim ip As IPAddress = Nothing
                                        While Not ct.IsCancellationRequested AndAlso queue.TryDequeue(ip)
                                            Dim mac As String = ArpMac(ip)
                                            If mac <> "" Then found(mac) = New LanDevice With {.Mac = mac, .Ip = ip.ToString()}
                                        End While
                                    End Sub) With {.IsBackground = True, .Name = "LAN scan"}
                t.Start()
                workers.Add(t)
            Next
            Await Task.Run(Sub()
                               For Each t In workers
                                   t.Join()
                               Next
                           End Sub)
            ct.ThrowIfCancellationRequested()

            ' this PC
            If net.LocalMac <> "" Then found(net.LocalMac) = New LanDevice With {.Mac = net.LocalMac, .Ip = net.LocalIp.ToString(), .IsThisPc = True}

            Dim devices = found.Values.ToList()
            Dim knownByMac = If(known, Enumerable.Empty(Of LanDevice)()).ToDictionary(Function(d) d.Mac, StringComparer.OrdinalIgnoreCase)
            For Each d In devices
                d.Vendor = LanWatch.VendorFor(d.Mac)
                d.IsRouter = net.Gateway IsNot Nothing AndAlso d.Ip = net.Gateway.ToString()
                If d.IsThisPc Then d.NetbiosName = Environment.MachineName
            Next

            ' names and details, a few devices at a time
            Dim gate As New SemaphoreSlim(12)
            Dim jobs = devices.Where(Function(d) Not d.IsThisPc).Select(
                Async Function(d)
                    Await gate.WaitAsync(ct)
                    Try
                        Await FillDetailsAsync(d, ct)
                    Catch ex As OperationCanceledException
                        Throw
                    Catch ex As Exception
                        Log.Write("Could not read details of " & d.Ip, ex)
                    Finally
                        gate.Release()
                    End Try
                End Function).ToList()
            Dim upnp = SsdpAsync(net.LocalIp, ct)
            Await Task.WhenAll(jobs)
            Dim upnpReplies = Await upnp

            ' UPnP: the device description, only for devices that don't have one yet (once is enough)
            For Each kv In upnpReplies
                Dim d = devices.FirstOrDefault(Function(x) x.Ip = kv.Key)
                If d Is Nothing Then Continue For
                d.Server = LanWatch.CleanName(kv.Value.Server)
                Dim prev As LanDevice = Nothing
                If knownByMac.TryGetValue(d.Mac, prev) AndAlso prev.UpnpModel <> "" AndAlso prev.Ip = d.Ip Then Continue For
                Try
                    Await FetchUpnpAsync(d, kv.Value.Location, ct)
                Catch ex As Exception When Not TypeOf ex Is OperationCanceledException
                End Try
            Next
            Return devices
        End Function

        Private Async Function FillDetailsAsync(d As LanDevice, ct As CancellationToken) As Task
            Dim ip = IPAddress.Parse(d.Ip)
            Dim pingTask = PingTtlAsync(ip)
            Dim dnsTask = ReverseDnsAsync(ip)
            Dim nbTask = NetbiosNameAsync(ip, ct)
            Dim mdnsTask = MdnsNameAsync(ip, ct)
            Await Task.WhenAll(pingTask, dnsTask, nbTask, mdnsTask)
            d.Ttl = pingTask.Result
            d.HostName = LanWatch.CleanName(dnsTask.Result)
            d.NetbiosName = LanWatch.CleanName(nbTask.Result)
            d.MdnsName = LanWatch.CleanName(LanWatch.ShortHostName(mdnsTask.Result))
        End Function

        Private Async Function PingTtlAsync(ip As IPAddress) As Task(Of Integer)
            Try
                Using p As New Ping()
                    Dim r = Await p.SendPingAsync(ip, 1000)
                    If r.Status = IPStatus.Success AndAlso r.Options IsNot Nothing Then Return r.Options.Ttl
                End Using
            Catch
            End Try
            Return 0
        End Function

        Private Async Function ReverseDnsAsync(ip As IPAddress) As Task(Of String)
            Try
                Dim t = Dns.GetHostEntryAsync(ip)
                If Await Task.WhenAny(t, Task.Delay(2500)) Is t Then
                    Dim h As String = t.Result.HostName
                    If h <> ip.ToString() Then Return h
                End If
            Catch
            End Try
            Return ""
        End Function

        ' ---------------- NetBIOS (Windows names) ----------------

        ''' <summary>A NetBIOS "node status" request for "*", as "nbtstat -A" sends.</summary>
        Friend Function BuildNbstatQuery(id As UShort) As Byte()
            Dim b As New List(Of Byte) From {CByte(id >> 8), CByte(id And &HFF), 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, &H20}
            Dim name(15) As Byte
            name(0) = AscW("*"c)
            For Each x In name
                b.Add(CByte(AscW("A"c) + (x >> 4)))
                b.Add(CByte(AscW("A"c) + (x And &HF)))
            Next
            b.AddRange({0, 0, &H21, 0, 1})                  ' end of name, type NBSTAT, class IN
            Return b.ToArray()
        End Function

        ''' <summary>The computer name from a node status reply (first unique name with suffix 0x00), or "".</summary>
        Friend Function ParseNbstat(data As Byte(), len As Integer) As String
            Try
                If data Is Nothing OrElse len < 57 OrElse len > data.Length Then Return ""
                If (data(3) And &HF) <> 0 OrElse ((data(6) << 8) Or data(7)) < 1 Then Return ""   ' error or no answer
                Dim pos As Integer = SkipDnsName(data, len, 12)
                If pos < 0 OrElse pos + 10 > len Then Return ""
                Dim rtype As Integer = (data(pos) << 8) Or data(pos + 1)
                If rtype <> &H21 Then Return ""
                Dim rdLen As Integer = (data(pos + 8) << 8) Or data(pos + 9)
                pos += 10
                If pos >= len OrElse pos + rdLen > len Then Return ""
                Dim count As Integer = data(pos)
                pos += 1
                For i = 0 To count - 1
                    If pos + 18 > len Then Exit For
                    Dim suffix As Byte = data(pos + 15)
                    Dim group As Boolean = (data(pos + 16) And &H80) <> 0
                    If suffix = 0 AndAlso Not group Then
                        Return Encoding.ASCII.GetString(data, pos, 15).Trim(" "c, ChrW(0))
                    End If
                    pos += 18
                Next
            Catch
            End Try
            Return ""
        End Function

        Private Async Function NetbiosNameAsync(ip As IPAddress, ct As CancellationToken) As Task(Of String)
            Return ParseNbstatReply(Await UdpAskAsync(ip, 137, BuildNbstatQuery(CUShort(Random.Shared.Next(1, 65535))), 900, ct))
        End Function

        Private Function ParseNbstatReply(r As Byte()) As String
            If r Is Nothing Then Return ""
            Return ParseNbstat(r, r.Length)
        End Function

        ' ---------------- Bonjour / mDNS ----------------

        ''' <summary>A DNS PTR query for the reverse name of the address ("4.3.2.1.in-addr.arpa").</summary>
        Friend Function BuildPtrQuery(ip As IPAddress, id As UShort) As Byte()
            Dim b As New List(Of Byte) From {CByte(id >> 8), CByte(id And &HFF), 0, 0, 0, 1, 0, 0, 0, 0, 0, 0}
            Dim parts = ip.GetAddressBytes().Reverse().Select(Function(x) x.ToString()).Concat({"in-addr", "arpa"})
            For Each p In parts
                b.Add(CByte(p.Length))
                b.AddRange(Encoding.ASCII.GetBytes(p))
            Next
            b.AddRange({0, 0, 12, 0, 1})                    ' type PTR, class IN
            Return b.ToArray()
        End Function

        ''' <summary>The first PTR answer of a DNS reply ("Marias-iPhone.local"), or "".</summary>
        Friend Function ParseDnsPtr(data As Byte(), len As Integer) As String
            Try
                If data Is Nothing OrElse len < 12 OrElse len > data.Length Then Return ""
                If (data(2) And &H80) = 0 Then Return ""                      ' not a reply
                Dim qd As Integer = (data(4) << 8) Or data(5)
                Dim an As Integer = (data(6) << 8) Or data(7)
                Dim pos As Integer = 12
                For i = 1 To qd
                    pos = SkipDnsName(data, len, pos)
                    If pos < 0 Then Return ""
                    pos += 4
                Next
                For i = 1 To an
                    pos = SkipDnsName(data, len, pos)
                    If pos < 0 OrElse pos + 10 > len Then Return ""
                    Dim rtype As Integer = (data(pos) << 8) Or data(pos + 1)
                    Dim rdLen As Integer = (data(pos + 8) << 8) Or data(pos + 9)
                    pos += 10
                    If pos + rdLen > len Then Return ""
                    If rtype = 12 Then Return ReadDnsName(data, len, pos)
                    pos += rdLen
                Next
            Catch
            End Try
            Return ""
        End Function

        ''' <summary>Position after a (possibly compressed) DNS name, or -1 if it is malformed.</summary>
        Friend Function SkipDnsName(data As Byte(), len As Integer, pos As Integer) As Integer
            Dim guard As Integer = 0
            While pos < len AndAlso guard < 128
                guard += 1
                Dim l As Integer = data(pos)
                If l = 0 Then Return pos + 1
                If (l And &HC0) = &HC0 Then Return If(pos + 2 <= len, pos + 2, -1)
                If (l And &HC0) <> 0 Then Return -1
                pos += 1 + l
            End While
            Return -1
        End Function

        ''' <summary>Reads a DNS name, following compression pointers (at most 20 jumps, so a loop can't hang it).</summary>
        Friend Function ReadDnsName(data As Byte(), len As Integer, pos As Integer) As String
            Dim labels As New List(Of String)
            Dim jumps As Integer = 0
            While pos >= 0 AndAlso pos < len AndAlso labels.Count < 64
                Dim l As Integer = data(pos)
                If l = 0 Then Exit While
                If (l And &HC0) = &HC0 Then
                    If pos + 1 >= len OrElse jumps >= 20 Then Return ""
                    pos = ((l And &H3F) << 8) Or data(pos + 1)
                    jumps += 1
                    Continue While
                End If
                If (l And &HC0) <> 0 OrElse pos + 1 + l > len Then Return ""
                labels.Add(Encoding.UTF8.GetString(data, pos + 1, l))
                pos += 1 + l
            End While
            Return String.Join(".", labels)
        End Function

        ''' <summary>Bonjour answers a direct ("legacy unicast") query on port 5353 with the device's own name.</summary>
        Private Async Function MdnsNameAsync(ip As IPAddress, ct As CancellationToken) As Task(Of String)
            Dim r = Await UdpAskAsync(ip, 5353, BuildPtrQuery(ip, CUShort(Random.Shared.Next(1, 65535))), 900, ct)
            If r Is Nothing Then Return ""
            Return ParseDnsPtr(r, r.Length)
        End Function

        ''' <summary>Sends one UDP packet and waits for one reply from that address (or Nothing after the timeout).</summary>
        Private Async Function UdpAskAsync(ip As IPAddress, port As Integer, packet As Byte(), timeoutMs As Integer, ct As CancellationToken) As Task(Of Byte())
            Try
                Using udp As New UdpClient(AddressFamily.InterNetwork)
                    Await udp.SendAsync(packet, packet.Length, New IPEndPoint(ip, port))
                    Using cts = CancellationTokenSource.CreateLinkedTokenSource(ct)
                        cts.CancelAfter(timeoutMs)
                        While True
                            Dim res = Await udp.ReceiveAsync(cts.Token)
                            If res.RemoteEndPoint.Address.Equals(ip) Then Return res.Buffer
                        End While
                    End Using
                End Using
            Catch ex As OperationCanceledException When Not ct.IsCancellationRequested
            Catch ex As SocketException
            End Try
            Return Nothing
        End Function

        ' ---------------- UPnP / SSDP ----------------

        Public Class SsdpReply
            Public Property Location As String = ""
            Public Property Server As String = ""
        End Class

        ''' <summary>The LOCATION and SERVER headers of an SSDP reply.</summary>
        Friend Function ParseSsdp(text As String) As SsdpReply
            Dim r As New SsdpReply()
            If String.IsNullOrEmpty(text) Then Return r
            For Each line In text.Split({ControlChars.CrLf, ControlChars.Lf}, StringSplitOptions.RemoveEmptyEntries)
                Dim colon As Integer = line.IndexOf(":"c)
                If colon <= 0 Then Continue For
                Dim name As String = line.Substring(0, colon).Trim()
                Dim value As String = line.Substring(colon + 1).Trim()
                If name.Equals("LOCATION", StringComparison.OrdinalIgnoreCase) Then r.Location = value
                If name.Equals("SERVER", StringComparison.OrdinalIgnoreCase) Then r.Server = value
            Next
            Return r
        End Function

        ''' <summary>Asks every UPnP device to say where its description is; replies for 3 seconds. Key = sender IP.</summary>
        Private Async Function SsdpAsync(localIp As IPAddress, ct As CancellationToken) As Task(Of Dictionary(Of String, SsdpReply))
            Dim res As New Dictionary(Of String, SsdpReply)
            Try
                Using udp As New UdpClient(New IPEndPoint(localIp, 0))
                    Dim msg As Byte() = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1" & vbCrLf & "HOST: 239.255.255.250:1900" & vbCrLf &
                                                                 "MAN: ""ssdp:discover""" & vbCrLf & "MX: 2" & vbCrLf & "ST: upnp:rootdevice" & vbCrLf & vbCrLf)
                    Dim target As New IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900)
                    Await udp.SendAsync(msg, msg.Length, target)
                    Await udp.SendAsync(msg, msg.Length, target)               ' UDP can be lost: twice
                    Using cts = CancellationTokenSource.CreateLinkedTokenSource(ct)
                        cts.CancelAfter(3000)
                        While res.Count < 256
                            Dim r = Await udp.ReceiveAsync(cts.Token)
                            If r.Buffer.Length > 4096 Then Continue While
                            Dim ip As String = r.RemoteEndPoint.Address.ToString()
                            Dim reply = ParseSsdp(Encoding.ASCII.GetString(r.Buffer))
                            If reply.Location <> "" AndAlso Not res.ContainsKey(ip) Then res(ip) = reply
                        End While
                    End Using
                End Using
            Catch ex As OperationCanceledException When Not ct.IsCancellationRequested
            Catch ex As SocketException
                Log.Write("UPnP search failed", ex)
            End Try
            Return res
        End Function

        Public Class UpnpInfo
            Public Property FriendlyName As String = ""
            Public Property Manufacturer As String = ""
            Public Property ModelName As String = ""
            Public Property ModelNumber As String = ""
            Public Property DeviceType As String = ""
        End Class

        ''' <summary>The root device's fields from a UPnP description. No DTDs or external entities are allowed.</summary>
        Friend Function ParseUpnpXml(xml As String) As UpnpInfo
            Dim info As New UpnpInfo()
            Dim settings As New XmlReaderSettings With {.DtdProcessing = DtdProcessing.Prohibit, .XmlResolver = Nothing,
                                                         .MaxCharactersInDocument = 200000, .IgnoreComments = True}
            Try
                Using sr As New StringReader(xml), r = XmlReader.Create(sr, settings)
                    r.Read()
                    While Not r.EOF
                        If r.NodeType <> XmlNodeType.Element Then
                            r.Read()
                            Continue While
                        End If
                        Dim n As String = r.LocalName
                        If n = "deviceList" Then Exit While                  ' sub-devices: the root's fields are enough
                        Select Case n
                            Case "friendlyName", "manufacturer", "modelName", "modelNumber", "deviceType"
                                Dim v As String = LanWatch.CleanName(r.ReadElementContentAsString())   ' moves to the next node
                                Select Case n
                                    Case "friendlyName" : If info.FriendlyName = "" Then info.FriendlyName = v
                                    Case "manufacturer" : If info.Manufacturer = "" Then info.Manufacturer = v
                                    Case "modelName" : If info.ModelName = "" Then info.ModelName = v
                                    Case "modelNumber" : If info.ModelNumber = "" Then info.ModelNumber = v
                                    Case "deviceType" : If info.DeviceType = "" Then info.DeviceType = v
                                End Select
                            Case Else
                                r.Read()
                        End Select
                    End While
                End Using
            Catch ex As XmlException
            End Try
            Return info
        End Function

        Private ReadOnly UpnpHttp As New HttpClient(New HttpClientHandler() With {.UseProxy = False, .AllowAutoRedirect = False}) With {
            .Timeout = TimeSpan.FromSeconds(3), .MaxResponseContentBufferSize = 65536}

        ''' <summary>Reads the device description, only from the device itself (http, same IP) and at most 64 KB.</summary>
        Private Async Function FetchUpnpAsync(d As LanDevice, location As String, ct As CancellationToken) As Task
            Dim u As Uri = Nothing
            If Not Uri.TryCreate(location, UriKind.Absolute, u) OrElse u.Scheme <> Uri.UriSchemeHttp OrElse u.Host <> d.Ip Then Return
            Dim xml As String = Await UpnpHttp.GetStringAsync(u, ct)
            Dim info = ParseUpnpXml(xml)
            d.UpnpName = info.FriendlyName
            d.UpnpMaker = info.Manufacturer
            d.UpnpModel = info.ModelName
            If info.ModelNumber <> "" AndAlso info.ModelName.IndexOf(info.ModelNumber, StringComparison.OrdinalIgnoreCase) < 0 Then
                d.UpnpModel = (d.UpnpModel & " " & info.ModelNumber).Trim()
            End If
            d.UpnpType = info.DeviceType
        End Function

        ' ---------------- open services (only when you ask) ----------------

        Public ReadOnly CommonPorts As (Port As Integer, Name As String)() = {
            (21, "FTP"), (22, "SSH"), (23, "Telnet"), (53, "DNS"), (80, "Web (HTTP)"), (139, "Windows sharing (NetBIOS)"),
            (443, "Web (HTTPS)"), (445, "Windows file sharing (SMB)"), (515, "Printer (LPD)"), (554, "Video stream (RTSP)"),
            (631, "Printer (IPP)"), (1883, "Smart home (MQTT)"), (3389, "Remote Desktop"), (5000, "Web admin / NAS"),
            (5001, "Web admin / NAS (HTTPS)"), (5900, "Remote control (VNC)"), (8008, "Chromecast"), (8009, "Chromecast"),
            (8080, "Web (alternative)"), (8443, "Web admin (HTTPS)"), (9100, "Printer (raw)"), (32400, "Plex"), (62078, "iPhone / iPad sync")}

        Public Function PortName(port As Integer) As String
            For Each p In CommonPorts
                If p.Port = port Then Return Tr(p.Name)
            Next
            Return port.ToString()
        End Function

        ''' <summary>Tries a TCP connection to each common port (0.8 s each, 8 at a time). Only ports that accept are returned.</summary>
        Public Async Function CheckPortsAsync(ip As String, ct As CancellationToken) As Task(Of List(Of Integer))
            Dim open As New ConcurrentBag(Of Integer)
            Dim gate As New SemaphoreSlim(8)
            Dim addr = IPAddress.Parse(ip)
            Await Task.WhenAll(CommonPorts.Select(
                Async Function(p)
                    Await gate.WaitAsync(ct)
                    Try
                        Using c As New TcpClient(AddressFamily.InterNetwork)
                            Using cts = CancellationTokenSource.CreateLinkedTokenSource(ct)
                                cts.CancelAfter(800)
                                Await c.ConnectAsync(addr, p.Port, cts.Token)
                                open.Add(p.Port)
                            End Using
                        End Using
                    Catch ex As Exception When Not ct.IsCancellationRequested
                    Finally
                        gate.Release()
                    End Try
                End Function))
            Return open.OrderBy(Function(x) x).ToList()
        End Function
    End Module
End Namespace
