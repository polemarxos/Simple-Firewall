Option Strict Off

Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression
Imports System.Net.Http
Imports System.Reflection
Imports System.Security.Cryptography
Imports System.Text.Json
Imports System.Text.RegularExpressions
Imports System.Threading.Tasks

Namespace SimpleFirewall

    Public Class UpdateInfo
        Public Version As Version
        Public Tag As String = ""
        Public Notes As String = ""
        Public PageUrl As String = ""
        Public IsPrerelease As Boolean
        Public InstallerUrl As String = ""
        Public InstallerName As String = ""
        Public InstallerSha256 As String = ""
        Public ZipUrl As String = ""
        Public ZipName As String = ""
        Public ZipSha256 As String = ""
        Public SumsUrl As String = ""
        Public SigUrl As String = ""             ' SHA256SUMS.txt.sig: the developer's signature of SHA256SUMS.txt
    End Class

    Public Class PreparedUpdate
        Public Info As UpdateInfo
        Public FilePath As String
        Public UseInstaller As Boolean
        Public Verified As Boolean
        Public FileSha256 As String = ""
    End Class

    ''' <summary>
    ''' Checks the GitHub releases of the project and installs a newer version.
    ''' Safety rules: only https://github.com URLs are downloaded, and the file must match the SHA-256 published
    ''' with the release (GitHub's asset "digest" or a SHA256SUMS.txt asset) before it is run.
    ''' </summary>
    Public Module Updater

        Public Const Repo As String = "polemarxos/Simple-Firewall"

        ''' <summary>
        ''' Public half (SubjectPublicKeyInfo, base64) of the key that signs SHA256SUMS.txt of every release
        ''' (tools/NewSigningKey.cs makes one). When it is set, an update is only installed if the release's checksums carry
        ''' a valid signature made with the matching private key, and the self check trusts only signed checksums.
        ''' Empty = not set up yet: nothing is required.
        ''' </summary>
        Public Const UpdateSigningKey As String = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE9MxYjqwFuSCbNbDD7V/zmPWV6I3335N80E1q75faocuW2oFtw8xSU1FzE6736WY2gclu3egLFDVHZ5fs7X7JQA=="

        Public ReadOnly Property SigningRequired As Boolean
            Get
                Return UpdateSigningKey <> ""
            End Get
        End Property

        ''' <summary>ECDSA P-256 / SHA-256 signature (DER, as made by "openssl dgst -sha256 -sign") of the checksum file.</summary>
        Public Function VerifySumsSignature(sums As Byte(), signature As Byte(), Optional publicKeyBase64 As String = Nothing) As Boolean
            Dim key As String = If(publicKeyBase64, UpdateSigningKey)
            If String.IsNullOrEmpty(key) OrElse sums Is Nothing OrElse signature Is Nothing OrElse signature.Length = 0 Then Return False
            Try
                Using ec As ECDsa = ECDsa.Create()
                    ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), Nothing)
                    Return ec.VerifyData(sums, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)
                End Using
            Catch
                Return False
            End Try
        End Function

        ''' <summary>
        ''' Downloads SHA256SUMS.txt. When signing is set up, its signature must be valid, otherwise this throws and nothing
        ''' from the release is trusted. Returns "" when the release has no checksum file (and signing is not set up).
        ''' </summary>
        Public Async Function LoadVerifiedSumsAsync(info As UpdateInfo) As Task(Of String)
            If info.SumsUrl = "" Then
                If SigningRequired Then Throw New InvalidDataException(Tr("This release has no signed checksums, so it is not trusted."))
                Return ""
            End If
            Dim sums As Byte() = Await Http.GetByteArrayAsync(info.SumsUrl)
            If SigningRequired Then
                If info.SigUrl = "" Then Throw New InvalidDataException(Tr("This release is not signed with the Simple Firewall signing key, so it is not trusted."))
                Dim sig As Byte() = Await Http.GetByteArrayAsync(info.SigUrl)
                If Not VerifySumsSignature(sums, sig) Then
                    Log.Write("SECURITY ALERT: release " & info.Tag & " has an invalid signature")
                    Throw New InvalidDataException(Tr("The signature of this release is not valid. It may have been tampered with, so it is not trusted."))
                End If
            End If
            Return Text.Encoding.UTF8.GetString(sums)
        End Function
        Public ReadOnly ReleasesPage As String = "https://github.com/" & Repo & "/releases"

        Private ReadOnly Http As HttpClient = CreateClient()

        Private Function CreateClient() As HttpClient
            Dim c As New HttpClient()
            c.Timeout = TimeSpan.FromMinutes(10)
            c.DefaultRequestHeaders.UserAgent.ParseAdd("SimpleFirewall-Updater/" & CurrentVersion().ToString(3))
            Return c
        End Function

        ' ---------- versions ----------

        Private Function Normalize(v As Version) As Version
            Return New Version(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build), Math.Max(0, v.Revision))
        End Function

        Public Function CurrentVersion() As Version
            Try
                Return Normalize(Assembly.GetEntryAssembly().GetName().Version)
            Catch
                Return New Version(0, 0, 0, 0)
            End Try
        End Function

        ' ---------- how this copy was installed ----------

        ''' <summary>True when installed with the setup program (it leaves unins000.exe next to the exe).</summary>
        Public Function IsInstalledBySetup() As Boolean
            Try
                Return File.Exists(Path.Combine(Path.GetDirectoryName(Environment.ProcessPath), "unins000.exe"))
            Catch
                Return False
            End Try
        End Function

        ''' <summary>"dotnet run" / bin\Debug builds must not replace themselves.</summary>
        Public Function IsDevBuild() As Boolean
            Dim p As String = Environment.ProcessPath
            Return Path.GetFileNameWithoutExtension(p).Equals("dotnet", StringComparison.OrdinalIgnoreCase) _
                OrElse p.IndexOf("\bin\Debug\", StringComparison.OrdinalIgnoreCase) >= 0 _
                OrElse p.IndexOf("\bin\Release\", StringComparison.OrdinalIgnoreCase) >= 0
        End Function

        ''' <summary>
        ''' Turns a release description into a short plain changelog for the update window: keeps the text above a "---"
        ''' line, drops download hints, links and "Full Changelog", removes Markdown marks and shows bullets as "•".
        ''' </summary>
        Public Function SimpleNotes(body As String, Optional maxLines As Integer = 12) As String
            If String.IsNullOrWhiteSpace(body) Then Return ""
            Dim result As New List(Of String)
            For Each raw As String In body.Replace(vbCr, "").Split(vbLf(0))
                Dim t As String = raw.Trim()
                If t = "---" OrElse t = "***" Then Exit For
                If t = "" Then Continue For
                Dim lower As String = t.ToLowerInvariant()
                If lower.Contains("full changelog") OrElse lower.StartsWith("**download") OrElse lower.StartsWith("download:") _
                   OrElse lower.StartsWith("installed copies update") OrElse lower.Contains("simplefirewall-win-x64.zip") _
                   OrElse lower.StartsWith("http://") OrElse lower.StartsWith("https://") Then Continue For
                If t.StartsWith("#") Then Continue For                           ' headings such as "## What's Changed"
                t = Regex.Replace(t, "\[([^\]]*)\]\([^)]*\)", "$1")            ' [text](link) -> text
                t = t.Replace("**", "").Replace("__", "").Replace("`", "")
                If t.StartsWith("- ") OrElse t.StartsWith("* ") Then
                    t = ChrW(&H2022) & " " & t.Substring(2).Trim()
                ElseIf raw.StartsWith("  ") AndAlso result.Count > 0 Then
                    result(result.Count - 1) &= " " & t                           ' wrapped bullet line
                    Continue For
                End If
                result.Add(t)
            Next
            If result.Count > maxLines Then
                result = result.GetRange(0, maxLines)
                result.Add("...")
            End If
            Return String.Join(vbCrLf, result)
        End Function

        ' ---------- checking ----------

        Private Function IsGithubUrl(url As String) As Boolean
            Dim u As Uri = Nothing
            Return Uri.TryCreate(url, UriKind.Absolute, u) AndAlso u.Scheme = Uri.UriSchemeHttps _
                AndAlso u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        End Function

        Private Function GetStr(el As JsonElement, name As String) As String
            Dim v As JsonElement
            If el.TryGetProperty(name, v) AndAlso v.ValueKind = JsonValueKind.String Then Return v.GetString()
            Return ""
        End Function

        Private Function GetBool(el As JsonElement, name As String) As Boolean
            Dim v As JsonElement
            If el.TryGetProperty(name, v) AndAlso (v.ValueKind = JsonValueKind.True) Then Return True
            Return False
        End Function

        ''' <summary>Newest published release (pre-releases included), or Nothing. Throws on network errors.</summary>
        Public Async Function GetLatestAsync() As Task(Of UpdateInfo)
            Using req As New HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/" & Repo & "/releases?per_page=10")
                req.Headers.Accept.ParseAdd("application/vnd.github+json")
                ' a check is small: give up after a minute instead of the 10 minutes allowed for downloads
                Using cts As New Threading.CancellationTokenSource(TimeSpan.FromSeconds(60))
                Using resp = Await Http.SendAsync(req, cts.Token)
                    If resp.StatusCode = Net.HttpStatusCode.Forbidden OrElse resp.StatusCode = CType(429, Net.HttpStatusCode) Then
                        ' GitHub's API allows 60 requests an hour per internet address (shared by every app on this PC,
                        ' and sometimes by other customers of the same provider): use the normal web pages instead
                        Log.Write("GitHub API limit reached (" & CInt(resp.StatusCode) & "), checking the releases page instead")
                        Return Await GetLatestFromWebAsync()
                    End If
                    resp.EnsureSuccessStatusCode()
                    Dim json As String = Await resp.Content.ReadAsStringAsync(cts.Token)
                    Using doc = JsonDocument.Parse(json)
                        Dim best As UpdateInfo = Nothing
                        For Each rel In doc.RootElement.EnumerateArray()
                            If GetBool(rel, "draft") Then Continue For
                            Dim info As UpdateInfo = ParseRelease(rel)
                            If info Is Nothing Then Continue For
                            If best Is Nothing OrElse info.Version > best.Version Then best = info
                        Next
                        Return best
                    End Using
                End Using
                End Using
            End Using
        End Function

        ' ---------- without the API (no hourly limit) ----------

        Private ReadOnly WebBase As String = "https://github.com/" & Repo
        Private ReadOnly HttpNoRedirect As HttpClient = CreateNoRedirectClient()

        Private Function CreateNoRedirectClient() As HttpClient
            Dim c As New HttpClient(New HttpClientHandler() With {.AllowAutoRedirect = False})
            c.Timeout = TimeSpan.FromSeconds(60)
            c.DefaultRequestHeaders.UserAgent.ParseAdd("SimpleFirewall-Updater/" & CurrentVersion().ToString(3))
            Return c
        End Function

        ''' <summary>
        ''' Release download links built from the tag, the same names the build uses. They're only trusted after
        ''' SHA256SUMS.txt passes the signature check, exactly like the ones the API returns.
        ''' </summary>
        Friend Function WebRelease(tag As String) As UpdateInfo
            Dim core As String = tag.TrimStart("v"c, "V"c).Split("-"c)(0)
            Dim v As Version = Nothing
            If Not Version.TryParse(core, v) Then Return Nothing
            v = Normalize(v)
            Dim dl As String = WebBase & "/releases/download/" & Uri.EscapeDataString(tag) & "/"
            Dim setup As String = "SimpleFirewall-Setup-" & v.ToString(3) & ".exe"
            Return New UpdateInfo With {
                .Version = v, .Tag = tag, .PageUrl = WebBase & "/releases/tag/" & Uri.EscapeDataString(tag),
                .InstallerName = setup, .InstallerUrl = dl & setup,
                .ZipName = "SimpleFirewall-win-x64.zip", .ZipUrl = dl & "SimpleFirewall-win-x64.zip",
                .SumsUrl = dl & "SHA256SUMS.txt", .SigUrl = dl & "SHA256SUMS.txt.sig"}
        End Function

        ''' <summary>The "## x.y.z" part of CHANGELOG.md, or "".</summary>
        Friend Function ChangelogSection(changelog As String, v As Version) As String
            If String.IsNullOrEmpty(changelog) Then Return ""
            Dim lines = changelog.Replace(vbCr, "").Split(ChrW(10))
            Dim res As New List(Of String)
            Dim inside As Boolean = False
            For Each line In lines
                If line.StartsWith("## ") Then
                    If inside Then Exit For
                    Dim lv As Version = Nothing
                    inside = Version.TryParse(line.Substring(3).Trim().TrimStart("v"c), lv) AndAlso Normalize(lv) = v
                    Continue For
                End If
                If inside Then res.Add(line)
            Next
            Return String.Join(vbLf, res).Trim()
        End Function

        ''' <summary>Newest release from github.com/.../releases/latest (a redirect to its tag), with notes from CHANGELOG.md.</summary>
        Public Async Function GetLatestFromWebAsync() As Task(Of UpdateInfo)
            Using resp = Await HttpNoRedirect.GetAsync(WebBase & "/releases/latest")
                If resp.StatusCode = Net.HttpStatusCode.NotFound Then Return Nothing        ' no releases
                Dim loc As Uri = resp.Headers.Location
                If loc Is Nothing Then resp.EnsureSuccessStatusCode() : Throw New HttpRequestException(Tr("GitHub did not say which release is the newest."))
                Dim locPath As String = loc.AbsolutePath
                Dim i As Integer = locPath.LastIndexOf("/tag/", StringComparison.Ordinal)
                If i < 0 Then Return Nothing
                Dim info As UpdateInfo = WebRelease(Uri.UnescapeDataString(locPath.Substring(i + 5)))
                If info Is Nothing Then Return Nothing
                Try
                    Dim changelogText As String = Await Http.GetStringAsync("https://raw.githubusercontent.com/" & Repo & "/" & Uri.EscapeDataString(info.Tag) & "/CHANGELOG.md")
                    info.Notes = ChangelogSection(changelogText, info.Version)
                Catch ex As Exception
                    Log.Write("Could not read the release notes", ex)
                End Try
                Return info
            End Using
        End Function

        Friend Function ParseRelease(rel As JsonElement) As UpdateInfo   ' Friend: used by the tests
            Dim tag As String = GetStr(rel, "tag_name")
            Dim core As String = tag.TrimStart("v"c, "V"c).Split("-"c)(0)
            Dim v As Version = Nothing
            If Not Version.TryParse(core, v) Then Return Nothing

            Dim info As New UpdateInfo With {
                .Version = Normalize(v), .Tag = tag, .Notes = GetStr(rel, "body"),
                .PageUrl = GetStr(rel, "html_url"), .IsPrerelease = GetBool(rel, "prerelease")
            }

            Dim assets As JsonElement
            If rel.TryGetProperty("assets", assets) AndAlso assets.ValueKind = JsonValueKind.Array Then
                For Each a In assets.EnumerateArray()
                    Dim name As String = GetStr(a, "name")
                    Dim url As String = GetStr(a, "browser_download_url")
                    If Not IsGithubUrl(url) Then Continue For

                    Dim digest As String = GetStr(a, "digest")          ' "sha256:<hex>" (GitHub adds this to release assets)
                    Dim sha As String = ""
                    If digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) Then sha = digest.Substring(7).ToLowerInvariant()

                    If Regex.IsMatch(name, "^SimpleFirewall-Setup.*\.exe$", RegexOptions.IgnoreCase) Then
                        info.InstallerUrl = url
                        info.InstallerName = name
                        info.InstallerSha256 = sha
                    ElseIf name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) AndAlso name.IndexOf("win-x64", StringComparison.OrdinalIgnoreCase) >= 0 Then
                        info.ZipUrl = url
                        info.ZipName = name
                        info.ZipSha256 = sha
                    ElseIf name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) Then
                        info.SumsUrl = url
                    ElseIf name.Equals("SHA256SUMS.txt.sig", StringComparison.OrdinalIgnoreCase) Then
                        info.SigUrl = url
                    End If
                Next
            End If
            Return info
        End Function

        ' ---------- downloading ----------

        ''' <summary>The SHA-256 listed for fileName in a SHA256SUMS.txt text, or "" (lower-case hex).</summary>
        Public Function HashFromSums(sumsText As String, fileName As String) As String
            If String.IsNullOrEmpty(sumsText) Then Return ""
            For Each line In sumsText.Split(New Char() {ChrW(10), ChrW(13)}, StringSplitOptions.RemoveEmptyEntries)
                Dim m = Regex.Match(line.Trim(), "^([0-9a-fA-F]{64})\s+\*?(.+)$")
                If m.Success AndAlso m.Groups(2).Value.Trim().Equals(fileName, StringComparison.OrdinalIgnoreCase) Then
                    Return m.Groups(1).Value.ToLowerInvariant()
                End If
            Next
            Return ""
        End Function

        ''' <summary>
        ''' The official SHA-256 of SimpleFirewall.exe for this version, from the SHA256SUMS.txt of its GitHub release.
        ''' "" when that release lists none (releases before 2.4.2). Throws on network errors.
        ''' </summary>
        Public Async Function GetPublishedExeHashAsync(v As Version) As Task(Of String)
            ' straight from the release downloads (not the API, so it doesn't count toward GitHub's hourly limit)
            For Each tag In {v.ToString(3), "v" & v.ToString(3)}
                Dim info As UpdateInfo = WebRelease(tag)
                Using resp = Await Http.GetAsync(info.SumsUrl, HttpCompletionOption.ResponseHeadersRead)
                    If resp.StatusCode = Net.HttpStatusCode.NotFound Then Continue For     ' no such tag, or a release without checksums
                    resp.EnsureSuccessStatusCode()
                End Using
                Return HashFromSums(Await LoadVerifiedSumsAsync(info), "SimpleFirewall.exe")
            Next
            Return ""
        End Function


        Private Async Function DownloadAsync(url As String, destPath As String, onProgress As Action(Of Integer)) As Task
            If Not IsGithubUrl(url) Then Throw New InvalidOperationException(Tr("Refusing to download from {0}", url))
            Using req As New HttpRequestMessage(HttpMethod.Get, url)
                req.Headers.Accept.ParseAdd("application/octet-stream")
                Using resp = Await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead)
                    resp.EnsureSuccessStatusCode()
                    Dim total As Long = If(resp.Content.Headers.ContentLength, 0L)
                    Using src = Await resp.Content.ReadAsStreamAsync()
                        Using fs As New FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None)
                            Dim buf(81919) As Byte
                            Dim readTotal As Long = 0
                            Dim n As Integer = Await src.ReadAsync(buf, 0, buf.Length)
                            While n > 0
                                Await fs.WriteAsync(buf, 0, n)
                                readTotal += n
                                If total > 0 AndAlso onProgress IsNot Nothing Then onProgress(CInt(readTotal * 100L \ total))
                                n = Await src.ReadAsync(buf, 0, buf.Length)
                            End While
                        End Using
                    End Using
                End Using
            End Using
        End Function

        Public Function Sha256File(path As String) As String
            Using fs As New FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
                Using sha = SHA256.Create()
                    Return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant()
                End Using
            End Using
        End Function

        Private Function ExtractExe(zipPath As String, outDir As String) As String
            Using zip = ZipFile.OpenRead(zipPath)
                For Each entry In zip.Entries
                    If entry.Name.Equals("SimpleFirewall.exe", StringComparison.OrdinalIgnoreCase) Then
                        Dim dest As String = Path.Combine(outDir, "SimpleFirewall.new.exe")
                        entry.ExtractToFile(dest, True)
                        Return dest
                    End If
                Next
            End Using
            Throw New InvalidDataException(Tr("SimpleFirewall.exe was not found inside {0}", Path.GetFileName(zipPath)))
        End Function

        ''' <summary>Downloads the right file for this installation and checks its SHA-256 (Verified = True when it matched).</summary>
        Public Async Function PrepareAsync(info As UpdateInfo, onProgress As Action(Of Integer)) As Task(Of PreparedUpdate)
            Dim sums As String = Await LoadVerifiedSumsAsync(info)
            If SigningRequired Then
                ' only checksums from the signed file count (GitHub's own asset digest is not used then)
                info.InstallerSha256 = HashFromSums(sums, info.InstallerName)
                info.ZipSha256 = HashFromSums(sums, info.ZipName)
            Else
                If info.InstallerSha256 = "" Then info.InstallerSha256 = HashFromSums(sums, info.InstallerName)
                If info.ZipSha256 = "" Then info.ZipSha256 = HashFromSums(sums, info.ZipName)
            End If

            Dim bySetup As Boolean = IsInstalledBySetup()
            Dim url As String, name As String, expected As String
            If bySetup AndAlso info.InstallerUrl <> "" Then
                url = info.InstallerUrl : name = info.InstallerName : expected = info.InstallerSha256
            ElseIf Not bySetup AndAlso info.ZipUrl <> "" Then
                url = info.ZipUrl : name = info.ZipName : expected = info.ZipSha256
            Else
                Throw New InvalidOperationException(Tr("This release has no download that fits how Simple Firewall is installed here. Open the releases page and update manually."))
            End If
            If SigningRequired AndAlso expected = "" Then
                Throw New InvalidDataException(Tr("{0} is not listed in the release's signed checksums, so it is not trusted.", name))
            End If

            SecureStore.Ensure()      ' downloads go to a folder only administrators can write to
            Dim folder As String = Path.Combine(SecureStore.Folder(), "update")
            If Directory.Exists(folder) Then
                Try
                    Directory.Delete(folder, True)
                Catch
                End Try
            End If
            Directory.CreateDirectory(folder)

            Dim dest As String = Path.Combine(folder, name)
            Await DownloadAsync(url, dest, onProgress)

            Dim verified As Boolean = False
            If expected <> "" Then
                Dim actual As String = Sha256File(dest)
                If Not actual.Equals(expected, StringComparison.OrdinalIgnoreCase) Then
                    File.Delete(dest)
                    Throw New InvalidDataException(Tr("The downloaded file does not match the SHA-256 checksum published with the release. It was deleted."))
                End If
                verified = True
            End If

            Dim result As New PreparedUpdate With {.Info = info, .Verified = verified, .UseInstaller = bySetup}
            result.FilePath = If(bySetup, dest, ExtractExe(dest, folder))
            result.FileSha256 = Sha256File(result.FilePath)
            Return result
        End Function

        ' ---------- applying ----------

        ' Everything is started with full paths (a bare "cmd" / "ping" / "sc" would be searched for in the current
        ' folder first). "cmd /s /c" removes the outer pair of quotes, so the command inside may contain its own.
        Private Function StartCmd(inner As String) As Process
            Dim psi As New ProcessStartInfo(SysPaths.System32("cmd.exe"), "/s /c """ & inner & """") With {
                .CreateNoWindow = True, .UseShellExecute = False, .WorkingDirectory = Environment.SystemDirectory
            }
            Return Process.Start(psi)
        End Function

        ''' <summary>Checks that the downloaded file is still exactly the one that was verified/approved.</summary>
        Public Sub Recheck(prepared As PreparedUpdate)
            If Not File.Exists(prepared.FilePath) OrElse Not Sha256File(prepared.FilePath).Equals(prepared.FileSha256, StringComparison.OrdinalIgnoreCase) Then
                Throw New InvalidDataException(Tr("The downloaded update file changed after it was checked. Nothing was installed."))
            End If
        End Sub

        ''' <summary>Starts the installer silently after this program has exited (a short delay lets it quit first).</summary>
        Public Sub LaunchInstaller(installerPath As String)
            Dim ping As String = """" & SysPaths.System32("ping.exe") & """"
            StartCmd(ping & " -n 3 127.0.0.1 >nul & start """" """ & installerPath & """ /SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /UPDATE=1")
        End Sub

        ''' <summary>Written by the swap script when the exe could not be replaced; read (and removed) at the next start.</summary>
        Private Function FailedMarker() As String
            Return Path.Combine(SecureStore.Folder(), "update-failed.txt")
        End Function

        ''' <summary>True (once) when the last standalone update could not replace the exe.</summary>
        Public Function TakeUpdateFailure() As Boolean
            Try
                Dim f As String = FailedMarker()
                If Not File.Exists(f) Then Return False
                File.Delete(f)
                Return True
            Catch
                Return False
            End Try
        End Function

        ''' <summary>
        ''' Portable copy: after this program exits, replace the exe with the new one and start it again. The exe can stay
        ''' locked for a while (antivirus scan, slow exit), so the move is retried for up to a minute; if it still fails,
        ''' the old version is started again and told so (update-failed.txt).
        ''' </summary>
        Public Sub LaunchPortableSwap(newExe As String)
            ' the paths go in environment variables: a .cmd file is read in the OEM code page, so Greek or other
            ' non-ASCII folder names written into it would break; environment variables keep them intact
            Dim lines As String() = {
                "@echo off",
                """%SFW_PING%"" -n 3 127.0.0.1 >nul",
                """%SFW_SC%"" stop %SFW_SVC% >nul 2>&1",
                "set /a n=0",
                ":retry",
                """%SFW_PING%"" -n 3 127.0.0.1 >nul",
                "move /y ""%SFW_NEW%"" ""%SFW_CUR%"" >nul 2>&1 && goto ok",
                "set /a n+=1",
                "if %n% lss 30 goto retry",
                "echo failed> ""%SFW_MARK%""",
                ":ok",
                """%SFW_SC%"" start %SFW_SVC% >nul 2>&1",
                "start """" ""%SFW_CUR%"" --tray"}
            ' the script lives in the update folder, which only administrators can change
            Dim script As String = Path.Combine(Path.GetDirectoryName(newExe), "swap.cmd")
            File.WriteAllLines(script, lines, Text.Encoding.ASCII)
            Dim psi As New ProcessStartInfo(SysPaths.System32("cmd.exe"), "/d /c """ & script & """") With {
                .CreateNoWindow = True, .UseShellExecute = False, .WorkingDirectory = Environment.SystemDirectory
            }
            psi.Environment("SFW_PING") = SysPaths.System32("ping.exe")
            psi.Environment("SFW_SC") = SysPaths.System32("sc.exe")
            psi.Environment("SFW_SVC") = GuardConfig.ServiceName
            psi.Environment("SFW_NEW") = newExe
            psi.Environment("SFW_CUR") = Environment.ProcessPath
            psi.Environment("SFW_MARK") = FailedMarker()
            Process.Start(psi)
        End Sub
    End Module
End Namespace
