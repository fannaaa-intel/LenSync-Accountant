Imports MySql.Data.MySqlClient

''' <summary>
''' Reset password (User Management, administrator): sets a temporary password for someone else's account. The
''' user must choose their own at the next log-in (must_change_password = 1, enforced by the log-in screen); the
''' lock is cleared and their open sessions end. A password is generated (it can be replaced); after saving it is
''' copied to the clipboard and shown once. It is never written to the log or the audit trail.
''' </summary>
Public Class frmResetUserPassword
    Inherits frmCardDialog

    Private ReadOnly _user As UserRow
    Private ReadOnly _policy As PasswordPolicy
    Private ReadOnly txtPassword As RoundedTextBox = NewInput("Temporary password", PasswordPolicy.MaxLength, password:=True)
    Private ReadOnly mtrStrength As New PasswordStrengthMeter()
    Private ReadOnly lnkGenerate As New LinkLabel()

    Public Sub New(user As UserRow)
        _user = user
        _policy = AuthService.GetSettingsOrDefaults().GetPasswordPolicy()
        ContentWidth96 = 440
        Text = AppInfo.ProductName & " — Reset password"
        txtPassword.ShowPasswordToggle = True
        mtrStrength.Policy = _policy
        lnkGenerate.Text = "Generate another password"
        lnkGenerate.AutoSize = True
        lnkGenerate.Font = UiTheme.FontSmall
        lnkGenerate.LinkColor = UiTheme.SecondaryBlue
        lnkGenerate.ActiveLinkColor = UiTheme.Navy
        lnkGenerate.BackColor = UiTheme.White
        AddHandler lnkGenerate.LinkClicked, Sub(s, e) Generate()
        AddHandler txtPassword.TextChanged, Sub(s, e) mtrStrength.Evaluate(txtPassword.Text, _user.Username)

        SetHeader("User Management", "Reset password",
                  $"Set a temporary password for {user.FullName} ({user.Username}). They must choose their own at the next log-in. " &
                  "The account is unlocked" & If(user.ActiveSessions > 0, " and their open sessions end.", "."))
        AddField("Temporary password", txtPassword, 6)
        AddRow(mtrStrength, 6, Function(w) mtrStrength.PreferredHeightFor(w))
        AddPair(lnkGenerate, Nothing, 8)
        SetButtons("Reset password", "Cancel")
        btnPrimary.ButtonStyle = RoundedButtonStyle.Danger
        Generate()
        TrackInputs(txtPassword)
    End Sub

    ''' <summary>The temporary password that was saved (after OK).</summary>
    Public ReadOnly Property TemporaryPassword As String

    Private Sub Generate()
        txtPassword.Text = UserRules.NewTemporaryPassword(_policy, _user.Username)
        mtrStrength.Evaluate(txtPassword.Text, _user.Username)
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        txtPassword.Focus()
        txtPassword.SelectAll()
    End Sub

    Protected Overrides Async Sub OnPrimaryClick()
        HideNotice()
        Dim pw As String = txtPassword.Text
        Dim problem As String = _policy.Problem(pw, _user.Username)
        If problem IsNot Nothing Then
            MarkErrors(txtPassword)
            ShowNotice(MessageKind.Error, problem)
            Return
        End If
        MarkErrors()
        SetBusy(True, "Saving…")
        Dim id As Integer = _user.Id
        Dim failure As String = Nothing
        Try
            Await Task.Run(Sub() UserManagementRepository.ResetPassword(id, pw))
        Catch ex As ActionRefusedException
            failure = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Admin password reset failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        SetBusy(False)
        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
            Return
        End If
        _TemporaryPassword = pw
        DialogResult = DialogResult.OK
        Close()
    End Sub

    ''' <summary>Asks for the temporary password and resets it. Returns True when done (and tells the admin the password).</summary>
    Public Shared Function ShowFor(owner As IWin32Window, user As UserRow) As Boolean
        If Not Session.IsAdmin Then
            frmMessage.ShowWarning(owner, "Administrators only", "Only the administrator (owner) can reset passwords.")
            Return False
        End If
        Using dlg As New frmResetUserPassword(user)
            If dlg.ShowDialog(owner) <> DialogResult.OK Then Return False
            Dim copied As Boolean = frmUserEditor.TryCopy(dlg.TemporaryPassword)
            frmMessage.ShowSuccess(owner, "Password reset",
                $"{user.Username}'s temporary password: {dlg.TemporaryPassword}" & Environment.NewLine & Environment.NewLine &
                If(copied, "It was copied to the clipboard. ", "") &
                "Give it to them in person; they must choose their own password at the next log-in.")
            Return True
        End Using
    End Function

End Class
