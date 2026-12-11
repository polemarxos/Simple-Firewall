Option Strict On

Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Security.Cryptography.X509Certificates

Namespace SimpleFirewall

    ''' <summary>Result of <see cref="Authenticode.Check"/>.</summary>
    Public Class SignatureInfo
        ''' <summary>Valid, NotSigned or Invalid.</summary>
        Public Status As String = "NotSigned"
        ''' <summary>Detail for the popup, e.g. "Valid (catalog)", "HashMismatch", "NotTrusted (0x800B0109)".</summary>
        Public RawStatus As String = ""
        ''' <summary>Subject of the signing certificate, e.g. "CN=Microsoft Windows, O=Microsoft Corporation, ...".</summary>
        Public Subject As String = ""
    End Class

    ''' <summary>
    ''' Checks a file's Authenticode signature with Windows' own WinVerifyTrust: first the signature embedded in the
    ''' file, then (for Windows files, which are signed through catalogs) the system catalogs. Much faster than starting
    ''' PowerShell and works where PowerShell is restricted. Revocation is not checked online (no network wait).
    ''' </summary>
    Public Module Authenticode

        Private ReadOnly GenericVerifyV2 As New Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE")

        Private Const WTD_UI_NONE As UInteger = 2
        Private Const WTD_REVOKE_NONE As UInteger = 0
        Private Const WTD_CHOICE_FILE As UInteger = 1
        Private Const WTD_CHOICE_CATALOG As UInteger = 2
        Private Const WTD_STATEACTION_VERIFY As UInteger = 1
        Private Const WTD_STATEACTION_CLOSE As UInteger = 2
        Private Const WTD_CACHE_ONLY_URL_RETRIEVAL As UInteger = &H1000UI

        Private Const TRUST_E_NOSIGNATURE As Integer = &H800B0100
        Private Const TRUST_E_SUBJECT_FORM_UNKNOWN As Integer = &H800B0003
        Private Const TRUST_E_PROVIDER_UNKNOWN As Integer = &H800B0001
        Private Const TRUST_E_BAD_DIGEST As Integer = &H80096010
        Private Const TRUST_E_EXPLICIT_DISTRUST As Integer = &H800B0111
        Private Const CERT_E_UNTRUSTEDROOT As Integer = &H800B0109

        <StructLayout(LayoutKind.Sequential)>
        Private Structure WINTRUST_FILE_INFO
            Public cbStruct As UInteger
            Public pcwszFilePath As IntPtr
            Public hFile As IntPtr
            Public pgKnownSubject As IntPtr
        End Structure

        <StructLayout(LayoutKind.Sequential)>
        Private Structure WINTRUST_CATALOG_INFO
            Public cbStruct As UInteger
            Public dwCatalogVersion As UInteger
            Public pcwszCatalogFilePath As IntPtr
            Public pcwszMemberTag As IntPtr
            Public pcwszMemberFilePath As IntPtr
            Public hMemberFile As IntPtr
            Public pbCalculatedFileHash As IntPtr
            Public cbCalculatedFileHash As UInteger
            Public pcCatalogContext As IntPtr
            Public hCatAdmin As IntPtr
        End Structure

        <StructLayout(LayoutKind.Sequential)>
        Private Structure WINTRUST_DATA
            Public cbStruct As UInteger
            Public pPolicyCallbackData As IntPtr
            Public pSIPClientData As IntPtr
            Public dwUIChoice As UInteger
            Public fdwRevocationChecks As UInteger
            Public dwUnionChoice As UInteger
            Public pUnion As IntPtr
            Public dwStateAction As UInteger
            Public hWVTStateData As IntPtr
            Public pwszURLReference As IntPtr
            Public dwProvFlags As UInteger
            Public dwUIContext As UInteger
            Public pSignatureSettings As IntPtr
        End Structure

        <StructLayout(LayoutKind.Sequential, CharSet:=CharSet.Unicode)>
        Private Structure CATALOG_INFO
            Public cbStruct As UInteger
            <MarshalAs(UnmanagedType.ByValTStr, SizeConst:=260)>
            Public wszCatalogFile As String
        End Structure

        <DllImport("wintrust.dll", ExactSpelling:=True)>
        Private Function WinVerifyTrust(hwnd As IntPtr, ByRef pgActionID As Guid, pWVTData As IntPtr) As Integer
        End Function

        <DllImport("wintrust.dll", ExactSpelling:=True)>
        Private Function WTHelperProvDataFromStateData(hStateData As IntPtr) As IntPtr
        End Function

        <DllImport("wintrust.dll", ExactSpelling:=True)>
        Private Function WTHelperGetProvSignerFromChain(pProvData As IntPtr, idxSigner As UInteger,
                                                        <MarshalAs(UnmanagedType.Bool)> fCounterSigner As Boolean, idxCounterSigner As UInteger) As IntPtr
        End Function

        <DllImport("wintrust.dll", ExactSpelling:=True)>
        Private Function WTHelperGetProvCertFromChain(pSgnr As IntPtr, idxCert As UInteger) As IntPtr
        End Function

        <DllImport("wintrust.dll", ExactSpelling:=True, CharSet:=CharSet.Unicode)>
        Private Function CryptCATAdminAcquireContext2(ByRef phCatAdmin As IntPtr, pgSubsystem As IntPtr,
                                                      pwszHashAlgorithm As String, pStrongHashPolicy As IntPtr, dwFlags As UInteger) As <MarshalAs(UnmanagedType.Bool)> Boolean
        End Function

        <DllImport("wintrust.dll", ExactSpelling:=True)>
        Private Function CryptCATAdminCalcHashFromFileHandle2(hCatAdmin As IntPtr, hFile As IntPtr, ByRef pcbHash As UInteger,
                                                              pbHash As Byte(), dwFlags As UInteger) As <MarshalAs(UnmanagedType.Bool)> Boolean
        End Function

        <DllImport("wintrust.dll", ExactSpelling:=True)>
        Private Function CryptCATAdminEnumCatalogFromHash(hCatAdmin As IntPtr, pbHash As Byte(), cbHash As UInteger,
                                                          dwFlags As UInteger, ByRef phPrevCatInfo As IntPtr) As IntPtr
        End Function

        <DllImport("wintrust.dll", ExactSpelling:=True, CharSet:=CharSet.Unicode)>
        Private Function CryptCATCatalogInfoFromContext(hCatInfo As IntPtr, ByRef psCatInfo As CATALOG_INFO, dwFlags As UInteger) As <MarshalAs(UnmanagedType.Bool)> Boolean
        End Function

        <DllImport("wintrust.dll", ExactSpelling:=True)>
        Private Function CryptCATAdminReleaseCatalogContext(hCatAdmin As IntPtr, hCatInfo As IntPtr, dwFlags As UInteger) As <MarshalAs(UnmanagedType.Bool)> Boolean
        End Function

        <DllImport("wintrust.dll", ExactSpelling:=True)>
        Private Function CryptCATAdminReleaseContext(hCatAdmin As IntPtr, dwFlags As UInteger) As <MarshalAs(UnmanagedType.Bool)> Boolean
        End Function

        ''' <summary>Checks the file. Throws only when the Windows functions themselves are unavailable.</summary>
        Public Function Check(filePath As String) As SignatureInfo
            Dim res As New SignatureInfo()
            Dim code As Integer = VerifyEmbedded(filePath, res)
            If code = 0 Then
                res.Status = "Valid"
                res.RawStatus = "Valid"
                Return res
            End If

            If code = TRUST_E_NOSIGNATURE OrElse code = TRUST_E_SUBJECT_FORM_UNKNOWN OrElse code = TRUST_E_PROVIDER_UNKNOWN Then
                ' no signature inside the file: Windows files are signed through catalogs (newer ones with SHA-256)
                For Each alg In {"SHA256", "SHA1"}
                    Dim catCode As Integer? = VerifyCatalog(filePath, alg, res)
                    If Not catCode.HasValue Then Continue For      ' not in any catalog with this hash
                    If catCode.Value = 0 Then
                        res.Status = "Valid"
                        res.RawStatus = "Valid (catalog)"
                    Else
                        SetInvalid(res, catCode.Value)
                    End If
                    Return res
                Next
                res.Status = "NotSigned"
                res.RawStatus = "NotSigned"
                res.Subject = ""
                Return res
            End If

            SetInvalid(res, code)
            Return res
        End Function

        Private Sub SetInvalid(res As SignatureInfo, code As Integer)
            res.Status = "Invalid"
            Select Case code
                Case TRUST_E_BAD_DIGEST : res.RawStatus = "HashMismatch"
                Case TRUST_E_EXPLICIT_DISTRUST : res.RawStatus = "Distrusted"
                Case CERT_E_UNTRUSTEDROOT : res.RawStatus = "NotTrusted"
                Case Else : res.RawStatus = "NotTrusted (0x" & code.ToString("X8") & ")"
            End Select
        End Sub

        Private Function VerifyEmbedded(filePath As String, res As SignatureInfo) As Integer
            Dim pPath As IntPtr = Marshal.StringToHGlobalUni(filePath)
            Dim pFile As IntPtr = IntPtr.Zero
            Try
                Dim fi As New WINTRUST_FILE_INFO With {
                    .cbStruct = CUInt(Marshal.SizeOf(Of WINTRUST_FILE_INFO)()), .pcwszFilePath = pPath}
                pFile = Marshal.AllocHGlobal(Marshal.SizeOf(Of WINTRUST_FILE_INFO)())
                Marshal.StructureToPtr(fi, pFile, False)
                Return RunVerify(WTD_CHOICE_FILE, pFile, res)
            Finally
                If pFile <> IntPtr.Zero Then Marshal.FreeHGlobal(pFile)
                Marshal.FreeHGlobal(pPath)
            End Try
        End Function

        ''' <summary>Nothing when the file is in no catalog; otherwise the WinVerifyTrust result for that catalog.</summary>
        Private Function VerifyCatalog(filePath As String, hashAlg As String, res As SignatureInfo) As Integer?
            Dim hCatAdmin As IntPtr = IntPtr.Zero
            Dim hCatInfo As IntPtr = IntPtr.Zero
            If Not CryptCATAdminAcquireContext2(hCatAdmin, IntPtr.Zero, hashAlg, IntPtr.Zero, 0) Then Return Nothing
            Try
                Dim hash As Byte()
                Using fs As New FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
                    Dim h As IntPtr = fs.SafeFileHandle.DangerousGetHandle()
                    Dim size As UInteger = 0
                    CryptCATAdminCalcHashFromFileHandle2(hCatAdmin, h, size, Nothing, 0)
                    If size = 0 OrElse size > 256 Then Return Nothing
                    hash = New Byte(CInt(size) - 1) {}
                    If Not CryptCATAdminCalcHashFromFileHandle2(hCatAdmin, h, size, hash, 0) Then Return Nothing
                End Using

                Dim prev As IntPtr = IntPtr.Zero
                hCatInfo = CryptCATAdminEnumCatalogFromHash(hCatAdmin, hash, CUInt(hash.Length), 0, prev)
                If hCatInfo = IntPtr.Zero Then Return Nothing

                Dim ci As New CATALOG_INFO With {.cbStruct = CUInt(Marshal.SizeOf(Of CATALOG_INFO)())}
                If Not CryptCATCatalogInfoFromContext(hCatInfo, ci, 0) Then Return Nothing

                Dim tag As String = Convert.ToHexString(hash)       ' member tag = the hash in upper-case hex
                Dim pCat As IntPtr = Marshal.StringToHGlobalUni(ci.wszCatalogFile)
                Dim pTag As IntPtr = Marshal.StringToHGlobalUni(tag)
                Dim pMember As IntPtr = Marshal.StringToHGlobalUni(filePath)
                Dim pHash As IntPtr = Marshal.AllocHGlobal(hash.Length)
                Dim pInfo As IntPtr = IntPtr.Zero
                Try
                    Marshal.Copy(hash, 0, pHash, hash.Length)
                    Dim info As New WINTRUST_CATALOG_INFO With {
                        .cbStruct = CUInt(Marshal.SizeOf(Of WINTRUST_CATALOG_INFO)()),
                        .pcwszCatalogFilePath = pCat, .pcwszMemberTag = pTag, .pcwszMemberFilePath = pMember,
                        .pbCalculatedFileHash = pHash, .cbCalculatedFileHash = CUInt(hash.Length), .hCatAdmin = hCatAdmin}
                    pInfo = Marshal.AllocHGlobal(Marshal.SizeOf(Of WINTRUST_CATALOG_INFO)())
                    Marshal.StructureToPtr(info, pInfo, False)
                    Return RunVerify(WTD_CHOICE_CATALOG, pInfo, res)
                Finally
                    If pInfo <> IntPtr.Zero Then Marshal.FreeHGlobal(pInfo)
                    Marshal.FreeHGlobal(pHash)
                    Marshal.FreeHGlobal(pMember)
                    Marshal.FreeHGlobal(pTag)
                    Marshal.FreeHGlobal(pCat)
                End Try
            Finally
                If hCatInfo <> IntPtr.Zero Then CryptCATAdminReleaseCatalogContext(hCatAdmin, hCatInfo, 0)
                CryptCATAdminReleaseContext(hCatAdmin, 0)
            End Try
        End Function

        ''' <summary>Runs WinVerifyTrust, reads the signer certificate's subject, and always closes the state.</summary>
        Private Function RunVerify(unionChoice As UInteger, pUnion As IntPtr, res As SignatureInfo) As Integer
            Dim data As New WINTRUST_DATA With {
                .cbStruct = CUInt(Marshal.SizeOf(Of WINTRUST_DATA)()),
                .dwUIChoice = WTD_UI_NONE, .fdwRevocationChecks = WTD_REVOKE_NONE,
                .dwUnionChoice = unionChoice, .pUnion = pUnion,
                .dwStateAction = WTD_STATEACTION_VERIFY, .dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL}
            Dim pData As IntPtr = Marshal.AllocHGlobal(Marshal.SizeOf(Of WINTRUST_DATA)())
            Try
                Marshal.StructureToPtr(data, pData, False)
                Dim action As Guid = GenericVerifyV2
                Dim code As Integer = WinVerifyTrust(IntPtr.Zero, action, pData)

                data = Marshal.PtrToStructure(Of WINTRUST_DATA)(pData)
                res.Subject = If(code = 0, SignerSubject(data.hWVTStateData), "")

                data.dwStateAction = WTD_STATEACTION_CLOSE
                Marshal.StructureToPtr(data, pData, True)
                WinVerifyTrust(IntPtr.Zero, action, pData)
                Return code
            Finally
                Marshal.FreeHGlobal(pData)
            End Try
        End Function

        Private Function SignerSubject(stateData As IntPtr) As String
            Try
                If stateData = IntPtr.Zero Then Return ""
                Dim provData As IntPtr = WTHelperProvDataFromStateData(stateData)
                If provData = IntPtr.Zero Then Return ""
                Dim sgnr As IntPtr = WTHelperGetProvSignerFromChain(provData, 0, False, 0)
                If sgnr = IntPtr.Zero Then Return ""
                Dim provCert As IntPtr = WTHelperGetProvCertFromChain(sgnr, 0)
                If provCert = IntPtr.Zero Then Return ""
                ' CRYPT_PROVIDER_CERT: DWORD cbStruct, then PCCERT_CONTEXT pCert (pointer-aligned)
                Dim pCert As IntPtr = Marshal.ReadIntPtr(provCert, IntPtr.Size)
                If pCert = IntPtr.Zero Then Return ""
                Using cert As New X509Certificate2(pCert)       ' duplicates the context
                    Return cert.Subject
                End Using
            Catch ex As Exception
                Log.Write("Could not read the signer certificate", ex)
                Return ""
            End Try
        End Function
    End Module
End Namespace
