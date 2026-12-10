Option Strict Off

Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Diagnostics.Eventing.Reader
Imports System.IO
Imports System.Xml.Linq

Namespace SimpleFirewall

    Public Class FirewallChange
        Inherits EventArgs
        Public EventId As Integer
        Public RuleName As String = ""
        Public ModifyingApplication As String = ""
        Public ModifyingUser As String = ""
    End Class

    ''' <summary>
    ''' Watches the Windows Firewall's own log for rule/setting changes made by OTHER programs (netsh, PowerShell,
    ''' wf.msc, malware...). Events: 2002/2003 setting changed, 2004 rule added, 2005 rule modified, 2006 rule
    ''' deleted, 2033 all rules deleted. Changes made by this program itself are filtered out.
    ''' </summary>
    Public Class FirewallWatcher
        Implements IDisposable

        Private Const Channel As String = "Microsoft-Windows-Windows Firewall With Advanced Security/Firewall"

        Public Event Changed As EventHandler(Of FirewallChange)

        Private _watcher As EventLogWatcher

        Public ReadOnly Property IsRunning As Boolean
            Get
                Return _watcher IsNot Nothing
            End Get
        End Property

        Public Sub Start()
            If _watcher IsNot Nothing Then Return

            ' the log is on by default; make sure
            Try
                Dim psi As New ProcessStartInfo(SysPaths.System32("wevtutil.exe"), $"set-log ""{Channel}"" /enabled:true") With {
                    .CreateNoWindow = True, .UseShellExecute = False, .WorkingDirectory = Environment.SystemDirectory,
                    .RedirectStandardOutput = True, .RedirectStandardError = True
                }
                Using p = Process.Start(psi)
                    p.StandardOutput.ReadToEnd()
                    p.WaitForExit(10000)
                End Using
            Catch ex As Exception
                Log.Write("Could not enable the firewall log", ex)
            End Try

            Dim query As New EventLogQuery(Channel, PathType.LogName,
                "*[System[(EventID=2002 or EventID=2003 or EventID=2004 or EventID=2005 or EventID=2006 or EventID=2033)]]")
            _watcher = New EventLogWatcher(query)
            AddHandler _watcher.EventRecordWritten, AddressOf OnEvent
            _watcher.Enabled = True
        End Sub

        Public Sub [Stop]()
            If _watcher Is Nothing Then Return
            Try
                _watcher.Enabled = False
                RemoveHandler _watcher.EventRecordWritten, AddressOf OnEvent
                _watcher.Dispose()
            Catch
            End Try
            _watcher = Nothing
        End Sub

        Private Sub OnEvent(sender As Object, e As EventRecordWrittenEventArgs)
            Try
                If e.EventRecord Is Nothing Then Return
                Dim id As Integer = e.EventRecord.Id
                Dim xml As String = e.EventRecord.ToXml()
                e.EventRecord.Dispose()

                Dim ns As XNamespace = "http://schemas.microsoft.com/win/2004/08/events/event"
                Dim data As New Dictionary(Of String, String)()
                For Each d In XDocument.Parse(xml).Descendants(ns + "Data")
                    Dim a = d.Attribute("Name")
                    If a IsNot Nothing Then data(a.Value) = d.Value
                Next

                Dim change As New FirewallChange With {
                    .EventId = id,
                    .RuleName = Value(data, "RuleName"),
                    .ModifyingApplication = Value(data, "ModifyingApplication"),
                    .ModifyingUser = Value(data, "ModifyingUser")
                }

                ' our own changes (the app and the guard service are the same exe)
                If change.ModifyingApplication <> "" AndAlso
                   String.Equals(change.ModifyingApplication, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) Then Return

                RaiseEvent Changed(Me, change)
            Catch ex As Exception
                Log.Write("Could not process a firewall event", ex)
            End Try
        End Sub

        Private Shared Function Value(d As Dictionary(Of String, String), name As String) As String
            Dim v As String = Nothing
            If d.TryGetValue(name, v) Then Return v.Trim()
            Return ""
        End Function

        Public Sub Dispose() Implements IDisposable.Dispose
            [Stop]()
        End Sub
    End Class
End Namespace
