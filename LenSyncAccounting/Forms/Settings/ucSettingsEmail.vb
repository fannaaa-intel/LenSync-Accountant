Imports System.Globalization

''' <summary>
''' Settings > Email (SMTP): the server that sends password-reset codes. The app password is stored encrypted
''' (Windows DPAPI, this PC) and is never shown again: leave the box empty to keep it. "Send test email" checks it.
''' smtp.secret.config stays as a fallback only; with no password anywhere LenSync is in DEV MODE.
''' </summary>
Public Class ucSettingsEmail
    Inherits SettingsPanelBase

    Private ReadOnly txtHost As RoundedTextBox = NewBox("smtp.gmail.com", 150)
    Private ReadOnly txtPort As RoundedTextBox = NewBox("587", 5)
    Private ReadOnly tglSsl As New ToggleSwitch With {.Text = "Use TLS (STARTTLS)"}
    Private ReadOnly txtUser As RoundedTextBox = NewBox("studio@gmail.com", 150)
    Private ReadOnly txtPassword As RoundedTextBox = NewBox("App password", 200)
    Private ReadOnly chkRemove As New ToggleSwitch With {.Text = "Remove the stored password (switch email off)"}
    Private ReadOnly txtFromName As RoundedTextBox = NewBox("Studio name (optional)", 150)
    Private ReadOnly txtFromEmail As RoundedTextBox = NewBox("Same as the user name (optional)", 150)
    Private ReadOnly lblStatus As Label
    Private ReadOnly btnSave As RoundedButton = NewButton("Save changes", RoundedButtonStyle.Primary)
    Private ReadOnly ntc As New NoticeBar()
    Private ReadOnly txtTestTo As RoundedTextBox = NewBox("Send the test to…", 150)
    Private ReadOnly btnTest As RoundedButton = NewButton("Send test email", RoundedButtonStyle.Secondary, Icons.Mail)
    Private ReadOnly ntcTest As New NoticeBar()
    Private _settings As StudioSettings

    Public Sub New()
        Dim server As SettingsCard = AddCard("Email server (SMTP)", "Used to email password-reset codes. Gmail: turn on 2-Step Verification and create an App password.")
        lblStatus = server.AddHint("")
        server.AddField("SMTP Server", txtHost)
        server.AddField("Port", txtPort)
        server.AddToggle(tglSsl, "Port 587 with TLS for Gmail and most providers.")
        server.AddField("User Name", txtUser)
        server.AddField("App Password", txtPassword)
        txtPassword.UseSystemPasswordChar = True
        txtPassword.ShowPasswordToggle = True
        server.AddToggle(chkRemove, Nothing)
        server.AddField("Sender Name", txtFromName)
        server.AddField("Sender Email", txtFromEmail)
        server.AddHint("The password is encrypted with Windows (DPAPI) for this PC and never shown, logged or exported. After restoring a backup on another PC, type it again.")
        server.AddNotice(ntc)
        server.AddButtons(False, btnSave)
        AddHandler btnSave.Click, Sub(s, e) Save()
        AddHandler chkRemove.CheckedChanged, Sub(s, e) txtPassword.Enabled = Not chkRemove.Checked

        Dim test As SettingsCard = AddCard("Test", "Sends a short message with the saved settings. Save first.")
        test.AddField("Send To", txtTestTo)
        test.AddNotice(ntcTest)
        test.AddButtons(False, btnTest)
        AddHandler btnTest.Click, Sub(s, e) SendTest()
    End Sub

    Public Overrides Async Sub LoadData()
        Dim s As StudioSettings = Nothing
        Dim source As String = ""
        Dim failure As String = Await Run(Sub()
                                              s = SettingsRepository.GetAll()
                                              EmailService.Invalidate()
                                              source = EmailService.Describe()
                                          End Sub)
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntc, MessageKind.Error, failure)
            MarkLoaded()
            Return
        End If
        s.Logo?.Dispose()
        s.Logo = Nothing
        _settings = s
        txtHost.Text = s.SmtpHost
        txtPort.Text = s.SmtpPort.ToString(CultureInfo.InvariantCulture)
        tglSsl.Checked = s.SmtpUseSsl
        txtUser.Text = s.SmtpUsername
        txtPassword.Clear()
        txtPassword.PlaceholderText = If(s.SmtpPasswordSet, "•••••••• stored (leave empty to keep it)", "App password")
        chkRemove.Checked = False
        chkRemove.Visible = s.SmtpPasswordSet
        RelayoutCards()   ' the hidden toggle takes no room
        txtFromName.Text = s.SmtpFromName
        txtFromEmail.Text = s.SmtpFromEmail
        If txtTestTo.Text.Length = 0 AndAlso Session.IsLoggedIn Then txtTestTo.Text = Session.CurrentUser.Email
        lblStatus.Text = "Email is sent using: " & source & "."
        lblStatus.ForeColor = If(source.Contains("DEV MODE"), UiTheme.Danger, UiTheme.Success)
        MarkLoaded()
    End Sub

    Private Async Sub Save()
        If _settings Is Nothing OrElse IsBusy Then Return
        HideNotice(ntc)
        txtPort.HasError = False
        Dim s As StudioSettings = _settings.CloneWithoutImage()
        s.SmtpHost = txtHost.Text.Trim()
        Dim port As Integer
        If Not Integer.TryParse(txtPort.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, port) Then
            txtPort.HasError = True
            Notify(ntc, MessageKind.Error, "Enter the port as a number, e.g. 587.")
            Return
        End If
        s.SmtpPort = port
        s.SmtpUseSsl = tglSsl.Checked
        s.SmtpUsername = txtUser.Text.Trim()
        s.SmtpFromName = txtFromName.Text.Trim()
        s.SmtpFromEmail = txtFromEmail.Text.Trim()
        Dim newPassword As String = If(chkRemove.Checked, "", If(txtPassword.Text.Length = 0, Nothing, txtPassword.Text))
        Dim problem As String = SettingsRules.EmailProblem(s, newPassword)
        If problem IsNot Nothing Then
            Notify(ntc, MessageKind.Error, problem)
            Return
        End If
        Dim changed As Integer
        Dim failure As String = Await Run(Sub()
                                              changed = SettingsRepository.SaveEmail(s, newPassword)
                                              EmailService.Invalidate()
                                          End Sub)
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntc, MessageKind.Error, failure)
            Return
        End If
        Notify(ntc, MessageKind.Success, If(changed = 0, "Nothing to save: no changes.", "Saved. Send a test email to check it."))
        RaiseSaved()
        LoadData()
    End Sub

    Private Async Sub SendTest()
        If IsBusy Then Return
        HideNotice(ntcTest)
        Dim toAddress As String = txtTestTo.Text.Trim()
        Dim result As ActionResult = Nothing
        btnTest.Spinning = True
        Dim failure As String = Await Run(Sub() result = EmailService.SendTestEmail(toAddress))
        If IsDisposed Then Return
        btnTest.Spinning = False
        If failure IsNot Nothing Then
            Notify(ntcTest, MessageKind.Error, failure)
        Else
            Notify(ntcTest, If(result.Ok, MessageKind.Success, MessageKind.Error), result.Message)
        End If
    End Sub

End Class
