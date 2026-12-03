Imports System.Drawing.Drawing2D
Imports System.Globalization

''' <summary>
''' Log-in window (maximized, full navy). Layout follows the login form of the LenSync billing app:
''' a brand panel on the left (lens rings, gold viewfinder frame, LENSYNC wordmark, studio name and
''' address at the bottom) and the sign-in form on the right ("LOG IN" / "Welcome back", Username,
''' Password with a Caps Lock hint, message, Log in, Forgot password?). Here the form sits in a white
''' rounded card on navy, and adds what the spec asks for: show/hide password, Remember me, Clear,
''' and a Sign up link.
''' The studio's name, address and logo come from studio_settings.
''' This form is the application's main form: it hides while frmMain is open and comes back on logout.
''' </summary>
Public Class frmLogin
    Inherits frmBaseWindow

    Private Const FormWidth96 As Integer = 360
    Private Const CardPad96 As Integer = 40
    Private Const Heading As String = "Welcome back"
    Private Shared ReadOnly Subtitle As String = $"Log in with your {AppInfo.ProductName} account to continue."

    Private ReadOnly pnlBrand As New BrandPanel()
    Private ReadOnly pnlPane As New Panel()
    Private ReadOnly ntcDevMode As New NoticeBar()
    Private ReadOnly cardLogin As New RoundedPanel()
    Private ReadOnly lblUsername As New Label()
    Private ReadOnly lblPassword As New Label()
    Private ReadOnly lblCaps As New Label()
    Private ReadOnly txtUsername As New RoundedTextBox()
    Private ReadOnly txtPassword As New RoundedTextBox()
    Private ReadOnly chkShowPassword As New CheckBox()
    Private ReadOnly chkRememberMe As New CheckBox()
    Private ReadOnly ntcMessage As New NoticeBar()
    Private ReadOnly btnLogin As New RoundedButton()
    Private ReadOnly btnForgotPassword As New RoundedButton()
    Private ReadOnly btnClear As New RoundedButton()
    Private ReadOnly pnlDivider As New Panel()
    Private ReadOnly lblNoAccount As New Label()
    Private ReadOnly lnkSignUp As New LinkLabel()
    Private ReadOnly lblFooter As New Label()
    Private ReadOnly tmrShake As New Timer With {.Interval = 15}

    Private _settings As StudioSettings = StudioSettings.Defaults()
    Private _busy As Boolean
    Private _noticeShown As Boolean
    Private _shakeStart As DateTime
    Private _headingTop As Integer
    Private _subtitleTop As Integer
    Private _subtitleHeight As Integer

    Public Sub New()
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None   ' every size below goes through UiHelper.Dpi
        Text = AppInfo.ProductTitle
        BackColor = UiTheme.Navy
        KeyPreview = True
        BuildControls()
        ResumeLayout(False)
    End Sub

    Private Sub BuildControls()
        pnlPane.BackColor = UiTheme.Navy
        pnlPane.AutoScroll = True
        cardLogin.BackColor = UiTheme.White
        cardLogin.BorderWidth = 0
        cardLogin.Radius = 20
        AddHandler cardLogin.Paint, AddressOf PaintCardHeader

        StyleCaption(lblUsername, "Username")
        StyleCaption(lblPassword, "Password")
        lblCaps.Text = "Caps Lock is on"
        lblCaps.Font = UiTheme.FontLabel
        lblCaps.ForeColor = UiTheme.DarkGold
        lblCaps.TextAlign = ContentAlignment.BottomRight
        lblCaps.Visible = False

        txtUsername.PlaceholderText = "Your username"
        txtUsername.MaxLength = 50
        txtPassword.PlaceholderText = "Your password"
        txtPassword.MaxLength = PasswordPolicy.MaxLength
        txtPassword.UseSystemPasswordChar = True

        For Each chk In {chkShowPassword, chkRememberMe}
            chk.AutoSize = True
            chk.Font = UiTheme.FontSmall
            chk.ForeColor = UiTheme.TextPrimary
            chk.BackColor = UiTheme.White
            chk.Cursor = Cursors.Hand
        Next
        chkShowPassword.Text = "Show password"
        chkRememberMe.Text = "Remember me"

        btnLogin.Text = "Log in"
        btnLogin.ButtonStyle = RoundedButtonStyle.Primary
        btnForgotPassword.Text = "Forgot password?"
        btnForgotPassword.ButtonStyle = RoundedButtonStyle.Ghost
        btnClear.Text = "Clear"
        btnClear.ButtonStyle = RoundedButtonStyle.Ghost

        pnlDivider.BackColor = UiTheme.CardBorder
        lblNoAccount.Text = "Don't have an account?"
        lblNoAccount.Font = UiTheme.FontSmall
        lblNoAccount.ForeColor = UiTheme.TextMuted
        lblNoAccount.AutoSize = True
        lnkSignUp.Text = "Sign up"
        lnkSignUp.Font = UiTheme.FontLabel
        lnkSignUp.AutoSize = True
        lnkSignUp.LinkColor = UiTheme.DarkGold
        lnkSignUp.ActiveLinkColor = UiTheme.Navy
        lnkSignUp.VisitedLinkColor = UiTheme.DarkGold
        lnkSignUp.LinkBehavior = LinkBehavior.HoverUnderline

        lblFooter.Font = UiTheme.FontSmall
        lblFooter.ForeColor = UiTheme.TextOnNavyMuted
        lblFooter.BackColor = UiTheme.Navy
        lblFooter.TextAlign = ContentAlignment.MiddleCenter
        lblFooter.AutoEllipsis = True

        ' Control order follows the reference form; the extras (checkboxes, Clear, Sign up) slot in after.
        cardLogin.Controls.AddRange(New Control() {lblUsername, lblCaps, txtUsername, lblPassword, txtPassword,
                                                   chkShowPassword, chkRememberMe, ntcMessage, btnLogin,
                                                   btnForgotPassword, btnClear, pnlDivider, lblNoAccount, lnkSignUp})
        pnlPane.Controls.AddRange(New Control() {ntcDevMode, cardLogin, lblFooter})
        Controls.Add(pnlPane)
        Controls.Add(pnlBrand)

        txtUsername.TabIndex = 0
        txtPassword.TabIndex = 1
        chkShowPassword.TabIndex = 2
        chkRememberMe.TabIndex = 3
        btnLogin.TabIndex = 4
        btnForgotPassword.TabIndex = 5
        btnClear.TabIndex = 6
        lnkSignUp.TabIndex = 7
        AcceptButton = btnLogin

        AddHandler btnLogin.Click, Sub(s, e) DoLogin()
        AddHandler btnClear.Click, Sub(s, e) ClearFields()
        AddHandler btnForgotPassword.Click, Sub(s, e) OpenForgotPassword()
        AddHandler lnkSignUp.LinkClicked, Sub(s, e) OpenSignUp()
        AddHandler chkShowPassword.CheckedChanged, Sub(s, e) txtPassword.UseSystemPasswordChar = Not chkShowPassword.Checked
        AddHandler txtPassword.KeyUp, Sub(s, e) UpdateCapsHint()
        AddHandler txtPassword.InnerTextBox.Enter, Sub(s, e) UpdateCapsHint()
        AddHandler txtPassword.InnerTextBox.Leave, Sub(s, e) lblCaps.Visible = False
        AddHandler txtUsername.TextChanged, Sub(s, e) OnCredentialsEdited()
        AddHandler txtPassword.TextChanged, Sub(s, e) OnCredentialsEdited()
        AddHandler tmrShake.Tick, AddressOf ShakeTick
        AddHandler pnlPane.Resize, Sub(s, e) LayoutPane()
    End Sub

    Private Shared Sub StyleCaption(lbl As Label, text As String)
        lbl.Text = text
        lbl.Font = UiTheme.FontLabel
        lbl.ForeColor = UiTheme.TextPrimary
        lbl.AutoSize = False
        lbl.TextAlign = ContentAlignment.BottomLeft
    End Sub

#Region "Layout"

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        MyBase.OnLayout(e)
        If pnlBrand Is Nothing Then Return
        Dim w As Integer = ClientSize.Width
        Dim h As Integer = ClientSize.Height
        ' Same split as the reference: brand panel 44% of the width, at least 340 px.
        Dim brandW As Integer = Math.Max(UiHelper.Dpi(340), CInt(w * 0.44))
        pnlBrand.Bounds = New Rectangle(0, 0, brandW, h)
        pnlPane.Bounds = New Rectangle(brandW, 0, Math.Max(0, w - brandW), h)
        LayoutPane()
    End Sub

    ''' <summary>Positions everything inside the card, then centers the card in the right-hand pane.</summary>
    Private Sub LayoutPane()
        If pnlPane Is Nothing OrElse cardLogin Is Nothing Then Return
        Dim fw As Integer = UiHelper.Dpi(FormWidth96)
        Dim pad As Integer = UiHelper.Dpi(CardPad96)

        ' Header (painted): caption, heading, subtitle.
        Dim y As Integer = pad
        _headingTop = y + UiTheme.FontCaption.Height + UiHelper.Dpi(10)
        _subtitleTop = _headingTop + UiTheme.FontTitleLarge.Height + UiHelper.Dpi(2)
        _subtitleHeight = TextRenderer.MeasureText(Subtitle, UiTheme.FontBody, New Size(fw, 0),
                                                   TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding).Height
        y = _subtitleTop + _subtitleHeight + UiHelper.Dpi(22)

        Dim labelH As Integer = UiTheme.FontLabel.Height + UiHelper.Dpi(4)
        Dim fieldH As Integer = UiHelper.Dpi(42)
        lblUsername.Bounds = New Rectangle(pad, y, fw, labelH)
        txtUsername.Bounds = New Rectangle(pad, y + labelH + UiHelper.Dpi(4), fw, fieldH)
        y = txtUsername.Bottom + UiHelper.Dpi(14)
        lblPassword.Bounds = New Rectangle(pad, y, fw \ 2, labelH)
        lblCaps.Bounds = New Rectangle(pad + fw \ 2, y, fw - fw \ 2, labelH)
        txtPassword.Bounds = New Rectangle(pad, y + labelH + UiHelper.Dpi(4), fw, fieldH)
        y = txtPassword.Bottom + UiHelper.Dpi(10)
        chkShowPassword.Location = New Point(pad, y)
        chkRememberMe.Location = New Point(pad + fw - chkRememberMe.Width, y)
        y = Math.Max(chkShowPassword.Bottom, chkRememberMe.Bottom) + UiHelper.Dpi(16)

        If _noticeShown Then
            ntcMessage.Bounds = New Rectangle(pad, y, fw, ntcMessage.PreferredHeightFor(fw))
            y = ntcMessage.Bottom + UiHelper.Dpi(14)
        End If

        btnLogin.Bounds = New Rectangle(pad, y, fw, UiHelper.Dpi(44))
        y = btnLogin.Bottom + UiHelper.Dpi(8)
        Dim half As Integer = (fw - UiHelper.Dpi(8)) \ 2
        btnForgotPassword.Bounds = New Rectangle(pad, y, half, UiHelper.Dpi(38))
        btnClear.Bounds = New Rectangle(pad + fw - half, y, half, UiHelper.Dpi(38))
        y = btnForgotPassword.Bottom + UiHelper.Dpi(14)

        pnlDivider.Bounds = New Rectangle(pad, y, fw, Math.Max(1, UiHelper.Dpi(1)))
        y = pnlDivider.Bottom + UiHelper.Dpi(14)
        Dim rowW As Integer = lblNoAccount.Width + UiHelper.Dpi(4) + lnkSignUp.Width
        Dim rowX As Integer = pad + (fw - rowW) \ 2
        Dim rowH As Integer = Math.Max(lblNoAccount.Height, lnkSignUp.Height)
        lblNoAccount.Location = New Point(rowX, y + (rowH - lblNoAccount.Height) \ 2)
        lnkSignUp.Location = New Point(lblNoAccount.Right + UiHelper.Dpi(4), y + (rowH - lnkSignUp.Height) \ 2)
        y += rowH + pad - UiHelper.Dpi(8)

        Dim cardW As Integer = fw + pad * 2
        Dim cardH As Integer = y

        ' Pane: optional DEV MODE banner on top, footer at the bottom, card centered in between.
        Dim paneW As Integer = pnlPane.ClientSize.Width
        Dim paneH As Integer = pnlPane.ClientSize.Height
        Dim margin As Integer = UiHelper.Dpi(24)
        Dim top As Integer = margin
        If ntcDevMode.Visible OrElse EmailService.IsDevMode Then
            Dim bannerW As Integer = Math.Min(paneW - margin * 2, cardW + UiHelper.Dpi(120))
            ntcDevMode.Bounds = New Rectangle((paneW - bannerW) \ 2, margin, bannerW, ntcDevMode.PreferredHeightFor(bannerW))
            top = ntcDevMode.Bottom + UiHelper.Dpi(16)
        End If
        Dim footerH As Integer = UiTheme.FontSmall.Height + UiHelper.Dpi(8)
        Dim usable As Integer = paneH - top - footerH - margin
        Dim cardTop As Integer = top + Math.Max(0, (usable - cardH) \ 2)
        Dim cardLeft As Integer = Math.Max(margin, (paneW - cardW) \ 2)
        If tmrShake.Enabled Then
            cardLogin.Size = New Size(cardW, cardH)
            cardLogin.Top = cardTop
        Else
            cardLogin.Bounds = New Rectangle(cardLeft, cardTop, cardW, cardH)
        End If
        lblFooter.Bounds = New Rectangle(margin, Math.Max(cardLogin.Bottom + margin, paneH - footerH - margin \ 2),
                                         Math.Max(0, paneW - margin * 2), footerH)
        cardLogin.Invalidate()
    End Sub

    Private Sub PaintCardHeader(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        Dim pad As Integer = UiHelper.Dpi(CardPad96)
        Dim fw As Integer = UiHelper.Dpi(FormWidth96)
        UiHelper.DrawSpaced(g, "LOG IN", UiTheme.FontCaption, UiTheme.DarkGold, pad, pad, UiHelper.Dpi(2.6F))
        TextRenderer.DrawText(g, Heading, UiTheme.FontTitleLarge, New Point(pad - UiHelper.Dpi(2), _headingTop), UiTheme.TextPrimary,
                              TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding)
        TextRenderer.DrawText(g, Subtitle, UiTheme.FontBody, New Rectangle(pad, _subtitleTop, fw, _subtitleHeight + UiHelper.Dpi(4)),
                              UiTheme.TextMuted, TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding)
    End Sub

#End Region

#Region "Start-up"

    Protected Overrides Sub OnLoad(e As EventArgs)
        MyBase.OnLoad(e)
        If EmailService.IsDevMode Then
            ntcDevMode.Width = UiHelper.Dpi(560)
            ntcDevMode.ShowMessage(MessageKind.Warning, "⚠ " & EmailService.DevModeWarning)
            AppLog.Warn(EmailService.DevModeWarning)
        End If
        Dim remembered As String = If(My.Settings.RememberedUsername, "").Trim()
        If remembered.Length > 0 Then
            txtUsername.Text = remembered
            chkRememberMe.Checked = True
        End If
        UpdateFooter()
        LayoutPane()
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        pnlBrand.Animate()
        FocusFirstEmpty()
        LoadStudio()
    End Sub

    ''' <summary>Studio name / address / logo for the brand panel, and an early warning if the database is down.</summary>
    Private Async Sub LoadStudio()
        Dim loaded As StudioSettings = Nothing
        Dim problem As String = Nothing
        Await Task.Run(
            Sub()
                Dim test As DbTestResult = Db.TestConnection()
                If Not test.Success Then
                    problem = test.Message
                    Return
                End If
                Try
                    loaded = SettingsRepository.GetStudioSettings()
                Catch ex As Exception
                    AppLog.Error("Loading studio settings for the login screen failed.", ex)
                    problem = "The studio settings could not be read: " & ex.Message
                End Try
            End Sub)
        If IsDisposed Then Return
        If loaded IsNot Nothing Then
            _settings?.Logo?.Dispose()
            _settings = loaded
            pnlBrand.SetStudio(loaded.StudioName, loaded.Address, loaded.Logo)
            UpdateFooter()
        End If
        If problem IsNot Nothing Then ShowNotice(MessageKind.Error, problem)
    End Sub

    Private Sub UpdateFooter()
        Dim studio As String = If(String.IsNullOrWhiteSpace(_settings.StudioName), "", "  ·  " & _settings.StudioName)
        lblFooter.Text = $"{AppInfo.ProductName}  ·  {AppInfo.ProductSubtitle}{studio}  ·  v{AppInfo.Version}"
    End Sub

    Private Sub FocusFirstEmpty()
        If txtUsername.Text.Trim().Length = 0 Then txtUsername.Focus() Else txtPassword.Focus()
    End Sub

    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        ' Enter in the username box moves on to the password instead of logging in without one.
        If keyData = Keys.Enter AndAlso txtUsername.InnerTextBox.Focused AndAlso
           txtPassword.Text.Length = 0 AndAlso txtUsername.Text.Trim().Length > 0 Then
            txtPassword.Focus()
            Return True
        End If
        Return MyBase.ProcessCmdKey(msg, keyData)
    End Function

    Protected Overrides Sub OnActivated(e As EventArgs)
        MyBase.OnActivated(e)
        UpdateCapsHint()
    End Sub

    Private Sub UpdateCapsHint()
        lblCaps.Visible = txtPassword.InnerTextBox.Focused AndAlso IsKeyLocked(Keys.CapsLock)
    End Sub

#End Region

#Region "Messages"

    Private Sub ShowNotice(kind As MessageKind, message As String)
        ntcMessage.Width = UiHelper.Dpi(FormWidth96)
        ntcMessage.ShowMessage(kind, message)
        _noticeShown = True
        LayoutPane()
    End Sub

    Private Sub HideNotice()
        If Not _noticeShown Then Return
        ntcMessage.HideMessage()
        _noticeShown = False
        LayoutPane()
    End Sub

    Private Sub OnCredentialsEdited()
        txtUsername.HasError = False
        txtPassword.HasError = False
        ' A stale "invalid username or password" goes away once the user starts correcting it.
        If _noticeShown AndAlso Not _busy AndAlso ntcMessage.Kind = MessageKind.Error AndAlso
           ntcMessage.Text.StartsWith(AuthService.InvalidCredentialsMessage, StringComparison.Ordinal) Then
            HideNotice()
        End If
    End Sub

    Private Sub ClearFields()
        txtUsername.Clear()
        txtPassword.Clear()
        txtUsername.HasError = False
        txtPassword.HasError = False
        HideNotice()
        txtUsername.Focus()
    End Sub

#End Region

#Region "Log in"

    Private Async Sub DoLogin()
        If _busy Then Return
        Dim username As String = txtUsername.Text.Trim()
        Dim password As String = txtPassword.Text
        txtUsername.HasError = username.Length = 0
        txtPassword.HasError = password.Length = 0
        If username.Length = 0 OrElse password.Length = 0 Then
            ShowNotice(MessageKind.Error, If(username.Length = 0, "Enter your username.", "Enter your password."))
            If username.Length = 0 Then txtUsername.Focus() Else txtPassword.Focus()
            Shake()
            Return
        End If

        SetBusy(True)
        Dim result As LoginResult = Nothing
        Dim failure As String = Nothing
        Try
            result = Await Task.Run(Function() AuthService.Login(username, password))
        Catch ex As MySql.Data.MySqlClient.MySqlException
            failure = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Log-in failed with an error.", ex)
            failure = "Could not log in: " & ex.Message
        End Try
        If IsDisposed Then Return
        SetBusy(False)

        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
            Shake()
            Return
        End If

        Select Case result.Status
            Case LoginStatus.Success
                SaveRememberMe(username)
                txtPassword.Clear()
                HideNotice()
                If result.User.MustChangePassword AndAlso Not ReplaceTemporaryPassword(result.User) Then Return
                OpenMainWindow()
                Return
            Case LoginStatus.Pending
                ShowNotice(MessageKind.Warning, result.Message)
            Case LoginStatus.InvalidCredentials
                txtPassword.HasError = True
                ShowNotice(MessageKind.Error, result.Message)
            Case Else
                ShowNotice(MessageKind.Error, result.Message)
        End Select
        txtPassword.Clear()
        txtPassword.Focus()
        Shake()
    End Sub

    ''' <summary>First log-in with a temporary password: a new one must be set before going in.</summary>
    Private Function ReplaceTemporaryPassword(user As User) As Boolean
        Using dlg As New frmChangePassword(user.Username, _settings.GetPasswordPolicy())
            If dlg.ShowDialog(Me) = DialogResult.OK Then
                frmMessage.ShowSuccess(Me, "Password changed", "Your new password is saved. Use it from now on.")
                Return True
            End If
        End Using
        AuthService.Logout(LogoutKind.DeclinedPasswordChange)
        ShowNotice(MessageKind.Info, $"You need to set your own password before using {AppInfo.ProductName}. Log in again when ready.")
        txtPassword.Focus()
        Return False
    End Function

    Private Sub SaveRememberMe(username As String)
        Try
            My.Settings.RememberedUsername = If(chkRememberMe.Checked, username, "")
            My.Settings.Save()
        Catch ex As Exception
            AppLog.Error("Could not save the remembered username.", ex)
        End Try
    End Sub

    Private Sub SetBusy(busy As Boolean)
        _busy = busy
        btnLogin.Enabled = Not busy
        btnForgotPassword.Enabled = Not busy
        btnClear.Enabled = Not busy
        lnkSignUp.Enabled = Not busy
        txtUsername.Enabled = Not busy
        txtPassword.Enabled = Not busy
        btnLogin.Text = If(busy, "Logging in…", "Log in")
        UseWaitCursor = busy
    End Sub

#End Region

#Region "Main window, sign up, forgot password"

    Private Sub OpenMainWindow()
        Dim main As New frmMain()
        AddHandler main.FormClosed, AddressOf MainWindowClosed
        Hide()
        main.Show()
    End Sub

    Private Sub MainWindowClosed(sender As Object, e As FormClosedEventArgs)
        Dim main As frmMain = DirectCast(sender, frmMain)
        RemoveHandler main.FormClosed, AddressOf MainWindowClosed
        If main.LoggedOut Then
            ' Back to the login screen for the next user.
            txtPassword.Clear()
            If Not chkRememberMe.Checked Then txtUsername.Clear()
            Show()
            WindowState = FormWindowState.Maximized
            Activate()
            If main.LogoutReason = LogoutKind.AutoLogout Then
                ShowNotice(MessageKind.Warning,
                           $"You were logged out after {main.AutoLogoutMinutes} minutes without activity. Log in again to continue.")
            Else
                ShowNotice(MessageKind.Info, "You have been logged out.")
            End If
            FocusFirstEmpty()
            LoadStudio()
        Else
            ' The main window was closed: the app ends with it.
            Close()
        End If
    End Sub

    Private Sub OpenSignUp()
        If _busy Then Return
        HideNotice()
        Using dlg As New frmSignUp(_settings.GetPasswordPolicy())
            If dlg.ShowDialog(Me) = DialogResult.OK Then
                txtUsername.Text = dlg.CreatedUsername
                txtPassword.Clear()
                ShowNotice(MessageKind.Info, "Account created. You can log in after an administrator approves it.")
            End If
        End Using
    End Sub

    Private Sub OpenForgotPassword()
        If _busy Then Return
        HideNotice()
        Using dlg As New frmForgotPassword(txtUsername.Text.Trim(), _settings.GetPasswordPolicy())
            If dlg.ShowDialog(Me) = DialogResult.OK Then
                txtUsername.Text = dlg.ResetUsername
                txtPassword.Clear()
                ShowNotice(MessageKind.Success, "Password changed. Log in with your new password.")
                txtPassword.Focus()
            End If
        End Using
    End Sub

#End Region

#Region "Shake"

    Private Sub Shake()
        _shakeStart = DateTime.Now
        tmrShake.Start()
    End Sub

    Private Sub ShakeTick(sender As Object, e As EventArgs)
        Dim restX As Integer = Math.Max(UiHelper.Dpi(24), (pnlPane.ClientSize.Width - cardLogin.Width) \ 2)
        Dim t As Double = (DateTime.Now - _shakeStart).TotalMilliseconds / 420.0
        If t >= 1 Then
            tmrShake.Stop()
            cardLogin.Left = restX
            Return
        End If
        cardLogin.Left = restX + CInt(Math.Sin(t * Math.PI * 6) * UiHelper.Dpi(8) * (1 - t))
    End Sub

#End Region

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            tmrShake.Dispose()
            _settings?.Logo?.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub

#Region "Brand panel"

    ''' <summary>
    ''' Navy panel: concentric lens rings that settle inward as the screen opens, a gold viewfinder
    ''' frame, the lens mark and LENSYNC wordmark, and the studio's logo, name and address at the bottom.
    ''' </summary>
    Private NotInheritable Class BrandPanel
        Inherits Control

        Private Const Motto As String = "INCOME · EXPENSES · REPORTS"
        Private Const Tagline As String = "Accounting management system for photography studios"
        Private ReadOnly _anim As New Timer With {.Interval = 15}
        Private _start As DateTime
        Private _t As Double = 1
        Private _studio As String = ""
        Private _address As String = ""
        Private _logo As Image

        Public Sub New()
            SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or
                     ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
            SetStyle(ControlStyles.Selectable, False)
            BackColor = UiTheme.Navy
            AddHandler _anim.Tick,
                Sub(s, e)
                    _t = Math.Min(1.0, (DateTime.Now - _start).TotalMilliseconds / 700.0)
                    If _t >= 1 Then _anim.Stop()
                    Invalidate()
                End Sub
        End Sub

        Public Sub Animate()
            _start = DateTime.Now
            _t = 0
            _anim.Start()
        End Sub

        ''' <summary>The logo stays owned by the caller (frmLogin's settings object).</summary>
        Public Sub SetStudio(name As String, address As String, logo As Image)
            _studio = If(name, "")
            _address = If(address, "")
            _logo = logo
            Invalidate()
        End Sub

        Private Shared Function EaseOut(t As Double) As Double
            Return 1 - Math.Pow(1 - t, 3)
        End Function

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.Clear(UiTheme.Navy)
            g.SmoothingMode = SmoothingMode.AntiAlias
            g.InterpolationMode = InterpolationMode.HighQualityBicubic
            Dim w As Integer = Width
            Dim h As Integer = Height
            Dim k As Double = EaseOut(_t)
            Dim c As New PointF(w / 2.0F, h * 0.4F)

            ' Lens rings: they settle inward as the screen opens (a focus pull).
            Dim baseR As Single = Math.Min(w, h) * 0.36F
            For i As Integer = 0 To 4
                Dim r As Single = baseR * (1 - i * 0.16F) + CSng(UiHelper.Dpi(30.0F) * (1 - k))
                Using p As New Pen(Color.FromArgb(CInt(255 * k), UiTheme.NavyBorder), If(i = 0, UiHelper.Dpi(1.5F), 1.0F))
                    g.DrawEllipse(p, c.X - r, c.Y - r, r * 2, r * 2)
                End Using
            Next

            ' Gold viewfinder frame; its corners grow in.
            Dim inset As Single = UiHelper.Dpi(32.0F)
            Dim arm As Single = CSng(UiHelper.Dpi(30.0F) * k)
            If arm > 0.5F Then DrawViewfinder(g, New RectangleF(inset, inset, w - inset * 2, h - inset * 2), UiTheme.Gold, arm, UiHelper.Dpi(2.0F))

            ' Captions in the top corners; the motto gives way on a narrow panel.
            Dim capTop As Single = inset + UiHelper.Dpi(18)
            Dim tracking As Single = UiHelper.Dpi(2.0F)
            Dim today As String = DateTime.Now.ToString("ddd · dd MMM yyyy", CultureInfo.GetCultureInfo("en-US")).ToUpperInvariant()
            Dim todayW As Single = UiHelper.MeasureSpaced(g, today, UiTheme.FontCaption, tracking)
            Dim mottoW As Single = UiHelper.MeasureSpaced(g, Motto, UiTheme.FontCaption, tracking)
            If mottoW + todayW + UiHelper.Dpi(24) <= w - inset * 2 - UiHelper.Dpi(36) Then
                UiHelper.DrawSpaced(g, Motto, UiTheme.FontCaption, UiTheme.TextOnNavyMuted, inset + UiHelper.Dpi(18), capTop, tracking)
            End If
            UiHelper.DrawSpaced(g, today, UiTheme.FontCaption, UiTheme.Gold, w - inset - UiHelper.Dpi(18) - todayW, capTop, tracking)

            ' Lens mark centered on the rings; wordmark and tagline under it.
            Dim markS As Single = UiHelper.Dpi(58.0F)
            DrawLensMark(g, New RectangleF(c.X - markS / 2, c.Y - markS / 2, markS, markS), UiTheme.White, UiTheme.Gold, UiHelper.Dpi(2.0F))
            Dim wordTop As Integer = CInt(c.Y + markS / 2 + UiHelper.Dpi(30))
            UiHelper.DrawSpaced(g, AppInfo.ProductName.ToUpperInvariant(), UiTheme.FontTitleLarge, UiTheme.White, c.X, wordTop,
                                UiHelper.Dpi(9.0F), centered:=True)
            Dim tagRect As New Rectangle(CInt(inset * 2), wordTop + UiTheme.FontTitleLarge.Height + UiHelper.Dpi(10),
                                         CInt(w - inset * 4), UiTheme.FontBody.Height * 2 + 4)
            TextRenderer.DrawText(g, Tagline, UiTheme.FontBody, tagRect, UiTheme.TextOnNavyMuted,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix)

            ' Studio logo, name and address, bottom-left inside the frame (from studio_settings).
            Dim left As Integer = CInt(inset + UiHelper.Dpi(18))
            Dim bottom As Integer = CInt(h - inset - UiHelper.Dpi(18))
            Dim addrH As Integer = If(_address.Length > 0, UiTheme.FontSmall.Height, 0)
            Dim nameH As Integer = If(_studio.Length > 0, UiTheme.FontBodyBold.Height, 0)
            Dim textLeft As Integer = left
            If _logo IsNot Nothing Then
                Dim logoS As Integer = UiHelper.Dpi(48)
                Dim logoTop As Integer = bottom - Math.Max(logoS, nameH + addrH)
                Dim scale As Single = Math.Min(logoS / CSng(_logo.Width), logoS / CSng(_logo.Height))
                Dim lw As Integer = CInt(_logo.Width * scale), lh As Integer = CInt(_logo.Height * scale)
                g.DrawImage(_logo, New Rectangle(left + (logoS - lw) \ 2, logoTop + (logoS - lh) \ 2, lw, lh))
                textLeft = left + logoS + UiHelper.Dpi(12)
                bottom = logoTop + (logoS + nameH + addrH) \ 2
            End If
            Dim textW As Integer = CInt(w - inset - UiHelper.Dpi(18)) - textLeft
            Dim nameTop As Integer = bottom - addrH - nameH
            If nameH > 0 Then
                TextRenderer.DrawText(g, _studio, UiTheme.FontBodyBold, New Rectangle(textLeft, nameTop, textW, nameH), UiTheme.White,
                                      TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis Or TextFormatFlags.SingleLine)
            End If
            If addrH > 0 Then
                TextRenderer.DrawText(g, _address, UiTheme.FontSmall, New Rectangle(textLeft, nameTop + nameH, textW, addrH), UiTheme.TextOnNavyMuted,
                                      TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis Or TextFormatFlags.SingleLine)
            End If
        End Sub

        ''' <summary>Four L-shaped corners of a camera viewfinder.</summary>
        Private Shared Sub DrawViewfinder(g As Graphics, r As RectangleF, color As Color, arm As Single, stroke As Single)
            Using p As New Pen(color, stroke) With {.StartCap = LineCap.Square, .EndCap = LineCap.Square}
                g.DrawLines(p, {New PointF(r.Left, r.Top + arm), New PointF(r.Left, r.Top), New PointF(r.Left + arm, r.Top)})
                g.DrawLines(p, {New PointF(r.Right - arm, r.Top), New PointF(r.Right, r.Top), New PointF(r.Right, r.Top + arm)})
                g.DrawLines(p, {New PointF(r.Right, r.Bottom - arm), New PointF(r.Right, r.Bottom), New PointF(r.Right - arm, r.Bottom)})
                g.DrawLines(p, {New PointF(r.Left + arm, r.Bottom), New PointF(r.Left, r.Bottom), New PointF(r.Left, r.Bottom - arm)})
            End Using
        End Sub

        ''' <summary>The lens mark: two rings inside viewfinder brackets.</summary>
        Private Shared Sub DrawLensMark(g As Graphics, r As RectangleF, color As Color, bracketColor As Color, stroke As Single)
            DrawViewfinder(g, r, bracketColor, r.Width * 0.28F, stroke)
            Using pen As New Pen(color, stroke)
                Dim cx As Single = r.X + r.Width / 2, cy As Single = r.Y + r.Height / 2
                Dim d1 As Single = r.Width * 0.52F, d2 As Single = r.Width * 0.24F
                g.DrawEllipse(pen, cx - d1 / 2, cy - d1 / 2, d1, d1)
                g.DrawEllipse(pen, cx - d2 / 2, cy - d2 / 2, d2, d2)
            End Using
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then _anim.Dispose()
            MyBase.Dispose(disposing)
        End Sub

    End Class

#End Region

End Class
