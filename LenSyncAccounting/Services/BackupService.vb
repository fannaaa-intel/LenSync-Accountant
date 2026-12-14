Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports MySql.Data.MySqlClient

''' <summary>
''' Backup and restore (Settings > Backup &amp; Restore).
'''
''' A backup is ONE .lensync file (a zip inside; backups made before Phase 11.8 are named .zip and restore the same
''' way, because files are recognised by their content): database.sql (mysqldump --routines --triggers
''' --single-transaction, no --databases, so it restores into any database name), attachments/ (the receipt files) and
''' manifest.txt (version, schema version, database, row count per table, triggers, routines).
''' mysqldump / mysql come from studio_settings.mysql_bin_path (XAMPP: C:\xampp\mysql\bin). The database user and password go into a temporary --defaults-extra-file that is deleted
''' straight after: they are never on a command line or in the log.
'''
''' Restore (administrator, typed confirmation): takes a safety backup first, drops and recreates the database,
''' loads database.sql, checks every table's row count and the triggers against the manifest, runs the migrations
''' an older backup doesn't have yet (SchemaMigrations), puts the attachments back (the old folder is kept until
''' everything succeeded) and rolls back from the safety backup on any failure.
''' backup_history rows newer than the backup are kept (re-inserted), then the Restore row and an audit row are added.
'''
''' Scheduled backups: frmMain calls RunScheduledIfDue every minute; IsDue is a pure function of the last successful
''' backup, the schedule and the time. GET_LOCK stops two PCs from backing up at the same moment.
''' </summary>
Public NotInheritable Class BackupService

    Private Sub New()
    End Sub

    Public Const Table As String = "backup_history"
    Public Const ConfirmWord As String = "RESTORE"
    Public Const FileExtension As String = ".lensync"
    ''' <summary>File picker: .lensync files; the second choice also shows the .zip backups made before Phase 11.8.</summary>
    Public Const DialogFilter As String = "LenSync backup (*.lensync)|*.lensync|All LenSync backups (*.lensync, *.zip)|*.lensync;*.zip"
    Private Const DumpEntry As String = "database.sql"
    Private Const ManifestEntry As String = "manifest.txt"
    Private Const AttachmentsEntry As String = "attachments/"
    Private Const LockName As String = "lensync_backup"
    Private Shared ReadOnly ProcessTimeout As TimeSpan = TimeSpan.FromMinutes(30)

    ''' <summary>Where backups go when Settings has no folder: %ProgramData%\LenSync\Backups.</summary>
    Public Shared ReadOnly Property DefaultFolder As String
        Get
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppInfo.ProductName, "Backups")
        End Get
    End Property

#Region "Schedule (pure)"

    ''' <summary>
    ''' True when a scheduled backup should run now. Daily: once a day after the time. Weekly: after the time, when the
    ''' last backup is at least 7 days old. Monthly: after the time, when the last backup is at least a month old.
    ''' </summary>
    Public Shared Function IsDue(lastSuccess As DateTime?, schedule As String, time As TimeSpan, now As DateTime) As Boolean
        If schedule Is Nothing OrElse schedule = "Off" Then Return False
        Dim slot As DateTime = now.Date.Add(time)
        If now < slot Then Return False
        If Not lastSuccess.HasValue Then Return True
        Dim last As DateTime = lastSuccess.Value
        Select Case schedule
            Case "Daily" : Return last < slot
            Case "Weekly" : Return last.Date <= now.Date.AddDays(-7)
            Case "Monthly" : Return last.Date <= now.Date.AddMonths(-1)
            Case Else : Return False
        End Select
    End Function

    ''' <summary>When the next scheduled backup will run (now when it is due), or Nothing when the schedule is Off.</summary>
    Public Shared Function NextDue(lastSuccess As DateTime?, schedule As String, time As TimeSpan, now As DateTime) As DateTime?
        If schedule Is Nothing OrElse schedule = "Off" Then Return Nothing
        If IsDue(lastSuccess, schedule, time, now) Then Return now
        Dim slot As DateTime = now.Date.Add(time)
        Dim nextSlot As DateTime = If(now < slot, slot, slot.AddDays(1))
        If Not lastSuccess.HasValue OrElse schedule = "Daily" Then Return nextSlot
        Dim earliest As DateTime = If(schedule = "Weekly", lastSuccess.Value.Date.AddDays(7), lastSuccess.Value.Date.AddMonths(1)).Add(time)
        Return If(earliest > nextSlot, earliest, nextSlot)
    End Function

#End Region

#Region "History"

    Public Shared Function ListHistory() As List(Of BackupRow)
        SettingsGuard.RequireAdminNow("view the backup history")
        Dim list As New List(Of BackupRow)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(
                "SELECT b.id, b.operation, b.trigger_type, b.file_path, b.file_size_bytes, COALESCE(b.database_name, '') AS database_name, " &
                "       b.includes_attachments, b.attachment_files, b.status, COALESCE(b.message, '') AS message, " &
                "       COALESCE(u.full_name, IF(b.trigger_type = 'Scheduled', 'Scheduled', '')) AS performed_by_name, b.is_deleted, b.started_at, b.finished_at " &
                "FROM backup_history b LEFT JOIN users u ON u.id = b.performed_by ORDER BY b.started_at DESC, b.id DESC LIMIT 500", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        list.Add(New BackupRow With {
                            .Id = Convert.ToInt32(r("id")),
                            .Operation = Convert.ToString(r("operation")),
                            .TriggerType = Convert.ToString(r("trigger_type")),
                            .FilePath = Convert.ToString(r("file_path")),
                            .FileSizeBytes = If(IsDBNull(r("file_size_bytes")), CType(Nothing, Long?), Convert.ToInt64(r("file_size_bytes"))),
                            .DatabaseName = Convert.ToString(r("database_name")),
                            .IncludesAttachments = Convert.ToBoolean(r("includes_attachments")),
                            .AttachmentFiles = If(IsDBNull(r("attachment_files")), CType(Nothing, Integer?), Convert.ToInt32(r("attachment_files"))),
                            .Status = Convert.ToString(r("status")),
                            .Message = Convert.ToString(r("message")),
                            .PerformedByName = Convert.ToString(r("performed_by_name")),
                            .IsDeleted = Convert.ToBoolean(r("is_deleted")),
                            .StartedAt = Convert.ToDateTime(r("started_at")),
                            .FinishedAt = If(IsDBNull(r("finished_at")), CType(Nothing, DateTime?), Convert.ToDateTime(r("finished_at")))})
                    End While
                End Using
            End Using
        End Using
        Return list
    End Function

    ''' <summary>When the last successful backup finished (any user, manual or scheduled), or Nothing.</summary>
    Public Shared Function LastSuccessfulBackup() As DateTime?
        Using conn = Db.GetConnection()
            Return LastSuccessfulBackup(conn)
        End Using
    End Function

    Private Shared Function LastSuccessfulBackup(conn As MySqlConnection) As DateTime?
        Using cmd As New MySqlCommand("SELECT MAX(COALESCE(finished_at, started_at)) FROM backup_history WHERE operation = 'Backup' AND status = 'Success'", conn)
            Dim v As Object = cmd.ExecuteScalar()
            Return If(v Is Nothing OrElse IsDBNull(v), CType(Nothing, DateTime?), Convert.ToDateTime(v))
        End Using
    End Function

    ''' <summary>Deletes a backup file (administrator); the history row stays, marked deleted with who and when.</summary>
    Public Shared Sub DeleteBackup(id As Integer)
        SettingsGuard.RequireAdmin("delete backups")
        Using conn = Db.GetConnection()
            Using tx = conn.BeginTransaction()
                SettingsGuard.RequireAdminInDb(conn, tx)
                Dim filePath As String, op As String, deleted As Boolean
                Using cmd As New MySqlCommand("SELECT file_path, operation, is_deleted FROM backup_history WHERE id = @id FOR UPDATE", conn, tx)
                    cmd.Parameters.AddWithValue("@id", id)
                    Using r = cmd.ExecuteReader()
                        If Not r.Read() Then Throw New SettingsActionException("That backup is no longer in the history.")
                        filePath = Convert.ToString(r("file_path"))
                        op = Convert.ToString(r("operation"))
                        deleted = Convert.ToBoolean(r("is_deleted"))
                    End Using
                End Using
                If op <> "Backup" Then Throw New SettingsActionException("Only backup files can be deleted.")
                If deleted Then Throw New SettingsActionException("That backup was already deleted.")
                Dim existed As Boolean = File.Exists(filePath)
                Using cmd As New MySqlCommand("UPDATE backup_history SET is_deleted = 1, deleted_by = @me, deleted_at = NOW() WHERE id = @id", conn, tx)
                    cmd.Parameters.AddWithValue("@me", Session.CurrentUser.Id)
                    cmd.Parameters.AddWithValue("@id", id)
                    cmd.ExecuteNonQuery()
                End Using
                AuditService.Log(conn, tx, AuditService.Actions.DeleteBackup, Table, id, AuditService.Values("is_deleted", False),
                                 AuditService.Values("is_deleted", True, "file", Path.GetFileName(filePath), "file_found", existed),
                                 $"Backup {Path.GetFileName(filePath)} deleted.")
                If existed Then File.Delete(filePath)   ' before the commit: if Windows refuses, nothing is marked
                tx.Commit()
            End Using
        End Using
    End Sub

#End Region

#Region "Backup"

    ''' <summary>A manual backup by the administrator into the Settings folder (or DefaultFolder).</summary>
    Public Shared Function Backup() As BackupResult
        SettingsGuard.RequireAdminNow("back up the database")
        Return RunBackup("Manual", Session.CurrentUser.Id, Nothing)
    End Function

    ''' <summary>
    ''' Called every minute by frmMain (any logged-in user, so the studio's PC backs up even when staff are working):
    ''' runs a scheduled backup when IsDue says so. Returns Nothing when nothing ran. Skips quietly when mysqldump is
    ''' not on this PC or another PC holds the backup lock.
    ''' </summary>
    Public Shared Function RunScheduledIfDue(now As DateTime) As BackupResult
        If Not Session.IsLoggedIn Then Return Nothing
        Dim cfg As BackupConfig = ReadConfig()
        If cfg Is Nothing OrElse cfg.Schedule = "Off" OrElse cfg.Folder.Length = 0 Then Return Nothing
        If Not File.Exists(Path.Combine(cfg.BinPath, "mysqldump.exe")) Then Return Nothing
        Using conn = Db.GetConnection()
            If Not IsDue(LastSuccessfulBackup(conn), cfg.Schedule, cfg.Time, now) Then Return Nothing
            If Not TryLock(conn) Then Return Nothing
            Try
                ' Another PC may have finished one while we waited for the lock.
                If Not IsDue(LastSuccessfulBackup(conn), cfg.Schedule, cfg.Time, now) Then Return Nothing
                AppLog.Info($"Scheduled ({cfg.Schedule}) backup starting.")
                Return RunBackup("Scheduled", Nothing, Nothing)
            Finally
                Unlock(conn)
            End Try
        End Using
    End Function

    Private Shared Function TryLock(conn As MySqlConnection) As Boolean
        Using cmd As New MySqlCommand("SELECT GET_LOCK(CONCAT(DATABASE(), '.', @n), 0)", conn)
            cmd.Parameters.AddWithValue("@n", LockName)
            Dim v As Object = cmd.ExecuteScalar()
            Return v IsNot Nothing AndAlso Not IsDBNull(v) AndAlso Convert.ToInt32(v) = 1
        End Using
    End Function

    Private Shared Sub Unlock(conn As MySqlConnection)
        Using cmd As New MySqlCommand("SELECT RELEASE_LOCK(CONCAT(DATABASE(), '.', @n))", conn)
            cmd.Parameters.AddWithValue("@n", LockName)
            cmd.ExecuteScalar()
        End Using
    End Sub

    Private NotInheritable Class BackupConfig
        Public Folder As String = ""
        Public BinPath As String = ""
        Public Schedule As String = "Off"
        Public Time As TimeSpan
    End Class

    Private Shared Function ReadConfig() As BackupConfig
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand("SELECT COALESCE(backup_folder, '') AS f, mysql_bin_path, backup_schedule, backup_time FROM studio_settings WHERE id = 1", conn)
                Using r = cmd.ExecuteReader()
                    If Not r.Read() Then Return Nothing
                    Return New BackupConfig With {
                        .Folder = Convert.ToString(r("f")).Trim(), .BinPath = Convert.ToString(r("mysql_bin_path")).Trim(),
                        .Schedule = Convert.ToString(r("backup_schedule")), .Time = DirectCast(r("backup_time"), TimeSpan)}
                End Using
            End Using
        End Using
    End Function

    ''' <summary>
    ''' Dumps the database and attachments into one .lensync file and records it in backup_history (Success or Failed).
    ''' suffix: added to the file name ("before-restore" for the safety backup).
    ''' </summary>
    Private Shared Function RunBackup(trigger As String, performedBy As Integer?, suffix As String) As BackupResult
        Dim started As DateTime = DateTime.Now
        Dim cfg As BackupConfig = ReadConfig()
        Dim folder As String = If(cfg Is Nothing OrElse cfg.Folder.Length = 0, DefaultFolder, cfg.Folder)
        Dim dbName As String = Db.DatabaseName
        Dim fileName As String = $"{AppInfo.ProductName}_{dbName}_{started:yyyyMMdd_HHmmss}{If(suffix Is Nothing, "", "_" & suffix)}{FileExtension}"
        Dim zipPath As String = Path.Combine(folder, fileName)
        Dim result As New BackupResult With {.FilePath = zipPath}
        Dim work As String = NewWorkFolder()
        Try
            Directory.CreateDirectory(folder)
            If File.Exists(zipPath) Then Throw New SettingsActionException("A backup with the same name already exists; wait a second and try again.")
            Dim dump As String = Path.Combine(work, DumpEntry)
            Dim dumpTool As String = BinTool(cfg, "mysqldump.exe")
            ' The manifest's row counts must describe the dump: count before and after, and dump again if someone
            ' wrote in between (restore checks every count, so a mismatch would make the backup unrestorable).
            Dim manifest As Manifest = Nothing
            For attempt As Integer = 1 To 3
                Dim before As Manifest = ReadDatabaseFacts(dbName)
                RunTool(dumpTool, {"--routines", "--triggers", "--single-transaction", "--skip-events", "--hex-blob", "--default-character-set=utf8mb4",
                                   "--result-file=" & dump, dbName}, Nothing)
                If Not File.Exists(dump) OrElse New FileInfo(dump).Length = 0 Then Throw New SettingsActionException("mysqldump produced an empty file.")
                manifest = ReadDatabaseFacts(dbName)
                If manifest.SameRows(before) Then Exit For
                If attempt = 3 Then Throw New SettingsActionException("The data kept changing while the backup ran. Try again when nobody is saving records.")
                AppLog.Info("Rows changed during the backup; dumping again.")
            Next

            manifest.Values("created_at") = started.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            manifest.Values("created_by") = If(Session.IsLoggedIn AndAlso performedBy.HasValue, Session.CurrentUser.Username, trigger)
            manifest.Values("trigger") = trigger
            Dim attachments As List(Of String) = ListAttachments()
            manifest.Values("attachments") = attachments.Count.ToString(CultureInfo.InvariantCulture)
            For Each kv In manifest.Rows
                result.RowCounts(kv.Key) = kv.Value
            Next

            Dim tmpZip As String = zipPath & ".part"
            Using fs As New FileStream(tmpZip, FileMode.Create, FileAccess.Write)
                Using zip As New ZipArchive(fs, ZipArchiveMode.Create)
                    zip.CreateEntryFromFile(dump, DumpEntry, CompressionLevel.Optimal)
                    Dim root As String = AttachmentService.Root
                    For Each rel In attachments
                        zip.CreateEntryFromFile(Path.Combine(root, rel), AttachmentsEntry & rel.Replace("\"c, "/"c), CompressionLevel.Optimal)
                    Next
                    Dim entry As ZipArchiveEntry = zip.CreateEntry(ManifestEntry)
                    Using w As New StreamWriter(entry.Open(), New UTF8Encoding(False))
                        w.Write(manifest.ToText())
                    End Using
                End Using
            End Using
            File.Move(tmpZip, zipPath)
            result.Ok = True
            result.FileSizeBytes = New FileInfo(zipPath).Length
            result.AttachmentFiles = attachments.Count
            result.Message = $"Backup saved: {fileName} ({AttachmentService.SizeText(result.FileSizeBytes)}, " &
                             $"{Formatters.Count(attachments.Count, "attachment", "attachments")})."
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse
                                   TypeOf ex Is SettingsActionException OrElse TypeOf ex Is MySqlException OrElse
                                   TypeOf ex Is InvalidDataException OrElse TypeOf ex Is ComponentModel.Win32Exception
            AppLog.Error("Backup failed.", ex)
            result.Ok = False
            result.Message = "The backup failed: " & ex.Message
            TryDelete(zipPath & ".part")
        Finally
            TryDeleteFolder(work)
        End Try

        Try
            result.HistoryId = WriteHistory("Backup", trigger, zipPath, If(result.Ok, result.FileSizeBytes, CType(Nothing, Long?)), dbName,
                                            result.Ok, result.AttachmentFiles, result.Ok, If(result.Ok, If(suffix Is Nothing, Nothing, "Safety backup taken before a restore."), result.Message),
                                            performedBy, started)
        Catch ex As MySqlException
            AppLog.Error("The backup could not be written to backup_history.", ex)
        End Try
        If result.Ok Then AppLog.Info(result.Message)
        Return result
    End Function

    Private Shared Function WriteHistory(operation As String, trigger As String, filePath As String, size As Long?, dbName As String,
                                         withAttachments As Boolean, attachmentFiles As Integer, ok As Boolean, message As String,
                                         performedBy As Integer?, started As DateTime) As Integer
        Using conn = Db.GetConnection()
            Using tx = conn.BeginTransaction()
                Dim id As Integer
                Using cmd As New MySqlCommand(
                    "INSERT INTO backup_history (operation, trigger_type, file_path, file_size_bytes, database_name, includes_attachments, attachment_files, " &
                    "  status, message, performed_by, started_at, finished_at) VALUES (@op, @t, @f, @sz, @db, @wa, @af, @st, @m, @by, @s, NOW()); SELECT LAST_INSERT_ID();", conn, tx)
                    cmd.Parameters.AddWithValue("@op", operation)
                    cmd.Parameters.AddWithValue("@t", trigger)
                    cmd.Parameters.AddWithValue("@f", Clip(filePath, 500))
                    cmd.Parameters.AddWithValue("@sz", If(size.HasValue, CObj(size.Value), DBNull.Value))
                    cmd.Parameters.AddWithValue("@db", dbName)
                    cmd.Parameters.AddWithValue("@wa", withAttachments)
                    cmd.Parameters.AddWithValue("@af", If(ok, CObj(attachmentFiles), DBNull.Value))
                    cmd.Parameters.AddWithValue("@st", If(ok, "Success", "Failed"))
                    cmd.Parameters.AddWithValue("@m", If(message Is Nothing, DBNull.Value, CObj(Clip(message, 1000))))
                    cmd.Parameters.AddWithValue("@by", If(performedBy.HasValue, CObj(performedBy.Value), DBNull.Value))
                    cmd.Parameters.AddWithValue("@s", started)
                    id = Convert.ToInt32(cmd.ExecuteScalar())
                End Using
                If ok AndAlso operation = "Backup" Then
                    AuditService.Log(conn, tx, AuditService.Actions.Backup, Table, id, Nothing,
                                     AuditService.Values("file", Path.GetFileName(filePath), "size_bytes", size, "attachments", attachmentFiles, "trigger", trigger),
                                     $"{trigger} backup {Path.GetFileName(filePath)}.",
                                     actorId:=If(performedBy.HasValue, performedBy, Nothing),
                                     actorName:=If(performedBy.HasValue, Nothing, "(scheduled)"))
                End If
                tx.Commit()
                Return id
            End Using
        End Using
    End Function

#End Region

#Region "Restore"

    ''' <summary>Reads a backup's manifest (administrators): what it holds, for the restore confirmation.</summary>
    Public Shared Function ReadBackupInfo(zipPath As String) As Dictionary(Of String, String)
        SettingsGuard.RequireAdmin("restore backups")
        Using zip = OpenBackup(zipPath)
            Dim m As Manifest = ReadManifest(zip)
            Dim info As New Dictionary(Of String, String)(m.Values, StringComparer.OrdinalIgnoreCase)
            For Each kv In m.Rows
                info("rows." & kv.Key) = kv.Value.ToString(CultureInfo.InvariantCulture)
            Next
            Return info
        End Using
    End Function

    ''' <summary>
    ''' Replaces the whole database (and the attachments folder) with the backup. confirmation must be "RESTORE".
    ''' Afterwards everyone must log in again (the sessions table is the backup's).
    ''' </summary>
    Public Shared Function Restore(zipPath As String, confirmation As String) As BackupResult
        SettingsGuard.RequireAdminNow("restore backups")
        If Not String.Equals(If(confirmation, "").Trim(), ConfirmWord, StringComparison.Ordinal) Then
            Throw New SettingsActionException($"Type {ConfirmWord} to confirm the restore.")
        End If
        Dim started As DateTime = DateTime.Now
        Dim dbName As String = Db.DatabaseName
        Dim me_ As Integer = Session.CurrentUser.Id
        Dim meName As String = Session.CurrentUser.Username
        Dim work As String = NewWorkFolder()
        Dim cfg As BackupConfig = ReadConfig()
        Dim mysqlExe As String = BinTool(cfg, "mysql.exe")
        Dim result As New BackupResult With {.FilePath = zipPath}
        Dim manifest As Manifest
        Dim attachmentsIn As String = Path.Combine(work, "attachments")
        Dim unpacked As Integer = 0
        Try
            ' 1. Read and unpack the backup.
            Using zip = OpenBackup(zipPath)
                manifest = ReadManifest(zip)
                zip.GetEntry(DumpEntry).ExtractToFile(Path.Combine(work, DumpEntry))
                For Each e In zip.Entries
                    If e.FullName.StartsWith(AttachmentsEntry, StringComparison.Ordinal) AndAlso e.Name.Length > 0 Then
                        Dim target As String = Path.GetFullPath(Path.Combine(attachmentsIn, e.FullName.Substring(AttachmentsEntry.Length).Replace("/"c, "\"c)))
                        unpacked += 1
                        If Not target.StartsWith(Path.GetFullPath(attachmentsIn) & "\", StringComparison.OrdinalIgnoreCase) Then
                            Throw New SettingsActionException("The backup contains an attachment path outside its folder; it was not restored.")
                        End If
                        Directory.CreateDirectory(Path.GetDirectoryName(target))
                        e.ExtractToFile(target)
                    End If
                Next
                Dim listed As String = manifest.Value("attachments", "0")
                If unpacked.ToString(CultureInfo.InvariantCulture) <> listed Then
                    Throw New SettingsActionException($"The backup is damaged: it holds {unpacked} of its {listed} attachments. It was not restored.")
                End If
            End Using
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is InvalidDataException OrElse TypeOf ex Is UnauthorizedAccessException
            TryDeleteFolder(work)
            Throw New SettingsActionException("The backup file could not be read: " & ex.Message)
        Catch
            TryDeleteFolder(work)
            Throw
        End Try

        ' 2. Safety backup of what is there now.
        Dim safety As BackupResult = RunBackup("Manual", me_, "before-restore")
        If Not safety.Ok Then
            TryDeleteFolder(work)
            Throw New SettingsActionException("The safety backup taken before restoring failed, so nothing was changed. " & safety.Message)
        End If
        Dim keptHistory As List(Of Dictionary(Of String, Object)) = ReadHistoryRows()

        ' 3. Replace the database, check it, bring an older one up to date, put the attachments back.
        Dim root As String = AttachmentService.Root
        Dim oldAttachments As String = Nothing
        Dim updated As String
        Try
            ReplaceDatabase(mysqlExe, dbName, Path.Combine(work, DumpEntry))
            Dim problem As String = Verify(dbName, manifest)
            If problem IsNot Nothing Then Throw New SettingsActionException("The restored database did not match the backup: " & problem)
            updated = Migrate(mysqlExe, dbName, work)

            If Directory.Exists(root) Then
                oldAttachments = root.TrimEnd("\"c) & ".before-restore-" & started.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
                Directory.Move(root, oldAttachments)
            End If
            If Directory.Exists(attachmentsIn) Then
                Directory.CreateDirectory(Path.GetDirectoryName(root.TrimEnd("\"c)))
                Directory.Move(attachmentsIn, root)
            End If
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse
                                   TypeOf ex Is SettingsActionException OrElse TypeOf ex Is MySqlException OrElse
                                   TypeOf ex Is ComponentModel.Win32Exception
            AppLog.Error("Restore failed; rolling back to the safety backup.", ex)
            Dim rolledBack As String = RollBack(mysqlExe, dbName, safety.FilePath, root, oldAttachments, work)
            TryWriteRestoreRow(zipPath, dbName, False, "Restore failed and was rolled back: " & ex.Message, me_, meName, started, keptHistory)
            TryDeleteFolder(work)
            Throw New SettingsActionException($"The restore failed: {ex.Message} {rolledBack}")
        End Try

        ' 4. Success: keep the newer history, record the restore, tidy up.
        TryWriteRestoreRow(zipPath, dbName, True, $"Restored from {Path.GetFileName(zipPath)} (backup of {manifest.Value("created_at")}).{updated}",
                           me_, meName, started, keptHistory)
        If oldAttachments IsNot Nothing Then TryDeleteFolder(oldAttachments)
        TryDeleteFolder(work)
        result.Ok = True
        result.AttachmentFiles = Integer.Parse(manifest.Value("attachments", "0"), CultureInfo.InvariantCulture)
        For Each kv In manifest.Rows
            result.RowCounts(kv.Key) = kv.Value
        Next
        result.Message = $"The database was restored from {Path.GetFileName(zipPath)} (backup of {manifest.Value("created_at")}).{updated} " &
                         $"A safety backup of the data before the restore was saved as {Path.GetFileName(safety.FilePath)}."
        AppLog.Info(result.Message)
        Return result
    End Function

    Private Shared Function OpenBackup(zipPath As String) As ZipArchive
        If String.IsNullOrWhiteSpace(zipPath) OrElse Not File.Exists(zipPath) Then Throw New SettingsActionException("The backup file was not found.")
        Dim zip As ZipArchive
        Try
            zip = ZipFile.OpenRead(zipPath)
        Catch ex As InvalidDataException
            Throw New SettingsActionException("That file is not a LenSync backup, or it is damaged.")
        End Try
        ' By content, not by name: older backups are .zip files with the same contents.
        If zip.GetEntry(DumpEntry) Is Nothing OrElse zip.GetEntry(ManifestEntry) Is Nothing Then
            zip.Dispose()
            Throw New SettingsActionException("That file is not a LenSync backup (database.sql or manifest.txt is missing).")
        End If
        Return zip
    End Function

    Private Shared Function ReadManifest(zip As ZipArchive) As Manifest
        Using r As New StreamReader(zip.GetEntry(ManifestEntry).Open(), Encoding.UTF8)
            Dim m As Manifest = Manifest.Parse(r.ReadToEnd())
            If m.Value("product") <> AppInfo.ProductName Then Throw New SettingsActionException("That file is not a LenSync backup (manifest).")
            Dim schema As Integer
            If Integer.TryParse(m.Value("schema_version"), NumberStyles.None, CultureInfo.InvariantCulture, schema) AndAlso schema > SchemaMigrations.Latest Then
                Throw New SettingsActionException($"This backup was made by a newer LenSync ({m.Value("app_version")}). Update LenSync on this PC first, then restore it.")
            End If
            Return m
        End Using
    End Function

    ''' <summary>DROP + CREATE the database, then feed database.sql to mysql through stdin.</summary>
    Private Shared Sub ReplaceDatabase(mysqlExe As String, dbName As String, dumpPath As String)
        MySqlConnection.ClearAllPools()
        Using conn As New MySqlConnection(ServerConnectionString())
            conn.Open()
            Using cmd As New MySqlCommand($"DROP DATABASE IF EXISTS `{dbName}`; CREATE DATABASE `{dbName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;", conn)
                cmd.ExecuteNonQuery()
            End Using
        End Using
        RunTool(mysqlExe, {"--default-character-set=utf8mb4", dbName}, dumpPath)
        MySqlConnection.ClearAllPools()
    End Sub

    ''' <summary>Every table's row count and the trigger / routine counts must match the manifest.</summary>
    Private Shared Function Verify(dbName As String, expected As Manifest) As String
        Dim actual As Manifest = ReadDatabaseFacts(dbName)
        For Each kv In expected.Rows
            Dim n As Long
            If Not actual.Rows.TryGetValue(kv.Key, n) Then Return $"table {kv.Key} is missing"
            If n <> kv.Value Then Return $"table {kv.Key} has {n} rows instead of {kv.Value}"
        Next
        For Each key In {"triggers", "routines", "views"}
            If actual.Value(key, "0") <> expected.Value(key, "0") Then Return $"{key}: {actual.Value(key, "0")} instead of {expected.Value(key, "0")}"
        Next
        Return Nothing
    End Function

    ''' <summary>
    ''' Runs the migrations the restored database doesn't have yet, in order, and checks that it is current afterwards.
    ''' Returns a sentence for the messages and the history ("" when it was already current).
    ''' </summary>
    Private Shared Function Migrate(mysqlExe As String, dbName As String, work As String) As String
        Using conn As New MySqlConnection(ServerConnectionString())
            conn.Open()
            Dim todo As List(Of SchemaMigrations.Migration) = SchemaMigrations.Missing(conn, dbName)
            If todo.Count = 0 Then Return ""
            For Each m In todo
                Dim file_ As String = Path.Combine(work, m.FileName)
                File.WriteAllText(file_, SchemaMigrations.Script(m), New UTF8Encoding(False))
                AppLog.Info($"Restore: running migration {m.FileName}.")
                RunTool(mysqlExe, {"--default-character-set=utf8mb4", dbName}, file_)
            Next
            Dim left As List(Of SchemaMigrations.Migration) = SchemaMigrations.Missing(conn, dbName)
            If left.Count > 0 Then Throw New SettingsActionException($"The older database could not be updated (migration {left(0).FileName}).")
            MySqlConnection.ClearAllPools()
            Return $" It was from an older version, so its database was updated (migrations {String.Join(", ", todo.Select(Function(m) m.Number.ToString("000", CultureInfo.InvariantCulture)))})."
        End Using
    End Function

    Private Shared Function RollBack(mysqlExe As String, dbName As String, safetyZip As String, root As String, oldAttachments As String, work As String) As String
        Dim msg As String
        Try
            Dim dump As String = Path.Combine(work, "safety.sql")
            Using zip = ZipFile.OpenRead(safetyZip)
                zip.GetEntry(DumpEntry).ExtractToFile(dump, True)
            End Using
            ReplaceDatabase(mysqlExe, dbName, dump)
            msg = "The data from before the restore was put back."
        Catch ex As Exception
            AppLog.Error("Rolling back the restore failed.", ex)
            msg = $"Putting the old data back ALSO failed ({ex.Message}). Restore the safety backup {Path.GetFileName(safetyZip)} as soon as possible."
        End Try
        Try
            If oldAttachments IsNot Nothing AndAlso Directory.Exists(oldAttachments) Then
                If Directory.Exists(root) Then Directory.Delete(root, True)
                Directory.Move(oldAttachments, root)
            End If
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            AppLog.Error("Putting the attachments folder back failed.", ex)
            msg &= $" The previous attachments are in {oldAttachments}."
        End Try
        Return msg
    End Function

    ''' <summary>backup_history as it is now (before the restore replaces it).</summary>
    Private Shared Function ReadHistoryRows() As List(Of Dictionary(Of String, Object))
        Dim rows As New List(Of Dictionary(Of String, Object))
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand("SELECT * FROM backup_history ORDER BY id", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        Dim d As New Dictionary(Of String, Object)
                        For i As Integer = 0 To r.FieldCount - 1
                            d(r.GetName(i)) = If(r.IsDBNull(i), Nothing, r.GetValue(i))
                        Next
                        rows.Add(d)
                    End While
                End Using
            End Using
        End Using
        Return rows
    End Function

    ''' <summary>
    ''' In the restored database: re-adds the history rows the backup didn't have (and marks files deleted since), then adds
    ''' the Restore row and its audit row. Users that don't exist in the restored data are left out (NULL).
    ''' </summary>
    Private Shared Sub TryWriteRestoreRow(zipPath As String, dbName As String, ok As Boolean, message As String, me_ As Integer, meName As String,
                                          started As DateTime, kept As List(Of Dictionary(Of String, Object)))
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    Dim users As New HashSet(Of Integer)
                    Using cmd As New MySqlCommand("SELECT id FROM users", conn, tx)
                        Using r = cmd.ExecuteReader()
                            While r.Read()
                                users.Add(Convert.ToInt32(r(0)))
                            End While
                        End Using
                    End Using
                    Dim userOrNull = Function(v As Object) As Object
                                         If v Is Nothing Then Return DBNull.Value
                                         Return If(users.Contains(Convert.ToInt32(v)), v, DBNull.Value)
                                     End Function
                    Dim present As New Dictionary(Of Integer, Boolean)
                    Using cmd As New MySqlCommand("SELECT id, is_deleted FROM backup_history", conn, tx)
                        Using r = cmd.ExecuteReader()
                            While r.Read()
                                present(Convert.ToInt32(r(0))) = Convert.ToBoolean(r(1))
                            End While
                        End Using
                    End Using
                    For Each row In kept
                        Dim id As Integer = Convert.ToInt32(row("id"))
                        Dim deletedBy As Object = userOrNull(row("deleted_by"))
                        Dim isDeleted As Boolean = Convert.ToBoolean(row("is_deleted")) AndAlso Not IsDBNull(deletedBy)
                        If present.ContainsKey(id) Then
                            If isDeleted AndAlso Not present(id) Then
                                Using cmd As New MySqlCommand("UPDATE backup_history SET is_deleted = 1, deleted_by = @by, deleted_at = @at WHERE id = @id", conn, tx)
                                    cmd.Parameters.AddWithValue("@by", deletedBy)
                                    cmd.Parameters.AddWithValue("@at", row("deleted_at"))
                                    cmd.Parameters.AddWithValue("@id", id)
                                    cmd.ExecuteNonQuery()
                                End Using
                            End If
                            Continue For
                        End If
                        Using cmd As New MySqlCommand(
                            "INSERT INTO backup_history (id, operation, trigger_type, file_path, file_size_bytes, database_name, includes_attachments, attachment_files, " &
                            "  status, message, performed_by, is_deleted, deleted_by, deleted_at, started_at, finished_at) " &
                            "VALUES (@id, @op, @t, @f, @sz, @db, @wa, @af, @st, @m, @by, @del, @dby, @dat, @s, @fin)", conn, tx)
                            cmd.Parameters.AddWithValue("@id", id)
                            cmd.Parameters.AddWithValue("@op", row("operation"))
                            cmd.Parameters.AddWithValue("@t", row("trigger_type"))
                            cmd.Parameters.AddWithValue("@f", row("file_path"))
                            cmd.Parameters.AddWithValue("@sz", If(row("file_size_bytes"), DBNull.Value))
                            cmd.Parameters.AddWithValue("@db", If(row("database_name"), DBNull.Value))
                            cmd.Parameters.AddWithValue("@wa", row("includes_attachments"))
                            cmd.Parameters.AddWithValue("@af", If(row("attachment_files"), DBNull.Value))
                            cmd.Parameters.AddWithValue("@st", row("status"))
                            cmd.Parameters.AddWithValue("@m", If(row("message"), DBNull.Value))
                            cmd.Parameters.AddWithValue("@by", userOrNull(row("performed_by")))
                            cmd.Parameters.AddWithValue("@del", isDeleted)
                            cmd.Parameters.AddWithValue("@dby", If(isDeleted, deletedBy, DBNull.Value))
                            cmd.Parameters.AddWithValue("@dat", If(isDeleted, row("deleted_at"), DBNull.Value))
                            cmd.Parameters.AddWithValue("@s", row("started_at"))
                            cmd.Parameters.AddWithValue("@fin", If(row("finished_at"), DBNull.Value))
                            cmd.ExecuteNonQuery()
                        End Using
                    Next

                    Dim actor As Object = userOrNull(me_)
                    Dim id_ As Long
                    Using cmd As New MySqlCommand(
                        "INSERT INTO backup_history (operation, trigger_type, file_path, file_size_bytes, database_name, includes_attachments, status, message, performed_by, started_at, finished_at) " &
                        "VALUES ('Restore', 'Manual', @f, @sz, @db, 1, @st, @m, @by, @s, NOW()); SELECT LAST_INSERT_ID();", conn, tx)
                        cmd.Parameters.AddWithValue("@f", Clip(zipPath, 500))
                        cmd.Parameters.AddWithValue("@sz", If(File.Exists(zipPath), CObj(New FileInfo(zipPath).Length), DBNull.Value))
                        cmd.Parameters.AddWithValue("@db", dbName)
                        cmd.Parameters.AddWithValue("@st", If(ok, "Success", "Failed"))
                        cmd.Parameters.AddWithValue("@m", Clip(message, 1000))
                        cmd.Parameters.AddWithValue("@by", actor)
                        cmd.Parameters.AddWithValue("@s", started)
                        id_ = Convert.ToInt64(cmd.ExecuteScalar())
                    End Using
                    ' Written directly: the restoring administrator may not exist in the restored users table (user_id NULL then).
                    Using cmd As New MySqlCommand(
                        "INSERT INTO audit_log (user_id, username, action, table_name, record_id, old_values, new_values, description, machine_name) " &
                        "VALUES (@uid, @u, @a, @t, @rid, NULL, @new, @d, @m)", conn, tx)
                        cmd.Parameters.AddWithValue("@uid", actor)
                        cmd.Parameters.AddWithValue("@u", meName)
                        cmd.Parameters.AddWithValue("@a", AuditService.Actions.Restore)
                        cmd.Parameters.AddWithValue("@t", Table)
                        cmd.Parameters.AddWithValue("@rid", id_)
                        cmd.Parameters.AddWithValue("@new", AuditService.ToJson(AuditService.Values("file", Path.GetFileName(zipPath), "result", If(ok, "restored", "failed, rolled back"))))
                        cmd.Parameters.AddWithValue("@d", Clip(message, 500))
                        cmd.Parameters.AddWithValue("@m", Clip(Environment.MachineName, 100))
                        cmd.ExecuteNonQuery()
                    End Using
                    tx.Commit()
                End Using
            End Using
        Catch ex As MySqlException
            AppLog.Error("The restore could not be recorded in backup_history / audit_log.", ex)
        End Try
    End Sub

#End Region

#Region "Tools, manifest, files"

    Private Shared Function BinTool(cfg As BackupConfig, exe As String) As String
        Dim bin As String = If(cfg Is Nothing OrElse cfg.BinPath.Length = 0, "C:\xampp\mysql\bin", cfg.BinPath)
        Dim p As String = Path.Combine(bin, exe)
        If Not File.Exists(p) Then
            Throw New SettingsActionException($"{exe} was not found in {bin}. Set the MySQL tools folder in Settings > Backup & Restore (XAMPP: C:\xampp\mysql\bin).")
        End If
        Return p
    End Function

    ''' <summary>Server, port, user and password from App.config's connection string, without a database.</summary>
    Private Shared Function ServerConnectionString() As String
        Dim b As New MySqlConnectionStringBuilder(Db.ConnectionString) With {.Database = ""}
        Return b.ConnectionString
    End Function

    ''' <summary>
    ''' Runs mysqldump / mysql with the credentials in a temporary option file (deleted afterwards). stdinFile: a file to
    ''' feed to the tool's standard input (mysql restore), or Nothing. Throws with the tool's error text on failure.
    ''' </summary>
    Private Shared Sub RunTool(exe As String, args As String(), stdinFile As String)
        Dim b As New MySqlConnectionStringBuilder(Db.ConnectionString)
        Dim optionFile As String = Path.Combine(Path.GetTempPath(), "lensync_" & Guid.NewGuid().ToString("N") & ".cnf")
        Try
            Dim cnf As New StringBuilder("[client]" & vbLf)
            cnf.Append("host=").Append(b.Server).Append(vbLf)
            cnf.Append("port=").Append(b.Port.ToString(CultureInfo.InvariantCulture)).Append(vbLf)
            cnf.Append("user=").Append(b.UserID).Append(vbLf)
            If Not String.IsNullOrEmpty(b.Password) Then cnf.Append("password=""").Append(b.Password.Replace("\", "\\").Replace("""", "\""")).Append("""" & vbLf)
            File.WriteAllText(optionFile, cnf.ToString(), New UTF8Encoding(False))

            Dim psi As New ProcessStartInfo(exe) With {
                .UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardError = True,
                .RedirectStandardOutput = True, .RedirectStandardInput = stdinFile IsNot Nothing,
                .WorkingDirectory = Path.GetDirectoryName(exe)}
            ' --defaults-extra-file must come first.
            psi.Arguments = Quote("--defaults-extra-file=" & optionFile) & " " & String.Join(" ", args.Select(AddressOf Quote))
            Using p As Process = Process.Start(psi)
                Dim errTask = p.StandardError.ReadToEndAsync()
                Dim outTask = p.StandardOutput.ReadToEndAsync()
                If stdinFile IsNot Nothing Then
                    Try
                        Using fs As New FileStream(stdinFile, FileMode.Open, FileAccess.Read)
                            fs.CopyTo(p.StandardInput.BaseStream)
                        End Using
                        p.StandardInput.Close()
                    Catch ex As IOException
                        ' mysql stopped at an error and closed its input: report its own message below, not "pipe has been ended".
                        If Not p.WaitForExit(10000) OrElse p.ExitCode = 0 Then Throw
                    End Try
                End If
                If Not p.WaitForExit(CInt(ProcessTimeout.TotalMilliseconds)) Then
                    Try
                        p.Kill()
                    Catch ex As InvalidOperationException
                    End Try
                    Throw New SettingsActionException($"{Path.GetFileName(exe)} did not finish within {ProcessTimeout.TotalMinutes:0} minutes.")
                End If
                p.WaitForExit()
                Dim err As String = errTask.Result.Trim()
                If p.ExitCode <> 0 Then
                    Throw New SettingsActionException($"{Path.GetFileName(exe)} failed (exit code {p.ExitCode}): {Clip(err, 400)}")
                End If
                If err.Length > 0 Then AppLog.Warn($"{Path.GetFileName(exe)}: {Clip(err, 400)}")
            End Using
        Finally
            TryDelete(optionFile)
        End Try
    End Sub

    Private Shared Function Quote(arg As String) As String
        If arg.IndexOfAny({" "c, """"c, ControlChars.Tab}) < 0 Then Return arg
        Return """" & arg.Replace("""", "\""") & """"
    End Function

    ''' <summary>Rows per base table (exact COUNT(*)), triggers, routines and views of a database.</summary>
    Private Shared Function ReadDatabaseFacts(dbName As String) As Manifest
        Dim m As New Manifest()
        m.Values("product") = AppInfo.ProductName
        m.Values("app_version") = AppInfo.Version
        m.Values("database") = dbName
        m.Values("format") = "1"
        Using conn As New MySqlConnection(ServerConnectionString())
            conn.Open()
            Using cmd As New MySqlCommand("SELECT VERSION()", conn)
                m.Values("server_version") = Convert.ToString(cmd.ExecuteScalar())
            End Using
            m.Values("schema_version") = SchemaMigrations.Version(conn, dbName).ToString(CultureInfo.InvariantCulture)
            Dim tables As New List(Of String)
            Using cmd As New MySqlCommand("SELECT table_name FROM information_schema.tables WHERE table_schema = @db AND table_type = 'BASE TABLE' ORDER BY table_name", conn)
                cmd.Parameters.AddWithValue("@db", dbName)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        tables.Add(Convert.ToString(r(0)))
                    End While
                End Using
            End Using
            For Each t In tables
                ' Table names come from information_schema, quoted as identifiers.
                Using cmd As New MySqlCommand($"SELECT COUNT(*) FROM `{dbName.Replace("`", "``")}`.`{t.Replace("`", "``")}`", conn)
                    m.Rows(t) = Convert.ToInt64(cmd.ExecuteScalar())
                End Using
            Next
            For Each q In {Tuple.Create("triggers", "SELECT COUNT(*) FROM information_schema.triggers WHERE trigger_schema = @db"),
                           Tuple.Create("routines", "SELECT COUNT(*) FROM information_schema.routines WHERE routine_schema = @db"),
                           Tuple.Create("views", "SELECT COUNT(*) FROM information_schema.views WHERE table_schema = @db")}
                Using cmd As New MySqlCommand(q.Item2, conn)
                    cmd.Parameters.AddWithValue("@db", dbName)
                    m.Values(q.Item1) = Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture)
                End Using
            Next
        End Using
        Return m
    End Function

    ''' <summary>Files under the attachments folder, relative paths.</summary>
    Private Shared Function ListAttachments() As List(Of String)
        Dim root As String = AttachmentService.Root
        Dim list As New List(Of String)
        If Not Directory.Exists(root) Then Return list
        Dim full As String = Path.GetFullPath(root).TrimEnd("\"c) & "\"
        For Each f In Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            list.Add(Path.GetFullPath(f).Substring(full.Length))
        Next
        Return list
    End Function

    Private Shared Function NewWorkFolder() As String
        Dim p As String = Path.Combine(Path.GetTempPath(), "lensync_backup_" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(p)
        Return p
    End Function

    Private Shared Sub TryDelete(p As String)
        Try
            If File.Exists(p) Then File.Delete(p)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            AppLog.Warn($"Could not delete {p}: {ex.Message}")
        End Try
    End Sub

    Private Shared Sub TryDeleteFolder(p As String)
        Try
            If Directory.Exists(p) Then Directory.Delete(p, True)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            AppLog.Warn($"Could not delete {p}: {ex.Message}")
        End Try
    End Sub

    Private Shared Function Clip(text As String, max As Integer) As String
        If text Is Nothing Then Return ""
        Return If(text.Length <= max, text, text.Substring(0, max))
    End Function

    ''' <summary>manifest.txt: "key=value" lines; table row counts as "rows.table=N".</summary>
    Private NotInheritable Class Manifest
        Public ReadOnly Values As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Public ReadOnly Rows As New SortedDictionary(Of String, Long)(StringComparer.OrdinalIgnoreCase)

        Public Function Value(key As String, Optional fallback As String = "") As String
            Dim v As String = Nothing
            Return If(Values.TryGetValue(key, v), v, fallback)
        End Function

        Public Function SameRows(other As Manifest) As Boolean
            Return Rows.Count = other.Rows.Count AndAlso Rows.All(Function(kv) other.Rows.ContainsKey(kv.Key) AndAlso other.Rows(kv.Key) = kv.Value)
        End Function

        Public Function ToText() As String
            Dim sb As New StringBuilder("# LenSync backup manifest" & vbCrLf)
            For Each kv In Values
                sb.Append(kv.Key).Append("="c).Append(kv.Value).Append(vbCrLf)
            Next
            For Each kv In Rows
                sb.Append("rows.").Append(kv.Key).Append("="c).Append(kv.Value.ToString(CultureInfo.InvariantCulture)).Append(vbCrLf)
            Next
            Return sb.ToString()
        End Function

        Public Shared Function Parse(text As String) As Manifest
            Dim m As New Manifest()
            For Each line In text.Split({vbCrLf, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                If line.StartsWith("#", StringComparison.Ordinal) Then Continue For
                Dim i As Integer = line.IndexOf("="c)
                If i <= 0 Then Continue For
                Dim k As String = line.Substring(0, i).Trim(), v As String = line.Substring(i + 1).Trim()
                Dim n As Long
                If k.StartsWith("rows.", StringComparison.OrdinalIgnoreCase) AndAlso Long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, n) Then
                    m.Rows(k.Substring(5)) = n
                Else
                    m.Values(k) = v
                End If
            Next
            Return m
        End Function
    End Class

#End Region

End Class
