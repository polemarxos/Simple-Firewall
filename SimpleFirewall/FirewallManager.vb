Option Strict Off

Imports System.Collections.Generic
Imports System.Globalization
Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports System.Text.Json

Namespace SimpleFirewall

    Public Enum RuleDuration
        Always = 0
        Minutes15 = 1
        Hour1 = 2
        Hours24 = 3
        UntilExit = 4
    End Enum

    Public Module DurationHelper
        Public ReadOnly Labels As String() = New String() {
            "Always", "For 15 minutes", "For 1 hour", "For 24 hours", "Until Simple Firewall closes"}

        Public Sub Resolve(d As RuleDuration, ByRef expiresAt As DateTime?, ByRef sessionOnly As Boolean)
            expiresAt = Nothing
            sessionOnly = False
            Select Case d
                Case RuleDuration.Minutes15 : expiresAt = DateTime.Now.AddMinutes(15)
                Case RuleDuration.Hour1 : expiresAt = DateTime.Now.AddHours(1)
                Case RuleDuration.Hours24 : expiresAt = DateTime.Now.AddHours(24)
                Case RuleDuration.UntilExit : sessionOnly = True
            End Select
        End Sub
    End Module

    Public Class RuleInfo
        Public Property Name As String
        Public Property Program As String = ""
        Public Property ServiceName As String = ""
        Public Property PackageFamily As String = ""
        Public Property Direction As String   ' Inbound / Outbound
        Public Property Action As String      ' Allow / Block
        Public Property Enabled As Boolean
        Public Property IsOurs As Boolean     ' created by this app
        Public Property ExpiresAt As DateTime? = Nothing
        Public Property SessionOnly As Boolean

        Public ReadOnly Property DisplayName As String
            Get
                If PackageFamily <> "" Then Return Tr("Store app: {0}", PackageFamily.Split("_"c)(0))
                If ServiceName <> "" Then Return Tr("Service: {0}", ServiceName)
                If Program <> "" Then Return Path.GetFileName(Program)
                Return Name
            End Get
        End Property

        Public ReadOnly Property PathText As String
            Get
                If Program <> "" Then Return Program
                If ServiceName <> "" Then Return "Windows service"
                If PackageFamily <> "" Then Return PackageFamily
                Return ""
            End Get
        End Property

        ''' <summary>Same key the connection monitor uses, so popups know which apps already have rules.</summary>
        Public ReadOnly Property KnownKey As String
            Get
                Dim inbound As Boolean = (Direction = "Inbound")
                If PackageFamily <> "" Then Return ConnectionMonitor.MakePackageKey(PackageFamily, inbound)
                If ServiceName <> "" Then Return ConnectionMonitor.MakeServiceKey(ServiceName, inbound)
                If Program <> "" Then Return ConnectionMonitor.MakeKey(Program, inbound)
                Return ""
            End Get
        End Property

        ''' <summary>
        ''' Stable id used to keep the selection after a rule is edited. It must NOT contain the action
        ''' (Allow/Block), otherwise the selection is lost when the action is switched.
        ''' </summary>
        Public ReadOnly Property Id As String
            Get
                If IsOurs AndAlso KnownKey <> "" Then Return "ours|" & KnownKey
                Return "sys|" & Name & "|" & Program & "|" & Direction
            End Get
        End Property

        Public ReadOnly Property ExpiresText As String
            Get
                If SessionOnly Then Return Tr("Until exit")
                If ExpiresAt.HasValue Then
                    Dim left As TimeSpan = ExpiresAt.Value - DateTime.Now
                    If left.TotalSeconds <= 0 Then Return Tr("expired")
                    If left.TotalDays >= 1 Then Return Tr("{0}d {1}h left", CInt(Math.Floor(left.TotalDays)), left.Hours)
                    If left.TotalHours >= 1 Then Return Tr("{0}h {1}m left", CInt(Math.Floor(left.TotalHours)), left.Minutes)
                    Return Tr("{0}m left", Math.Max(1, left.Minutes))
                End If
                Return "-"
            End Get
        End Property
    End Class

    ' ---------- import / export ----------
    Public Class RuleExportItem
        Public Property Program As String = ""
        Public Property ServiceName As String = ""
        Public Property PackageFamily As String = ""
        Public Property Direction As String = "Outbound"
        Public Property Action As String = "Block"
        Public Property Enabled As Boolean = True
    End Class

    Public Class RuleExportFile
        Public Property Version As Integer = 1
        Public Property Rules As List(Of RuleExportItem) = New List(Of RuleExportItem)
    End Class

    Public Class ImportResult
        Public Added As Integer
        Public SkippedMissing As Integer
        Public Failed As Integer
    End Class

    ''' <summary>
    ''' Thin wrapper around the Windows Firewall with Advanced Security COM API (HNetCfg.FwPolicy2).
    ''' Uses late binding, so no COM reference is needed.
    ''' Not thread-safe: use one instance per thread (the UI thread uses one, the guard service creates its own).
    ''' </summary>
    Public Class FirewallManager

        Public Const GroupName As String = "SimpleFirewall (VB)"
        Public Const LockdownGroup As String = "SimpleFirewall Lockdown"
        ''' <summary>Group of the one rule that lets Simple Firewall itself go online; never listed, exported or backed up.</summary>
        Public Const SelfGroup As String = "SimpleFirewall Self"
        ' rules from the LAN tab that block a device on your network from this PC (not shown in the rules list)
        Public Const LanGroup As String = "SimpleFirewall LAN"
        Public Const SelfRuleName As String = "VBFW Self - Simple Firewall (outbound)"

        ''' <summary>
        ''' Simple Firewall's own exe: it is never listed and gets no rules other than its hidden Allow rule (a Block rule
        ''' for it would win over the Allow). Set by the app at startup; empty in the tests and the guard service.
        ''' </summary>
        Public Shared Property OwnExe As String = ""

        Public Shared Function IsOwnExe(programPath As String) As Boolean
            Return OwnExe <> "" AndAlso Not String.IsNullOrEmpty(programPath) AndAlso
                   String.Equals(Environment.ExpandEnvironmentVariables(programPath), OwnExe, StringComparison.OrdinalIgnoreCase)
        End Function
        Private Const LockOutName As String = "VBFW Lockdown (Outbound)"
        Private Const LockInName As String = "VBFW Lockdown (Inbound)"

        Private Const DIR_IN As Integer = 1
        Private Const DIR_OUT As Integer = 2
        Private Const ACT_BLOCK As Integer = 0
        Private Const ACT_ALLOW As Integer = 1
        Private Const PROFILES_ALL As Integer = &H7FFFFFFF
        Private Const PROTO_ANY As Integer = 256

        ' ---------- one policy object per manager (creating it is slow) ----------
        Private _policy As Object

        Private Function Policy() As Object
            If _policy Is Nothing Then
                _policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"))
            End If
            Return _policy
        End Function

        Private Sub ResetPolicy()
            _policy = Nothing
        End Sub

        ' ---------- rule list cache (enumerating hundreds of rules through COM is slow) ----------
        Private _cacheOurs As List(Of RuleInfo)
        Private _countOurs As Integer = -1
        Private _cacheAll As List(Of RuleInfo)
        Private _countAll As Integer = -1

        ''' <summary>Forget the cached rule lists (called after every change we make; call it for "Refresh").</summary>
        Public Sub InvalidateCache()
            _cacheOurs = Nothing
            _cacheAll = Nothing
            LastOwnChangeUtc = DateTime.UtcNow
        End Sub

        ''' <summary>When this manager last changed (or was asked to re-read) the rules - used to recognise our own changes.</summary>
        Public LastOwnChangeUtc As DateTime = DateTime.MinValue

        ' =====================================================================
        '  Firewall state / default outbound policy
        ' =====================================================================

        Public Function IsFirewallEnabled() As Boolean
            Dim p = Policy()
            ' 1 = Domain, 2 = Private, 4 = Public
            Return CBool(p.FirewallEnabled(1)) AndAlso CBool(p.FirewallEnabled(2)) AndAlso CBool(p.FirewallEnabled(4))
        End Function

        Public Sub SetFirewallEnabled(enabled As Boolean)
            Dim p = Policy()
            p.FirewallEnabled(1) = enabled
            p.FirewallEnabled(2) = enabled
            p.FirewallEnabled(4) = enabled
        End Sub

        ''' <summary>Default outbound action for Domain, Private, Public (0 = block, 1 = allow).</summary>
        Public Function GetDefaultOutbound() As Integer()
            Dim p = Policy()
            Return New Integer() {CInt(p.DefaultOutboundAction(1)), CInt(p.DefaultOutboundAction(2)), CInt(p.DefaultOutboundAction(4))}
        End Function

        Public Sub RestoreDefaultOutbound(values As Integer())
            If values Is Nothing OrElse values.Length < 3 Then
                SetDefaultOutboundBlocked(False)
                Return
            End If
            Dim p = Policy()
            p.DefaultOutboundAction(1) = values(0)
            p.DefaultOutboundAction(2) = values(1)
            p.DefaultOutboundAction(4) = values(2)
        End Sub

        Public Sub SetDefaultOutboundBlocked(blocked As Boolean)
            Dim v As Integer = If(blocked, ACT_BLOCK, ACT_ALLOW)
            Dim p = Policy()
            p.DefaultOutboundAction(1) = v
            p.DefaultOutboundAction(2) = v
            p.DefaultOutboundAction(4) = v
        End Sub

        ' =====================================================================
        '  Lockdown (block everything while the app is not running)
        ' =====================================================================

        ' armed = True : block-all rules exist and are enabled
        ' armed = False: block-all rules (if any) are disabled
        Public Sub SetLockdown(armed As Boolean)
            Dim p = Policy()
            Dim foundOut As Boolean = False
            Dim foundIn As Boolean = False

            For Each r In p.Rules
                Try
                    If CStr(r.Grouping) = LockdownGroup Then
                        If CBool(r.Enabled) <> armed Then r.Enabled = armed
                        If CStr(r.Name) = LockOutName Then foundOut = True
                        If CStr(r.Name) = LockInName Then foundIn = True
                    End If
                Catch
                End Try
            Next

            If armed Then
                If Not foundOut Then AddBlockAllRule(p, LockOutName, DIR_OUT)
                If Not foundIn Then AddBlockAllRule(p, LockInName, DIR_IN)
            End If
            InvalidateCache()
        End Sub

        Public Sub RemoveLockdownRules()
            RemoveRule(LockOutName)
            RemoveRule(LockInName)
        End Sub

        Private Sub AddBlockAllRule(p As Object, ruleName As String, direction As Integer)
            Dim rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"))
            rule.Name = ruleName
            rule.Description = "Blocks all traffic while Simple Firewall is not running"
            rule.Grouping = LockdownGroup
            rule.Direction = direction
            rule.Action = ACT_BLOCK
            rule.Protocol = PROTO_ANY
            rule.Profiles = PROFILES_ALL
            rule.Enabled = True
            p.Rules.Add(rule)
        End Sub

        ' =====================================================================
        '  Reading rules
        ' =====================================================================

        ''' <summary>
        ''' Our rules (or, with includeSystemRules, every app/service rule). Cached: the cache is dropped after
        ''' our own changes, and re-read when the total number of rules in Windows changes.
        ''' </summary>
        Public Function GetRules(includeSystemRules As Boolean, Optional force As Boolean = False) As List(Of RuleInfo)
            Dim cached As List(Of RuleInfo) = If(includeSystemRules, _cacheAll, _cacheOurs)
            Dim cachedCount As Integer = If(includeSystemRules, _countAll, _countOurs)

            If cached IsNot Nothing AndAlso Not force Then
                Try
                    If CInt(Policy().Rules.Count) = cachedCount Then Return New List(Of RuleInfo)(cached)
                Catch ex As Exception
                    Log.Write("Rule count check failed", ex)
                    ResetPolicy()
                End Try
            End If

            Dim result As List(Of RuleInfo)
            Dim count As Integer
            Dim sw As Stopwatch = Stopwatch.StartNew()
            Try
                result = ReadRules(Policy(), includeSystemRules, count)
            Catch ex As Exception
                ' the firewall service may have been restarted: get a fresh policy object and try once more
                Log.Write("Reading rules failed, retrying", ex)
                ResetPolicy()
                result = ReadRules(Policy(), includeSystemRules, count)
            End Try

            sw.Stop()
            If sw.ElapsedMilliseconds > 1000 Then Log.Write($"Reading {count} firewall rules took {sw.ElapsedMilliseconds} ms")
            If includeSystemRules Then
                _cacheAll = result
                _countAll = count
            Else
                _cacheOurs = result
                _countOurs = count
            End If
            Return New List(Of RuleInfo)(result)
        End Function

        Private Function ReadRules(p As Object, includeSystemRules As Boolean, ByRef totalCount As Integer) As List(Of RuleInfo)
            Dim result As New List(Of RuleInfo)
            totalCount = CInt(p.Rules.Count)
            For Each r In p.Rules
                Try
                    Dim grouping As String = CStr(r.Grouping)
                    If grouping = LockdownGroup OrElse grouping = SelfGroup OrElse grouping = LanGroup Then Continue For
                    Dim isOurs As Boolean = (grouping = GroupName)
                    If Not includeSystemRules AndAlso Not isOurs Then Continue For

                    Dim app As String = If(CStr(r.ApplicationName), "")
                    Dim svc As String = ""
                    Try
                        svc = If(CStr(r.ServiceName), "")
                    Catch
                    End Try
                    If Not isOurs AndAlso app = "" AndAlso svc = "" Then Continue For ' only app/service based rules
                    If IsOwnExe(app) Then Continue For                                  ' Simple Firewall itself: hidden

                    Dim info As New RuleInfo With {
                        .Name = CStr(r.Name),
                        .Program = app,
                        .ServiceName = svc,
                        .Direction = If(CInt(r.Direction) = DIR_IN, "Inbound", "Outbound"),
                        .Action = If(CInt(r.Action) = ACT_ALLOW, "Allow", "Block"),
                        .Enabled = CBool(r.Enabled),
                        .IsOurs = isOurs
                    }
                    If isOurs Then ParseDescription(CStr(r.Description), info)
                    result.Add(info)
                Catch
                    ' skip rules that can't be read
                End Try
            Next
            Return result
        End Function

        Private Shared Function MakeDescription(expiresAt As DateTime?, sessionOnly As Boolean, packageFamily As String) As String
            Dim d As String = "Created by SimpleFirewall"
            If sessionOnly Then
                d &= " | expires=session"
            ElseIf expiresAt.HasValue Then
                d &= " | expires=" & expiresAt.Value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)
            End If
            If Not String.IsNullOrEmpty(packageFamily) Then d &= " | pkg=" & packageFamily
            Return d
        End Function

        Private Shared Sub ParseDescription(desc As String, info As RuleInfo)
            If String.IsNullOrEmpty(desc) Then Return
            For Each part In desc.Split("|"c)
                Dim t As String = part.Trim()
                If t.StartsWith("expires=") Then
                    Dim v As String = t.Substring(8)
                    If v = "session" Then
                        info.SessionOnly = True
                    Else
                        Dim dt As DateTime
                        If DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, dt) Then
                            info.ExpiresAt = dt.ToLocalTime()
                        End If
                    End If
                ElseIf t.StartsWith("pkg=") Then
                    info.PackageFamily = t.Substring(4)
                End If
            Next
        End Sub

        ' =====================================================================
        '  Creating rules
        ' =====================================================================

        ''' <summary>
        ''' FNV-1a hash of the lower-case text. String.GetHashCode() can't be used for rule names: .NET gives it a different
        ''' value in every run, so a name built today would not match the same rule tomorrow.
        ''' </summary>
        Public Shared Function StableHash(text As String) As UInteger
            Dim h As UInteger = 2166136261UI
            For Each ch As Char In text.ToLowerInvariant()
                h = h Xor CUInt(AscW(ch))
                h = CUInt((CULng(h) * 16777619UL) And &HFFFFFFFFUL)
            Next
            Return h
        End Function

        Public Shared Function BuildName(programPath As String, inbound As Boolean, allow As Boolean) As String
            Return $"VBFW - {Path.GetFileName(programPath)} [{If(inbound, "In", "Out")}, {If(allow, "Allow", "Block")}] ({StableHash(programPath)})"
        End Function

        Public Shared Function BuildServiceName(serviceName As String, inbound As Boolean, allow As Boolean) As String
            Return $"VBFW - service {serviceName} [{If(inbound, "In", "Out")}, {If(allow, "Allow", "Block")}]"
        End Function

        Public Shared Function BuildPackageName(family As String, inbound As Boolean, allow As Boolean) As String
            Return $"VBFW - store app {family.Split("_"c)(0)} [{If(inbound, "In", "Out")}, {If(allow, "Allow", "Block")}] ({StableHash(family)})"
        End Function

        Private Sub AddRuleCore(name As String, oppositeName As String, description As String,
                                program As String, service As String, packageSid As String,
                                inbound As Boolean, allow As Boolean)
            Dim p = Policy()

            ' no duplicates; and remove the opposite action for the same target (otherwise Block always wins)
            RemoveRule(name)
            RemoveRule(oppositeName)
            ' rules made by older versions have names that can't be rebuilt, so also match them by target and direction.
            ' Reading the rule list can fail with 0x80071130 "Fast Cache data not found" (a Windows rule for an app
            ' package that's no longer installed): the new rule is still added, only this clean-up is skipped.
            Try
                RemoveOurRulesFor(p, program, service, packageSid, inbound)
            Catch ex As Exception
                Log.Write("Could not read the rule list to remove old duplicates (rule is still added)", ex)
            End Try

            ' Windows sometimes refuses with the same error for a moment: try once more before giving up
            For attempt = 1 To 2
                Try
                    AddRuleOnce(p, name, description, program, service, packageSid, inbound, allow)
                    Exit For
                Catch ex As Exception When attempt = 1 AndAlso IsAppDataError(ex)
                    Log.Write("Windows Firewall refused the rule for a moment, trying again", ex)
                    Threading.Thread.Sleep(500)
                    p = Policy()
                End Try
            Next
            InvalidateCache()
        End Sub

        ''' <summary>0x80071130 "Fast Cache data not found" and its relatives (Windows' app package data).</summary>
        Friend Shared Function IsAppDataError(ex As Exception) As Boolean
            Dim h As Integer = ex.HResult
            Return h >= &H80071130 AndAlso h <= &H80071134
        End Function

        Private Sub AddRuleOnce(p As Object, name As String, description As String, program As String, service As String,
                                packageSid As String, inbound As Boolean, allow As Boolean)
            Dim rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"))
            rule.Name = name
            rule.Description = description
            rule.Grouping = GroupName
            If program <> "" Then rule.ApplicationName = program
            If service <> "" Then rule.ServiceName = service
            If packageSid <> "" Then rule.LocalAppPackageId = packageSid
            rule.Direction = If(inbound, DIR_IN, DIR_OUT)
            rule.Action = If(allow, ACT_ALLOW, ACT_BLOCK)
            rule.Protocol = PROTO_ANY
            rule.Profiles = PROFILES_ALL
            rule.Enabled = True
            p.Rules.Add(rule)
        End Sub

        Public Sub AddRule(programPath As String, inbound As Boolean, allow As Boolean,
                           Optional expiresAt As DateTime? = Nothing, Optional sessionOnly As Boolean = False)
            If Not File.Exists(programPath) Then
                Throw New FileNotFoundException("Program not found.", programPath)
            End If
            If IsOwnExe(programPath) Then Return        ' Simple Firewall is always allowed by its own hidden rule
            AddRuleCore(BuildName(programPath, inbound, allow), BuildName(programPath, inbound, Not allow),
                        MakeDescription(expiresAt, sessionOnly, Nothing), programPath, "", "", inbound, allow)
        End Sub

        Public Sub AddServiceRule(serviceName As String, inbound As Boolean, allow As Boolean,
                                  Optional expiresAt As DateTime? = Nothing, Optional sessionOnly As Boolean = False)
            If String.IsNullOrWhiteSpace(serviceName) Then Throw New ArgumentException("No service selected.")
            AddRuleCore(BuildServiceName(serviceName, inbound, allow), BuildServiceName(serviceName, inbound, Not allow),
                        MakeDescription(expiresAt, sessionOnly, Nothing), "", serviceName, "", inbound, allow)
        End Sub

        Public Sub AddPackageRule(family As String, inbound As Boolean, allow As Boolean,
                                  Optional expiresAt As DateTime? = Nothing, Optional sessionOnly As Boolean = False)
            Dim sid As String = AppIdentity.PackageSidFromFamily(family)
            If String.IsNullOrEmpty(sid) Then Throw New InvalidOperationException("Could not determine the package identity of " & family)
            AddRuleCore(BuildPackageName(family, inbound, allow), BuildPackageName(family, inbound, Not allow),
                        MakeDescription(expiresAt, sessionOnly, family), "", "", sid, inbound, allow)
        End Sub

        ' =====================================================================
        '  LAN devices: block a device on your network from this PC
        ' =====================================================================

        Public Shared Function DeviceRuleName(mac As String, inbound As Boolean) As String
            Return $"SFW LAN - block {mac} [{If(inbound, "In", "Out")}]"
        End Function

        ''' <summary>
        ''' Two rules (in and out) that block all traffic between this PC and the device's address. The device stays on
        ''' the network; only this PC stops talking to it.
        ''' </summary>
        Public Sub BlockDevice(mac As String, ip As String, label As String)
            If LanWatch.NormalizeMac(mac) = "" Then Throw New ArgumentException("No MAC address.")
            Dim addr As Net.IPAddress = Nothing
            If Not Net.IPAddress.TryParse(ip, addr) Then Throw New ArgumentException("No IP address.")
            Dim p = Policy()
            For Each inbound In {True, False}
                Dim name As String = DeviceRuleName(mac, inbound)
                RemoveRule(name)
                Dim rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"))
                rule.Name = name
                rule.Description = "Blocks " & LanWatch.CleanName(label) & " (" & mac & ") from this PC. Made by Simple Firewall's LAN tab."
                rule.Grouping = LanGroup
                rule.RemoteAddresses = addr.ToString()
                rule.Direction = If(inbound, DIR_IN, DIR_OUT)
                rule.Action = ACT_BLOCK
                rule.Protocol = PROTO_ANY
                rule.Profiles = PROFILES_ALL
                rule.Enabled = True
                p.Rules.Add(rule)
            Next
            InvalidateCache()
        End Sub

        Public Sub UnblockDevice(mac As String)
            RemoveRule(DeviceRuleName(mac, True))
            RemoveRule(DeviceRuleName(mac, False))
            InvalidateCache()
        End Sub

        ''' <summary>MAC -> blocked IP, for every device blocked from the LAN tab.</summary>
        Public Function BlockedDevices() As Dictionary(Of String, String)
            Dim res As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
            Try
                For Each r In Policy().Rules
                    Try
                        If CStr(r.Grouping) <> LanGroup Then Continue For
                        Dim name As String = CStr(r.Name)
                        Dim i As Integer = name.IndexOf("block ", StringComparison.Ordinal)
                        If i < 0 Then Continue For
                        Dim mac As String = LanWatch.NormalizeMac(name.Substring(i + 6, Math.Min(17, name.Length - i - 6)))
                        If mac = "" Then Continue For
                        res(mac) = CStr(r.RemoteAddresses).Split("/"c)(0)
                    Catch
                    End Try
                Next
            Catch ex As Exception
                Log.Write("Could not read the LAN device rules", ex)
            End Try
            Return res
        End Function

        ''' <summary>A blocked device got a new address from the router: move its rules to the new address.</summary>
        Public Sub MoveDeviceBlock(mac As String, newIp As String)
            Dim p = Policy()
            For Each inbound In {True, False}
                Try
                    Dim r = p.Rules.Item(DeviceRuleName(mac, inbound))
                    r.RemoteAddresses = newIp
                Catch ex As Exception
                    Log.Write("Could not move the block of " & mac & " to " & newIp, ex)
                End Try
            Next
            InvalidateCache()
        End Sub

        ' =====================================================================
        '  Editing / removing rules
        ' =====================================================================

        Public Sub RemoveRule(name As String)
            Try
                Policy().Rules.Remove(name)
            Catch
                ' not found - ignore
            End Try
            InvalidateCache()
        End Sub

        ''' <summary>Removes our rules (any name) for the same program / service / Store app and direction.</summary>
        Private Sub RemoveOurRulesFor(p As Object, program As String, service As String, packageSid As String, inbound As Boolean,
                                      Optional keepName As String = Nothing)
            Dim names As New List(Of String)
            For Each x In p.Rules
                Try
                    If CStr(x.Grouping) <> GroupName Then Continue For
                    If (CInt(x.Direction) = DIR_IN) <> inbound Then Continue For
                    Dim app As String = If(CStr(x.ApplicationName), "")
                    Dim svc As String = ""
                    Dim pkg As String = ""
                    Try
                        svc = If(CStr(x.ServiceName), "")
                    Catch
                    End Try
                    Try
                        pkg = If(CStr(x.LocalAppPackageId), "")
                    Catch
                    End Try
                    If String.Equals(app, program, StringComparison.OrdinalIgnoreCase) AndAlso
                       String.Equals(svc, service, StringComparison.OrdinalIgnoreCase) AndAlso
                       String.Equals(pkg, packageSid, StringComparison.OrdinalIgnoreCase) AndAlso
                       CStr(x.Name) <> keepName Then
                        names.Add(CStr(x.Name))
                    End If
                Catch ex As Exception
                    Log.Write("Could not check a rule for duplicates", ex)
                End Try
            Next
            For Each n In names
                RemoveRule(n)
            Next
        End Sub

        Private Function FindRule(p As Object, info As RuleInfo) As Object
            For Each x In p.Rules
                Try
                    Dim svc As String = ""
                    Try
                        svc = If(CStr(x.ServiceName), "")
                    Catch
                    End Try
                    If CStr(x.Name) = info.Name AndAlso
                       If(CStr(x.ApplicationName), "") = info.Program AndAlso
                       svc = info.ServiceName AndAlso
                       (CInt(x.Direction) = DIR_IN) = (info.Direction = "Inbound") Then
                        Return x
                    End If
                Catch
                End Try
            Next
            Return Nothing
        End Function

        Public Sub SetRuleEnabled(info As RuleInfo, enabled As Boolean)
            Dim target = FindRule(Policy(), info)
            If target Is Nothing Then Throw New InvalidOperationException("Rule not found: " & info.Name)
            target.Enabled = enabled
            InvalidateCache()
        End Sub

        Private Shared Function NameFor(info As RuleInfo, allow As Boolean) As String
            Dim inbound As Boolean = (info.Direction = "Inbound")
            If info.PackageFamily <> "" Then Return BuildPackageName(info.PackageFamily, inbound, allow)
            If info.ServiceName <> "" Then Return BuildServiceName(info.ServiceName, inbound, allow)
            If info.Program <> "" Then Return BuildName(info.Program, inbound, allow)
            Return info.Name
        End Function

        ''' <summary>Switches an existing rule between Allow and Block (works for any rule, not just ours).</summary>
        Public Sub ChangeAction(info As RuleInfo, allow As Boolean)
            If (info.Action = "Allow") = allow Then Return

            Dim p = Policy()
            Dim target = FindRule(p, info)
            If target Is Nothing Then Throw New InvalidOperationException("Rule not found: " & info.Name)

            Dim newName As String = Nothing
            If info.IsOurs Then
                newName = NameFor(info, allow)
                If newName <> info.Name Then RemoveRule(newName) ' avoid a name clash
                ' leftovers from older versions (other names, same app and direction) would still win if they block
                Dim pkg As String = ""
                Try
                    pkg = If(CStr(target.LocalAppPackageId), "")
                Catch
                End Try
                RemoveOurRulesFor(p, info.Program, info.ServiceName, pkg, info.Direction = "Inbound", info.Name)
            End If

            target.Action = If(allow, ACT_ALLOW, ACT_BLOCK)
            If newName IsNot Nothing Then target.Name = newName
            InvalidateCache()
        End Sub

        ''' <summary>Makes one of our rules temporary (or permanent when both arguments are empty).</summary>
        Public Sub SetExpiry(info As RuleInfo, expiresAt As DateTime?, sessionOnly As Boolean)
            If Not info.IsOurs Then Throw New InvalidOperationException("Only rules created by Simple Firewall can be made temporary.")
            Dim target = FindRule(Policy(), info)
            If target Is Nothing Then Throw New InvalidOperationException("Rule not found: " & info.Name)
            target.Description = MakeDescription(expiresAt, sessionOnly, info.PackageFamily)
            InvalidateCache()
        End Sub

        ''' <summary>Removes expired temporary rules (and, if asked, all "until exit" rules). Returns how many were removed.</summary>
        Public Function RemoveExpired(includeSession As Boolean, Optional force As Boolean = False) As Integer
            Dim names As New List(Of String)
            Dim now As DateTime = DateTime.Now
            For Each info In GetRules(False, force)
                If Not info.IsOurs Then Continue For
                If (includeSession AndAlso info.SessionOnly) OrElse
                   (info.ExpiresAt.HasValue AndAlso info.ExpiresAt.Value <= now) Then
                    names.Add(info.Name)
                End If
            Next
            For Each n In names
                RemoveRule(n)
            Next
            Return names.Count
        End Function

        ''' <summary>
        ''' Rules whose program file (or Windows service) no longer exists. Rules on drives that are not available
        ''' right now are skipped, and system rules that share their name with another rule are skipped too
        ''' (removing by name could hit the wrong one).
        ''' </summary>
        Public Function GetMissingAppRules(includeSystemRules As Boolean) As List(Of RuleInfo)
            Dim all As List(Of RuleInfo) = GetRules(includeSystemRules, True)
            Dim nameCounts As Dictionary(Of String, Integer) = all.GroupBy(Function(r) r.Name).ToDictionary(Function(g) g.Key, Function(g) g.Count())
            Dim result As New List(Of RuleInfo)

            For Each r In all
                Dim missing As Boolean = False
                If r.Program <> "" Then
                    If r.Program.Equals("System", StringComparison.OrdinalIgnoreCase) Then Continue For
                    Dim p As String = Environment.ExpandEnvironmentVariables(r.Program)
                    If p.Contains("*") OrElse p.Contains("%") Then Continue For
                    Dim root As String = Path.GetPathRoot(p)
                    If String.IsNullOrEmpty(root) OrElse Not Directory.Exists(root) Then Continue For   ' drive not available
                    missing = Not File.Exists(p)
                ElseIf r.ServiceName <> "" Then
                    missing = Not AppIdentity.ServiceExists(r.ServiceName)
                End If
                If Not missing Then Continue For
                If Not r.IsOurs AndAlso nameCounts(r.Name) > 1 Then Continue For
                result.Add(r)
            Next
            Return result
        End Function

        ' =====================================================================
        '  Simple Firewall's own access (update checks)
        ' =====================================================================

        ''' <summary>Makes sure exactly one outbound Allow rule exists for this exe (recreated if missing or changed).</summary>
        Public Sub EnsureSelfRule(exePath As String)
            Dim p = Policy()

            ' any other rule for this exe goes (old ones made from a popup, or a Block rule that would win over the Allow)
            Dim others As New List(Of String)
            For Each r In p.Rules
                Try
                    If CStr(r.Grouping) = SelfGroup Then Continue For
                    Dim app As String = If(CStr(r.ApplicationName), "")
                    If app <> "" AndAlso String.Equals(Environment.ExpandEnvironmentVariables(app), exePath, StringComparison.OrdinalIgnoreCase) Then
                        others.Add(CStr(r.Name))
                    End If
                Catch
                End Try
            Next
            For Each n In others
                Log.Write("Removed the rule """ & n & """ for Simple Firewall itself (it is always allowed by its own rule)")
                RemoveRule(n)
            Next

            Dim found As Integer = 0
            Dim ok As Boolean = False
            For Each r In p.Rules
                Try
                    If CStr(r.Name) <> SelfRuleName Then Continue For
                    found += 1
                    ok = String.Equals(If(CStr(r.ApplicationName), ""), exePath, StringComparison.OrdinalIgnoreCase) AndAlso
                         CInt(r.Direction) = DIR_OUT AndAlso CInt(r.Action) = ACT_ALLOW AndAlso CBool(r.Enabled) AndAlso
                         CStr(r.Grouping) = SelfGroup AndAlso CInt(r.Protocol) = PROTO_ANY
                Catch
                End Try
            Next
            If found = 1 AndAlso ok Then Return

            RemoveSelfRule()
            Dim rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"))
            rule.Name = SelfRuleName
            rule.Description = "Lets Simple Firewall itself reach the internet (update checks). Managed automatically."
            rule.Grouping = SelfGroup
            rule.ApplicationName = exePath
            rule.Direction = DIR_OUT
            rule.Action = ACT_ALLOW
            rule.Protocol = PROTO_ANY
            rule.Profiles = PROFILES_ALL
            rule.Enabled = True
            p.Rules.Add(rule)
            InvalidateCache()
        End Sub

        Public Sub RemoveSelfRule()
            For i As Integer = 1 To 10          ' Remove() deletes one rule per call; there should only ever be one
                Dim exists As Boolean = False
                For Each r In Policy().Rules
                    Try
                        If CStr(r.Name) = SelfRuleName Then
                            exists = True
                            Exit For
                        End If
                    Catch
                    End Try
                Next
                If Not exists Then Exit For
                RemoveRule(SelfRuleName)
            Next
        End Sub

        ''' <summary>Removes every rule created by this app (used by the uninstaller).</summary>
        Public Function RemoveAllOurRules() As Integer
            Dim names As New List(Of String)
            For Each info In GetRules(False, True)
                If info.IsOurs Then names.Add(info.Name)
            Next
            For Each n In names
                RemoveRule(n)
            Next
            ' devices blocked from the LAN tab
            For Each mac In BlockedDevices().Keys
                UnblockDevice(mac)
            Next
            RemoveSelfRule()
            Return names.Count
        End Function

        Private Sub DisableByName(name As String)
            Dim p = Policy()
            For Each r In p.Rules
                Try
                    If CStr(r.Name) = name Then
                        r.Enabled = False
                        Exit For
                    End If
                Catch
                End Try
            Next
            InvalidateCache()
        End Sub

        ' =====================================================================
        '  Import / export
        ' =====================================================================

        ''' <summary>Our permanent rules (temporary and system rules are left out), sorted so equal rule sets give equal files.</summary>
        Public Shared Function BuildExportFile(rules As IEnumerable(Of RuleInfo)) As RuleExportFile
            Dim data As New RuleExportFile()
            For Each r In rules
                If Not r.IsOurs OrElse r.SessionOnly OrElse r.ExpiresAt.HasValue Then Continue For ' only permanent rules
                data.Rules.Add(New RuleExportItem With {
                    .Program = r.Program, .ServiceName = r.ServiceName, .PackageFamily = r.PackageFamily,
                    .Direction = r.Direction, .Action = r.Action, .Enabled = r.Enabled})
            Next
            data.Rules = data.Rules.OrderBy(Function(x) x.Program, StringComparer.OrdinalIgnoreCase) _
                                   .ThenBy(Function(x) x.ServiceName, StringComparer.OrdinalIgnoreCase) _
                                   .ThenBy(Function(x) x.PackageFamily, StringComparer.OrdinalIgnoreCase) _
                                   .ThenBy(Function(x) x.Direction).ToList()
            Return data
        End Function

        Public Shared Function SerializeExport(data As RuleExportFile) As String
            Return JsonSerializer.Serialize(data, New JsonSerializerOptions() With {.WriteIndented = True})
        End Function

        ''' <summary>Reads a rules file; throws InvalidDataException when it is not one.</summary>
        Public Shared Function ReadExportFile(filePath As String) As RuleExportFile
            Dim text As String = File.ReadAllText(filePath)
            Dim data As RuleExportFile
            Try
                ' it must really have a "Rules" list: "{}" or another program's JSON is not a rules file
                Using doc = JsonDocument.Parse(text)
                    Dim rulesEl As JsonElement
                    If doc.RootElement.ValueKind <> JsonValueKind.Object OrElse
                       Not doc.RootElement.TryGetProperty("Rules", rulesEl) OrElse rulesEl.ValueKind <> JsonValueKind.Array Then
                        Throw New InvalidDataException("This is not a Simple Firewall rules file.")
                    End If
                End Using
                data = JsonSerializer.Deserialize(Of RuleExportFile)(text)
            Catch ex As JsonException
                Throw New InvalidDataException("This is not a Simple Firewall rules file.", ex)
            End Try
            If data Is Nothing OrElse data.Rules Is Nothing Then Throw New InvalidDataException("This is not a Simple Firewall rules file.")
            Return data
        End Function

        Public Function ExportRules(filePath As String, rules As IEnumerable(Of RuleInfo)) As Integer
            Dim data As RuleExportFile = BuildExportFile(rules)
            File.WriteAllText(filePath, SerializeExport(data))
            Return data.Rules.Count
        End Function

        ''' <summary>Removes our permanent rules (temporary ones stay). Used before restoring a backup.</summary>
        Public Function RemoveOurPermanentRules() As Integer
            Dim names As New List(Of String)
            For Each info In GetRules(False, True)
                If info.IsOurs AndAlso Not info.SessionOnly AndAlso Not info.ExpiresAt.HasValue Then names.Add(info.Name)
            Next
            For Each n In names
                RemoveRule(n)
            Next
            Return names.Count
        End Function

        Public Function ImportRules(filePath As String) As ImportResult
            Return ImportData(ReadExportFile(filePath))
        End Function

        ''' <summary>How many rules are in one set but not the other (by program/service/app, direction, action, on/off).</summary>
        Public Shared Function CountDifferences(a As RuleExportFile, b As RuleExportFile) As Integer
            Dim key = Function(x As RuleExportItem) $"{If(x.Program, "").ToLowerInvariant()}|{If(x.ServiceName, "").ToLowerInvariant()}|{If(x.PackageFamily, "").ToLowerInvariant()}|{x.Direction}|{x.Action}|{x.Enabled}"
            Dim sa As New HashSet(Of String)(a.Rules.Select(key))
            Dim sb As New HashSet(Of String)(b.Rules.Select(key))
            Return sa.Except(sb).Count() + sb.Except(sa).Count()
        End Function

        Public Function ImportData(data As RuleExportFile) As ImportResult
            Dim res As New ImportResult()

            For Each it In data.Rules
                Try
                    Dim inbound As Boolean = (it.Direction = "Inbound")
                    Dim allow As Boolean = (it.Action = "Allow")
                    Dim name As String
                    If Not String.IsNullOrEmpty(it.PackageFamily) Then
                        AddPackageRule(it.PackageFamily, inbound, allow)
                        name = BuildPackageName(it.PackageFamily, inbound, allow)
                    ElseIf Not String.IsNullOrEmpty(it.ServiceName) Then
                        AddServiceRule(it.ServiceName, inbound, allow)
                        name = BuildServiceName(it.ServiceName, inbound, allow)
                    Else
                        If String.IsNullOrEmpty(it.Program) OrElse Not File.Exists(it.Program) Then
                            res.SkippedMissing += 1
                            Continue For
                        End If
                        AddRule(it.Program, inbound, allow)
                        name = BuildName(it.Program, inbound, allow)
                    End If
                    If Not it.Enabled Then DisableByName(name)
                    res.Added += 1
                Catch ex As Exception
                    Log.Write("Import: could not create a rule", ex)
                    res.Failed += 1
                End Try
            Next
            Return res
        End Function

    End Class
End Namespace
