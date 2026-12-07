Imports System.Drawing.Drawing2D
Imports System.Globalization

''' <summary>
''' Log-in window (maximized), split screen:
''' - left: the LenSync brand panel (navy gradient with soft glows, logo, headline, what the system
'''   does, and the studio's name / address / logo in a frosted card at the bottom);
''' - right: a clean white pane with the sign-in form: Username and Password (with icons, a focus halo
'''   and an eye button to show / hide the password), Remember me switch, Forgot password link,
'''   Log in + Clear, and a Sign up link.
''' The studio's name, address and logo come from studio_settings.
''' This form is the application's main form: it hides while frmMain is open and comes back on logout.
''' </summary>
Public Class frmLogin
    Inherits frmBaseWindow

    Private Const FormWidth96 As Integer = 380
    Private Const Heading As String = "Welcome back"
    Private Shared ReadOnly Subtitle As String = $"Log in to your {AppInfo.ProductName} account to continue."

    Private ReadOnly pnlBrand As New BrandPanel()
    Private ReadOnly pnlPane As New Panel()
    Private ReadOnly ntcDevMode As New NoticeBar()
    Private ReadOnly pnlForm As New Panel()
    Private ReadOnly lblUsername As New Label()
    Private ReadOnly lblPassword As New Label()
    Private ReadOnly lblCaps As New Label()
    Private ReadOnly txtUsername As New RoundedTextBox()
    Private ReadOnly txtPassword As New RoundedTextBox()
    Private ReadOnly chkRememberMe As New ToggleSwitch()
    Private ReadOnly lnkForgotPassword As New LinkLabel()
    Private ReadOnly ntcMessage As New NoticeBar()
    Private ReadOnly btnLogin As New RoundedButton()

    Private ReadOnly lblNoAccount As New Label()
    Private ReadOnly lnkSignUp As New LinkLabel()
    Private ReadOnly lblFooter As New Label()
    Private ReadOnly tmrShake As New Timer With {.Interval = 15}

    Private _settings As StudioSettings = StudioSettings.Defaults()
    Private _busy As Boolean
    Private _noticeShown As Boolean
    Private _shakeStart As DateTime
    Private _subtitleTop As Integer
    Private _subtitleHeight As Integer
    Private _dividerTop As Integer

    Public Sub New()
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None   ' every size below goes through UiHelper.Dpi
        Text = AppInfo.ProductTitle
        BackColor = UiTheme.White
        KeyPreview = True
        BuildControls()
        ResumeLayout(False)
    End Sub

    Private Sub BuildControls()
        pnlPane.BackColor = UiTheme.White
        pnlPane.AutoScroll = True
        pnlForm.BackColor = UiTheme.White
        UiHelper.SetDoubleBuffered(pnlForm)
        AddHandler pnlForm.Paint, AddressOf PaintFormHeader

        StyleCaption(lblUsername, "Username")
        StyleCaption(lblPassword, "Password")
        lblCaps.Text = "Caps Lock is on"
        lblCaps.Font = UiTheme.FontLabel
        lblCaps.ForeColor = UiTheme.DarkGold
        lblCaps.BackColor = UiTheme.White
        lblCaps.TextAlign = ContentAlignment.BottomRight
        lblCaps.Visible = False

        For Each txt In {txtUsername, txtPassword}
            txt.FocusRing = True
            txt.SoftFill = True
            txt.Radius = 12
        Next
        txtUsername.IconGlyph = Icons.Account
        txtUsername.PlaceholderText = "Enter your username"
        txtUsername.MaxLength = 50
        txtPassword.IconGlyph = Icons.Lock
        txtPassword.PlaceholderText = "Enter your password"
        txtPassword.MaxLength = PasswordPolicy.MaxLength
        txtPassword.UseSystemPasswordChar = True
        txtPassword.ShowPasswordToggle = True

        chkRememberMe.Text = "Remember me"
        chkRememberMe.BackColor = UiTheme.White

        StyleLink(lnkForgotPassword, "Forgot password?")
        StyleLink(lnkSignUp, "Create an account")

        btnLogin.Text = "Log in   " & ChrW(&H2192)
        btnLogin.ButtonStyle = RoundedButtonStyle.Primary
        btnLogin.Radius = 12


        lblNoAccount.Text = $"New to {AppInfo.ProductName}?"
        lblNoAccount.Font = UiTheme.FontSmall
        lblNoAccount.ForeColor = UiTheme.TextMuted
        lblNoAccount.BackColor = UiTheme.White
        lblNoAccount.AutoSize = True

        lblFooter.Font = UiTheme.FontSmall
        lblFooter.ForeColor = UiTheme.TextMuted
        lblFooter.BackColor = UiTheme.White
        lblFooter.TextAlign = ContentAlignment.MiddleCenter
        lblFooter.AutoEllipsis = True

        pnlForm.Controls.AddRange(New Control() {lblUsername, txtUsername, lblPassword, lblCaps, txtPassword,
                                                 chkRememberMe, lnkForgotPassword, ntcMessage, btnLogin,
                                                 lblNoAccount, lnkSignUp})
        pnlPane.Controls.AddRange(New Control() {ntcDevMode, pnlForm, lblFooter})
        Controls.Add(pnlPane)
        Controls.Add(pnlBrand)

        txtUsername.TabIndex = 0
        txtPassword.TabIndex = 1
        chkRememberMe.TabIndex = 2
        lnkForgotPassword.TabIndex = 3
        btnLogin.TabIndex = 4
        lnkSignUp.TabIndex = 5
        AcceptButton = btnLogin

        AddHandler btnLogin.Click, Sub(s, e) DoLogin()

        AddHandler lnkForgotPassword.LinkClicked, Sub(s, e) OpenForgotPassword()
        AddHandler lnkSignUp.LinkClicked, Sub(s, e) OpenSignUp()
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
        lbl.BackColor = UiTheme.White
        lbl.AutoSize = False
        lbl.TextAlign = ContentAlignment.BottomLeft
    End Sub

    Private Shared Sub StyleLink(lnk As LinkLabel, text As String)
        lnk.Text = text
        lnk.Font = UiTheme.FontLabel
        lnk.AutoSize = True
        lnk.BackColor = UiTheme.White
        lnk.LinkColor = UiTheme.DarkGold
        lnk.ActiveLinkColor = UiTheme.Navy
        lnk.VisitedLinkColor = UiTheme.DarkGold
        lnk.DisabledLinkColor = UiTheme.TextDisabled
        lnk.LinkBehavior = LinkBehavior.HoverUnderline
    End Sub

#Region "Layout"

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        MyBase.OnLayout(e)
        If pnlBrand Is Nothing Then Return
        Dim w As Integer = ClientSize.Width
        Dim h As Integer = ClientSize.Height
        ' Brand panel takes 46% of the width, at least 340 px; the form gets the rest.
        Dim brandW As Integer = Math.Max(UiHelper.Dpi(340), CInt(w * 0.46))
        pnlBrand.Bounds = New Rectangle(0, 0, brandW, h)
        pnlPane.Bounds = New Rectangle(brandW, 0, Math.Max(0, w - brandW), h)
        LayoutPane()
    End Sub

    ''' <summary>Positions everything inside the form block, then centers the block in the right-hand pane.</summary>
    Private Sub LayoutPane()
        If pnlPane Is Nothing OrElse pnlForm Is Nothing Then Return
        Dim fw As Integer = UiHelper.Dpi(FormWidth96)
        Dim ring As Integer = txtUsername.FocusRingWidth   ' inputs draw their focus halo inside their bounds
        Dim x As Integer = ring                            ' left edge of the visible column

        ' Header (painted): heading and subtitle.
        _subtitleTop = UiTheme.FontTitleLarge.Height + UiHelper.Dpi(6)
        _subtitleHeight = TextRenderer.MeasureText(Subtitle, UiTheme.FontBody, New Size(fw, 0),
                                                   TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding).Height
        Dim y As Integer = _subtitleTop + _subtitleHeight + UiHelper.Dpi(30)

        Dim labelH As Integer = UiTheme.FontLabel.Height + UiHelper.Dpi(2)
        Dim fieldH As Integer = UiHelper.Dpi(46) + ring * 2
        lblUsername.Bounds = New Rectangle(x, y, fw, labelH)
        txtUsername.Bounds = New Rectangle(x - ring, lblUsername.Bottom + UiHelper.Dpi(7) - ring, fw + ring * 2, fieldH)
        y = txtUsername.Bottom - ring + UiHelper.Dpi(18)
        lblPassword.Bounds = New Rectangle(x, y, fw \ 2, labelH)
        lblCaps.Bounds = New Rectangle(x + fw \ 2, y, fw - fw \ 2, labelH)
        txtPassword.Bounds = New Rectangle(x - ring, lblPassword.Bottom + UiHelper.Dpi(7) - ring, fw + ring * 2, fieldH)
        y = txtPassword.Bottom - ring + UiHelper.Dpi(16)

        chkRememberMe.Size = chkRememberMe.PreferredSize
        Dim rowH As Integer = Math.Max(chkRememberMe.Height, lnkForgotPassword.Height)
        chkRememberMe.Location = New Point(x - UiHelper.Dpi(2), y + (rowH - chkRememberMe.Height) \ 2)
        lnkForgotPassword.Location = New Point(x + fw - lnkForgotPassword.Width, y + (rowH - lnkForgotPassword.Height) \ 2)
        y += rowH + UiHelper.Dpi(24)

        If _noticeShown Then
            ntcMessage.Bounds = New Rectangle(x, y, fw, ntcMessage.PreferredHeightFor(fw))
            y = ntcMessage.Bottom + UiHelper.Dpi(16)
        End If

        Dim buttonH As Integer = UiHelper.Dpi(48)

        btnLogin.Bounds = New Rectangle(x, y, fw, buttonH)

        y = btnLogin.Bottom + UiHelper.Dpi(28)

        _dividerTop = y   ' painted
        y += UiHelper.Dpi(24)
        Dim linkW As Integer = lblNoAccount.Width + UiHelper.Dpi(4) + lnkSignUp.Width
        Dim linkX As Integer = x + (fw - linkW) \ 2
        Dim linkH As Integer = Math.Max(lblNoAccount.Height, lnkSignUp.Height)
        lblNoAccount.Location = New Point(linkX, y + (linkH - lblNoAccount.Height) \ 2)
        lnkSignUp.Location = New Point(lblNoAccount.Right + UiHelper.Dpi(4), y + (linkH - lnkSignUp.Height) \ 2)
        y += linkH

        Dim blockW As Integer = fw + ring * 2
        Dim blockH As Integer = y + ring

        ' Pane: optional DEV MODE banner on top, footer at the bottom, form centered in between.
        Dim paneW As Integer = pnlPane.ClientSize.Width
        Dim paneH As Integer = pnlPane.ClientSize.Height
        Dim margin As Integer = UiHelper.Dpi(28)
        Dim top As Integer = margin
        If ntcDevMode.Visible OrElse EmailService.IsDevMode Then
            Dim bannerW As Integer = Math.Min(paneW - margin * 2, blockW + UiHelper.Dpi(120))
            ntcDevMode.Bounds = New Rectangle((paneW - bannerW) \ 2, margin, bannerW, ntcDevMode.PreferredHeightFor(bannerW))
            top = ntcDevMode.Bottom + UiHelper.Dpi(16)
        End If
        Dim footerH As Integer = UiTheme.FontSmall.Height + UiHelper.Dpi(8)
        Dim usable As Integer = paneH - top - footerH - margin
        Dim blockTop As Integer = top + Math.Max(0, (usable - blockH) \ 2)
        Dim blockLeft As Integer = Math.Max(margin, (paneW - blockW) \ 2)
        If tmrShake.Enabled Then
            pnlForm.Size = New Size(blockW, blockH)
            pnlForm.Top = blockTop
        Else
            pnlForm.Bounds = New Rectangle(blockLeft, blockTop, blockW, blockH)
        End If
        lblFooter.Bounds = New Rectangle(margin, Math.Max(pnlForm.Bottom + margin, paneH - footerH - margin \ 2),
                                         Math.Max(0, paneW - margin * 2), footerH)
        pnlForm.Invalidate()
    End Sub

    Private Sub PaintFormHeader(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        Dim ring As Integer = txtUsername.FocusRingWidth
        Dim fw As Integer = UiHelper.Dpi(FormWidth96)
        TextRenderer.DrawText(g, Heading, UiTheme.FontTitleLarge, New Point(ring - UiHelper.Dpi(2), 0), UiTheme.TextPrimary,
                              TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding)
        TextRenderer.DrawText(g, Subtitle, UiTheme.FontBody, New Rectangle(ring, _subtitleTop, fw, _subtitleHeight + UiHelper.Dpi(4)),
                              UiTheme.TextMuted, TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding)
        Using p As New Pen(UiTheme.CardBorder, Math.Max(1.0F, UiHelper.Dpi(1.0F)))
            g.DrawLine(p, ring, _dividerTop, ring + fw, _dividerTop)
        End Using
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
        txtPassword.ConcealPassword()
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
        lnkForgotPassword.Enabled = Not busy
        chkRememberMe.Enabled = Not busy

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
            ElseIf main.LogoutReason = LogoutKind.EndedByAdmin Then
                ShowNotice(MessageKind.Warning,
                           "You were logged out: the administrator ended your session or changed your account. " &
                           "Log in again, or contact the administrator if you can't.")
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
        Dim restX As Integer = Math.Max(UiHelper.Dpi(24), (pnlPane.ClientSize.Width - pnlForm.Width) \ 2)
        Dim t As Double = (DateTime.Now - _shakeStart).TotalMilliseconds / 420.0
        If t >= 1 Then
            tmrShake.Stop()
            pnlForm.Left = restX
            Return
        End If
        pnlForm.Left = restX + CInt(Math.Sin(t * Math.PI * 6) * UiHelper.Dpi(8) * (1 - t))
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
    ''' Left half of the login screen. A navy gradient with soft gold and blue glows, faint lens rings and
    ''' a dot grid (cached in a bitmap, redrawn only on resize); over it the LenSync logo and date, a
    ''' headline, what the system does, and the studio's logo / name / address in a frosted card.
    ''' Everything fades in and rises into place, one piece after another, when the screen opens.
    ''' </summary>
    Private NotInheritable Class BrandPanel
        Inherits Control

        Private Const Eyebrow As String = "ACCOUNTING FOR PHOTO STUDIOS"
        Private Const HeadlineTop As String = "Every peso,"
        Private Const HeadlineBottom As String = "in sharp focus."
        Private Const Tagline As String = "Income, expenses and financial reports for your studio, kept accurate and in one place."
        Private Shared ReadOnly Features As String()() = {
            New String() {Icons.Income, "Income monitoring", "Payments from billing, verified before they count."},
            New String() {Icons.Expenses, "Expense tracking", "Inventory purchases and operating costs together."},
            New String() {Icons.Reports, "Financial reports", "Statements built from posted records, ready to export."}
        }

        Private ReadOnly _anim As New Timer With {.Interval = 15}
        Private _start As DateTime
        Private _t As Double            ' 0..1 over the opening animation; stays 1 afterwards
        Private _studio As String = ""
        Private _address As String = ""
        Private _logo As Image
        Private _background As Bitmap

        Public Sub New()
            SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or
                     ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
            SetStyle(ControlStyles.Selectable, False)
            BackColor = UiTheme.Navy
            AddHandler _anim.Tick,
                Sub(s, e)
                    _t = Math.Min(1.0, (DateTime.Now - _start).TotalMilliseconds / 1100.0)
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

        ''' <summary>Eased progress of one element that starts <paramref name="delay"/> into the animation.</summary>
        Private Function Progress(delay As Double) As Single
            Dim x As Double = Math.Max(0.0, Math.Min(1.0, (_t - delay) / 0.5))
            Return CSng(1 - Math.Pow(1 - x, 3))
        End Function

        ''' <summary>A color faded in from the navy behind it (GDI text has no alpha).</summary>
        Private Shared Function Fade(c As Color, p As Single) As Color
            Return UiHelper.Blend(UiTheme.Navy, c, p)
        End Function

        Private Shared Function Rise(p As Single) As Integer
            Return CInt((1 - p) * UiHelper.Dpi(16))
        End Function

#Region "Background"

        Protected Overrides Sub OnSizeChanged(e As EventArgs)
            MyBase.OnSizeChanged(e)
            _background?.Dispose()
            _background = Nothing
        End Sub

        Private Sub EnsureBackground()
            Dim w As Integer = Width, h As Integer = Height
            If w <= 0 OrElse h <= 0 Then Return
            If _background IsNot Nothing AndAlso _background.Width = w AndAlso _background.Height = h Then Return
            _background?.Dispose()
            _background = New Bitmap(w, h)
            Using g As Graphics = Graphics.FromImage(_background)
                g.SmoothingMode = SmoothingMode.AntiAlias
                Using lg As New LinearGradientBrush(New Rectangle(0, 0, w, h), UiTheme.NavyDeep, UiTheme.NavyLift,
                                                    LinearGradientMode.ForwardDiagonal)
                    lg.InterpolationColors = New ColorBlend() With {
                        .Colors = {UiTheme.NavyDeep, UiTheme.Navy, UiTheme.NavyLift},
                        .Positions = {0.0F, 0.55F, 1.0F}}
                    g.FillRectangle(lg, 0, 0, w, h)
                End Using

                Dim big As Single = Math.Max(w, h)
                DrawGlow(g, New PointF(w * 0.95F, h * 0.05F), big * 0.55F, UiTheme.Gold, 52)
                DrawGlow(g, New PointF(w * 0.02F, h * 1.0F), big * 0.6F, UiTheme.SecondaryBlue, 120)

                ' Lens rings, bottom-right, mostly outside the panel; one of them gold.
                Dim c As New PointF(w * 1.02F, h * 0.92F)
                Dim baseR As Single = Math.Min(w, h)
                For i As Integer = 0 To 5
                    Dim r As Single = baseR * (0.14F + i * 0.1F)
                    Dim ringColor As Color = If(i = 2, Color.FromArgb(70, UiTheme.Gold), Color.FromArgb(22, UiTheme.White))
                    Using p As New Pen(ringColor, If(i = 2, UiHelper.Dpi(1.5F), 1.0F))
                        g.DrawEllipse(p, c.X - r, c.Y - r, r * 2, r * 2)
                    End Using
                Next

                ' Dot grid that fades out towards the bottom-left.
                Dim stepPx As Integer = UiHelper.Dpi(22)
                Dim dot As Single = UiHelper.Dpi(1.6F)
                Using b As New SolidBrush(UiTheme.White)
                    For y As Integer = stepPx \ 2 To h Step stepPx
                        For x As Integer = stepPx \ 2 To w Step stepPx
                            Dim a As Integer = CInt(34 * (x / CSng(w)) * (1 - y / CSng(h)))
                            If a < 3 Then Continue For
                            b.Color = Color.FromArgb(a, UiTheme.White)
                            g.FillEllipse(b, x - dot / 2, y - dot / 2, dot, dot)
                        Next
                    Next
                End Using
            End Using
        End Sub

        Private Shared Sub DrawGlow(g As Graphics, center As PointF, radius As Single, glowColor As Color, alpha As Integer)
            Using path As New GraphicsPath()
                path.AddEllipse(center.X - radius, center.Y - radius, radius * 2, radius * 2)
                Using b As New PathGradientBrush(path)
                    b.CenterPoint = center
                    b.CenterColor = Color.FromArgb(alpha, glowColor)
                    b.SurroundColors = {Color.FromArgb(0, glowColor)}
                    ' Ease the falloff so the glow has no visible edge.
                    b.Blend = New Blend() With {.Factors = {0.0F, 0.25F, 0.65F, 1.0F}, .Positions = {0.0F, 0.4F, 0.75F, 1.0F}}
                    g.FillPath(b, path)
                End Using
            End Using
        End Sub

#End Region

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            EnsureBackground()
            If _background IsNot Nothing Then g.DrawImageUnscaled(_background, 0, 0) Else g.Clear(UiTheme.Navy)
            g.SmoothingMode = SmoothingMode.AntiAlias
            g.InterpolationMode = InterpolationMode.HighQualityBicubic

            Dim w As Integer = Width
            Dim h As Integer = Height
            Dim pad As Integer = If(w < UiHelper.Dpi(520), UiHelper.Dpi(36), UiHelper.Dpi(64))
            Dim contentW As Integer = Math.Max(0, Math.Min(w - pad * 2, UiHelper.Dpi(470)))
            Const oneLine As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or
                                               TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis

            ' 1) Logo lockup top-left, today's date top-right.
            Dim top As Integer = UiHelper.Dpi(48)
            Dim pLogo As Single = Progress(0)
            Dim markS As Integer = UiHelper.Dpi(42)
            DrawAppMark(g, New Rectangle(pad, top, markS, markS), pLogo)
            Dim wordX As Integer = pad + markS + UiHelper.Dpi(14)
            Dim wordW As Integer = UiHelper.TextWidth(g, AppInfo.ProductName, UiTheme.FontBrand)
            TextRenderer.DrawText(g, AppInfo.ProductName, UiTheme.FontBrand, New Rectangle(wordX, top, wordW + UiHelper.Dpi(4), markS),
                                  Fade(UiTheme.White, pLogo), oneLine Or TextFormatFlags.VerticalCenter)
            Dim tracking As Single = UiHelper.Dpi(2.0F)
            Dim today As String = DateTime.Now.ToString("ddd · dd MMM yyyy", CultureInfo.GetCultureInfo("en-US")).ToUpperInvariant()
            Dim todayW As Single = UiHelper.MeasureSpaced(g, today, UiTheme.FontCaption, tracking)
            If wordX + wordW + UiHelper.Dpi(24) + todayW <= w - pad Then
                UiHelper.DrawSpaced(g, today, UiTheme.FontCaption, Fade(UiTheme.Gold, pLogo), w - pad - todayW,
                                    top + (markS - UiTheme.FontCaption.Height) / 2.0F, tracking)
            End If

            ' 2) Studio card at the bottom (from studio_settings).
            Dim cardH As Integer = UiHelper.Dpi(72)
            Dim cardBottom As Integer = h - UiHelper.Dpi(44)
            Dim hasStudio As Boolean = _studio.Length > 0 OrElse _logo IsNot Nothing
            Dim areaBottom As Integer = cardBottom - UiHelper.Dpi(32)
            If hasStudio Then
                Dim pCard As Single = Progress(0.5)
                Dim cardRect As New Rectangle(pad, cardBottom - cardH + Rise(pCard), Math.Min(contentW, UiHelper.Dpi(380)), cardH)
                DrawStudioCard(g, cardRect, pCard)
                areaBottom = cardBottom - cardH - UiHelper.Dpi(32)
            End If
            Dim areaTop As Integer = top + markS + UiHelper.Dpi(32)
            Dim avail As Integer = areaBottom - areaTop

            ' 3) Hero block, centered in the space between. The big headline steps down on a narrow
            '    panel; the feature list, then the tagline, give way on a short one.
            Dim headFont As Font = UiTheme.FontDisplay
            If Math.Max(UiHelper.TextWidth(g, HeadlineTop, headFont), UiHelper.TextWidth(g, HeadlineBottom, headFont)) > contentW Then
                headFont = UiTheme.FontTitleLarge
            End If
            Dim lineH As Integer = headFont.Height
            Dim eyebrowH As Integer = UiTheme.FontCaption.Height
            Dim bodyH As Integer = TextRenderer.MeasureText(g, Tagline, UiTheme.FontBody, New Size(contentW, 0),
                                                           TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix).Height
            Dim rowH As Integer = UiHelper.Dpi(44)
            Dim rowGap As Integer = UiHelper.Dpi(16)
            Dim featuresH As Integer = Features.Length * rowH + (Features.Length - 1) * rowGap
            Dim heroH As Integer = eyebrowH + UiHelper.Dpi(16) + lineH * 2
            Dim showBody As Boolean = heroH + UiHelper.Dpi(18) + bodyH <= avail
            If showBody Then heroH += UiHelper.Dpi(18) + bodyH
            Dim showFeatures As Boolean = heroH + UiHelper.Dpi(40) + featuresH <= avail
            If showFeatures Then heroH += UiHelper.Dpi(40) + featuresH
            Dim y As Integer = areaTop + Math.Max(0, (avail - heroH) \ 2)

            Dim p As Single = Progress(0.08)
            UiHelper.DrawSpaced(g, Eyebrow, UiTheme.FontCaption, Fade(UiTheme.Gold, p), pad, y + Rise(p), tracking)
            y += eyebrowH + UiHelper.Dpi(16)

            p = Progress(0.14)
            TextRenderer.DrawText(g, HeadlineTop, headFont, New Rectangle(pad - UiHelper.Dpi(2), y + Rise(p), contentW, lineH),
                                  Fade(UiTheme.White, p), oneLine)
            TextRenderer.DrawText(g, HeadlineBottom, headFont, New Rectangle(pad - UiHelper.Dpi(2), y + lineH + Rise(p), contentW, lineH),
                                  Fade(UiTheme.Gold, p), oneLine)
            y += lineH * 2

            If showBody Then
                y += UiHelper.Dpi(18)
                p = Progress(0.22)
                TextRenderer.DrawText(g, Tagline, UiTheme.FontBody, New Rectangle(pad, y + Rise(p), contentW, bodyH),
                                      Fade(UiTheme.TextOnNavyMuted, p), TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix)
                y += bodyH
            End If

            If showFeatures Then
                y += UiHelper.Dpi(40)
                For i As Integer = 0 To Features.Length - 1
                    p = Progress(0.3 + i * 0.08)
                    DrawFeature(g, Features(i), New Rectangle(pad, y + Rise(p), contentW, rowH), p)
                    y += rowH + rowGap
                Next
            End If
        End Sub

        ''' <summary>The app mark: a gold rounded square with a navy lens (two rings and a glint).</summary>
        Private Shared Sub DrawAppMark(g As Graphics, r As Rectangle, p As Single)
            Using path As GraphicsPath = UiHelper.RoundedRect(New RectangleF(r.X, r.Y, r.Width, r.Height), UiHelper.Dpi(12.0F))
                Using b As New SolidBrush(Fade(UiTheme.Gold, p))
                    g.FillPath(b, path)
                End Using
            End Using
            Dim cx As Single = r.X + r.Width / 2.0F, cy As Single = r.Y + r.Height / 2.0F
            Dim d1 As Single = r.Width * 0.56F, d2 As Single = r.Width * 0.24F
            Using pen As New Pen(UiTheme.Navy, UiHelper.Dpi(2.2F))
                g.DrawEllipse(pen, cx - d1 / 2, cy - d1 / 2, d1, d1)
                g.DrawEllipse(pen, cx - d2 / 2, cy - d2 / 2, d2, d2)
            End Using
            Dim dot As Single = UiHelper.Dpi(4.0F)
            Using b As New SolidBrush(UiTheme.Navy)
                g.FillEllipse(b, r.X + r.Width * 0.76F - dot / 2, r.Y + r.Height * 0.24F - dot / 2, dot, dot)
            End Using
        End Sub

        ''' <summary>A rounded frosted-glass rectangle (alpha scaled by the fade-in).</summary>
        Private Shared Sub DrawGlass(g As Graphics, r As Rectangle, radius As Single, p As Single)
            Using path As GraphicsPath = UiHelper.RoundedRect(New RectangleF(r.X, r.Y, r.Width - 1, r.Height - 1), radius)
                Using b As New SolidBrush(Color.FromArgb(CInt(UiTheme.GlassOnNavy.A * p), UiTheme.GlassOnNavy))
                    g.FillPath(b, path)
                End Using
                Using pen As New Pen(Color.FromArgb(CInt(UiTheme.GlassBorderOnNavy.A * p), UiTheme.GlassBorderOnNavy), 1.0F)
                    g.DrawPath(pen, path)
                End Using
            End Using
        End Sub

        Private Shared Sub DrawFeature(g As Graphics, feature As String(), r As Rectangle, p As Single)
            Dim chip As New Rectangle(r.X, r.Y, r.Height, r.Height)
            DrawGlass(g, chip, UiHelper.Dpi(12.0F), p)
            Icons.Draw(g, feature(0), UiTheme.FontIcon, Fade(UiTheme.Gold, p), chip)
            Dim textX As Integer = chip.Right + UiHelper.Dpi(16)
            Dim textW As Integer = Math.Max(0, r.Right - textX)
            Dim titleH As Integer = UiTheme.FontBodyBold.Height
            Dim descH As Integer = UiTheme.FontSmall.Height
            Dim textTop As Integer = r.Y + (r.Height - titleH - descH - UiHelper.Dpi(2)) \ 2
            Const flags As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or
                                             TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
            TextRenderer.DrawText(g, feature(1), UiTheme.FontBodyBold, New Rectangle(textX, textTop, textW, titleH),
                                  Fade(UiTheme.White, p), flags)
            TextRenderer.DrawText(g, feature(2), UiTheme.FontSmall, New Rectangle(textX, textTop + titleH + UiHelper.Dpi(2), textW, descH),
                                  Fade(UiTheme.TextOnNavyMuted, p), flags)
        End Sub

        ''' <summary>Studio logo (or a camera glyph), name and address in a frosted card.</summary>
        Private Sub DrawStudioCard(g As Graphics, r As Rectangle, p As Single)
            DrawGlass(g, r, UiHelper.Dpi(16.0F), p)
            Dim inner As Integer = UiHelper.Dpi(14)
            Dim logoS As Integer = r.Height - inner * 2
            Dim logoRect As New Rectangle(r.X + inner, r.Y + inner, logoS, logoS)
            If _logo IsNot Nothing Then
                Using path As GraphicsPath = UiHelper.RoundedRect(New RectangleF(logoRect.X, logoRect.Y, logoS, logoS), UiHelper.Dpi(10.0F))
                    Using b As New SolidBrush(Fade(UiTheme.White, p))
                        g.FillPath(b, path)
                    End Using
                End Using
                Dim fit As Integer = logoS - UiHelper.Dpi(8)
                Dim scale As Single = Math.Min(fit / CSng(_logo.Width), fit / CSng(_logo.Height))
                Dim lw As Integer = CInt(_logo.Width * scale), lh As Integer = CInt(_logo.Height * scale)
                g.DrawImage(_logo, New Rectangle(logoRect.X + (logoS - lw) \ 2, logoRect.Y + (logoS - lh) \ 2, lw, lh))
            Else
                DrawGlass(g, logoRect, UiHelper.Dpi(10.0F), p)
                Icons.Draw(g, Icons.Camera, UiTheme.FontIcon, Fade(UiTheme.Gold, p), logoRect)
            End If

            Dim textX As Integer = logoRect.Right + UiHelper.Dpi(14)
            Dim textW As Integer = Math.Max(0, r.Right - inner - textX)
            Dim nameH As Integer = If(_studio.Length > 0, UiTheme.FontBodyBold.Height, 0)
            Dim addrH As Integer = If(_address.Length > 0, UiTheme.FontSmall.Height, 0)
            Dim textTop As Integer = r.Y + (r.Height - nameH - addrH - If(addrH > 0, UiHelper.Dpi(2), 0)) \ 2
            Const flags As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or
                                             TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
            If nameH > 0 Then
                TextRenderer.DrawText(g, _studio, UiTheme.FontBodyBold, New Rectangle(textX, textTop, textW, nameH), Fade(UiTheme.White, p), flags)
            End If
            If addrH > 0 Then
                TextRenderer.DrawText(g, _address, UiTheme.FontSmall, New Rectangle(textX, textTop + nameH + UiHelper.Dpi(2), textW, addrH),
                                      Fade(UiTheme.TextOnNavyMuted, p), flags)
            End If
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then
                _anim.Dispose()
                _background?.Dispose()
            End If
            MyBase.Dispose(disposing)
        End Sub

    End Class

#End Region

End Class
