Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Text.RegularExpressions

Namespace SimpleFirewall

    Public Class BackupEntry
        Public Property FilePath As String = ""
        Public Property Created As DateTime
        Public Property Reason As String = ""
        Public Property RuleCount As Integer = -1   ' -1 = file could not be read

        ''' <summary>Text for the list, e.g. "Before import".</summary>
        Public ReadOnly Property ReasonText As String
            Get
                Select Case Reason
                    Case "daily" : Return Tr("Daily backup")
                    Case "manual" : Return Tr("Made by you")
                    Case "import" : Return Tr("Before import")
                    Case "delete" : Return Tr("Before deleting rules")
                    Case "remove-missing" : Return Tr("Before removing missing apps")
                    Case "restore" : Return Tr("Before restoring a backup")
                    Case "update" : Return Tr("Before updating Simple Firewall")
                    Case "self-heal" : Return Tr("Before undoing changes by another program")
                    Case "risky-tools" : Return Tr("Before blocking risky Windows tools")
                    Case Else : Return Reason
                End Select
            End Get
        End Property
    End Class

    ''' <summary>
    ''' Snapshots of our permanent rules, kept in %ProgramData%\SimpleFirewall\backups (only administrators can change
    ''' it, so nobody can plant a backup that would later be restored). A snapshot is taken once a day and before every
    ''' risky change; identical snapshots are not stored twice and only the newest <see cref="KeepCount"/> are kept.
    ''' </summary>
    Public Module RuleBackups

        Public Const KeepCount As Integer = 30
        Private ReadOnly NamePattern As New Regex("^rules-(\d{8}-\d{6})-([a-z-]+)\.json$", RegexOptions.IgnoreCase)

        Public Function Folder() As String
            Return Path.Combine(SecureStore.Folder(), "backups")
        End Function

        ' ---------- with the firewall ----------

        ''' <summary>Backs up the current rules. Never throws (a failed backup must not stop the action). Returns the file or Nothing.</summary>
        Public Function TryCreate(fw As FirewallManager, reason As String) As String
            Try
                SecureStore.Ensure()
                Return Save(Folder(), FirewallManager.BuildExportFile(fw.GetRules(False, True)), reason, DateTime.Now)
            Catch ex As Exception
                Log.Write("Rule backup (" & reason & ") failed", ex)
                Return Nothing
            End Try
        End Function

        ''' <summary>Once a day: a backup when the newest one is older than 20 hours.</summary>
        Public Sub DailyIfDue(fw As FirewallManager)
            Try
                If IsDailyDue(Folder(), DateTime.Now) Then TryCreate(fw, "daily")
            Catch ex As Exception
                Log.Write("Daily rule backup failed", ex)
            End Try
        End Sub

        ''' <summary>Makes our permanent rules exactly those of the backup (the current rules are backed up first).</summary>
        Public Function Restore(fw As FirewallManager, backupFile As String) As ImportResult
            FirewallManager.ReadExportFile(backupFile)          ' check it before anything is removed
            TryCreate(fw, "restore")
            fw.RemoveOurPermanentRules()
            Return fw.ImportRules(backupFile)
        End Function

        ' ---------- files (no firewall needed; used by the tests) ----------

        Public Function Save(dir As String, data As RuleExportFile, reason As String, now As DateTime) As String
            If data Is Nothing OrElse data.Rules.Count = 0 Then Return Nothing
            Directory.CreateDirectory(dir)
            Dim json As String = FirewallManager.SerializeExport(data)

            ' the same rules as the newest backup: nothing new to keep
            Dim newest As BackupEntry = List(dir).FirstOrDefault()
            If newest IsNot Nothing Then
                Try
                    If File.ReadAllText(newest.FilePath) = json Then Return Nothing
                Catch
                End Try
            End If

            Dim safeReason As String = Regex.Replace(If(reason, "").ToLowerInvariant(), "[^a-z-]", "")
            If safeReason = "" Then safeReason = "manual"
            ' two backups in the same second (e.g. "restore" right after "import"): use the next free second
            Dim t As DateTime = now
            Dim target As String = NameFor(dir, t, safeReason)
            While File.Exists(target)
                t = t.AddSeconds(1)
                target = NameFor(dir, t, safeReason)
            End While

            Dim tmp As String = target & ".tmp"
            File.WriteAllText(tmp, json)
            File.Move(tmp, target)
            Prune(dir, KeepCount)
            Return target
        End Function

        Private Function NameFor(dir As String, t As DateTime, reason As String) As String
            Return Path.Combine(dir, $"rules-{t.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{reason}.json")
        End Function

        ''' <summary>Backups in the folder, newest first.</summary>
        Public Function List(dir As String) As List(Of BackupEntry)
            Dim result As New List(Of BackupEntry)
            If Not Directory.Exists(dir) Then Return result
            For Each f In Directory.GetFiles(dir, "rules-*.json")
                Dim m As Match = NamePattern.Match(Path.GetFileName(f))
                If Not m.Success Then Continue For
                Dim created As DateTime
                If Not DateTime.TryParseExact(m.Groups(1).Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, created) Then Continue For
                result.Add(New BackupEntry With {.FilePath = f, .Created = created, .Reason = m.Groups(2).Value.ToLowerInvariant()})
            Next
            Return result.OrderByDescending(Function(b) b.Created).ToList()
        End Function

        ''' <summary>Reads how many rules each backup holds (slower, for the backups window).</summary>
        Public Sub LoadCounts(entries As IEnumerable(Of BackupEntry))
            For Each b In entries
                Try
                    b.RuleCount = FirewallManager.ReadExportFile(b.FilePath).Rules.Count
                Catch
                    b.RuleCount = -1
                End Try
            Next
        End Sub

        Public Sub Prune(dir As String, keep As Integer)
            For Each old In List(dir).Skip(keep)
                Try
                    File.Delete(old.FilePath)
                Catch ex As Exception
                    Log.Write("Could not delete old backup " & old.FilePath, ex)
                End Try
            Next
        End Sub

        Public Function IsDailyDue(dir As String, now As DateTime) As Boolean
            Dim newest As BackupEntry = List(dir).FirstOrDefault()
            Return newest Is Nothing OrElse (now - newest.Created).TotalHours >= 20
        End Function

    End Module
End Namespace
