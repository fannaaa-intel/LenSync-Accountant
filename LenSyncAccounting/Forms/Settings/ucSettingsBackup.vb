Imports System.Globalization
Imports System.IO

''' <summary>
''' Settings > Backup &amp; Restore: back up now (database + attachments in one .lensync file), restore from a file or from the
''' history (typed RESTORE, safety backup first, everyone logged out afterwards), the backup folder / schedule /
''' MySQL tools folder, and the history of backups and restores.
''' </summary>
Public Class ucSettingsBackup
    Inherits SettingsPanelBase

    Private ReadOnly lblLast As Label
    Private ReadOnly lblNext As Label
    Private ReadOnly btnBackup As RoundedButton = NewButton("Back up now", RoundedButtonStyle.Primary, Icons.Save)
    Private ReadOnly btnRestoreFile As RoundedButton = NewButton("Restore from file…", RoundedButtonStyle.Secondary, Icons.Upload)
    Private ReadOnly ntcNow As New NoticeBar()

    Private ReadOnly txtFolder As RoundedTextBox = NewBox(BackupService.DefaultFolder, 255)
    Private ReadOnly btnBrowseFolder As RoundedButton = NewButton("Browse…", RoundedButtonStyle.Secondary, Icons.Folder)
    Private ReadOnly cboSchedule As RoundedDropDown = NewDropDown(SettingsRules.Schedules)
    Private ReadOnly cboTime As RoundedDropDown = NewDropDown(TimeSlots())
    Private ReadOnly txtBin As RoundedTextBox = NewBox("C:\xampp\mysql\bin", 255)
    Private ReadOnly btnBrowseBin As RoundedButton = NewButton("Browse…", RoundedButtonStyle.Secondary, Icons.Folder)
    Private ReadOnly btnSave As RoundedButton = NewButton("Save changes", RoundedButtonStyle.Primary)
    Private ReadOnly ntcSettings As New NoticeBar()

    Private ReadOnly dgvHistory As New ThemedGrid()
    Private ReadOnly btnOpenFolder As RoundedButton = NewButton("Open folder", RoundedButtonStyle.Secondary, Icons.Folder)
    Private ReadOnly btnRestoreSelected As RoundedButton = NewButton("Restore selected", RoundedButtonStyle.Secondary, Icons.History)
    Private ReadOnly btnDelete As RoundedButton = NewButton("Delete selected", RoundedButtonStyle.Danger)
    Private ReadOnly ntcHistory As New NoticeBar()

    Private _settings As StudioSettings
    Private _history As New List(Of BackupRow)

    ''' <summary>Raised after a successful restore: frmMain logs everyone out.</summary>
    Public Event RestoreCompleted As EventHandler

    Public Sub New()
        Dim now As SettingsCard = AddCard("Back up now", "One .lensync file with all of LenSync's records and the attached receipts.")
        lblLast = now.AddHint("Last backup: …", 6)
        lblNext = now.AddHint("Next scheduled backup: …")
        now.AddNotice(ntcNow)
        now.AddButtons(False, btnBackup, btnRestoreFile)
        AddHandler btnBackup.Click, Sub(s, e) BackupNow()
        AddHandler btnRestoreFile.Click, Sub(s, e) RestoreFromFile()

        Dim cfg As SettingsCard = AddCard("Settings", "Where backups go and when LenSync takes one by itself (while the app is open).")
        cfg.AddFieldWithButton("Backup Folder", txtFolder, btnBrowseFolder)
        cfg.AddField("Schedule", cboSchedule)
        cfg.AddField("Time", cboTime)
        cfg.AddFieldWithButton("MySQL Tools Folder (mysqldump.exe, mysql.exe)", txtBin, btnBrowseBin)
        cfg.AddHint("Keep a copy of the backup folder off this PC too (USB drive or cloud folder). Scheduled backups run when the time has passed and LenSync is open on this PC.")
        cfg.AddNotice(ntcSettings)
        cfg.AddButtons(False, btnSave)
        AddHandler btnBrowseFolder.Click, Sub(s, e) BrowseInto(txtFolder, "Choose the folder for backups.")
        AddHandler btnBrowseBin.Click, Sub(s, e) BrowseInto(txtBin, "Choose the folder that holds mysqldump.exe and mysql.exe.")
        AddHandler btnSave.Click, Sub(s, e) SaveSettings()

        Dim hist As SettingsCard = AddCard("History", "Every backup and restore, newest first. Deleting removes the file; the row stays.")
        dgvHistory.EmptyText = "No backups yet."
        dgvHistory.BackgroundColor = UiTheme.White
        dgvHistory.AddColumn("date", "Date", 18, 130)
        dgvHistory.AddColumn("op", "Operation", 11, 80)
        dgvHistory.AddColumn("trigger", "Trigger", 11, 80)
        dgvHistory.AddColumn("file", "File", 28, 160)
        dgvHistory.AddColumn("size", "Size", 9, 70, rightAlign:=True)
        dgvHistory.AddColumn("by", "By", 13, 100)
        dgvHistory.AddColumn("status", "Status", 10, 80)
        hist.AddFull(dgvHistory, Function(w) dgvHistory.ColumnHeadersHeight + dgvHistory.RowTemplate.Height * Math.Max(2, Math.Min(8, dgvHistory.Rows.Count)) + UiHelper.Dpi(2), 10)
        hist.AddNotice(ntcHistory)
        hist.AddButtons(False, btnDelete, btnRestoreSelected, btnOpenFolder)
        AddHandler dgvHistory.SelectionChanged, Sub(s, e) UpdateButtons()
        AddHandler dgvHistory.CellPainting, AddressOf PaintStatusCell
        AddHandler dgvHistory.CellDoubleClick, Sub(s, e) If e.RowIndex >= 0 Then OpenFolder()
        AddHandler btnOpenFolder.Click, Sub(s, e) OpenFolder()
        AddHandler btnRestoreSelected.Click, Sub(s, e) RestoreSelected()
        AddHandler btnDelete.Click, Sub(s, e) DeleteSelected()
        UpdateButtons()
    End Sub

    ''' <summary>00:00, 00:30 … 23:30.</summary>
    Private Shared Function TimeSlots() As String()
        Return Enumerable.Range(0, 48).Select(Function(i) TimeSpan.FromMinutes(i * 30).ToString("hh\:mm", CultureInfo.InvariantCulture)).ToArray()
    End Function

    Public ReadOnly Property History As List(Of BackupRow)
        Get
            Return _history
        End Get
    End Property

    Private Function SelectedRow() As BackupRow
        Return If(dgvHistory.CurrentRow Is Nothing, Nothing, TryCast(dgvHistory.CurrentRow.Tag, BackupRow))
    End Function

    Private Sub UpdateButtons()
        Dim r As BackupRow = SelectedRow()
        Dim isFile As Boolean = r IsNot Nothing AndAlso r.Operation = "Backup" AndAlso r.FileExists
        btnRestoreSelected.Enabled = isFile AndAlso r.Status = "Success"
        btnDelete.Enabled = r IsNot Nothing AndAlso r.Operation = "Backup" AndAlso Not r.IsDeleted
    End Sub

#Region "Loading"

    Public Overrides Async Sub LoadData()
        Dim s As StudioSettings = Nothing
        Dim hist As List(Of BackupRow) = Nothing
        Dim last As DateTime? = Nothing
        Dim failure As String = Await Run(Sub()
                                              s = SettingsRepository.GetAll()
                                              hist = BackupService.ListHistory()
                                              last = BackupService.LastSuccessfulBackup()
                                          End Sub)
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcNow, MessageKind.Error, failure)
            MarkLoaded()
            Return
        End If
        s.Logo?.Dispose()
        s.Logo = Nothing
        _settings = s
        txtFolder.Text = s.BackupFolder
        cboSchedule.SelectedIndex = Math.Max(0, Array.IndexOf(SettingsRules.Schedules, s.BackupSchedule))
        cboTime.SelectedIndex = Math.Max(0, Math.Min(47, CInt(Math.Round(s.BackupTime.TotalMinutes / 30))))
        txtBin.Text = s.MysqlBinPath
        FillHistory(hist, last)
        MarkLoaded()
    End Sub

    Private Sub FillHistory(hist As List(Of BackupRow), last As DateTime?)
        _history = hist
        lblLast.Text = "Last backup: " & If(last.HasValue, Formatters.StudioDateTime(last.Value), "never")
        lblLast.ForeColor = If(last.HasValue AndAlso last.Value > DateTime.Now.AddDays(-8), UiTheme.TextMuted, UiTheme.Danger)
        Dim nextDue As DateTime? = If(_settings Is Nothing, Nothing,
                                      BackupService.NextDue(last, _settings.BackupSchedule, _settings.BackupTime, DateTime.Now))
        lblNext.Text = "Next scheduled backup: " & If(nextDue.HasValue, Formatters.StudioDateTime(nextDue.Value), "off (set a schedule below)") &
                       " · Folder: " & If(String.IsNullOrWhiteSpace(_settings?.BackupFolder), BackupService.DefaultFolder, _settings.BackupFolder)
        dgvHistory.Rows.Clear()
        For Each b In hist
            Dim size As String = If(b.FileSizeBytes.HasValue, SizeText(b.FileSizeBytes.Value), "—")
            Dim status As String = If(b.IsDeleted, "Deleted", b.Status)
            Dim i As Integer = dgvHistory.Rows.Add(Formatters.StudioDateTime(b.StartedAt), b.Operation, b.TriggerType,
                                                   Path.GetFileName(b.FilePath), size, If(b.PerformedByName.Length = 0, "—", b.PerformedByName), status)
            dgvHistory.Rows(i).Tag = b
            If b.Message.Length > 0 Then dgvHistory.Rows(i).Cells("status").ToolTipText = b.Message
            dgvHistory.Rows(i).Cells("file").ToolTipText = b.FilePath
        Next
        UpdateButtons()
        RelayoutCards()
    End Sub

    Friend Shared Function SizeText(bytes As Long) As String
        If bytes >= 1024L * 1024L Then Return (bytes / 1024.0 / 1024.0).ToString("#,##0.0", Formatters.Culture) & " MB"
        Return Math.Max(1L, (bytes + 1023L) \ 1024L).ToString("#,##0", Formatters.Culture) & " KB"
    End Function

    Private Async Sub ReloadHistory()
        Dim hist As List(Of BackupRow) = Nothing
        Dim last As DateTime? = Nothing
        Dim failure As String = Await Run(Sub()
                                              hist = BackupService.ListHistory()
                                              last = BackupService.LastSuccessfulBackup()
                                          End Sub)
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcHistory, MessageKind.Error, failure)
            Return
        End If
        FillHistory(hist, last)
    End Sub

    Private Sub PaintStatusCell(sender As Object, e As DataGridViewCellPaintingEventArgs)
        If e.RowIndex < 0 OrElse dgvHistory.Columns(e.ColumnIndex).Name <> "status" Then Return
        Dim text As String = Convert.ToString(e.Value)
        Dim colors As Tuple(Of Color, Color)
        Select Case text
            Case "Success" : colors = Tuple.Create(UiTheme.SuccessSoft, UiTheme.Success)
            Case "Failed" : colors = Tuple.Create(UiTheme.DangerSoft, UiTheme.Danger)
            Case "Running" : colors = Tuple.Create(UiTheme.LightGold, UiTheme.DarkGold)
            Case Else : colors = Tuple.Create(UiTheme.PageBackground, UiTheme.TextMuted)
        End Select
        ThemedGrid.PaintPillCell(e, text, colors.Item1, colors.Item2)
        e.Handled = True
    End Sub

#End Region

#Region "Backup and restore"

    Private Sub BackupNow()
        If IsBusy Then Return
        HideNotice(ntcNow)
        Dim result As BackupResult = Nothing
        Dim ex As Exception = frmBusy.Run(FindForm(), "Backing up the database and attachments…", Sub() result = BackupService.Backup())
        If IsDisposed Then Return
        If ex IsNot Nothing Then
            Notify(ntcNow, MessageKind.Error, FailureText(ex))
        ElseIf result.Ok Then
            Notify(ntcNow, MessageKind.Success, $"Backed up to {result.FilePath} ({SizeText(result.FileSizeBytes)}, {Formatters.Count(result.AttachmentFiles, "attachment", "attachments")}).")
        Else
            Notify(ntcNow, MessageKind.Error, result.Message)
        End If
        ReloadHistory()
    End Sub

    Private Shared Function FailureText(ex As Exception) As String
        If TypeOf ex Is ActionRefusedException Then Return ex.Message
        If TypeOf ex Is MySql.Data.MySqlClient.MySqlException Then Return Db.FriendlyMessage(DirectCast(ex, MySql.Data.MySqlClient.MySqlException))
        AppLog.Error("Backup & Restore failed.", ex)
        Return ex.Message
    End Function

    Private Sub RestoreFromFile()
        If IsBusy Then Return
        Dim start As String = If(String.IsNullOrWhiteSpace(_settings?.BackupFolder), BackupService.DefaultFolder, _settings.BackupFolder)
        Using dlg As New OpenFileDialog With {
            .Title = "Restore from a LenSync backup",
            .Filter = BackupService.DialogFilter,
            .InitialDirectory = If(Directory.Exists(start), start, ""),
            .CheckFileExists = True}
            If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return
            RestoreFile(dlg.FileName, ntcNow)
        End Using
    End Sub

    Private Sub RestoreSelected()
        Dim r As BackupRow = SelectedRow()
        If r Is Nothing OrElse Not r.FileExists Then Return
        RestoreFile(r.FilePath, ntcHistory)
    End Sub

    Private Sub RestoreFile(zipPath As String, notice As NoticeBar)
        HideNotice(notice)
        Dim info As Dictionary(Of String, String) = Nothing
        Dim ex As Exception = frmBusy.Run(FindForm(), "Reading the backup…", Sub() info = BackupService.ReadBackupInfo(zipPath))
        If ex IsNot Nothing Then
            Notify(notice, MessageKind.Error, FailureText(ex))
            Return
        End If
        Dim confirmation As String
        Using dlg As New frmRestoreBackup(Path.GetFileName(zipPath), info)
            If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return
            confirmation = dlg.Confirmation
        End Using
        Dim result As BackupResult = Nothing
        ex = frmBusy.Run(FindForm(), "Restoring the backup… Don't close LenSync.", Sub() result = BackupService.Restore(zipPath, confirmation))
        If IsDisposed Then Return
        If ex IsNot Nothing Then
            Notify(notice, MessageKind.Error, FailureText(ex))
            ReloadHistory()
            Return
        End If
        If Not result.Ok Then
            Notify(notice, MessageKind.Error, result.Message)
            ReloadHistory()
            Return
        End If
        frmMessage.ShowSuccess(FindForm(), "Backup restored",
                               result.Message & vbCrLf & vbCrLf & "Everyone must log in again now.")
        RaiseEvent RestoreCompleted(Me, EventArgs.Empty)
    End Sub

    Private Sub OpenFolder()
        Dim r As BackupRow = SelectedRow()
        Dim folder As String
        If r IsNot Nothing AndAlso r.FilePath.Length > 0 Then
            folder = Path.GetDirectoryName(r.FilePath)
        Else
            folder = If(String.IsNullOrWhiteSpace(_settings?.BackupFolder), BackupService.DefaultFolder, _settings.BackupFolder)
        End If
        If Not Directory.Exists(folder) Then
            Notify(ntcHistory, MessageKind.Warning, $"The folder {folder} doesn't exist (yet).")
            Return
        End If
        Try
            If r IsNot Nothing AndAlso r.FileExists Then
                Process.Start("explorer.exe", "/select,""" & r.FilePath & """")
            Else
                Process.Start("explorer.exe", """" & folder & """")
            End If
        Catch ex As Exception
            Notify(ntcHistory, MessageKind.Error, "Windows couldn't open the folder: " & ex.Message)
        End Try
    End Sub

    Private Async Sub DeleteSelected()
        Dim r As BackupRow = SelectedRow()
        If r Is Nothing OrElse IsBusy Then Return
        If Not frmMessage.Confirm(FindForm(), "Delete backup",
                                  $"Delete {Path.GetFileName(r.FilePath)} from {Formatters.StudioDateTime(r.StartedAt)}?" & vbCrLf &
                                  "The file is removed from the disk; it can't be restored afterwards.", "Delete", destructive:=True) Then Return
        HideNotice(ntcHistory)
        Dim id As Integer = r.Id
        Dim failure As String = Await Run(Sub() BackupService.DeleteBackup(id))
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcHistory, MessageKind.Error, failure)
        Else
            Notify(ntcHistory, MessageKind.Success, "Backup deleted.")
        End If
        ReloadHistory()
    End Sub

#End Region

#Region "Settings"

    Private Sub BrowseInto(box As RoundedTextBox, description As String)
        Using dlg As New FolderBrowserDialog With {.Description = description, .ShowNewFolderButton = True}
            If Directory.Exists(box.Text.Trim()) Then dlg.SelectedPath = box.Text.Trim()
            If dlg.ShowDialog(FindForm()) = DialogResult.OK Then box.Text = dlg.SelectedPath
        End Using
    End Sub

    Private Async Sub SaveSettings()
        If _settings Is Nothing OrElse IsBusy Then Return
        HideNotice(ntcSettings)
        Dim s As StudioSettings = _settings.CloneWithoutImage()
        s.BackupFolder = txtFolder.Text.Trim()
        s.BackupSchedule = If(cboSchedule.SelectedItem, "Off")
        s.BackupTime = TimeSpan.FromMinutes(Math.Max(0, cboTime.SelectedIndex) * 30)
        s.MysqlBinPath = txtBin.Text.Trim()
        Dim problem As String = SettingsRules.BackupProblem(s)
        If problem IsNot Nothing Then
            Notify(ntcSettings, MessageKind.Error, problem)
            Return
        End If
        Dim changed As Integer
        Dim failure As String = Await Run(Sub() changed = SettingsRepository.SaveBackupSettings(s))
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcSettings, MessageKind.Error, failure)
            Return
        End If
        Dim warn As String = If(File.Exists(Path.Combine(s.MysqlBinPath, "mysqldump.exe")), "",
                                " Note: mysqldump.exe isn't in that MySQL folder, so backups will fail until it is.")
        Notify(ntcSettings, If(warn.Length = 0, MessageKind.Success, MessageKind.Warning),
               If(changed = 0, "Nothing to save: no changes.", "Saved.") & warn)
        If changed > 0 Then RaiseSaved()
        _settings = s
        ReloadHistory()
    End Sub

#End Region

End Class
