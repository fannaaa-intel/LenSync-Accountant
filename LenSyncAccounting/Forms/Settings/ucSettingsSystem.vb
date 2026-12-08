Imports System.IO

''' <summary>
''' Settings > System Info: the LenSync version, .NET, the database connection, the last backup, how email is sent,
''' the attachments and backup folders, the studio and the current date/time in the studio's format; then About
''' and Help. Refresh re-checks everything.
''' </summary>
Public Class ucSettingsSystem
    Inherits SettingsPanelBase

    Private ReadOnly fields As New DetailFieldColumns With {.BackColor = UiTheme.White}
    Private ReadOnly btnRefresh As RoundedButton = NewButton("Refresh", RoundedButtonStyle.Secondary, Icons.Refresh)
    Private ReadOnly ntc As New NoticeBar()
    Private _db As DbTestResult

    Public Sub New()
        Dim info As SettingsCard = AddCard("System information", "What this copy of LenSync runs on. Useful when asking for help.")
        info.AddFull(fields, Function(w) fields.PreferredHeightFor(w), 10)
        info.AddNotice(ntc)
        info.AddButtons(False, btnRefresh)
        AddHandler btnRefresh.Click, Sub(s, e) LoadData()

        Dim about As SettingsCard = AddCard("About " & AppInfo.ProductName, AppInfo.ProductTitle & " · version " & AppInfo.Version)
        about.AddHint(AppInfo.ProductName & " keeps the books of a photo studio: income from the Billing System, purchases from the " &
                      "Inventory System, operating expenses entered here, and the financial reports built from them. " &
                      "Any studio can use it: its name, logo and details come from Settings > General.")

        Dim help As SettingsCard = AddCard("Help", "Where to look first.")
        help.AddHint("• Can't connect to the database: start MySQL in the XAMPP Control Panel, then click Refresh." & vbCrLf &
                     "• Password-reset codes not arriving: Settings > Email, then Send test email." & vbCrLf &
                     "• Backups failing: Settings > Backup & Restore, check the MySQL tools folder (C:\xampp\mysql\bin for XAMPP)." & vbCrLf &
                     "• A month can't be changed: it is closed. Reopen it in Settings > Accounting (with a reason)." & vbCrLf &
                     "• Who changed what: Settings > Audit Trail.")
    End Sub

    ''' <summary>
    ''' The Windows edition, release and build from the registry, e.g. "Windows 11 Pro 24H2 (build 26200)".
    ''' Environment.OSVersion reports Windows 8 (6.2) to apps without a compatibility manifest, and the registry's
    ''' ProductName still says "Windows 10" on Windows 11, so builds from 22000 up are relabelled.
    ''' </summary>
    Friend Shared Function WindowsVersion() As String
        Try
            Using key As Microsoft.Win32.RegistryKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey("SOFTWARE\Microsoft\Windows NT\CurrentVersion")
                If key Is Nothing Then Return Environment.OSVersion.VersionString
                Dim product As String = CStr(If(key.GetValue("ProductName"), "Windows"))
                Dim release As String = CStr(If(key.GetValue("DisplayVersion"), If(key.GetValue("ReleaseId"), "")))
                Dim buildText As String = CStr(If(key.GetValue("CurrentBuild"), ""))
                Dim build As Integer
                If Integer.TryParse(buildText, build) AndAlso build >= 22000 Then product = product.Replace("Windows 10", "Windows 11")
                Dim text As String = product
                If release.Length > 0 Then text &= " " & release
                If buildText.Length > 0 Then text &= $" (build {buildText})"
                Return text
            End Using
        Catch ex As Exception
            Return Environment.OSVersion.VersionString
        End Try
    End Function
    ''' <summary>The last database check (tests).</summary>
    Public ReadOnly Property DatabaseCheck As DbTestResult
        Get
            Return _db
        End Get
    End Property

    Public Overrides Async Sub LoadData()
        HideNotice(ntc)
        btnRefresh.Spinning = True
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
                                          End Sub)
        If IsDisposed Then Return
        btnRefresh.Spinning = False
        _db = check
        If failure IsNot Nothing Then Notify(ntc, MessageKind.Error, failure)
        If s IsNot Nothing Then
            s.Logo?.Dispose()
            s.Logo = Nothing
        End If

        Dim app As New List(Of DetailField) From {
            DetailField.Heading("Application"),
            New DetailField("Product", AppInfo.ProductTitle),
            New DetailField("Version", AppInfo.Version),
            New DetailField(".NET", Environment.Version.ToString() & If(Environment.Is64BitProcess, " (64-bit)", " (32-bit)")),
            New DetailField("Windows", WindowsVersion()),
            New DetailField("Computer", Environment.MachineName),
            DetailField.Heading("Database")}
        If check Is Nothing Then
            app.Add(New DetailField("Status", "Not checked", UiTheme.Danger))
        Else
            app.Add(New DetailField("Server", If(check.ServerDisplay.Length = 0, "—", check.ServerDisplay)))
            app.Add(New DetailField("Database", If(check.DatabaseName.Length = 0, Db.DatabaseName, check.DatabaseName)))
            app.Add(New DetailField("Version", If(check.ServerVersion.Length = 0, "—", check.ServerVersion)))
            app.Add(New DetailField("Status", If(check.Success, "Connected", check.Message), If(check.Success, UiTheme.Success, UiTheme.Danger), wrap:=True))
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

        fields.SetColumns(New List(Of List(Of DetailField)) From {app, studio})
        MarkLoaded()
    End Sub

End Class
