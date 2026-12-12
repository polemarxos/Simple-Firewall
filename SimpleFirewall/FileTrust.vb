Option Strict Off

Imports System.Collections.Concurrent
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json
Imports System.Text.RegularExpressions
Imports System.Threading

Namespace SimpleFirewall

    Public Class TrustResult
        Public Status As String = "Unknown"      ' Valid, NotSigned, Invalid, Unknown
        Public RawStatus As String = ""
        Public Subject As String = ""
        Public Publisher As String = ""
        Public IsMicrosoft As Boolean
        Public Sha256 As String = ""
        Public Company As String = ""
        Public Description As String = ""
        Public Version As String = ""
        Public OriginalName As String = ""       ' OriginalFilename from the version info (kept when a file is renamed)
        Public InternalName As String = ""
    End Class

    ''' <summary>
    ''' Publisher / Authenticode signature / SHA-256 of a program file.
    ''' The signature is checked with Windows' WinVerifyTrust (embedded signatures and catalog-signed Windows files);
    ''' PowerShell's Get-AuthenticodeSignature is only the fallback if that fails. Results are cached; Verify() blocks,
    ''' so call it from a background thread.
    ''' </summary>
    Public Module FileTrust

        Private ReadOnly _cache As New ConcurrentDictionary(Of String, Lazy(Of TrustResult))()
        Private ReadOnly _gate As New SemaphoreSlim(2)
        Private ReadOnly _lastByPath As New ConcurrentDictionary(Of String, TrustResult)()
        Private Const MaxHashBytes As Long = 200L * 1024 * 1024

        ' Microsoft-signed tools that malware commonly abuses: never auto-allowed, always ask.
        Private ReadOnly Abusable As String() = New String() {
            "cmd.exe", "powershell.exe", "pwsh.exe", "powershell_ise.exe", "wscript.exe", "cscript.exe", "mshta.exe",
            "certutil.exe", "bitsadmin.exe", "regsvr32.exe", "rundll32.exe", "msiexec.exe", "installutil.exe",
            "msbuild.exe", "curl.exe", "wmic.exe", "ftp.exe", "tftp.exe", "netsh.exe", "forfiles.exe", "hh.exe",
            "odbcconf.exe", "regasm.exe", "regsvcs.exe", "cmstp.exe", "ieexec.exe", "pcalua.exe", "scriptrunner.exe",
            "syncappvpublishingserver.exe", "wsl.exe", "bash.exe", "ssh.exe", "scp.exe", "sftp.exe", "telnet.exe"}

        Private Function KeyFor(programPath As String) As String
            Try
                Dim fi As New FileInfo(programPath)
                Return programPath.ToLowerInvariant() & "|" & fi.Length & "|" & fi.LastWriteTimeUtc.Ticks
            Catch
                Return programPath.ToLowerInvariant()
            End Try
        End Function

        ''' <summary>Result if it has already been computed, otherwise Nothing (never blocks).</summary>
        Public Function TryGetCached(programPath As String) As TrustResult
            Dim lz As Lazy(Of TrustResult) = Nothing
            If _cache.TryGetValue(KeyFor(programPath), lz) AndAlso lz.IsValueCreated Then Return lz.Value
            Return Nothing
        End Function

        ''' <summary>Company / description / version only (fast, no signature check).</summary>
        Public Function Quick(programPath As String) As TrustResult
            Dim res As New TrustResult()
            ReadVersionInfo(programPath, res)
            Return res
        End Function

        ''' <summary>Full check. Blocking (signature check and file hash): call from a background thread.</summary>
        Public Function Verify(programPath As String) As TrustResult
            Dim lz As Lazy(Of TrustResult) = _cache.GetOrAdd(KeyFor(programPath),
                Function(k) New Lazy(Of TrustResult)(Function() DoVerify(programPath)))
            Return lz.Value
        End Function

        ''' <summary>
        ''' Valid Microsoft signature, not one of the abusable tools (also when renamed: the original name stored inside
        ''' the file is checked too) and in a folder only administrators can write to (Windows, Program Files).
        ''' A Microsoft-signed copy in Downloads, AppData or Temp always asks.
        ''' </summary>
        Public Function CanAutoAllow(programPath As String, tr As TrustResult) As Boolean
            If tr Is Nothing OrElse Not tr.IsMicrosoft Then Return False
            If IsAbusable(Path.GetFileName(programPath), tr.OriginalName, tr.InternalName) Then Return False
            Return IsProtectedLocation(programPath, ProtectedRoots())
        End Function

        ''' <summary>
        ''' Key used to remember a Microsoft-signed app you allowed that runs from a changing folder (for example Visual
        ''' Studio's BackgroundDownload.exe, which runs from a new Temp folder each time): file name plus the original
        ''' name stored inside the file, so a renamed file doesn't match. "" when the file can't be remembered.
        ''' </summary>
        Public Function RememberKey(programPath As String, tr As TrustResult) As String
            If tr Is Nothing OrElse Not tr.IsMicrosoft Then Return ""
            Dim fileName As String = Path.GetFileName(If(programPath, ""))
            If fileName = "" OrElse IsAbusable(fileName, tr.OriginalName, tr.InternalName) Then Return ""
            Return fileName.ToLowerInvariant() & "|" & If(tr.OriginalName, "").Trim().ToLowerInvariant()
        End Function

        ''' <summary>Quick check before the signature is read: could this file be one of the remembered apps?</summary>
        Public Function MayBeRemembered(programPath As String, remembered As IEnumerable(Of String)) As Boolean
            If remembered Is Nothing Then Return False
            Dim prefix As String = Path.GetFileName(If(programPath, "")).ToLowerInvariant() & "|"
            For Each k In remembered
                If k IsNot Nothing AndAlso k.StartsWith(prefix, StringComparison.Ordinal) Then Return True
            Next
            Return False
        End Function

        ''' <summary>Valid Microsoft signature and you allowed this app before (any folder).</summary>
        Public Function IsRemembered(programPath As String, tr As TrustResult, remembered As IEnumerable(Of String)) As Boolean
            If remembered Is Nothing Then Return False
            Dim key As String = RememberKey(programPath, tr)
            Return key <> "" AndAlso remembered.Contains(key)
        End Function

        ''' <summary>True when the file name, its original name or its internal name is one of the abusable tools.</summary>
        Public Function IsAbusable(fileName As String, originalName As String, internalName As String) As Boolean
            For Each n In {fileName, originalName, internalName}
                Dim t As String = If(n, "").Trim().ToLowerInvariant()
                If t = "" Then Continue For
                If t.EndsWith(".mui") Then t = t.Substring(0, t.Length - 4)
                If Not t.Contains("."c) Then t &= ".exe"             ' InternalName is often given without ".exe"
                If Array.IndexOf(Abusable, t) >= 0 Then Return True
            Next
            Return False
        End Function

        Public Function ProtectedRoots() As String()
            Return {Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)}
        End Function

        ''' <summary>
        ''' True when the file is inside one of the roots (Windows / Program Files) but not in the few places below them that
        ''' ordinary users can write to (Windows\Temp, Windows\Tasks, spool and tracing folders).
        ''' </summary>
        Public Function IsProtectedLocation(programPath As String, roots As IEnumerable(Of String)) As Boolean
            Dim full As String
            Try
                full = Path.GetFullPath(programPath)
            Catch
                Return False
            End Try
            Dim sep As Char = Path.DirectorySeparatorChar
            For Each root In roots
                If String.IsNullOrEmpty(root) Then Continue For
                Dim r As String = root.TrimEnd(sep) & sep
                If Not full.StartsWith(r, StringComparison.OrdinalIgnoreCase) Then Continue For
                Dim rest As String = full.Substring(r.Length).ToLowerInvariant()
                For Each writable In {"temp", "tasks", "tracing", "debug", "registration" & sep & "crmlog",
                                      "system32" & sep & "spool", "system32" & sep & "tasks",
                                      "syswow64" & sep & "tasks", "system32" & sep & "com" & sep & "dmp"}
                    If rest.StartsWith(writable & sep) Then Return False
                Next
                Return True
            Next
            Return False
        End Function

        ' ---------- internals ----------

        Private Sub ReadVersionInfo(programPath As String, res As TrustResult)
            Try
                Dim vi = FileVersionInfo.GetVersionInfo(programPath)
                res.Company = If(vi.CompanyName, "")
                res.Description = If(vi.FileDescription, "")
                res.Version = If(vi.FileVersion, "")
                res.OriginalName = If(vi.OriginalFilename, "")
                res.InternalName = If(vi.InternalName, "")
            Catch
            End Try
        End Sub

        Private Function DoVerify(programPath As String) As TrustResult
            Dim res As New TrustResult()
            Try
                If Not File.Exists(programPath) Then Return res
                ReadVersionInfo(programPath, res)

                _gate.Wait()
                Try
                    CheckSignature(programPath, res)
                Finally
                    _gate.Release()
                End Try

                ComputeHash(programPath, res)
            Catch ex As Exception
                Log.Write("File check failed for " & programPath, ex)
            End Try
            _lastByPath(programPath.ToLowerInvariant()) = res     ' the file existed when checked
            Return res
        End Function

        ''' <summary>
        ''' The last full check of a file at this path, even if the file has been deleted since (programs that run from
        ''' Temp are often gone by the time you answer the popup). Nothing if it was never checked.
        ''' </summary>
        Public Function LastKnown(programPath As String) As TrustResult
            Dim res As TrustResult = Nothing
            If programPath IsNot Nothing AndAlso _lastByPath.TryGetValue(programPath.ToLowerInvariant(), res) Then Return res
            Return Nothing
        End Function

        Private Sub CheckSignature(programPath As String, res As TrustResult)
            Try
                Dim sig As SignatureInfo = Authenticode.Check(programPath)
                res.Status = sig.Status
                res.RawStatus = sig.RawStatus
                res.Subject = sig.Subject
                res.Publisher = ExtractName(res.Subject)
                res.IsMicrosoft = (res.Status = "Valid" AndAlso
                                   res.Subject.IndexOf("O=Microsoft Corporation", StringComparison.OrdinalIgnoreCase) >= 0)
                Return
            Catch ex As Exception
                Log.Write("WinVerifyTrust check failed, trying PowerShell for " & programPath, ex)
            End Try
            CheckSignaturePowerShell(programPath, res)
        End Sub

        Private Sub CheckSignaturePowerShell(programPath As String, res As TrustResult)
            Dim script As String =
                "$ErrorActionPreference='Stop'; " &
                "$s = Get-AuthenticodeSignature -LiteralPath '" & programPath.Replace("'", "''") & "'; " &
                "$subj = ''; if ($s.SignerCertificate) { $subj = $s.SignerCertificate.Subject }; " &
                "@{ Status = [string]$s.Status; Subject = $subj } | ConvertTo-Json -Compress"
            Dim encoded As String = Convert.ToBase64String(Encoding.Unicode.GetBytes(script))
            Dim psi As New ProcessStartInfo(SysPaths.PowerShell(), "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " & encoded) With {
                .CreateNoWindow = True, .WorkingDirectory = Environment.SystemDirectory, .UseShellExecute = False, .RedirectStandardOutput = True, .RedirectStandardError = True
            }
            Using p = Process.Start(psi)
                Dim readTask = p.StandardOutput.ReadToEndAsync()
                Dim errTask = p.StandardError.ReadToEndAsync()
                If Not p.WaitForExit(25000) Then
                    Try
                        p.Kill()
                    Catch
                    End Try
                    Log.Write("Signature check timed out for " & programPath)
                    Return
                End If
                Dim output As String = readTask.Result.Trim()
                If output = "" Then Return

                Using doc = JsonDocument.Parse(output)
                    Dim raw As String = doc.RootElement.GetProperty("Status").GetString()
                    Dim subject As String = doc.RootElement.GetProperty("Subject").GetString()
                    res.RawStatus = raw
                    res.Subject = If(subject, "")
                    Select Case raw
                        Case "Valid" : res.Status = "Valid"
                        Case "NotSigned" : res.Status = "NotSigned"
                        Case "HashMismatch", "NotTrusted" : res.Status = "Invalid"
                        Case Else : res.Status = "Unknown"
                    End Select
                    res.Publisher = ExtractName(res.Subject)
                    res.IsMicrosoft = (res.Status = "Valid" AndAlso
                                       res.Subject.IndexOf("O=Microsoft Corporation", StringComparison.OrdinalIgnoreCase) >= 0)
                End Using
            End Using
        End Sub

        Private Function ExtractName(subject As String) As String
            If String.IsNullOrEmpty(subject) Then Return ""
            Dim m = Regex.Match(subject, "CN=(?:""([^""]+)""|([^,]+))")
            If m.Success Then Return If(m.Groups(1).Success, m.Groups(1).Value, m.Groups(2).Value).Trim()
            m = Regex.Match(subject, "O=(?:""([^""]+)""|([^,]+))")
            If m.Success Then Return If(m.Groups(1).Success, m.Groups(1).Value, m.Groups(2).Value).Trim()
            Return subject
        End Function

        Private Sub ComputeHash(programPath As String, res As TrustResult)
            Try
                If New FileInfo(programPath).Length > MaxHashBytes Then Return
                Using fs As New FileStream(programPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
                    Using sha = SHA256.Create()
                        res.Sha256 = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant()
                    End Using
                End Using
            Catch ex As Exception
                Log.Write("Hashing failed for " & programPath, ex)
            End Try
        End Sub
    End Module
End Namespace
