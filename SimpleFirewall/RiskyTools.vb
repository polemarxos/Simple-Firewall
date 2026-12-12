Imports System.Collections.Generic
Imports System.IO

Namespace SimpleFirewall

    Public Class RiskyTool
        Public Property Path As String = ""
        Public Property Why As String = ""
        ''' <summary>Ticked in the dialog. Tools that people use on purpose (curl, ssh, msiexec) start unticked.</summary>
        Public Property Suggested As Boolean = True
    End Class

    ''' <summary>
    ''' Windows tools that malware uses to download or run code while looking like Windows ("living off the land").
    ''' Blocking their internet access costs normal users nothing; the few people who use them on purpose can untick them.
    ''' </summary>
    Public Module RiskyTools

        ' name, why, ticked by default, folders below Windows to look in ("" = System32 and SysWOW64)
        Private ReadOnly Tools As (Name As String, Why As String, Suggested As Boolean, Folders As String())() = {
            ("powershell.exe", "runs scripts that download and start programs", True, {"System32\WindowsPowerShell\v1.0", "SysWOW64\WindowsPowerShell\v1.0"}),
            ("powershell_ise.exe", "script editor that can run downloaded code", True, {"System32\WindowsPowerShell\v1.0", "SysWOW64\WindowsPowerShell\v1.0"}),
            ("mshta.exe", "runs web pages (HTA) as programs", True, Nothing),
            ("certutil.exe", "often used to download files", True, Nothing),
            ("bitsadmin.exe", "background downloader", True, Nothing),
            ("regsvr32.exe", "can load scripts from the internet", True, Nothing),
            ("rundll32.exe", "runs code from DLL files", True, Nothing),
            ("wscript.exe", "runs VBScript / JScript files", True, Nothing),
            ("cscript.exe", "runs VBScript / JScript files", True, Nothing),
            ("cmstp.exe", "can run code from a downloaded profile", True, Nothing),
            ("hh.exe", "help files can contain scripts", True, {""}),
            ("forfiles.exe", "can start other programs", True, Nothing),
            ("odbcconf.exe", "can load DLLs", True, Nothing),
            ("ftp.exe", "old file transfer tool", True, Nothing),
            ("tftp.exe", "old file transfer tool", True, Nothing),
            ("msbuild.exe", "can build and run code from a project file", True, {"Microsoft.NET\Framework\v4.0.30319", "Microsoft.NET\Framework64\v4.0.30319"}),
            ("installutil.exe", "can run code from a DLL", True, {"Microsoft.NET\Framework\v4.0.30319", "Microsoft.NET\Framework64\v4.0.30319"}),
            ("regasm.exe", "can run code from a DLL", True, {"Microsoft.NET\Framework\v4.0.30319", "Microsoft.NET\Framework64\v4.0.30319"}),
            ("regsvcs.exe", "can run code from a DLL", True, {"Microsoft.NET\Framework\v4.0.30319", "Microsoft.NET\Framework64\v4.0.30319"}),
            ("curl.exe", "downloader - untick it if you use curl yourself", False, Nothing),
            ("msiexec.exe", "installs MSI packages, also from the internet", False, Nothing),
            ("ssh.exe", "remote shell - leave unticked if you use SSH", False, {"System32\OpenSSH"}),
            ("scp.exe", "file copy over SSH", False, {"System32\OpenSSH"}),
            ("sftp.exe", "file transfer over SSH", False, {"System32\OpenSSH"})}

        ''' <summary>The tools that exist on this PC (windowsDir is a parameter so the tests can use a fake folder).</summary>
        Public Function Find(windowsDir As String) As List(Of RiskyTool)
            Dim result As New List(Of RiskyTool)
            For Each t In Tools
                Dim folders As String() = If(t.Folders, {"System32", "SysWOW64"})
                For Each f In folders
                    Dim p As String = Path.Combine(windowsDir, f.Replace("\"c, Path.DirectorySeparatorChar), t.Name)
                    If File.Exists(p) Then result.Add(New RiskyTool With {.Path = p, .Why = Tr(t.Why), .Suggested = t.Suggested})
                Next
            Next
            Return result
        End Function
    End Module
End Namespace
