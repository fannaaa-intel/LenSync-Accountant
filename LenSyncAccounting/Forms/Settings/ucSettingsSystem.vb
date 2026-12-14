Imports System.IO

''' <summary>
''' Settings > System Information: the database connection, the last backup, how email is sent, the attachments and
''' backup folders, the studio and the current date/time in the studio's format; then About (with the version) and
''' Help. It checks again by itself each time it is shown and every minute while it stays open, off the UI thread.
''' </summary>
Public Class ucSettingsSystem
    Inherits SettingsPanelBase

    Private ReadOnly fields As New DetailFieldColumns With {.BackColor = UiTheme.White}
    ''' <summary>Runs only while the section is visible.</summary>
    Private ReadOnly tmrRefresh As New Timer With {.Interval = 60000}
    Private ReadOnly ntc As New NoticeBar()
    Private _db As DbTestResult

    Public Sub New()
        Dim info As SettingsCard = AddCard("System information", "Checked when you open this page and every minute while it is open.")
        info.AddFull(fields, Function(w) fields.PreferredHeightFor(w), 10)
        info.AddNotice(ntc)
        AddHandler tmrRefresh.Tick, Sub(s, e) LoadData()

        Dim about As SettingsCard = AddCard("About " & AppInfo.ProductName, AppInfo.ProductTitle & " · version " & AppInfo.Version)
        about.AddHint(AppInfo.ProductName & " keeps the books of a photo studio: income from the Billing System, purchases from the " &
                      "Inventory System, operating expenses entered here, and the financial reports built from them. " &
                      "Any studio can use it: its name, logo and details come from Settings > General.")

        Dim help As SettingsCard = AddCard("Help", "Where to look first.")
        help.AddHint("• Can't connect to the database: start MySQL in the XAMPP Control Panel. This page checks again every minute." & vbCrLf &
                     "• Password-reset codes not arriving: Settings > Email, then Send test email." & vbCrLf &
                     "• Backups failing: Settings > Backup & Restore, check the MySQL tools folder (C:\xampp\mysql\bin for XAMPP)." & vbCrLf &
                     "• A month can't be changed: it is closed. Reopen it in Settings > Accounting Periods (with a reason)." & vbCrLf &
                     "• Who changed what: Settings > Audit Trail.")
    End Sub

    ''' <summary>The last database check (tests).</summary>
    Public ReadOnly Property DatabaseCheck As DbTestResult
        Get
            Return _db
        End Get
    End Property

    ''' <summary>Shown again after another section: check now, then every minute. Hidden: stop checking.</summary>
    Protected Overrides Sub OnVisibleChanged(e As EventArgs)
        MyBase.OnVisibleChanged(e)
        If tmrRefresh Is Nothing OrElse IsDisposed OrElse Disposing OrElse Not IsAllowed Then Return
        tmrRefresh.Enabled = Visible
        If Visible AndAlso Loaded Then LoadData()   ' the first load comes from OnLoad
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then tmrRefresh.Dispose()
        MyBase.Dispose(disposing)
    End Sub

    Public Overrides Async Sub LoadData()
        If IsBusy Then Return   ' the previous check is still waiting for the database
        Dim check As DbTestResult = Nothing
        Dim s As StudioSettings = Nothing
        Dim last As DateTime? = Nothing
        Dim email As String = ""
        Dim failure As String = Await Run(Sub()
                                              check = Db.TestConnection()
                                              If check.Success Then
                                                  s = SettingsRepository.GetAll()
                                                  last = BackupService.LastSuccessfulBackup()
                                                  EmailService.Invalidate()
                                                  email = EmailService.Describe()
                                              End If
                                          End Sub, quiet:=Loaded)
        If IsDisposed Then Return
        _db = check
        If failure IsNot Nothing Then Notify(ntc, MessageKind.Error, failure) Else HideNotice(ntc)
        If s IsNot Nothing Then
            s.Logo?.Dispose()
            s.Logo = Nothing
        End If

        Dim database As New List(Of DetailField) From {
            DetailField.Heading("Database")}
        If check Is Nothing Then
            database.Add(New DetailField("Status", "Not checked", UiTheme.Danger))
        Else
            database.Add(New DetailField("Server", If(check.ServerDisplay.Length = 0, "—", check.ServerDisplay)))
            database.Add(New DetailField("Database", If(check.DatabaseName.Length = 0, Db.DatabaseName, check.DatabaseName)))
            database.Add(New DetailField("Status", If(check.Success, "Connected", check.Message), If(check.Success, UiTheme.Success, UiTheme.Danger), wrap:=True))
        End If

        Dim backupFolder As String = If(s Is Nothing OrElse String.IsNullOrWhiteSpace(s.BackupFolder), BackupService.DefaultFolder, s.BackupFolder)
        Dim studio As New List(Of DetailField) From {
            DetailField.Heading("Studio"),
            New DetailField("Name", If(s Is Nothing OrElse s.StudioName.Length = 0, "—", s.StudioName)),
            New DetailField("Date / time", Formatters.StudioDateTime(DateTime.Now)),
            New DetailField("Logged in", If(Session.CurrentUser Is Nothing, "—", $"{Session.CurrentUser.FullName} ({Session.CurrentUser.Role})")),
            DetailField.Heading("Backups, email & files"),
            New DetailField("Last backup", If(last.HasValue, Formatters.StudioDateTime(last.Value), "never"), If(last.HasValue, Nothing, UiTheme.Danger)),
            New DetailField("Schedule", If(s Is Nothing, "—", If(s.BackupSchedule = "Off", "Off", $"{s.BackupSchedule} at {s.BackupTime:hh\:mm}"))),
            New DetailField("Backup folder", backupFolder, wrap:=True),
            New DetailField("Email", If(email.Length = 0, "—", email), If(email.Contains("DEV MODE"), UiTheme.Danger, Nothing), wrap:=True),
            New DetailField("Attachments", AttachmentService.Root, wrap:=True)}
        If Not Directory.Exists(backupFolder) Then studio.Add(New DetailField("", "The backup folder doesn't exist yet: it is created by the first backup.", UiTheme.TextMuted, wrap:=True))

        fields.SetColumns(New List(Of List(Of DetailField)) From {database, studio})
        MarkLoaded()
    End Sub

End Class
