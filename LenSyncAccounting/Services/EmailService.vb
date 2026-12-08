Imports System.Configuration
Imports System.Net
Imports System.Net.Mail

''' <summary>
''' Sends email (forgot-password codes, the Settings test email) over SMTP.
'''
''' Where the settings come from (Phase 9):
'''  1. Settings > Email (studio_settings: smtp_host, smtp_port, smtp_use_ssl, smtp_username, smtp_from_name,
'''     smtp_from_email and the app password encrypted with DPAPI in smtp_password_protected), when a password is stored there;
'''  2. otherwise smtp.secret.config next to the exe (App.config loads it into &lt;appSettings&gt;; git-ignored,
'''     only smtp.secret.config.example is committed). Keys: SmtpHost, SmtpPort, SmtpUser, SmtpFrom, SmtpPassword.
'''
''' DEV MODE: when neither has a password nothing is sent. The code is returned to the screen, written to the log,
''' and the login screen shows an "Email not configured" warning so this can't ship unnoticed.
''' The password is never logged or shown.
''' </summary>
Public NotInheritable Class EmailService

    Private Sub New()
    End Sub

    Public Const SecretFileName As String = "smtp.secret.config"

    ''' <summary>Where the active settings came from.</summary>
    Public Enum ConfigSource
        None
        Settings
        SecretFile
    End Enum

    Private Shared _cache As Resolved
    Private Shared _cacheAt As DateTime
    Private Shared ReadOnly CacheLock As New Object()

    Private NotInheritable Class Resolved
        Public Source As ConfigSource
        Public Host As String = "smtp.gmail.com"
        Public Port As Integer = 587
        Public UseSsl As Boolean = True
        Public UserName As String = ""
        Public Password As String = ""
        Public FromAddress As String = ""
        Public FromName As String = ""
    End Class

    ''' <summary>Forget the cached settings (Settings > Email calls it after saving).</summary>
    Public Shared Sub Invalidate()
        SyncLock CacheLock
            _cache = Nothing
        End SyncLock
    End Sub

    Private Shared Function Current() As Resolved
        SyncLock CacheLock
            If _cache IsNot Nothing AndAlso (DateTime.UtcNow - _cacheAt).TotalSeconds < 15 Then Return _cache
        End SyncLock
        Dim r As Resolved = Resolve()
        SyncLock CacheLock
            _cache = r
            _cacheAt = DateTime.UtcNow
        End SyncLock
        Return r
    End Function

    Private Shared Function Resolve() As Resolved
        Dim db As SmtpSettings = SettingsRepository.ReadSmtp()
        If db IsNot Nothing AndAlso db.Password.Length > 0 AndAlso db.Host.Trim().Length > 0 Then
            Return New Resolved With {
                .Source = ConfigSource.Settings, .Host = db.Host.Trim(), .Port = db.Port, .UseSsl = db.UseSsl,
                .UserName = db.UserName.Trim(), .Password = CleanPassword(db.Password, db.Host),
                .FromAddress = If(db.FromEmail.Trim().Length > 0, db.FromEmail.Trim(), db.UserName.Trim()),
                .FromName = If(db.FromName.Trim().Length > 0, db.FromName.Trim(), db.StudioName.Trim())}
        End If
        Dim host As String = Setting("SmtpHost", "smtp.gmail.com")
        Dim port As Integer
        If Not Integer.TryParse(Setting("SmtpPort", "587"), port) OrElse port <= 0 OrElse port > 65535 Then port = 587
        Dim user As String = Setting("SmtpUser", "")
        Dim pw As String = CleanPassword(If(ConfigurationManager.AppSettings("SmtpPassword"), ""), host)
        Return New Resolved With {
            .Source = If(pw.Length > 0, ConfigSource.SecretFile, ConfigSource.None), .Host = host, .Port = port, .UseSsl = True,
            .UserName = user, .Password = pw, .FromAddress = Setting("SmtpFrom", user),
            .FromName = If(db Is Nothing, "", db.StudioName.Trim())}
    End Function

    Private Shared Function Setting(key As String, fallback As String) As String
        Dim value As String = ConfigurationManager.AppSettings(key)
        Return If(String.IsNullOrWhiteSpace(value), fallback, value.Trim())
    End Function

    ''' <summary>Google shows app passwords in groups ("abcd efgh ijkl mnop"); the spaces aren't part of it.</summary>
    Private Shared Function CleanPassword(pw As String, host As String) As String
        pw = If(pw, "")
        If If(host, "").Trim().EndsWith("gmail.com", StringComparison.OrdinalIgnoreCase) Then pw = pw.Replace(" ", "")
        Return pw.Trim()
    End Function

    Public Shared ReadOnly Property Source As ConfigSource
        Get
            Return Current().Source
        End Get
    End Property

    Public Shared ReadOnly Property Host As String
        Get
            Return Current().Host
        End Get
    End Property

    Public Shared ReadOnly Property Port As Integer
        Get
            Return Current().Port
        End Get
    End Property

    Public Shared ReadOnly Property UserName As String
        Get
            Return Current().UserName
        End Get
    End Property

    Public Shared ReadOnly Property FromAddress As String
        Get
            Return Current().FromAddress
        End Get
    End Property

    ''' <summary>True when an SMTP password is set (Settings or the secret file), so codes are really emailed.</summary>
    Public Shared ReadOnly Property IsConfigured As Boolean
        Get
            Return Current().Password.Length > 0
        End Get
    End Property

    ''' <summary>Email is not configured: reset codes are shown on screen instead of emailed.</summary>
    Public Shared ReadOnly Property IsDevMode As Boolean
        Get
            Return Not IsConfigured
        End Get
    End Property

    Public Const DevModeWarning As String =
        "Email not configured (DEV MODE). Password-reset codes are shown on screen instead of emailed. " &
        "The administrator sets up email in Settings > Email before the studio uses this copy."

    ''' <summary>"Settings > Email (smtp.gmail.com:587)" / "smtp.secret.config (...)" / "not configured (DEV MODE)".</summary>
    Public Shared Function Describe() As String
        Dim c As Resolved = Current()
        Select Case c.Source
            Case ConfigSource.Settings : Return $"Settings > Email ({c.Host}:{c.Port})"
            Case ConfigSource.SecretFile : Return $"{SecretFileName} ({c.Host}:{c.Port})"
            Case Else : Return "not configured (DEV MODE)"
        End Select
    End Function

    ''' <summary>Emails the 6-digit reset code. Ok = False with a readable message when sending fails.</summary>
    Public Shared Function SendResetCode(toEmail As String, toName As String, code As String,
                                         expiryMinutes As Integer, studioName As String) As ActionResult
        Dim studio As String = If(String.IsNullOrWhiteSpace(studioName), AppInfo.ProductName, studioName.Trim())
        Dim subject As String = $"Your {AppInfo.ProductName} password reset code"
        Dim plain As String =
            $"Hello {toName}," & vbCrLf & vbCrLf &
            $"Your {AppInfo.ProductName} password reset code is: {code}" & vbCrLf & vbCrLf &
            $"It expires in {expiryMinutes} minutes and works once. If you did not ask to reset your password, " &
            "ignore this email; your password stays the same." & vbCrLf & vbCrLf &
            $"{studio} · {AppInfo.ProductTitle}"
        Dim body As String =
            $"<p>Hello {WebUtility.HtmlEncode(toName)},</p>" &
            "<p>Your password reset code is:</p>" &
            $"<p style=""font-size:30px;font-weight:bold;letter-spacing:6px;color:{ColorTranslator.ToHtml(UiTheme.Navy)};margin:8px 0"">{code}</p>" &
            $"<p style=""color:{ColorTranslator.ToHtml(UiTheme.TextMuted)}"">It expires in {expiryMinutes} minutes and works once. If you did not ask to reset your password, " &
            "ignore this email; your password stays the same.</p>"
        Dim result As ActionResult = Send(toEmail, toName, subject, plain, Html(body, studio), studio, "the reset code")
        If result.Ok Then AppLog.Info($"Reset code emailed to {Validators.MaskEmail(toEmail)}.")
        Return result
    End Function

    ''' <summary>Settings > Email "Send test email" (administrators only): a short message to toEmail with the current settings.</summary>
    Public Shared Function SendTestEmail(toEmail As String) As ActionResult
        SettingsGuard.RequireAdmin("send a test email")
        If Not Validators.IsValidEmail(toEmail) Then Return ActionResult.Fail("Enter a valid email address to send the test to.")
        Invalidate()
        Dim c As Resolved = Current()
        Dim studio As String = If(c.FromName.Length > 0, c.FromName, AppInfo.ProductName)
        Dim plain As String =
            $"This is a test email from {AppInfo.ProductName} ({studio})." & vbCrLf & vbCrLf &
            $"If you can read this, password-reset codes will reach your users. Sent through {c.Host}:{c.Port}."
        Dim body As String =
            $"<p>This is a test email from {WebUtility.HtmlEncode(AppInfo.ProductName)}.</p>" &
            $"<p>If you can read this, password-reset codes will reach your users. Sent through {WebUtility.HtmlEncode(c.Host)}:{c.Port}.</p>"
        Dim result As ActionResult = Send(toEmail, toEmail, $"{AppInfo.ProductName} test email", plain, Html(body, studio), studio, "the test email")
        AuditService.Log(AuditService.Actions.TestEmail, SettingsRules.Table, 1, Nothing,
                         AuditService.Values("to", Validators.MaskEmail(toEmail), "server", $"{c.Host}:{c.Port}", "source", c.Source.ToString(), "result", If(result.Ok, "sent", "failed")),
                         If(result.Ok, "Test email sent.", "Test email failed: " & result.Message))
        If result.Ok Then Return ActionResult.Success($"Test email sent to {toEmail}. Check the inbox (and the spam folder).")
        Return result
    End Function

    Private Shared Function Html(body As String, studio As String) As String
        Return $"<div style=""font-family:Segoe UI,Arial,sans-serif;color:{ColorTranslator.ToHtml(UiTheme.TextPrimary)};max-width:480px"">" &
               $"<div style=""background:{ColorTranslator.ToHtml(UiTheme.Navy)};color:{ColorTranslator.ToHtml(UiTheme.White)};padding:16px 20px;border-bottom:3px solid {ColorTranslator.ToHtml(UiTheme.Gold)};font-size:18px;font-weight:bold"">" &
               WebUtility.HtmlEncode(AppInfo.ProductName) & "</div>" &
               "<div style=""padding:20px"">" & body &
               $"<p style=""color:{ColorTranslator.ToHtml(UiTheme.TextMuted)};font-size:12px"">{WebUtility.HtmlEncode(studio)} · {WebUtility.HtmlEncode(AppInfo.ProductTitle)}</p>" &
               "</div></div>"
    End Function

    Private Shared Function Send(toEmail As String, toName As String, subject As String, plain As String, html As String,
                                 studio As String, what As String) As ActionResult
        Dim c As Resolved = Current()
        If c.Password.Length = 0 Then Return ActionResult.Fail("Email is not configured: enter the SMTP settings and app password in Settings > Email.")
        Dim where As String = If(c.Source = ConfigSource.Settings, "Settings > Email", SecretFileName)
        If c.UserName.Length = 0 OrElse c.FromAddress.Length = 0 Then
            Return ActionResult.Fail($"Email is only partly set up: the user name / sender address is empty in {where}.")
        End If
        Try
            ' Gmail needs TLS 1.2; .NET Framework may not offer it by default on older Windows.
            ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol Or SecurityProtocolType.Tls12
            Using msg As New MailMessage()
                msg.From = New MailAddress(c.FromAddress, If(c.FromName.Length > 0, c.FromName, studio))
                msg.To.Add(New MailAddress(toEmail, toName))
                msg.Subject = subject
                msg.Body = plain
                msg.IsBodyHtml = False
                msg.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(html, Nothing, "text/html"))
                Using client As New SmtpClient(c.Host, c.Port)
                    client.EnableSsl = c.UseSsl
                    client.DeliveryMethod = SmtpDeliveryMethod.Network
                    client.UseDefaultCredentials = False
                    client.Credentials = New NetworkCredential(c.UserName, c.Password)
                    client.Timeout = 20000
                    client.Send(msg)
                End Using
            End Using
            Return ActionResult.Success()

        Catch ex As SmtpException When ex.Message.IndexOf("Authentication", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                                       ex.StatusCode = SmtpStatusCode.ClientNotPermitted OrElse
                                       ex.StatusCode = SmtpStatusCode.MustIssueStartTlsFirst
            AppLog.Error("SMTP sign-in failed.", ex)
            Return ActionResult.Fail($"The email server refused the sign-in. Check the user name, the app password and TLS in {where}.")
        Catch ex As Exception
            AppLog.Error($"Sending {what} failed.", ex)
            Return ActionResult.Fail($"Could not send {what}. Check the internet connection and the server / port, then try again. (" & ex.Message & ")")
        End Try
    End Function

End Class
