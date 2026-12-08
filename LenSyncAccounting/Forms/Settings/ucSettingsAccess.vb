Imports System.Globalization

''' <summary>
''' Settings > User &amp; Access: password rules (sign-up, My Account, administrator resets and first-login changes all
''' read them per call), failed log-ins before locking, auto-logout minutes (applied to this window at once) and how
''' long a password-reset code stays valid.
''' </summary>
Public Class ucSettingsAccess
    Inherits SettingsPanelBase

    Private ReadOnly cboMinLength As RoundedDropDown = NewDropDown(Enumerable.Range(6, 15).Select(Function(n) n.ToString(CultureInfo.InvariantCulture) & " characters").ToArray())
    Private ReadOnly tglUpper As New ToggleSwitch With {.Text = "Require an uppercase letter (A–Z)"}
    Private ReadOnly tglNumber As New ToggleSwitch With {.Text = "Require a number (0–9)"}
    Private ReadOnly tglSymbol As New ToggleSwitch With {.Text = "Require a symbol (! @ # …)"}
    Private ReadOnly lblPolicy As Label
    Private ReadOnly cboMaxFailed As RoundedDropDown = NewDropDown(Enumerable.Range(1, 20).Select(Function(n) n.ToString(CultureInfo.InvariantCulture) & " attempts").ToArray())
    Private ReadOnly cboLogout As RoundedDropDown = NewDropDown(LogoutChoices.Select(Function(m) LogoutText(m)).ToArray())
    Private ReadOnly cboOtp As RoundedDropDown = NewDropDown(OtpChoices.Select(Function(m) m.ToString(CultureInfo.InvariantCulture) & " minutes").ToArray())
    Private ReadOnly btnSave As RoundedButton = NewButton("Save changes", RoundedButtonStyle.Primary)
    Private ReadOnly ntc As New NoticeBar()
    Private _settings As StudioSettings

    Private Shared ReadOnly LogoutChoices As Integer() = {0, 5, 10, 15, 20, 30, 45, 60, 90, 120, 240, 480}
    Private Shared ReadOnly OtpChoices As Integer() = {5, 10, 15, 20, 30, 60}

    Private Shared Function LogoutText(m As Integer) As String
        Return If(m = 0, "Off (never)", If(m < 60, m.ToString(CultureInfo.InvariantCulture) & " minutes",
                  (m \ 60).ToString(CultureInfo.InvariantCulture) & If(m = 60, " hour", " hours")))
    End Function

    Public Sub New()
        Dim pw As SettingsCard = AddCard("Password rules", "Apply to new passwords: sign-up, My Account, administrator resets and first-login changes.")
        pw.AddField("Minimum Length", cboMinLength)
        pw.AddToggle(tglUpper, Nothing)
        pw.AddToggle(tglNumber, Nothing)
        pw.AddToggle(tglSymbol, Nothing)
        lblPolicy = pw.AddHint("")
        For Each t In {tglUpper, tglNumber, tglSymbol}
            AddHandler t.CheckedChanged, Sub(s, e) UpdatePolicy()
        Next
        AddHandler cboMinLength.SelectedIndexChanged, Sub(s, e) UpdatePolicy()

        Dim access As SettingsCard = AddCard("Sign-in and sessions", "Existing passwords keep working; the new rules apply the next time a password is set.")
        access.AddField("Lock the Account After", cboMaxFailed)
        access.AddField("Auto-logout After Inactivity", cboLogout)
        access.AddField("Reset Code Expires After", cboOtp)
        access.AddHint("Auto-logout applies to this window straight away and to other PCs at their next log-in. Locked accounts are unlocked in User Management.")
        access.AddNotice(ntc)
        access.AddButtons(False, btnSave)
        AddHandler btnSave.Click, Sub(s, e) Save()
        UpdatePolicy()
    End Sub

    Public Overrides Async Sub LoadData()
        Dim s As StudioSettings = Nothing
        Dim failure As String = Await Run(Sub() s = SettingsRepository.GetAll())
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntc, MessageKind.Error, failure)
            MarkLoaded()
            Return
        End If
        s.Logo?.Dispose()
        s.Logo = Nothing
        _settings = s
        cboMinLength.SelectedIndex = Math.Max(0, Math.Min(cboMinLength.Items.Length - 1, s.PasswordMinLength - 6))
        tglUpper.Checked = s.PasswordRequireUppercase
        tglNumber.Checked = s.PasswordRequireNumber
        tglSymbol.Checked = s.PasswordRequireSymbol
        cboMaxFailed.SelectedIndex = Math.Max(0, Math.Min(19, s.MaxFailedLogins - 1))
        cboLogout.SelectedIndex = Nearest(LogoutChoices, s.AutoLogoutMinutes)
        cboOtp.SelectedIndex = Nearest(OtpChoices, s.OtpExpiryMinutes)
        UpdatePolicy()
        MarkLoaded()
    End Sub

    ''' <summary>Index of the choice equal to (or nearest above) value.</summary>
    Private Shared Function Nearest(choices As Integer(), value As Integer) As Integer
        For i As Integer = 0 To choices.Length - 1
            If choices(i) >= value Then Return i
        Next
        Return choices.Length - 1
    End Function

    Private Function MinLength() As Integer
        Return 6 + Math.Max(0, cboMinLength.SelectedIndex)
    End Function

    Private Sub UpdatePolicy()
        lblPolicy.Text = "New passwords: " & New PasswordPolicy(MinLength(), tglUpper.Checked, tglNumber.Checked, tglSymbol.Checked).Describe()
        RelayoutCards()
    End Sub

    Private Async Sub Save()
        If _settings Is Nothing OrElse IsBusy Then Return
        HideNotice(ntc)
        Dim s As StudioSettings = _settings.CloneWithoutImage()
        s.PasswordMinLength = MinLength()
        s.PasswordRequireUppercase = tglUpper.Checked
        s.PasswordRequireNumber = tglNumber.Checked
        s.PasswordRequireSymbol = tglSymbol.Checked
        s.MaxFailedLogins = cboMaxFailed.SelectedIndex + 1
        s.AutoLogoutMinutes = LogoutChoices(Math.Max(0, cboLogout.SelectedIndex))
        s.OtpExpiryMinutes = OtpChoices(Math.Max(0, cboOtp.SelectedIndex))
        Dim problem As String = SettingsRules.AccessProblem(s)
        If problem IsNot Nothing Then
            Notify(ntc, MessageKind.Error, problem)
            Return
        End If
        Dim changed As Integer
        Dim failure As String = Await Run(Sub() changed = SettingsRepository.SaveAccess(s))
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntc, MessageKind.Error, failure)
            Return
        End If
        _settings = s
        Notify(ntc, MessageKind.Success, If(changed = 0, "Nothing to save: no changes.", $"Saved: {Formatters.Count(changed, "rule", "rules")} changed."))
        RaiseSaved()
    End Sub

End Class
