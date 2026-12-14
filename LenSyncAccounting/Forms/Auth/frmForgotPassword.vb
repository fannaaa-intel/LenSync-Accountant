''' <summary>
''' Forgot password in three steps (SPEC):
'''   1 Account: username or email → "Verify account" checks it exists → "Send code".
'''   2 Verify:  6-digit code sent by email (10-minute expiry, single use), "Resend code".
'''   3 Reset:   new password + confirm, show/hide, strength meter → "Reset password".
''' In DEV MODE (email not configured) the code is shown in a message box and in the dialog instead.
''' OK = password changed; ResetUsername holds the account's username for the login screen.
''' </summary>
Public Class frmForgotPassword
    Inherits frmCardDialog

    Private Enum ResetStep
        Account = 0
        Verify = 1
        Reset = 2
    End Enum

    Private ReadOnly stpSteps As New StepIndicator()

    ' Step 1
    Private ReadOnly txtAccount As RoundedTextBox = NewInput("Your username or email address", 150)
    Private lblAccount As Label

    ' Step 2
    Private ReadOnly lblCodeInfo As New Label()
    Private ReadOnly txtCode As RoundedTextBox = NewInput("000000", 6)
    Private lblCode As Label
    Private ReadOnly lblExpiry As New Label()
    Private ReadOnly btnResend As New RoundedButton()
    Private pnlCodeFooter As Panel

    ' Step 3
    Private ReadOnly txtNewPassword As RoundedTextBox = NewInput("New password", PasswordPolicy.MaxLength, password:=True)
    Private ReadOnly txtConfirmPassword As RoundedTextBox = NewInput("Type it again", PasswordPolicy.MaxLength, password:=True)
    Private lblNewPassword As Label
    Private lblConfirmPassword As Label
    Private ReadOnly chkShowPassword As CheckBox = NewCheckBox("Show password")
    Private pnlShowPassword As Panel
    Private ReadOnly mtrStrength As New PasswordStrengthMeter()

    Private ReadOnly tmrClock As New Timer With {.Interval = 1000}

    Private _step As ResetStep = ResetStep.Account
    Private _accountVerified As Boolean
    Private _userId As Integer
    Private _username As String = ""
    Private _maskedEmail As String = ""
    Private _resetId As Integer
    Private _codeDeadline As DateTime
    Private _resendAllowedAt As DateTime
    Private _devMode As Boolean
    Private _devCode As String = ""

    Public Property ResetUsername As String = ""

    Public Sub New(prefill As String, policy As PasswordPolicy)
        Text = AppInfo.ProductName & " — Forgot password"
        mtrStrength.Policy = policy
        stpSteps.Steps = {"Account", "Verify", "Reset"}

        lblCodeInfo.Font = UiTheme.FontBody
        lblCodeInfo.ForeColor = UiTheme.TextPrimary
        lblCodeInfo.AutoSize = False
        lblExpiry.Font = UiTheme.FontSmall
        lblExpiry.ForeColor = UiTheme.TextMuted
        lblExpiry.AutoSize = True
        btnResend.ButtonStyle = RoundedButtonStyle.Ghost
        btnResend.Text = "Resend code"
        btnResend.Size = New Size(UiHelper.Dpi(150), UiHelper.Dpi(32))
        txtCode.TextAlign = HorizontalAlignment.Center
        txtCode.Font = UiTheme.FontHeading

        AddRow(stpSteps, 18, Function(w) stpSteps.PreferredRowHeight)
        ' Step 1
        lblAccount = AddField("Username or email address", txtAccount, 6)
        ' Step 2
        AddRow(lblCodeInfo, 12, Function(w) TextRenderer.MeasureText(If(lblCodeInfo.Text, ""), lblCodeInfo.Font, New Size(w, 0),
                                                                     TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix).Height + UiHelper.Dpi(2))
        lblCode = AddField("6-digit code", txtCode, 4)
        pnlCodeFooter = AddPair(lblExpiry, btnResend, 6)
        ' Step 3
        lblNewPassword = AddField("New password", txtNewPassword, 10)
        lblConfirmPassword = AddField("Confirm new password", txtConfirmPassword, 6)
        pnlShowPassword = AddPair(chkShowPassword, Nothing, 6)
        AddRow(mtrStrength, 8, Function(w) mtrStrength.PreferredHeightFor(w))

        txtAccount.Text = If(prefill, "").Trim()

        AddHandler txtAccount.TextChanged, Sub(s, e) OnAccountEdited()
        AddHandler txtCode.KeyPress, AddressOf DigitsOnly
        AddHandler txtCode.TextChanged, AddressOf OnCodeChanged
        AddHandler btnResend.Click, Sub(s, e) If Not IsBusy Then SendCode(isResend:=True)
        AddHandler txtNewPassword.TextChanged, Sub(s, e) mtrStrength.Evaluate(txtNewPassword.Text, _username)
        AddHandler chkShowPassword.CheckedChanged,
            Sub(s, e)
                txtNewPassword.UseSystemPasswordChar = Not chkShowPassword.Checked
                txtConfirmPassword.UseSystemPasswordChar = Not chkShowPassword.Checked
            End Sub
        AddHandler tmrClock.Tick, Sub(s, e) UpdateClock()

        ShowStep(ResetStep.Account)
        TrackInputs(txtAccount, txtCode, txtNewPassword, txtConfirmPassword)
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        txtAccount.Focus()
        txtAccount.SelectAll()
    End Sub

#Region "Steps"

    Private Sub ShowStep(target As ResetStep)
        _step = target
        stpSteps.CurrentStep = CInt(target)
        HideNotice()
        MarkErrors()

        Dim step1 As Control() = {lblAccount, txtAccount}
        Dim step2 As Control() = {lblCodeInfo, lblCode, txtCode, pnlCodeFooter}
        Dim step3 As Control() = {lblNewPassword, txtNewPassword, lblConfirmPassword, txtConfirmPassword, pnlShowPassword, mtrStrength}
        For Each c In step1 : SetRowVisible(c, target = ResetStep.Account) : Next
        For Each c In step2 : SetRowVisible(c, target = ResetStep.Verify) : Next
        For Each c In step3 : SetRowVisible(c, target = ResetStep.Reset) : Next

        Select Case target
            Case ResetStep.Account
                SetHeader("Step 1 of 3", "Forgot password",
                          "Enter your username or the email address on your account. We'll email you a 6-digit code.")
                SetButtons(If(_accountVerified, "Send code", "Verify account"), "Back to login")
                tmrClock.Stop()
                If _accountVerified Then ShowAccountFound()
                txtAccount.Focus()
            Case ResetStep.Verify
                SetHeader("Step 2 of 3", "Check your email", Nothing)
                lblCodeInfo.Text = $"We sent a 6-digit code to {_maskedEmail}. Enter it below."
                SetButtons("Verify code", "Back")
                txtCode.Text = ""
                RelayoutCard()
                If _devMode Then ShowDevCodeNotice()
                UpdateClock()
                tmrClock.Start()
                txtCode.Focus()
            Case ResetStep.Reset
                SetHeader("Step 3 of 3", "Choose a new password", "Pick a strong password that only you know.")
                SetButtons("Reset password", "Cancel")
                tmrClock.Stop()
                txtNewPassword.Text = ""
                txtConfirmPassword.Text = ""
                mtrStrength.Evaluate("", _username)
                txtNewPassword.Focus()
        End Select
    End Sub

    Protected Overrides Sub OnPrimaryClick()
        Select Case _step
            Case ResetStep.Account
                If _accountVerified Then SendCode(isResend:=False) Else VerifyAccount()
            Case ResetStep.Verify
                VerifyCode()
            Case ResetStep.Reset
                SaveNewPassword()
        End Select
    End Sub

    Protected Overrides Sub OnSecondaryClick()
        If _step = ResetStep.Verify Then
            ShowStep(ResetStep.Account)
        Else
            MyBase.OnSecondaryClick()
        End If
    End Sub

#End Region

#Region "Step 1: account"

    Private Sub OnAccountEdited()
        If Not _accountVerified Then Return
        ' A different account was typed: check it again before sending anything.
        _accountVerified = False
        _userId = 0
        SetButtons("Verify account", "Back to login")
        HideNotice()
    End Sub

    Private Async Sub VerifyAccount()
        HideNotice()
        Dim text As String = txtAccount.Text.Trim()
        If text.Length = 0 Then
            MarkErrors(txtAccount)
            ShowNotice(MessageKind.Error, "Enter your username or email address.")
            Return
        End If

        SetBusy(True, "Checking…")
        Dim result As ResetAccountResult
        Try
            result = Await Task.Run(Function() AuthService.FindAccountForReset(text))
        Catch ex As Exception
            result = New ResetAccountResult With {.Message = ErrorText(ex)}
        End Try
        If IsDisposed Then Return
        SetBusy(False)

        If Not result.Ok Then
            MarkErrors(txtAccount)
            ShowNotice(MessageKind.Error, result.Message)
            Return
        End If
        MarkErrors()
        _accountVerified = True
        _userId = result.UserId
        _username = result.Username
        _maskedEmail = result.MaskedEmail
        SetButtons("Send code", "Back to login")
        ShowAccountFound()
    End Sub

    Private Sub ShowAccountFound()
        If EmailService.IsDevMode Then
            ShowNotice(MessageKind.Warning,
                $"Account found: {_username}. Email is not configured (DEV MODE), so the code will be shown on screen instead of sent to {_maskedEmail}.")
        Else
            ShowNotice(MessageKind.Success, $"Account found: {_username}. We'll send the code to {_maskedEmail}.")
        End If
    End Sub

    ''' <summary>Sends a code (step 1 → 2) or a new one (Resend on step 2).</summary>
    Private Async Sub SendCode(isResend As Boolean)
        HideNotice()
        SetBusy(True, If(isResend, Nothing, "Sending…"))
        btnResend.Enabled = False
        Dim uid As Integer = _userId
        Dim result As SendCodeResult
        Try
            result = Await Task.Run(Function() AuthService.SendResetCode(uid))
        Catch ex As Exception
            result = New SendCodeResult With {.Message = ErrorText(ex)}
        End Try
        If IsDisposed Then Return
        SetBusy(False)

        If Not result.Ok Then
            If result.RetryAfterSeconds > 0 Then _resendAllowedAt = DateTime.Now.AddSeconds(result.RetryAfterSeconds)
            UpdateClock()
            ShowNotice(MessageKind.Error, result.Message)
            Return
        End If

        _codeDeadline = DateTime.Now.AddSeconds(result.ExpiresInSeconds)
        _resendAllowedAt = DateTime.Now.AddSeconds(AuthService.ResendCooldownSeconds)
        _devMode = result.DevMode
        _devCode = result.DevCode

        If _step <> ResetStep.Verify Then
            ShowStep(ResetStep.Verify)
        Else
            txtCode.Text = ""
            txtCode.Focus()
            UpdateClock()
            If _devMode Then
                ShowDevCodeNotice()
            Else
                ShowNotice(MessageKind.Success, "A new code is on its way. Earlier codes no longer work.")
            End If
        End If

        If _devMode Then
            frmMessage.ShowWarning(Me, "Email not configured — DEV MODE",
                $"Email is not configured, so the code was NOT emailed." & vbCrLf & vbCrLf &
                $"Your code is:  {_devCode}" & vbCrLf & vbCrLf &
                $"It expires in {result.ExpiresInSeconds \ 60} minutes. It was also written to the log:" & vbCrLf &
                AppLog.CurrentFile & vbCrLf & vbCrLf &
                "The administrator sets up email in Settings > Email to send real emails.")
            txtCode.Focus()
        End If
    End Sub

    Private Sub ShowDevCodeNotice()
        ShowNotice(MessageKind.Warning, $"DEV MODE: email is not configured, so nothing was emailed. Your code is {_devCode}.")
    End Sub

#End Region

#Region "Step 2: verify the code"

    Private Sub DigitsOnly(sender As Object, e As KeyPressEventArgs)
        If Not Char.IsControl(e.KeyChar) AndAlso Not Char.IsDigit(e.KeyChar) Then e.Handled = True
    End Sub

    Private Sub OnCodeChanged(sender As Object, e As EventArgs)
        ' Pasted codes may contain spaces or dashes ("123 456"): keep the digits only.
        Dim digits As New String(txtCode.Text.Where(AddressOf Char.IsDigit).ToArray())
        If digits <> txtCode.Text Then
            txtCode.Text = digits
            txtCode.InnerTextBox.SelectionStart = digits.Length
            Return
        End If
        ' All six digits typed: check right away.
        If digits.Length = 6 AndAlso _step = ResetStep.Verify AndAlso Not IsBusy Then VerifyCode()
    End Sub

    Private Async Sub VerifyCode()
        Dim code As String = txtCode.Text.Trim()
        If code.Length <> 6 Then
            MarkErrors(txtCode)
            ShowNotice(MessageKind.Error, "Enter all 6 digits from the email.")
            Return
        End If

        SetBusy(True, "Checking…")
        Dim uid As Integer = _userId
        Dim result As VerifyCodeResult
        Try
            result = Await Task.Run(Function() AuthService.VerifyResetCode(uid, code))
        Catch ex As Exception
            result = New VerifyCodeResult With {.Message = ErrorText(ex)}
        End Try
        If IsDisposed Then Return
        SetBusy(False)

        If Not result.Ok Then
            MarkErrors(txtCode)
            ShowNotice(MessageKind.Error, result.Message)
            txtCode.Text = ""
            txtCode.Focus()
            Return
        End If
        _resetId = result.ResetId
        ShowStep(ResetStep.Reset)
    End Sub

    Private Sub UpdateClock()
        If _step <> ResetStep.Verify Then Return
        Dim left As TimeSpan = _codeDeadline - DateTime.Now
        If _codeDeadline = Nothing Then
            lblExpiry.Text = ""
        ElseIf left.TotalSeconds > 0 Then
            lblExpiry.Text = $"Code expires in {CInt(Math.Floor(left.TotalMinutes))}:{left.Seconds:00}"
            lblExpiry.ForeColor = UiTheme.TextMuted
        Else
            lblExpiry.Text = "Code expired. Get a new one →"
            lblExpiry.ForeColor = UiTheme.Danger
        End If

        Dim wait As Integer = CInt(Math.Ceiling((_resendAllowedAt - DateTime.Now).TotalSeconds))
        If wait > 0 Then
            btnResend.Text = $"Resend code ({wait}s)"
            btnResend.Enabled = False
        Else
            btnResend.Text = "Resend code"
            btnResend.Enabled = Not IsBusy
        End If
        pnlCodeFooter.PerformLayout()
    End Sub

#End Region

#Region "Step 3: new password"

    Private Async Sub SaveNewPassword()
        HideNotice()
        Dim pw As String = txtNewPassword.Text
        Dim problem As String = mtrStrength.Policy.Problem(pw, _username)
        If problem IsNot Nothing Then
            MarkErrors(txtNewPassword)
            ShowNotice(MessageKind.Error, problem)
            Return
        End If
        If txtConfirmPassword.Text <> pw Then
            MarkErrors(txtConfirmPassword)
            ShowNotice(MessageKind.Error, "The two passwords do not match.")
            Return
        End If
        MarkErrors()

        SetBusy(True, "Saving…")
        Dim uid As Integer = _userId
        Dim rid As Integer = _resetId
        Dim result As ActionResult
        Try
            result = Await Task.Run(Function() AuthService.CompleteReset(uid, rid, pw))
        Catch ex As Exception
            result = ActionResult.Fail(ErrorText(ex))
        End Try
        If IsDisposed Then Return
        SetBusy(False)

        If Not result.Ok Then
            ShowNotice(MessageKind.Error, result.Message)
            Return
        End If
        ResetUsername = _username
        DialogResult = DialogResult.OK
        Close()
    End Sub

#End Region

    Protected Overrides Sub SetBusy(busy As Boolean, Optional busyText As String = Nothing)
        MyBase.SetBusy(busy, busyText)
        txtAccount.Enabled = Not busy
        txtCode.Enabled = Not busy
        If busy Then btnResend.Enabled = False Else UpdateClock()
    End Sub

    Private Shared Function ErrorText(ex As Exception) As String
        Dim mysql = TryCast(ex, MySql.Data.MySqlClient.MySqlException)
        If mysql IsNot Nothing Then Return Db.FriendlyMessage(mysql)
        AppLog.Error("Forgot password step failed.", ex)
        Return "Something went wrong: " & ex.Message
    End Function

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then tmrClock.Dispose()
        MyBase.Dispose(disposing)
    End Sub

End Class
