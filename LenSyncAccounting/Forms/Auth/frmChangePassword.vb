''' <summary>
''' Forced password change at first login (users.must_change_password = 1, e.g. the seeded admin).
''' The user is already logged in; OK = password replaced, Cancel = they chose "Log out" (the caller
''' ends the session and goes back to the login screen).
''' </summary>
Public Class frmChangePassword
    Inherits frmCardDialog

    Private ReadOnly txtNewPassword As RoundedTextBox = NewInput("New password", PasswordPolicy.MaxLength, password:=True)
    Private ReadOnly txtConfirmPassword As RoundedTextBox = NewInput("Type it again", PasswordPolicy.MaxLength, password:=True)
    Private ReadOnly chkShowPassword As CheckBox = NewCheckBox("Show password")
    Private ReadOnly mtrStrength As New PasswordStrengthMeter()
    Private ReadOnly _username As String

    Public Sub New(username As String, policy As PasswordPolicy)
        _username = username
        Text = AppInfo.ProductName & " — Set a new password"
        mtrStrength.Policy = policy

        SetHeader("First log-in", "Set a new password",
                  "You logged in with a temporary password. Choose your own password to continue.")
        AddField("New password", txtNewPassword)
        AddField("Confirm new password", txtConfirmPassword, 8)
        AddPair(chkShowPassword, Nothing, 10)
        AddRow(mtrStrength, 10, Function(w) mtrStrength.PreferredHeightFor(w))
        SetButtons("Save password", "Log out")
        TrackInputs(txtNewPassword, txtConfirmPassword)

        AddHandler txtNewPassword.TextChanged, Sub(s, e) mtrStrength.Evaluate(txtNewPassword.Text, _username)
        AddHandler chkShowPassword.CheckedChanged,
            Sub(s, e)
                txtNewPassword.UseSystemPasswordChar = Not chkShowPassword.Checked
                txtConfirmPassword.UseSystemPasswordChar = Not chkShowPassword.Checked
            End Sub
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        txtNewPassword.Focus()
    End Sub

    Protected Overrides Async Sub OnPrimaryClick()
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
        Dim result As ActionResult
        Try
            result = Await Task.Run(Function() AuthService.ChangeTemporaryPassword(pw))
        Catch ex As MySql.Data.MySqlClient.MySqlException
            result = ActionResult.Fail(Db.FriendlyMessage(ex))
        Catch ex As Exception
            AppLog.Error("Changing the temporary password failed.", ex)
            result = ActionResult.Fail("The password could not be saved: " & ex.Message)
        End Try
        If IsDisposed Then Return
        SetBusy(False)

        If Not result.Ok Then
            MarkErrors(txtNewPassword)
            ShowNotice(MessageKind.Error, result.Message)
            Return
        End If
        DialogResult = DialogResult.OK
        Close()
    End Sub

End Class
