Imports System.Collections.Concurrent
Imports System.Net
Imports System.Net.Sockets
Imports System.Threading
Imports System.Threading.Tasks

Namespace SimpleFirewall

    ''' <summary>Reverse-DNS lookups in the background with a cache (never blocks the UI).</summary>
    Public Class HostResolver
        Private ReadOnly _cache As New ConcurrentDictionary(Of String, String)()   ' ip -> host ("" = no name)
        Private ReadOnly _inflight As New ConcurrentDictionary(Of String, Byte)()
        Private ReadOnly _gate As New SemaphoreSlim(6)

        Public Event Resolved As EventHandler

        ''' <summary>Cached name only; Nothing = unknown yet (does not start a lookup).</summary>
        Public Function Peek(ip As String) As String
            Dim v As String = Nothing
            If _cache.TryGetValue(ip, v) Then Return v
            Return Nothing
        End Function

        ''' <summary>Returns the cached name ("" if the address has none) or Nothing while a lookup is running.</summary>
        Public Function Lookup(ip As String) As String
            If String.IsNullOrEmpty(ip) Then Return ""
            Dim v As String = Nothing
            If _cache.TryGetValue(ip, v) Then Return v
            If ShouldSkip(ip) Then
                _cache(ip) = ""
                Return ""
            End If
            If _inflight.TryAdd(ip, 0) Then
                Task.Run(Function() ResolveAsync(ip))
            End If
            Return Nothing
        End Function

        Private Shared Function ShouldSkip(ip As String) As Boolean
            Dim addr As IPAddress = Nothing
            If Not IPAddress.TryParse(ip, addr) Then Return True
            If addr.AddressFamily = AddressFamily.InterNetwork Then
                Dim b = addr.GetAddressBytes()
                If b(0) >= 224 Then Return True            ' multicast / broadcast / reserved
                If b(0) = 0 Then Return True
            ElseIf addr.AddressFamily = AddressFamily.InterNetworkV6 Then
                If addr.IsIPv6Multicast Then Return True
            End If
            Return False
        End Function

        Private Async Function ResolveAsync(ip As String) As Task
            Await _gate.WaitAsync()
            Try
                Dim host As String = ""
                Try
                    Dim t = Dns.GetHostEntryAsync(ip)
                    Dim done = Await Task.WhenAny(t, Task.Delay(3000))
                    If done Is t Then host = t.Result.HostName
                Catch
                End Try
                If host = ip Then host = ""
                If _cache.Count > 20000 Then _cache.Clear()
                _cache(ip) = host
            Finally
                _gate.Release()
                Dim b As Byte
                _inflight.TryRemove(ip, b)
            End Try
            RaiseEvent Resolved(Me, EventArgs.Empty)
        End Function
    End Class
End Namespace
