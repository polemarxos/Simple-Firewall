Option Strict Off

Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Text.Json
Imports Microsoft.Win32

Namespace SimpleFirewall

    Public Class StoreApp
        Public Property Name As String
        Public Property Family As String
        Public Overrides Function ToString() As String
            Return Name
        End Function
    End Class

    Public Class ServiceEntry
        Public Property Name As String
        Public Property Display As String
        Public Overrides Function ToString() As String
            If String.IsNullOrEmpty(Display) OrElse Display = Name Then Return Name
            Return Name & "  -  " & Display
        End Function
    End Class

    ''' <summary>Tiny CSV helpers (quoted fields).</summary>
    Public Module CsvUtil
        Public Function Quote(s As String) As String
            Return """" & If(s, "").Replace("""", """""") & """"
        End Function

        Public Function ParseLine(line As String) As List(Of String)
            Dim result As New List(Of String)
            Dim sb As New StringBuilder()
            Dim inQuotes As Boolean = False
            Dim i As Integer = 0
            While i < line.Length
                Dim c As Char = line(i)
                If inQuotes Then
                    If c = """"c Then
                        If i + 1 < line.Length AndAlso line(i + 1) = """"c Then
                            sb.Append(""""c)
                            i += 1
                        Else
                            inQuotes = False
                        End If
                    Else
                        sb.Append(c)
                    End If
                Else
                    If c = """"c Then
                        inQuotes = True
                    ElseIf c = ","c Then
                        result.Add(sb.ToString())
                        sb.Clear()
                    Else
                        sb.Append(c)
                    End If
                End If
                i += 1
            End While
            result.Add(sb.ToString())
            Return result
        End Function
    End Module

    ''' <summary>Helpers to identify Windows services and Microsoft Store (UWP) apps.</summary>
    Public Module AppIdentity

        Private Declare Unicode Function DeriveAppContainerSidFromAppContainerName Lib "userenv" (pszAppContainerName As String, ByRef ppsidAppContainerSid As IntPtr) As Integer
        Private Declare Unicode Function ConvertSidToStringSid Lib "advapi32" Alias "ConvertSidToStringSidW" (pSid As IntPtr, ByRef stringSid As IntPtr) As Boolean
        Private Declare Function LocalFree Lib "kernel32" (hMem As IntPtr) As IntPtr
        Private Declare Function FreeSid Lib "advapi32" (pSid As IntPtr) As IntPtr

        ''' <summary>Package family name -> package SID string (S-1-15-2-...), used by firewall rules for Store apps.</summary>
        Public Function PackageSidFromFamily(family As String) As String
            Dim sidPtr As IntPtr = IntPtr.Zero
            Dim strPtr As IntPtr = IntPtr.Zero
            Try
                If DeriveAppContainerSidFromAppContainerName(family, sidPtr) <> 0 Then Return Nothing
                If Not ConvertSidToStringSid(sidPtr, strPtr) Then Return Nothing
                Return Marshal.PtrToStringUni(strPtr)
            Catch
                Return Nothing
            Finally
                If strPtr <> IntPtr.Zero Then LocalFree(strPtr)
                If sidPtr <> IntPtr.Zero Then FreeSid(sidPtr)
            End Try
        End Function

        ''' <summary>"C:\Program Files\WindowsApps\Name_1.0_x64__pubid\app.exe" -> "Name_pubid" (or Nothing).</summary>
        Public Function PackageFamilyFromPath(programPath As String) As String
            If String.IsNullOrEmpty(programPath) Then Return Nothing
            Dim marker As String = "\WindowsApps\"
            Dim i As Integer = programPath.IndexOf(marker, StringComparison.OrdinalIgnoreCase)
            If i < 0 Then Return Nothing
            Dim rest As String = programPath.Substring(i + marker.Length)
            Dim folder As String = rest.Split("\"c)(0)
            Dim parts As String() = folder.Split("_"c)
            If parts.Length < 5 Then Return Nothing   ' Name_Version_Arch_ResourceId_PublisherId
            Return parts(0) & "_" & parts(parts.Length - 1)
        End Function

        ''' <summary>Names of the Windows services running inside the process with this PID (empty if none).</summary>
        Public Function ServicesForPid(pid As Integer) As List(Of String)
            Dim result As New List(Of String)
            Try
                Dim psi As New ProcessStartInfo(SysPaths.System32("tasklist.exe"), $"/svc /fi ""PID eq {pid}"" /fo csv /nh") With {
                    .CreateNoWindow = True, .WorkingDirectory = Environment.SystemDirectory, .UseShellExecute = False, .RedirectStandardOutput = True
                }
                Using p = Process.Start(psi)
                    Dim output As String = p.StandardOutput.ReadToEnd()
                    p.WaitForExit(4000)
                    For Each line In output.Split(New String() {vbCr, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                        Dim fields = CsvUtil.ParseLine(line)
                        If fields.Count >= 3 AndAlso fields(2).Trim() <> "N/A" Then
                            For Each s In fields(2).Split(","c)
                                If s.Trim() <> "" Then result.Add(s.Trim())
                            Next
                        End If
                    Next
                End Using
            Catch
            End Try
            Return result
        End Function

        ''' <summary>True if a Windows service with this short name is still installed.</summary>
        Public Function ServiceExists(serviceName As String) As Boolean
            Try
                Using k = Registry.LocalMachine.OpenSubKey("SYSTEM\CurrentControlSet\Services\" & serviceName)
                    Return k IsNot Nothing
                End Using
            Catch
                Return True   ' when unsure, treat it as existing
            End Try
        End Function

        ''' <summary>All Win32 services (own/shared process) from the registry.</summary>
        Public Function InstalledServices() As List(Of ServiceEntry)
            Dim list As New List(Of ServiceEntry)
            Try
                Using root = Registry.LocalMachine.OpenSubKey("SYSTEM\CurrentControlSet\Services")
                    For Each name In root.GetSubKeyNames()
                        Try
                            Using k = root.OpenSubKey(name)
                                Dim t = k.GetValue("Type")
                                If t Is Nothing Then Continue For
                                If (Convert.ToInt32(t) And &H30) = 0 Then Continue For
                                Dim disp As String = TryCast(k.GetValue("DisplayName"), String)
                                If disp IsNot Nothing AndAlso disp.StartsWith("@") Then disp = Nothing
                                list.Add(New ServiceEntry With {.Name = name, .Display = disp})
                            End Using
                        Catch
                        End Try
                    Next
                End Using
            Catch
            End Try
            list.Sort(Function(a, b) String.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase))
            Return list
        End Function

        ''' <summary>Installed Store apps (asks PowerShell; takes a few seconds, call from a background thread).</summary>
        Public Function InstalledStoreApps() As List(Of StoreApp)
            Dim list As New List(Of StoreApp)
            Try
                Dim script As String = "Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.IsResourcePackage } | Select-Object Name,PackageFamilyName | ConvertTo-Json -Compress"
                Dim encoded As String = Convert.ToBase64String(Encoding.Unicode.GetBytes(script))
                Dim psi As New ProcessStartInfo(SysPaths.PowerShell(), "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " & encoded) With {
                    .CreateNoWindow = True, .WorkingDirectory = Environment.SystemDirectory, .UseShellExecute = False, .RedirectStandardOutput = True
                }
                Using p = Process.Start(psi)
                    Dim output As String = p.StandardOutput.ReadToEnd()
                    p.WaitForExit(30000)
                    output = output.Trim()
                    If output = "" Then Return list
                    Using doc = JsonDocument.Parse(output)
                        If doc.RootElement.ValueKind = JsonValueKind.Array Then
                            For Each el In doc.RootElement.EnumerateArray()
                                AddStoreApp(list, el)
                            Next
                        ElseIf doc.RootElement.ValueKind = JsonValueKind.Object Then
                            AddStoreApp(list, doc.RootElement)
                        End If
                    End Using
                End Using
            Catch
            End Try
            list.Sort(Function(a, b) String.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase))
            Return list
        End Function

        Private Sub AddStoreApp(list As List(Of StoreApp), el As JsonElement)
            Dim n As String = el.GetProperty("Name").GetString()
            Dim f As String = el.GetProperty("PackageFamilyName").GetString()
            If Not String.IsNullOrEmpty(n) AndAlso Not String.IsNullOrEmpty(f) Then
                list.Add(New StoreApp With {.Name = n, .Family = f})
            End If
        End Sub
    End Module
End Namespace
