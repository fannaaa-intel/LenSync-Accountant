''' <summary>
''' Sign up (SPEC: full name, unique username, email, password + confirm, show/hide, strength meter,
''' terms). The account is saved as a Staff account with status Pending; an administrator approves it
''' in User Management before it can log in. OK = account created (CreatedUsername holds the name).
''' </summary>
Public Class frmSignUp
    Inherits frmCardDialog

    Private ReadOnly txtFullName As RoundedTextBox = NewInput("e.g. Juan Dela Cruz", 120)
    Private ReadOnly txtUsername As RoundedTextBox = NewInput("Letters, numbers, . _ -", 50)
    Private ReadOnly txtEmail As RoundedTextBox = NewInput("name@example.com", 150)
    Private ReadOnly txtPassword As RoundedTextBox = NewInput("Create a password", PasswordPolicy.MaxLength, password:=True)
    Private ReadOnly txtConfirmPassword As RoundedTextBox = NewInput("Type it again", PasswordPolicy.MaxLength, password:=True)
    Private ReadOnly chkShowPassword As CheckBox = NewCheckBox("Show password")
    Private ReadOnly mtrStrength As New PasswordStrengthMeter()
    Private ReadOnly chkTerms As CheckBox = NewCheckBox("I agree to the Terms and Privacy Policy")
    Private ReadOnly lnkTerms As New LinkLabel()

    Public Property CreatedUsername As String = ""

    Public Sub New(policy As PasswordPolicy)
        Text = AppInfo.ProductName & " — Sign up"
        mtrStrength.Policy = policy

        lnkTerms.Text = "Read terms"
        lnkTerms.AutoSize = True
        lnkTerms.Font = UiTheme.FontSmall
        lnkTerms.LinkColor = UiTheme.DarkGold
        lnkTerms.ActiveLinkColor = UiTheme.Navy
        lnkTerms.VisitedLinkColor = UiTheme.DarkGold
        lnkTerms.BackColor = UiTheme.White
        lnkTerms.LinkBehavior = LinkBehavior.HoverUnderline

        ContentWidth96 = 480
        SetHeader("Sign up", "Create your account",
                  "An administrator approves new accounts before they can log in.")
        AddField("Full name", txtFullName, 12)
        AddFieldPair("Username", txtUsername, "Email address", txtEmail, 12)
        AddFieldPair("Password", txtPassword, "Confirm password", txtConfirmPassword, 8)
        AddPair(chkShowPassword, Nothing, 6)
        AddRow(mtrStrength, 8, Function(w) mtrStrength.PreferredHeightFor(w))
        AddPair(chkTerms, lnkTerms, 6)
        SetButtons("Sign up", "Back to login")
        TrackInputs(txtFullName, txtUsername, txtEmail, txtPassword, txtConfirmPassword, chkTerms)

        AddHandler txtPassword.TextChanged, Sub(s, e) mtrStrength.Evaluate(txtPassword.Text, txtUsername.Text.Trim())
        AddHandler txtUsername.TextChanged, Sub(s, e) mtrStrength.Evaluate(txtPassword.Text, txtUsername.Text.Trim())
        AddHandler chkShowPassword.CheckedChanged,
            Sub(s, e)
                txtPassword.UseSystemPasswordChar = Not chkShowPassword.Checked
                txtConfirmPassword.UseSystemPasswordChar = Not chkShowPassword.Checked
            End Sub
        AddHandler lnkTerms.LinkClicked, Sub(s, e) ShowTerms()
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        txtFullName.Focus()
    End Sub

    Private Sub ShowTerms()
        frmMessage.ShowInfo(Me, "Terms and Privacy Policy",
            "• Your account is for your own use at this studio. Don't share your password." & vbCrLf &
            "• An administrator approves, deactivates or removes accounts." & vbCrLf &
            "• Your name, username and email are stored in this studio's " & AppInfo.ProductName & " database and used " &
            "only to run the system (log-in, password reset, activity records)." & vbCrLf &
            "• What you add or change is recorded in the activity log with your name and the time.")
    End Sub

    Protected Overrides Async Sub OnPrimaryClick()
        HideNotice()
        Dim fullName As String = txtFullName.Text.Trim()
        Dim username As String = txtUsername.Text.Trim()
        Dim email As String = txtEmail.Text.Trim()
        Dim pw As String = txtPassword.Text

        ' Check on screen first, top to bottom, so the first problem gets the focus.
        If fullName.Length < 2 Then
            Fail(txtFullName, "Enter your full name.") : Return
        End If
        If Not Validators.IsValidUsername(username) Then
            Fail(txtUsername, "Usernames are 3-50 characters: letters, numbers, dot, underscore or hyphen.") : Return
        End If
        If Not Validators.IsValidEmail(email) Then
            Fail(txtEmail, "Enter a valid email address.") : Return
        End If
        Dim problem As String = mtrStrength.Policy.Problem(pw, username)
        If problem IsNot Nothing Then
            Fail(txtPassword, problem) : Return
        End If
        If txtConfirmPassword.Text <> pw Then
            Fail(txtConfirmPassword, "The two passwords do not match.") : Return
        End If
        If Not chkTerms.Checked Then
            MarkErrors()
            ShowNotice(MessageKind.Error, "Please agree to the Terms and Privacy Policy.")
            chkTerms.Focus()
            Return
        End If
        MarkErrors()

        SetBusy(True, "Creating account…")
        Dim result As ActionResult
        Try
            result = Await Task.Run(Function() AuthService.SignUp(fullName, username, email, pw, True))
        Catch ex As MySql.Data.MySqlClient.MySqlException
            result = ActionResult.Fail(Db.FriendlyMessage(ex))
        Catch ex As Exception
            AppLog.Error("Sign-up failed.", ex)
            result = ActionResult.Fail("The account could not be created: " & ex.Message)
        End Try
        If IsDisposed Then Return
        SetBusy(False)

        If Not result.Ok Then
            ' Point at the field the server complained about when it is clear which one.
            If result.Message.IndexOf("username", StringComparison.OrdinalIgnoreCase) >= 0 Then
                MarkErrors(txtUsername)
            ElseIf result.Message.IndexOf("email", StringComparison.OrdinalIgnoreCase) >= 0 Then
                MarkErrors(txtEmail)
            End If
            ShowNotice(MessageKind.Error, result.Message)
            Return
        End If

        CreatedUsername = username
        frmMessage.ShowSuccess(Me, "Account created",
            "Your account is waiting for administrator approval. You can log in once an administrator approves it.")
        DialogResult = DialogResult.OK
        Close()
    End Sub

    Private Sub Fail(box As RoundedTextBox, message As String)
        MarkErrors(box)
        ShowNotice(MessageKind.Error, message)
    End Sub

End Class
