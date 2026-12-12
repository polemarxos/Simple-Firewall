Imports System.Collections.Generic
Imports System.Linq

Namespace SimpleFirewall

    ''' <summary>
    ''' One row of the rules list: an application (or Windows service / Store app) with ALL its incoming and outgoing
    ''' rules, or a group header for the same program name found in several folders (for example the many temporary
    ''' copies of backgrounddownload.exe that Visual Studio creates).
    ''' </summary>
    Public Class AppEntry
        Public Key As String = ""
        Public Name As String = ""
        Public PathText As String = ""
        Public Program As String = ""
        Public ServiceName As String = ""
        Public PackageFamily As String = ""
        Public InRules As New List(Of RuleInfo)()
        Public OutRules As New List(Of RuleInfo)()
        Public Children As New List(Of AppEntry)()
        Public IsGroup As Boolean
        Public IsChild As Boolean
        Public Expanded As Boolean

        ''' <summary>The entries that actions apply to: the entry itself, or the children of a group.</summary>
        Public Function Leaves() As List(Of AppEntry)
            If IsGroup Then Return Children
            Return New List(Of AppEntry) From {Me}
        End Function

        Public Function DirRules(inbound As Boolean) As List(Of RuleInfo)
            If IsGroup Then Return Children.SelectMany(Function(c) c.DirRules(inbound)).ToList()
            Return If(inbound, InRules, OutRules)
        End Function

        Public Function AllRules() As List(Of RuleInfo)
            Return DirRules(True).Concat(DirRules(False)).ToList()
        End Function

        ''' <summary>"" (no rule), "Allow", "Block" or "Mixed".</summary>
        Public Function State(inbound As Boolean) As String
            Dim rs As List(Of RuleInfo) = DirRules(inbound)
            If rs.Count = 0 Then Return ""
            Dim allows As Integer = rs.Where(Function(r) r.Action = "Allow").Count()
            If allows = rs.Count Then Return "Allow"
            If allows = 0 Then Return "Block"
            Return "Mixed"
        End Function

        ''' <summary>True when every rule of that direction is switched off.</summary>
        Public Function AllDisabled(inbound As Boolean) As Boolean
            Dim rs As List(Of RuleInfo) = DirRules(inbound)
            Return rs.Count > 0 AndAlso rs.All(Function(r) Not r.Enabled)
        End Function

        ''' <summary>"Enabled", "Disabled" or "Mixed".</summary>
        Public Function EnabledState() As String
            Dim rs As List(Of RuleInfo) = AllRules()
            Dim on_ As Integer = rs.Where(Function(r) r.Enabled).Count()
            If on_ = rs.Count Then Return "Enabled"
            If on_ = 0 Then Return "Disabled"
            Return "Mixed"
        End Function

        Public Function IsOurs() As Boolean
            Return AllRules().Any(Function(r) r.IsOurs)
        End Function

        ''' <summary>The soonest expiry among the rules ("-" when none expires).</summary>
        Public Function ExpiresText() As String
            Dim soonest As RuleInfo = Nothing
            For Each r In AllRules()
                If r.SessionOnly Then
                    If soonest Is Nothing Then soonest = r
                ElseIf r.ExpiresAt.HasValue Then
                    If soonest Is Nothing OrElse soonest.SessionOnly OrElse Not soonest.ExpiresAt.HasValue OrElse r.ExpiresAt.Value < soonest.ExpiresAt.Value Then soonest = r
                End If
            Next
            Return If(soonest Is Nothing, "-", soonest.ExpiresText)
        End Function

        Private Function ExpiresSortKey() As String
            Dim best As Long = Long.MaxValue
            For Each r In AllRules()
                If r.ExpiresAt.HasValue AndAlso r.ExpiresAt.Value.Ticks < best Then best = r.ExpiresAt.Value.Ticks
            Next
            Return If(best = Long.MaxValue, If(AllRules().Any(Function(r) r.SessionOnly), "1", "2"), "0" & best.ToString("D20"))
        End Function

        Public Function SortKey(column As Integer) As String
            Select Case column
                Case 0 : Return Name
                Case 1 : Return PathText
                Case 2 : Return State(True)
                Case 3 : Return State(False)
                Case 4 : Return EnabledState()
                Case Else : Return ExpiresSortKey()
            End Select
        End Function

        ' ---------- building the list ----------

        Private Shared Function KeyOf(r As RuleInfo) As String
            If r.PackageFamily <> "" Then Return "pkg:" & r.PackageFamily
            If r.ServiceName <> "" Then Return "svc:" & r.ServiceName
            If r.Program <> "" Then Return "prog:" & r.Program
            Return "rule:" & r.Name
        End Function

        ''' <summary>
        ''' Groups the rules into one entry per application, and entries with the same name (in several folders)
        ''' under a group header. Result is sorted by the given column.
        ''' </summary>
        Public Shared Function Build(rules As IEnumerable(Of RuleInfo), expandedGroups As HashSet(Of String),
                                     sortColumn As Integer, ascending As Boolean) As List(Of AppEntry)
            Dim map As New Dictionary(Of String, AppEntry)(StringComparer.OrdinalIgnoreCase)
            For Each r In rules
                Dim k As String = KeyOf(r)
                Dim e As AppEntry = Nothing
                If Not map.TryGetValue(k, e) Then
                    e = New AppEntry With {
                        .Key = k, .Name = r.DisplayName, .PathText = r.PathText, .Program = r.Program,
                        .ServiceName = r.ServiceName, .PackageFamily = r.PackageFamily}
                    map(k) = e
                End If
                If r.Direction = "Inbound" Then e.InRules.Add(r) Else e.OutRules.Add(r)
            Next

            Dim top As New List(Of AppEntry)
            For Each grp In map.Values.GroupBy(Function(x) x.Name, StringComparer.OrdinalIgnoreCase)
                Dim members As List(Of AppEntry) = grp.OrderBy(Function(x) x.PathText, StringComparer.OrdinalIgnoreCase).ToList()
                If members.Count = 1 Then
                    top.Add(members(0))
                Else
                    Dim header As New AppEntry With {
                        .IsGroup = True, .Key = "grp:" & grp.Key.ToLowerInvariant(), .Name = members(0).Name,
                        .PathText = Tr("{0} locations", members.Count), .Children = members}
                    header.Expanded = expandedGroups.Contains(header.Key)
                    For Each m In members
                        m.IsChild = True
                    Next
                    top.Add(header)
                End If
            Next

            Dim sorted As IEnumerable(Of AppEntry) = If(ascending,
                top.OrderBy(Function(x) x.SortKey(sortColumn), StringComparer.OrdinalIgnoreCase).ThenBy(Function(x) x.Name, StringComparer.OrdinalIgnoreCase),
                top.OrderByDescending(Function(x) x.SortKey(sortColumn), StringComparer.OrdinalIgnoreCase).ThenBy(Function(x) x.Name, StringComparer.OrdinalIgnoreCase))
            Return sorted.ToList()
        End Function

        ''' <summary>The rows as shown: group headers followed by their children when expanded.</summary>
        Public Shared Function Flatten(entries As IEnumerable(Of AppEntry)) As List(Of AppEntry)
            Dim result As New List(Of AppEntry)
            For Each e In entries
                result.Add(e)
                If e.IsGroup AndAlso e.Expanded Then result.AddRange(e.Children)
            Next
            Return result
        End Function
    End Class
End Namespace
