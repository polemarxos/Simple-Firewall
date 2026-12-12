Imports System.Threading.Tasks

Namespace SimpleFirewall

    Public Enum SelfCheckResult
        NotChecked
        ''' <summary>Same SHA-256 as the SimpleFirewall.exe published with this version's GitHub release.</summary>
        Official
        ''' <summary>Different SHA-256: not the file that was released.</summary>
        Modified
        ''' <summary>Could not be checked (offline, or a release that publishes no exe checksum).</summary>
        Unknown
        ''' <summary>Built locally (dotnet run / bin folders): nothing to compare with.</summary>
        DevBuild
    End Enum

    ''' <summary>
    ''' Checks that the running SimpleFirewall.exe is the file published on GitHub for this version. This catches a
    ''' corrupted, repackaged or patched copy. It can't protect against an exe that was modified to skip this very
    ''' check - for that, verify the download itself (gh attestation verify, see the README).
    ''' </summary>
    Public Module SelfCheck

        Public Property Result As SelfCheckResult = SelfCheckResult.NotChecked
        Public Property OwnSha256 As String = ""

        Public Async Function RunAsync() As Task(Of SelfCheckResult)
            If Updater.IsDevBuild() Then
                Result = SelfCheckResult.DevBuild
                Return Result
            End If
            Try
                If OwnSha256 = "" Then OwnSha256 = Await Task.Run(Function() Updater.Sha256File(Environment.ProcessPath))
                Dim official As String = Await Updater.GetPublishedExeHashAsync(Updater.CurrentVersion())
                Result = Compare(OwnSha256, official)
            Catch ex As IO.InvalidDataException
                Log.Write("Self check: " & ex.Message)          ' e.g. the release's signature is not valid
                If Result <> SelfCheckResult.Official AndAlso Result <> SelfCheckResult.Modified Then Result = SelfCheckResult.Unknown
            Catch ex As Exception
                Log.Write("Self check: could not reach GitHub", ex)
                If Result <> SelfCheckResult.Official AndAlso Result <> SelfCheckResult.Modified Then Result = SelfCheckResult.Unknown
            End Try
            Return Result
        End Function

        Public Function Compare(own As String, official As String) As SelfCheckResult
            If String.IsNullOrEmpty(official) OrElse String.IsNullOrEmpty(own) Then Return SelfCheckResult.Unknown
            Return If(own.Equals(official, StringComparison.OrdinalIgnoreCase), SelfCheckResult.Official, SelfCheckResult.Modified)
        End Function

        Public Function Describe() As String
            Select Case Result
                Case SelfCheckResult.Official : Return Tr("official build (checked against GitHub)")
                Case SelfCheckResult.Modified : Return Tr("NOT the official build - download it again from GitHub")
                Case SelfCheckResult.DevBuild : Return Tr("local build")
                Case SelfCheckResult.Unknown : Return Tr("not verified yet")
                Case Else : Return Tr("checking...")
            End Select
        End Function
    End Module
End Namespace
