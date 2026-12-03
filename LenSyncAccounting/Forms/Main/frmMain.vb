''' <summary>
''' Main window, opened by frmLogin after a successful log-in. Phase 0/2: navy header with the
''' logged-in user and Log out, plus the "Setup check" card. Phase 3 turns this into the shell with the
''' icon sidebar and a content panel that hosts the screens (UserControls).
''' </summary>
Public Class frmMain

    Private ReadOnly lblUser As New Label()
    Private ReadOnly btnLogout As New RoundedButton()

    ''' <summary>True when closed with Log out (frmLogin shows itself again); False = the app is closing.</summary>
    Public Property LoggedOut As Boolean

    Public Sub New()
        InitializeComponent()
        lblUser.AutoSize = True
        btnLogout.Text = "Log out"
        btnLogout.ButtonStyle = RoundedButtonStyle.Accent
        pnlHeader.Controls.Add(lblUser)
        pnlHeader.Controls.Add(btnLogout)
        AddHandler btnLogout.Click, Sub(s, e) LogOut()
        ApplyTheme()
        UiHelper.SetDoubleBuffered(pnlContent)
        UiHelper.SetDoubleBuffered(pnlHeader)
    End Sub

    Private Sub LogOut()
        If Not frmMessage.Confirm(Me, "Log out", "Log out of " & AppInfo.ProductName & "?", "Log out", "Cancel") Then Return
        AuthService.Logout(LogoutKind.UserLogout)
        LoggedOut = True
        Close()
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        ' Closed with the X (or Windows shutting down) while still logged in: record the session end.
        If Not LoggedOut Then AuthService.Logout(LogoutKind.AppClosed)
        MyBase.OnFormClosed(e)
    End Sub

    Private Sub ApplyTheme()
        Text = AppInfo.ProductTitle

        pnlHeader.BackColor = UiTheme.Navy
        pnlAccent.BackColor = UiTheme.Gold
        pnlContent.BackColor = UiTheme.PageBackground

        lblBrand.Font = UiTheme.FontBrand
        lblBrand.ForeColor = UiTheme.TextOnNavy
        lblBrand.Text = AppInfo.ProductName
        lblBrandSubtitle.Font = UiTheme.FontBody
        lblBrandSubtitle.ForeColor = UiTheme.Gold
        lblBrandSubtitle.Text = AppInfo.ProductSubtitle
        lblVersion.Font = UiTheme.FontSmall
        lblVersion.ForeColor = UiTheme.Gold
        lblVersion.Text = "v" & AppInfo.Version
        lblUser.Font = UiTheme.FontBody
        lblUser.ForeColor = UiTheme.TextOnNavy
        If Session.IsLoggedIn Then
            lblUser.Text = $"{Session.CurrentUser.FullName}  ·  {Session.CurrentUser.Role}"
        End If
        lblCardHint.Text = "You're logged in. The dashboard and sidebar come in Phase 3."

        cardSetup.BackColor = UiTheme.White
        lblCardTitle.Font = UiTheme.FontHeading
        lblCardTitle.ForeColor = UiTheme.TextPrimary
        lblCardHint.ForeColor = UiTheme.TextMuted
        lblMessage.ForeColor = UiTheme.TextPrimary

        For Each caption As Label In {lblServerCaption, lblDbCaption, lblConfigCaption, lblSampleCaption}
            caption.Font = UiTheme.FontLabel
            caption.ForeColor = UiTheme.TextMuted
        Next
    End Sub

#Region "Layout"

    ' Layout (not Resize) runs after DPI scaling, so positions are right at any scale.
    Private Sub pnlHeader_Layout(sender As Object, e As LayoutEventArgs) Handles pnlHeader.Layout
        Dim h As Integer = pnlHeader.ClientSize.Height
        Dim sidePad As Integer = UiHelper.Dpi(24)
        lblBrand.Location = New Point(sidePad, (h - lblBrand.Height) \ 2)
        ' Subtitle sits on the brand's text baseline area.
        lblBrandSubtitle.Location = New Point(lblBrand.Right + UiHelper.Dpi(8),
                                              lblBrand.Top + (lblBrand.Height - lblBrandSubtitle.Height) \ 2 + UiHelper.Dpi(2))
        btnLogout.Size = New Size(UiHelper.Dpi(110), UiHelper.Dpi(36))
        btnLogout.Location = New Point(pnlHeader.ClientSize.Width - btnLogout.Width - sidePad,
                                       (h - btnLogout.Height) \ 2)
        lblVersion.Location = New Point(btnLogout.Left - lblVersion.Width - UiHelper.Dpi(20),
                                        (h - lblVersion.Height) \ 2)
        lblUser.Location = New Point(lblVersion.Left - lblUser.Width - UiHelper.Dpi(20),
                                     (h - lblUser.Height) \ 2)
    End Sub

    Private Sub pnlContent_Layout(sender As Object, e As LayoutEventArgs) Handles pnlContent.Layout
        UiHelper.CenterInParent(cardSetup)
    End Sub

#End Region

#Region "Connection test"

    Private Sub frmMain_Shown(sender As Object, e As EventArgs) Handles Me.Shown
        RunConnectionTest()
    End Sub

    Private Sub btnTestConnection_Click(sender As Object, e As EventArgs) Handles btnTestConnection.Click
        RunConnectionTest()
    End Sub

    Private Async Sub RunConnectionTest()
        btnTestConnection.Enabled = False
        btnTestConnection.Text = "Checking…"
        SetStatus(lblServerStatus, "Checking…", UiTheme.TextMuted)
        SetStatus(lblDbStatus, "Checking…", UiTheme.TextMuted)
        lblConfigValue.Text = "—"
        lblMessage.Text = "Contacting MySQL…"

        ' Runs off the UI thread so the window never freezes while MySQL is slow or down.
        Dim result As DbTestResult = Await Task.Run(Function() Db.TestConnection())
        If IsDisposed Then Return

        ShowResult(result)
        btnTestConnection.Text = "Test connection"
        btnTestConnection.Enabled = True
    End Sub

    Private Sub ShowResult(result As DbTestResult)
        lblConfigValue.Text = If(String.IsNullOrEmpty(result.ServerDisplay), "—", result.ServerDisplay)
        lblConfigValue.ForeColor = UiTheme.TextPrimary

        If result.ServerReachable Then
            SetStatus(lblServerStatus, "● Connected — " & result.ServerVersion, UiTheme.Success)
        Else
            SetStatus(lblServerStatus, "● Not reachable", UiTheme.Danger)
        End If

        If result.DatabaseExists Then
            SetStatus(lblDbStatus, "● " & result.DatabaseName & " found", UiTheme.Success)
        ElseIf result.ServerReachable Then
            SetStatus(lblDbStatus, "● " & result.DatabaseName & " not created yet", UiTheme.DarkGold)
        Else
            SetStatus(lblDbStatus, "● Not checked", UiTheme.TextMuted)
        End If

        lblMessage.Text = result.Message
        lblMessage.ForeColor = If(result.ServerReachable, UiTheme.TextPrimary, UiTheme.Danger)
    End Sub

    Private Shared Sub SetStatus(target As Label, text As String, color As Color)
        target.Text = text
        target.ForeColor = color
    End Sub

#End Region

    Private Sub btnSampleDialog_Click(sender As Object, e As EventArgs) Handles btnSampleDialog.Click
        Dim typed As String = txtSample.Text.Trim()
        Dim message As String =
            "Pop-up windows like this one keep a fixed size and open centered on the main window. " &
            "Press Enter or Esc to close." &
            If(typed.Length > 0, Environment.NewLine & Environment.NewLine & "You typed: " & typed, "")
        frmMessage.ShowInfo(Me, "Sample dialog", message)
    End Sub

End Class
