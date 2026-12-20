Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Text
Imports Xunit

Namespace SimpleFirewall.Tests

    Public Class LanTests

        <Theory>
        <InlineData("aa-bb-cc-dd-ee-ff", "AA:BB:CC:DD:EE:FF")>
        <InlineData("AABBCCDDEEFF", "AA:BB:CC:DD:EE:FF")>
        <InlineData("00:00:00:00:00:00", "")>
        <InlineData("FF:FF:FF:FF:FF:FF", "")>
        <InlineData("12:34", "")>
        <InlineData(Nothing, "")>
        Public Sub NormalizeMac(input As String, expected As String)
            Assert.Equal(expected, LanWatch.NormalizeMac(input))
        End Sub

        <Theory>
        <InlineData("F0:D5:BF:00:00:01", False)>   ' Intel
        <InlineData("DA:A1:19:00:00:01", True)>    ' phone private address
        <InlineData("02:00:00:00:00:01", True)>
        Public Sub RandomMac(mac As String, expected As Boolean)
            Assert.Equal(expected, LanWatch.IsRandomMac(mac))
        End Sub

        <Fact>
        Public Sub Vendors_FromTheEmbeddedList()
            Assert.Equal("Raspberry Pi Foundation", LanWatch.VendorFor("B8:27:EB:12:34:56"))
            Assert.Equal("Synology", LanWatch.VendorFor("00:11:32:AA:BB:CC"))
            Assert.Equal("TP-Link", LanWatch.VendorFor("98:DE:D0:00:00:01"))
            Assert.Equal("", LanWatch.VendorFor("DA:A1:19:00:00:01"))   ' private address: maker unknown
        End Sub

        <Theory>
        <InlineData("desktop-abc.lan", "desktop-abc")>
        <InlineData("Marias-iPhone.local.", "Marias-iPhone")>
        <InlineData("192.168.1.5", "")>
        <InlineData("", "")>
        Public Sub ShortHostName(input As String, expected As String)
            Assert.Equal(expected, LanWatch.ShortHostName(input))
        End Sub

        <Fact>
        Public Sub CleanName_RemovesControlCharsAndLimitsLength()
            Assert.Equal("Living room TV", LanWatch.CleanName("Living" & vbCrLf & "room" & ChrW(&H202E) & "TV"))
            Assert.Equal(80, LanWatch.CleanName(New String("x"c, 500)).Length)
        End Sub

        <Fact>
        Public Sub HostsToScan_Slash24()
            Dim hosts = LanWatch.HostsToScan(IPAddress.Parse("192.168.1.10"), IPAddress.Parse("255.255.255.0"))
            Assert.Equal(253, hosts.Count)                          ' 254 hosts minus this PC
            Assert.Equal("192.168.1.1", hosts.First().ToString())
            Assert.Equal("192.168.1.254", hosts.Last().ToString())
            Assert.DoesNotContain(hosts, Function(h) h.ToString() = "192.168.1.10")
        End Sub

        <Fact>
        Public Sub HostsToScan_BigNetworkIsLimited()
            Assert.Equal(1021, LanWatch.HostsToScan(IPAddress.Parse("10.0.1.7"), IPAddress.Parse("255.255.252.0")).Count)
            Dim big = LanWatch.HostsToScan(IPAddress.Parse("10.20.30.40"), IPAddress.Parse("255.0.0.0"))
            Assert.Equal(253, big.Count)                            ' only the /24 around this PC
            Assert.All(big, Sub(h) Assert.StartsWith("10.20.30.", h.ToString()))
        End Sub

        <Theory>
        <InlineData("192.168.0.1", True)>
        <InlineData("10.1.2.3", True)>
        <InlineData("172.20.0.1", True)>
        <InlineData("172.32.0.1", False)>
        <InlineData("8.8.8.8", False)>
        Public Sub PrivateAddresses(ip As String, expected As Boolean)
            Assert.Equal(expected, LanWatch.IsPrivate(IPAddress.Parse(ip)))
        End Sub

        <Fact>
        Public Sub GuessKind_Examples()
            Assert.Equal("router", LanWatch.GuessKind(New LanDevice With {.IsRouter = True}))
            Assert.Equal("printer", LanWatch.GuessKind(New LanDevice With {.Vendor = "Seiko Epson"}))
            Assert.Equal("printer", LanWatch.GuessKind(New LanDevice With {.OpenPorts = New List(Of Integer) From {9100}}))
            Assert.Equal("nas", LanWatch.GuessKind(New LanDevice With {.Vendor = "Synology"}))
            Assert.Equal("tv", LanWatch.GuessKind(New LanDevice With {.UpnpType = "urn:schemas-upnp-org:device:MediaRenderer:1", .UpnpName = "[TV] Samsung 7 Series"}))
            Assert.Equal("phone", LanWatch.GuessKind(New LanDevice With {.Mac = "DA:A1:19:00:00:01", .MdnsName = "Marias-iPhone"}))
            Assert.Equal("phone", LanWatch.GuessKind(New LanDevice With {.Mac = "DA:A1:19:00:00:01", .Ttl = 64}))
            Assert.Equal("pc", LanWatch.GuessKind(New LanDevice With {.NetbiosName = "DESKTOP-7Q2"}))
            Assert.Equal("smarthome", LanWatch.GuessKind(New LanDevice With {.Vendor = "Espressif"}))
            Assert.Equal("media", LanWatch.GuessKind(New LanDevice With {.MdnsName = "Chromecast-Ultra"}))
            Assert.Equal("unknown", LanWatch.GuessKind(New LanDevice With {.Mac = "F0:D5:BF:00:00:01"}))
            ' a phone called Anastasia must not become a NAS
            Assert.Equal("phone", LanWatch.GuessKind(New LanDevice With {.MdnsName = "Anastasias-iPhone"}))
        End Sub

        Private Shared Function Dev(mac As String, ip As String, Optional mdns As String = "") As LanDevice
            Return New LanDevice With {.Mac = mac, .Ip = ip, .MdnsName = mdns}
        End Function

        <Fact>
        Public Sub Merge_FirstScanIsTheBaseline_ThenNewDevicesAreReported()
            Dim rec As New LanNetworkRecord()
            Dim t0 = New DateTime(2026, 12, 20, 10, 0, 0)
            Dim r1 = LanWatch.Merge(rec, {Dev("F0:D5:BF:00:00:01", "192.168.1.2"), Dev("00:11:32:00:00:01", "192.168.1.3")}, t0)
            Assert.Empty(r1.NewDevices)
            Assert.True(rec.Baselined)
            Assert.Equal(2, rec.Devices.Count)

            Dim r2 = LanWatch.Merge(rec, {Dev("F0:D5:BF:00:00:01", "192.168.1.2"), Dev("B8:27:EB:00:00:09", "192.168.1.9")}, t0.AddMinutes(10))
            Assert.Single(r2.NewDevices)
            Assert.Equal("B8:27:EB:00:00:09", r2.NewDevices(0).Mac)
            Assert.False(rec.Devices.First(Function(d) d.Mac = "00:11:32:00:00:01").Online)   ' not seen this time
            Assert.Equal(t0, rec.Devices.First(Function(d) d.Mac = "00:11:32:00:00:01").LastSeen)
        End Sub

        <Fact>
        Public Sub Merge_OnlyLastSeen_IsNotWorthSaving()
            Dim rec As New LanNetworkRecord()
            LanWatch.Merge(rec, {Dev("F0:D5:BF:00:00:01", "192.168.1.2")}, DateTime.Now)
            Dim r = LanWatch.Merge(rec, {Dev("F0:D5:BF:00:00:01", "192.168.1.2")}, DateTime.Now.AddMinutes(5))
            Assert.False(r.Changed)
            Dim moved = LanWatch.Merge(rec, {Dev("F0:D5:BF:00:00:01", "192.168.1.77")}, DateTime.Now.AddMinutes(10))
            Assert.True(moved.Changed)
            Assert.Equal("192.168.1.77", rec.Devices(0).Ip)
        End Sub

        <Fact>
        Public Sub Merge_PhoneWithNewPrivateMac_IsTheSameDevice()
            Dim rec As New LanNetworkRecord()
            LanWatch.Merge(rec, {Dev("DA:A1:19:00:00:01", "192.168.1.20", "Marias-iPhone")}, DateTime.Now)
            rec.Devices(0).CustomName = "Maria's phone"
            Dim r = LanWatch.Merge(rec, {Dev("DE:AD:BE:00:00:02", "192.168.1.21", "Marias-iPhone")}, DateTime.Now.AddDays(1))
            Assert.Empty(r.NewDevices)
            Assert.Single(rec.Devices)
            Assert.Equal("DE:AD:BE:00:00:02", rec.Devices(0).Mac)
            Assert.Equal("Maria's phone", rec.Devices(0).DisplayName)
        End Sub

        <Fact>
        Public Sub Merge_TwoPhonesWithTheSameName_AreNotJoined()
            Dim rec As New LanNetworkRecord()
            LanWatch.Merge(rec, {Dev("DA:A1:19:00:00:01", "192.168.1.20", "iPhone")}, DateTime.Now)
            Dim r = LanWatch.Merge(rec, {Dev("DA:A1:19:00:00:01", "192.168.1.20", "iPhone"), Dev("DE:AD:BE:00:00:02", "192.168.1.21", "iPhone")}, DateTime.Now)
            Assert.Single(r.NewDevices)
            Assert.Equal(2, rec.Devices.Count)
        End Sub

        <Fact>
        Public Sub Store_RoundTrip()
            Dim f = Path.Combine(Path.GetTempPath(), "sfw-lan-" & Guid.NewGuid().ToString("N") & ".json")
            LanStore.FileOverride = f
            Try
                Dim s As New LanStore()
                Dim rec = s.GetNetwork("AA:BB:CC:00:00:01", "Home")
                LanWatch.Merge(rec, {Dev("F0:D5:BF:00:00:01", "192.168.1.2")}, DateTime.Now)
                rec.Devices(0).CustomName = "Office PC"
                s.Save()
                Dim back = LanStore.Load()
                Assert.Equal("Office PC", back.GetNetwork("aa:bb:cc:00:00:01", "").Devices(0).CustomName)
                Assert.True(back.Networks("AA:BB:CC:00:00:01").Baselined)
            Finally
                LanStore.FileOverride = Nothing
                File.Delete(f)
            End Try
        End Sub

        ' ---------------- parsers fed by other devices ----------------

        Private Shared Function NbstatReply(names As (Name As String, Suffix As Byte, Group As Boolean)()) As Byte()
            Dim q = LanScanner.BuildNbstatQuery(&H1234US)
            Dim b As New List(Of Byte)
            b.AddRange({&H12, &H34, &H84, 0, 0, 0, 0, 1, 0, 0, 0, 0})
            b.AddRange(q.Skip(12).Take(34))                          ' the name
            b.AddRange({0, &H21, 0, 1, 0, 0, 0, 0})                  ' type, class, ttl
            Dim rd As New List(Of Byte) From {CByte(names.Length)}
            For Each n In names
                Dim nm = Encoding.ASCII.GetBytes(n.Name.PadRight(15))
                rd.AddRange(nm)
                rd.Add(n.Suffix)
                rd.AddRange({If(n.Group, CByte(&H84), CByte(&H4)), 0})
            Next
            rd.AddRange({0, 0, 0, 0, 0, 0})
            b.AddRange({CByte(rd.Count >> 8), CByte(rd.Count And &HFF)})
            b.AddRange(rd)
            Return b.ToArray()
        End Function

        <Fact>
        Public Sub Nbstat_Query_And_Reply()
            Dim q = LanScanner.BuildNbstatQuery(1)
            Assert.Equal(50, q.Length)
            Assert.Equal(CByte(&H20), q(12))
            Dim reply = NbstatReply({("WORKGROUP", CByte(0), True), ("DESKTOP-7Q2", CByte(0), False), ("DESKTOP-7Q2", CByte(&H20), False)})
            Assert.Equal("DESKTOP-7Q2", LanScanner.ParseNbstat(reply, reply.Length))
        End Sub

        <Fact>
        Public Sub Nbstat_BrokenReplies_GiveNothing()
            Dim reply = NbstatReply({("DESKTOP-7Q2", CByte(0), False)})
            For cut = 0 To reply.Length - 1
                LanScanner.ParseNbstat(reply, cut)                  ' never throws, whatever the length
            Next
            reply(reply.Length - 30) = 200                         ' says 200 names
            LanScanner.ParseNbstat(reply, reply.Length)
            Assert.Equal("", LanScanner.ParseNbstat(New Byte(99) {}, 100))
            Assert.Equal("", LanScanner.ParseNbstat(Nothing, 0))
        End Sub

        Private Shared Function PtrReply(ip As String, target As String, Optional compress As Boolean = False) As Byte()
            Dim q = LanScanner.BuildPtrQuery(IPAddress.Parse(ip), 7)
            Dim b As New List(Of Byte)(q)
            b(2) = &H84 : b(7) = 1                                  ' reply, 1 answer
            b.AddRange({&HC0, 12, 0, 12, 0, 1, 0, 0, 0, 10})           ' name -> question, type PTR, class, ttl
            Dim rd As New List(Of Byte)
            For Each label In target.Split("."c)
                rd.Add(CByte(label.Length))
                rd.AddRange(Encoding.UTF8.GetBytes(label))
            Next
            rd.Add(0)
            b.AddRange({0, CByte(rd.Count)})
            b.AddRange(rd)
            Return b.ToArray()
        End Function

        <Fact>
        Public Sub Ptr_Query_And_Reply()
            Dim q = LanScanner.BuildPtrQuery(IPAddress.Parse("192.168.1.20"), 7)
            Assert.Contains("in-addr", Encoding.ASCII.GetString(q))
            Dim r = PtrReply("192.168.1.20", "Marias-iPhone.local")
            Assert.Equal("Marias-iPhone.local", LanScanner.ParseDnsPtr(r, r.Length))
        End Sub

        <Fact>
        Public Sub Dns_PointerLoop_DoesNotHang()
            ' a name that points to itself
            Dim data As Byte() = {0, 0, &H84, 0, 0, 0, 0, 1, 0, 0, 0, 0, &HC0, 12, 0, 12, 0, 1, 0, 0, 0, 0, 0, 2, &HC0, 24}
            Assert.Equal("", LanScanner.ParseDnsPtr(data, data.Length))
            Assert.Equal("", LanScanner.ReadDnsName(data, data.Length, 24))
            Dim r = PtrReply("10.0.0.5", "nas.local")
            For cut = 0 To r.Length - 1
                LanScanner.ParseDnsPtr(r, cut)                      ' never throws
            Next
        End Sub

        <Fact>
        Public Sub Ssdp_Headers()
            Dim r = LanScanner.ParseSsdp("HTTP/1.1 200 OK" & vbCrLf & "CACHE-CONTROL: max-age=1800" & vbCrLf &
                                         "Location: http://192.168.1.30:9197/dmr" & vbCrLf & "SERVER: Linux/4.1 UPnP/1.0 Samsung/1.0" & vbCrLf & vbCrLf)
            Assert.Equal("http://192.168.1.30:9197/dmr", r.Location)
            Assert.Equal("Linux/4.1 UPnP/1.0 Samsung/1.0", r.Server)
        End Sub

        <Fact>
        Public Sub Upnp_Description()
            Dim xml = "<?xml version=""1.0""?><root xmlns=""urn:schemas-upnp-org:device-1-0""><device>" &
                      "<deviceType>urn:schemas-upnp-org:device:MediaRenderer:1</deviceType><friendlyName>[TV] Living room</friendlyName>" &
                      "<manufacturer>Samsung Electronics</manufacturer><modelName>QE55Q80A</modelName>" &
                      "<deviceList><device><friendlyName>sub</friendlyName></device></deviceList></device></root>"
            Dim i = LanScanner.ParseUpnpXml(xml)
            Assert.Equal("[TV] Living room", i.FriendlyName)
            Assert.Equal("Samsung Electronics", i.Manufacturer)
            Assert.Equal("QE55Q80A", i.ModelName)
            Assert.Contains("MediaRenderer", i.DeviceType)
        End Sub

        <Fact>
        Public Sub Upnp_RefusesDtdAndEntities()
            Dim evil = "<?xml version=""1.0""?><!DOCTYPE r [<!ENTITY x SYSTEM ""file:///c:/windows/win.ini"">]>" &
                       "<root><device><friendlyName>&x;</friendlyName></device></root>"
            Dim i = LanScanner.ParseUpnpXml(evil)
            Assert.Equal("", i.FriendlyName)
            Assert.Equal("", LanScanner.ParseUpnpXml("not xml at all <<<").FriendlyName)
        End Sub
    End Class
End Namespace
