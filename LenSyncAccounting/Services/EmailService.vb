Imports System.Configuration
Imports System.Net
Imports System.Net.Mail

''' <summary>
''' Sends email (the forgot-password code) over SMTP with TLS (STARTTLS on port 587).
'''
''' Settings come from &lt;appSettings&gt;, which App.config loads from smtp.secret.config next to the exe
''' (copied there by the build when the file exists; the file is git-ignored, only
''' smtp.secret.config.example is committed). Keys: SmtpHost, SmtpPort, SmtpUser, SmtpFrom, SmtpPassword.
''' Phase 9 moves these into Settings (studio_settings).
'''
''' DEV MODE: when SmtpPassword is empty nothing is sent. The code is returned to the screen, written to
''' the log, and the login screen shows an "Email not configured" warning so this can't ship unnoticed.
''' </summary>
Public NotInheritable Class EmailService

    Private Sub New()
    End Sub

    Public Const SecretFileName As String = "smtp.secret.config"

    Private Shared Function Setting(key As String, fallback As String) As String
        Dim value As String = ConfigurationManager.AppSettings(key)
        Return If(String.IsNullOrWhiteSpace(value), fallback, value.Trim())
    End Function

    Public Shared ReadOnly Property Host As String
        Get
            Return Setting("SmtpHost", "smtp.gmail.com")
        End Get
    End Property

    Public Shared ReadOnly Property Port As Integer
        Get
            Dim p As Integer
            If Integer.TryParse(Setting("SmtpPort", "587"), p) AndAlso p > 0 AndAlso p <= 65535 Then Return p
            Return 587
        End Get
    End Property

    Public Shared ReadOnly Property UserName As String
        Get
            Return Setting("SmtpUser", "")
        End Get
    End Property

    Public Shared ReadOnly Property FromAddress As String
        Get
            Return Setting("SmtpFrom", UserName)
        End Get
    End Property

    Private Shared ReadOnly Property Password As String
        Get
            Dim pw As String = If(ConfigurationManager.AppSettings("SmtpPassword"), "")
            ' Google shows app passwords in groups ("abcd efgh ijkl mnop"); the spaces aren't part of it.
            If Host.EndsWith("gmail.com", StringComparison.OrdinalIgnoreCase) Then pw = pw.Replace(" ", "")
            Return pw.Trim()
        End Get
    End Property

    ''' <summary>True when an SMTP password is set, so codes are really emailed.</summary>
    Public Shared ReadOnly Property IsConfigured As Boolean
        Get
            Return Password.Length > 0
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
        "Fill in " & SecretFileName & " next to LenSync before a studio uses this copy."

    ''' <summary>Emails the 6-digit reset code. Ok = False with a readable message when sending fails.</summary>
    Public Shared Function SendResetCode(toEmail As String, toName As String, code As String,
                                         expiryMinutes As Integer, studioName As String) As ActionResult
        If IsDevMode Then Return ActionResult.Fail("Email is not configured.")
        If UserName.Length = 0 OrElse FromAddress.Length = 0 Then
            Return ActionResult.Fail($"Email is only partly set up: SmtpUser / SmtpFrom are empty in {SecretFileName}.")
        End If

        Dim studio As String = If(String.IsNullOrWhiteSpace(studioName), AppInfo.ProductName, studioName.Trim())
        Dim subject As String = $"Your {AppInfo.ProductName} password reset code"
        Dim plain As String =
            $"Hello {toName}," & vbCrLf & vbCrLf &
            $"Your {AppInfo.ProductName} password reset code is: {code}" & vbCrLf & vbCrLf &
            $"It expires in {expiryMinutes} minutes and works once. If you did not ask to reset your password, " &
            "ignore this email; your password stays the same." & vbCrLf & vbCrLf &
            $"{studio} · {AppInfo.ProductTitle}"
        Dim navy As String = ColorTranslator.ToHtml(UiTheme.Navy)
        Dim gold As String = ColorTranslator.ToHtml(UiTheme.Gold)
        Dim white As String = ColorTranslator.ToHtml(UiTheme.White)
        Dim text As String = ColorTranslator.ToHtml(UiTheme.TextPrimary)
        Dim muted As String = ColorTranslator.ToHtml(UiTheme.TextMuted)
        Dim html As String =
            $"<div style=""font-family:Segoe UI,Arial,sans-serif;color:{text};max-width:480px"">" &
            $"<div style=""background:{navy};color:{white};padding:16px 20px;border-bottom:3px solid {gold};font-size:18px;font-weight:bold"">" &
            WebUtility.HtmlEncode(AppInfo.ProductName) & "</div>" &
            "<div style=""padding:20px"">" &
            $"<p>Hello {WebUtility.HtmlEncode(toName)},</p>" &
            "<p>Your password reset code is:</p>" &
            $"<p style=""font-size:30px;font-weight:bold;letter-spacing:6px;color:{navy};margin:8px 0"">{code}</p>" &
            $"<p style=""color:{muted}"">It expires in {expiryMinutes} minutes and works once. If you did not ask to reset your password, " &
            "ignore this email; your password stays the same.</p>" &
            $"<p style=""color:{muted};font-size:12px"">{WebUtility.HtmlEncode(studio)} · {WebUtility.HtmlEncode(AppInfo.ProductTitle)}</p>" &
            "</div></div>"

        Try
            ' Gmail needs TLS 1.2; .NET Framework may not offer it by default on older Windows.
            ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol Or SecurityProtocolType.Tls12

            Using msg As New MailMessage()
                msg.From = New MailAddress(FromAddress, studio)
                msg.To.Add(New MailAddress(toEmail, toName))
                msg.Subject = subject
                msg.Body = plain
                msg.IsBodyHtml = False
                msg.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(html, Nothing, "text/html"))

                Using client As New SmtpClient(Host, Port)
                    client.EnableSsl = True
                    client.DeliveryMethod = SmtpDeliveryMethod.Network
                    client.UseDefaultCredentials = False
                    client.Credentials = New NetworkCredential(UserName, Password)
                    client.Timeout = 20000
                    client.Send(msg)
                End Using
            End Using
            AppLog.Info($"Reset code emailed to {Validators.MaskEmail(toEmail)}.")
            Return ActionResult.Success()

        Catch ex As SmtpException When ex.Message.IndexOf("Authentication", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                                       ex.StatusCode = SmtpStatusCode.ClientNotPermitted OrElse
                                       ex.StatusCode = SmtpStatusCode.MustIssueStartTlsFirst
            AppLog.Error("SMTP sign-in failed.", ex)
            Return ActionResult.Fail($"The email server refused the sign-in. Check SmtpUser and the app password in {SecretFileName}.")
        Catch ex As Exception
            AppLog.Error("Sending the reset code failed.", ex)
            Return ActionResult.Fail("The code could not be emailed. Check the internet connection and try again. (" & ex.Message & ")")
        End Try
    End Function

End Class
