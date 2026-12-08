Imports MySql.Data.MySqlClient

''' <summary>
''' My Account (Phase 8): the logged-in user's own profile and password. Staff open it from the sidebar; the
''' administrator from Settings. Profile: full name, email and contact number (username and role are shown, but
''' only an administrator changes them in User Management). Change password: the current password, a new one that
''' meets the studio's password rules (same meter as sign-up) and its confirmation. Everything goes through
''' AccountService, which only touches the caller's own row and writes the audit rows.
''' </summary>
Public Class ucMyAccount
    Inherits UserControl
    Implements IStudioNameScreen

    Public Event CloseRequested As EventHandler
    Public Event DataLoaded As EventHandler

    Private Const MinContentWidth96 As Integer = 1000
    Private Const PadX96 As Integer = 24
    Private Const TopPad96 As Integer = 18
    Private Const BottomPad96 As Integer = 18
    Private Const Gap96 As Integer = 16
    Private Const CardPad96 As Integer = 24
    Private Const FieldHeight96 As Integer = 40
    Private Const MaxCardWidth96 As Integer = 620

    Private ReadOnly pnlPage As New Panel()
    Private ReadOnly btnClose As New RoundedButton()
    Private ReadOnly cardProfile As New RoundedPanel()
    Private ReadOnly cardPassword As New RoundedPanel()
    Private ReadOnly cardInfo As New RoundedPanel()

    Private ReadOnly txtFullName As New RoundedTextBox()
    Private ReadOnly txtUsername As New RoundedTextBox()
    Private ReadOnly txtEmail As New RoundedTextBox()
    Private ReadOnly txtContact As New RoundedTextBox()
    Private ReadOnly btnSaveProfile As New RoundedButton()
    Private ReadOnly ntcProfile As New NoticeBar()

    Private ReadOnly txtCurrent As New RoundedTextBox()
    Private ReadOnly txtNew As New RoundedTextBox()
    Private ReadOnly txtConfirm As New RoundedTextBox()
    Private ReadOnly mtrStrength As New PasswordStrengthMeter()
    Private ReadOnly btnChangePassword As New RoundedButton()
    Private ReadOnly ntcPassword As New NoticeBar()

    Private ReadOnly fldInfo As New DetailFieldColumns()
    Private ReadOnly _labels As New Dictionary(Of Control, Label)
    Private ReadOnly tips As New ToolTip()

    Private _studioName As String
    Private _account As UserRow
    Private _policy As PasswordPolicy
    Private _busy As Boolean
    Private _loadError As String

    Public Sub New(Optional studioName As String = "")
        _studioName = If(studioName, "")
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        BackColor = UiTheme.PageBackground
        Font = UiTheme.FontBody
        DoubleBuffered = True
        AutoScroll = True
        pnlPage.BackColor = UiTheme.PageBackground
        UiHelper.SetDoubleBuffered(pnlPage)
        AddHandler pnlPage.Paint, AddressOf PaintHeader

        btnClose.Text = "Close"
        btnClose.ButtonStyle = RoundedButtonStyle.Secondary
        tips.SetToolTip(btnClose, "Back to the dashboard")
        AddHandler btnClose.Click, Sub(s, e) RaiseEvent CloseRequested(Me, EventArgs.Empty)

        For Each c In {cardProfile, cardPassword, cardInfo}
            c.BackColor = UiTheme.White
            c.Radius = UiTheme.RadiusTile
            UiHelper.SetDoubleBuffered(c)
            AddHandler c.Paint, AddressOf PaintCardTitle
        Next

        Field(cardProfile, txtFullName, "Full Name", "Enter your full name", UserRules.MaxFullName)
        Field(cardProfile, txtUsername, "Username", "", 50)
        txtUsername.ReadOnly = True
        tips.SetToolTip(txtUsername, "Only the administrator can change usernames (User Management)")
        Field(cardProfile, txtEmail, "Email Address", "Enter your email", UserRules.MaxEmail)
        Field(cardProfile, txtContact, "Contact Number", "Enter your contact number", UserRules.MaxContact)
        btnSaveProfile.Text = "Save changes"
        btnSaveProfile.ButtonStyle = RoundedButtonStyle.Primary
        AddHandler btnSaveProfile.Click, Sub(s, e) SaveProfile()
        ntcProfile.Visible = False
        cardProfile.Controls.AddRange(New Control() {btnSaveProfile, ntcProfile})

        Field(cardPassword, txtCurrent, "Current Password", "Your current password", PasswordPolicy.MaxLength)
        Field(cardPassword, txtNew, "New Password", "Choose a new password", PasswordPolicy.MaxLength)
        Field(cardPassword, txtConfirm, "Confirm New Password", "Type it again", PasswordPolicy.MaxLength)
        For Each t In {txtCurrent, txtNew, txtConfirm}
            t.UseSystemPasswordChar = True
            t.ShowPasswordToggle = True
        Next
        AddHandler txtNew.TextChanged, Sub(s, e) mtrStrength.Evaluate(txtNew.Text, If(_account?.Username, ""))
        btnChangePassword.Text = "Change password"
        btnChangePassword.ButtonStyle = RoundedButtonStyle.Primary
        AddHandler btnChangePassword.Click, Sub(s, e) ChangePassword()
        ntcPassword.Visible = False
        cardPassword.Controls.AddRange(New Control() {mtrStrength, btnChangePassword, ntcPassword})

        fldInfo.BackColor = UiTheme.White
        cardInfo.Controls.Add(fldInfo)

        pnlPage.Controls.AddRange(New Control() {btnClose, cardProfile, cardPassword, cardInfo})
        Controls.Add(pnlPage)
        Dim order As Control() = {txtFullName, txtEmail, txtContact, btnSaveProfile, txtCurrent, txtNew, txtConfirm, btnChangePassword, btnClose}
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
        cardProfile.TabIndex = 0
        cardPassword.TabIndex = 1
        btnClose.TabIndex = 2
        SetEnabled(False)
        ResumeLayout(False)
    End Sub

    Private Sub Field(card As RoundedPanel, box As RoundedTextBox, caption As String, placeholder As String, maxLength As Integer)
        box.PlaceholderText = placeholder
        box.MaxLength = maxLength
        box.AccessibleName = caption
        Dim lbl As New Label With {.Text = caption, .Font = UiTheme.FontLabel, .ForeColor = UiTheme.TextPrimary, .AutoSize = True, .BackColor = UiTheme.White}
        _labels(box) = lbl
        card.Controls.Add(lbl)
        card.Controls.Add(box)
    End Sub

    ''' <summary>Shown inside Settings (the administrator's My Account): no Close button, Settings has its own way back.</summary>
    Public Property Embedded As Boolean
        Get
            Return Not btnClose.Visible
        End Get
        Set(value As Boolean)
            btnClose.Visible = Not value
            PerformLayout()
        End Set
    End Property

    ''' <summary>The account shown (after DataLoaded).</summary>
    Public ReadOnly Property Account As UserRow
        Get
            Return _account
        End Get
    End Property

#Region "Layout and painting"

    Private Shared Function Dpi(v As Integer) As Integer
        Return UiHelper.Dpi(v)
    End Function

    ' Inside Settings the Settings header already names the screen: no header of its own and no outer padding.
    Private ReadOnly Property PadX As Integer
        Get
            Return If(Embedded, 0, Dpi(PadX96))
        End Get
    End Property

    Private ReadOnly Property TopPad As Integer
        Get
            Return If(Embedded, 0, Dpi(TopPad96))
        End Get
    End Property

    Private ReadOnly Property MinWidth As Integer
        Get
            Return Dpi(If(Embedded, 760, MinContentWidth96))
        End Get
    End Property

    Private Function HeaderHeight() As Integer
        If Embedded Then Return 0
        Return UiTheme.FontCaption.Height + Dpi(6) + UiTheme.FontGreeting.Height + Dpi(4) + UiTheme.FontSmall.Height
    End Function

    Private Shared ReadOnly Property CardTitleHeight As Integer
        Get
            Return UiTheme.FontHeading.Height + Dpi(4) + UiTheme.FontSmall.Height + Dpi(16)
        End Get
    End Property

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        If pnlPage Is Nothing Then
            MyBase.OnLayout(e)
            Return
        End If
        Dim before As Size = ClientSize
        LayoutPage()
        MyBase.OnLayout(e)
        If ClientSize <> before Then
            LayoutPage()
            MyBase.OnLayout(e)
        End If
    End Sub

    Private Sub LayoutPage()
        Dim w As Integer = Math.Max(ClientSize.Width, MinWidth)
        Dim needed As Integer = Arrange(w, measureOnly:=True)
        If needed > ClientSize.Height AndAlso Not VerticalScroll.Visible Then
            w = Math.Max(ClientSize.Width - SystemInformation.VerticalScrollBarWidth, MinWidth)
            needed = Arrange(w, measureOnly:=True)
        End If
        Dim h As Integer = Math.Max(ClientSize.Height, needed)
        Dim pos As Point = AutoScrollPosition
        pnlPage.Bounds = New Rectangle(pos.X, pos.Y, w, h)
        Arrange(w, measureOnly:=False)
        pnlPage.Invalidate()
    End Sub

    ''' <summary>Two columns (profile | password + account info), centred up to MaxCardWidth96 each. Returns the page height needed.</summary>
    Private Function Arrange(w As Integer, measureOnly As Boolean) As Integer
        Dim x As Integer = PadX
        Dim gap As Integer = Dpi(Gap96)
        Dim y As Integer = TopPad
        Dim hh As Integer = HeaderHeight()
        Dim bh As Integer = Dpi(FieldHeight96)
        If Not measureOnly Then
            Dim bw As Integer = TextRenderer.MeasureText(btnClose.Text, btnClose.Font).Width + Dpi(30)
            btnClose.Bounds = New Rectangle(w - x - bw, y + (hh - bh) \ 2, bw, bh)
        End If
        If hh > 0 Then y += hh + gap + Dpi(4)
        Dim avail As Integer = w - x - If(Embedded, Dpi(8), x)   ' embedded: the Settings panels' 8 px right gutter
        Dim colW As Integer = Math.Min(Dpi(MaxCardWidth96), (avail - gap) \ 2)
        Dim left As Integer = x
        Dim right As Integer = left + colW + gap

        Dim hProfile As Integer = StackFields(cardProfile, colW, {New RoundedTextBox() {txtFullName, txtUsername}, New RoundedTextBox() {txtEmail, txtContact}},
                                              btnSaveProfile, ntcProfile, Nothing, measureOnly)
        Dim hPassword As Integer = StackFields(cardPassword, colW, {New RoundedTextBox() {txtCurrent}, New RoundedTextBox() {txtNew}, New RoundedTextBox() {txtConfirm}},
                                               btnChangePassword, ntcPassword, mtrStrength, measureOnly)
        Dim infoH As Integer = CardTitleHeight + Dpi(CardPad96) + (UiTheme.FontBody.Height + Dpi(7)) * 4 + UiTheme.FontCaption.Height + Dpi(12) + Dpi(CardPad96) \ 2
        If Not measureOnly Then
            cardProfile.Bounds = New Rectangle(left, y, colW, hProfile)
            cardPassword.Bounds = New Rectangle(right, y, colW, hPassword)
            cardInfo.Bounds = New Rectangle(left, cardProfile.Bottom + gap, colW, infoH)
            Dim pad As Integer = Dpi(CardPad96)
            fldInfo.Bounds = New Rectangle(pad, pad + CardTitleHeight, colW - pad * 2, infoH - pad - pad \ 2 - CardTitleHeight)
        End If
        Return y + Math.Max(hProfile + gap + infoH, hPassword) + Dpi(If(Embedded, 8, BottomPad96))
    End Function

    ''' <summary>Title, caption + box rows, an optional meter, the notice and the button. Returns the card height.</summary>
    Private Function StackFields(card As RoundedPanel, width As Integer, rows As RoundedTextBox()(), button As RoundedButton, notice As NoticeBar,
                                 meter As PasswordStrengthMeter, measureOnly As Boolean) As Integer
        Dim pad As Integer = Dpi(CardPad96)
        Dim inner As Integer = width - pad * 2
        Dim y As Integer = pad + CardTitleHeight
        Dim colGap As Integer = Dpi(12)
        For Each row In rows
            Dim cw As Integer = (inner - colGap * (row.Length - 1)) \ row.Length
            Dim lh As Integer = 0
            For i As Integer = 0 To row.Length - 1
                Dim b As RoundedTextBox = row(i)
                Dim lbl As Label = _labels(b)
                Dim bx As Integer = pad + i * (cw + colGap)
                lh = lbl.PreferredHeight + Dpi(5)
                If Not measureOnly Then
                    lbl.Location = New Point(bx, y)
                    b.Bounds = New Rectangle(bx, y + lh, If(i = row.Length - 1, pad + inner - bx, cw), Dpi(FieldHeight96))
                End If
            Next
            y += lh + Dpi(FieldHeight96) + Dpi(14)
        Next
        If meter IsNot Nothing Then
            Dim mh As Integer = meter.PreferredHeightFor(inner)
            If Not measureOnly Then meter.Bounds = New Rectangle(pad, y - Dpi(6), inner, mh)
            y += mh + Dpi(8)
        End If
        If notice.Visible Then
            Dim nh As Integer = notice.PreferredHeightFor(inner)
            If Not measureOnly Then notice.Bounds = New Rectangle(pad, y, inner, nh)
            y += nh + Dpi(12)
        End If
        Dim bw As Integer = TextRenderer.MeasureText(button.Text, button.Font).Width + Dpi(40)
        If Not measureOnly Then button.Bounds = New Rectangle(pad + inner - bw, y, bw, Dpi(44))
        Return y + Dpi(44) + pad
    End Function

    Private Sub PaintHeader(sender As Object, e As PaintEventArgs)
        If Embedded Then Return
        Dim g As Graphics = e.Graphics
        Dim x As Integer = PadX
        Dim y As Integer = TopPad
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Dim caption As String = AppInfo.ProductName.ToUpperInvariant() & If(_studioName.Length > 0, "  ·  " & _studioName.ToUpperInvariant(), "") &
                                If(Session.IsLoggedIn, "  ·  " & Session.CurrentUser.Role.ToUpperInvariant(), "")
        Dim textW As Integer = Math.Max(0, btnClose.Left - Dpi(16) - x)
        UiHelper.DrawSpaced(g, caption, UiTheme.FontCaption, UiTheme.DarkGold, x, y, UiHelper.Dpi(1.8F))
        y += UiTheme.FontCaption.Height + Dpi(6)
        TextRenderer.DrawText(g, AppScreens.Title(AppScreen.MyAccount), UiTheme.FontGreeting,
                              New Rectangle(x - Dpi(2), y, textW, UiTheme.FontGreeting.Height), UiTheme.TextPrimary, one)
        y += UiTheme.FontGreeting.Height + Dpi(4)
        Dim sub_ As String = If(_loadError, If(_account Is Nothing, "Loading…",
                                $"Signed in as {_account.Username}  ·  {_account.Role}  ·  update your profile and change your password."))
        TextRenderer.DrawText(g, sub_, UiTheme.FontSmall, New Rectangle(x, y, textW, UiTheme.FontSmall.Height),
                              If(_loadError Is Nothing, UiTheme.TextMuted, UiTheme.Danger), one)
    End Sub

    Private Sub PaintCardTitle(sender As Object, e As PaintEventArgs)
        Dim card As RoundedPanel = DirectCast(sender, RoundedPanel)
        Dim g As Graphics = e.Graphics
        Dim pad As Integer = Dpi(CardPad96)
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Dim title As String, note As String
        If card Is cardProfile Then
            title = "Profile"
            note = "Your name and contact details. The username and role are set by the administrator."
        ElseIf card Is cardPassword Then
            title = "Change password"
            note = If(_policy Is Nothing, "", _policy.Describe())
        Else
            title = "Account"
            note = "Read only."
        End If
        Using b As New SolidBrush(UiTheme.Gold)
            g.FillRectangle(b, pad, pad - Dpi(8), Dpi(28), Dpi(3))
        End Using
        TextRenderer.DrawText(g, title, UiTheme.FontHeading, New Rectangle(pad - Dpi(1), pad, card.Width - pad * 2, UiTheme.FontHeading.Height),
                              UiTheme.TextPrimary, one)
        TextRenderer.DrawText(g, note, UiTheme.FontSmall, New Rectangle(pad, pad + UiTheme.FontHeading.Height + Dpi(4), card.Width - pad * 2, UiTheme.FontSmall.Height),
                              UiTheme.TextMuted, one)
    End Sub

#End Region

#Region "Loading and saving"

    Protected Overrides Sub OnLoad(e As EventArgs)
        MyBase.OnLoad(e)
        LoadAccount()
    End Sub

    Public Async Sub LoadAccount()
        If Not Session.IsLoggedIn Then Return
        Dim account As UserRow = Nothing
        Dim policy As PasswordPolicy = Nothing
        _loadError = Nothing
        Try
            Dim r = Await Task.Run(Function() Tuple.Create(AccountService.GetMyAccount(), AuthService.GetSettingsOrDefaults().GetPasswordPolicy()))
            account = r.Item1
            policy = r.Item2
        Catch ex As ActionRefusedException
            _loadError = ex.Message
        Catch ex As MySqlException
            AppLog.Error("My Account load failed.", ex)
            _loadError = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        If account IsNot Nothing Then
            _account = account
            _policy = policy
            mtrStrength.Policy = policy
            txtFullName.Text = account.FullName
            txtUsername.Text = account.Username
            txtEmail.Text = account.Email
            txtContact.Text = account.ContactNo
            ShowInfo()
            SetEnabled(True)
        End If
        PerformLayout()
        pnlPage.Invalidate()
        For Each c In {cardProfile, cardPassword, cardInfo}
            c.Invalidate()
        Next
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Private Sub ShowInfo()
        Dim a As UserRow = _account
        Dim d = Function(x As DateTime?) If(x.HasValue, x.Value.ToString("MMM d, yyyy h:mm tt", Formatters.Culture), "—")
        Dim left As New List(Of DetailField) From {
            DetailField.Heading("Account"),
            New DetailField("User ID", a.UserCode),
            New DetailField("Role", a.Role),
            New DetailField("Status", a.Status, If(a.Status = UserStatuses.Active, UiTheme.Success, UiTheme.Danger)),
            New DetailField("Member since", d(a.CreatedAt))}
        Dim right As New List(Of DetailField) From {
            DetailField.Heading("Security"),
            New DetailField("Last login", d(a.LastLoginAt)),
            New DetailField("Password set", d(a.PasswordChangedAt)),
            New DetailField("Approved by", If(a.ApprovedByName.Length > 0, a.ApprovedByName, "—")),
            New DetailField("Sessions open", a.ActiveSessions.ToString(Formatters.Culture))}
        fldInfo.SetColumns(New List(Of List(Of DetailField)) From {left, right})
    End Sub

    Private Sub SetEnabled(enabled As Boolean)
        For Each c As Control In New Control() {txtFullName, txtEmail, txtContact, btnSaveProfile, txtCurrent, txtNew, txtConfirm, btnChangePassword}
            c.Enabled = enabled AndAlso Not _busy
        Next
    End Sub

    Private Async Sub SaveProfile()
        If _busy OrElse _account Is Nothing Then Return
        HideNotice(ntcProfile)
        Dim name As String = txtFullName.Text, email As String = txtEmail.Text, contact As String = txtContact.Text
        For Each t In {txtFullName, txtEmail, txtContact}
            t.HasError = False
        Next
        If name.Trim().Length < 2 Then
            Fail(ntcProfile, txtFullName, "Enter your full name.")
            Return
        End If
        If Not Validators.IsValidEmail(email) Then
            Fail(ntcProfile, txtEmail, "Enter a valid email address.")
            Return
        End If
        If Not UserRules.IsValidContact(contact) Then
            Fail(ntcProfile, txtContact, "Enter a contact number of at least 7 digits (digits, spaces, + - ( )).")
            Return
        End If
        Dim result As ActionResult = Await Run(Function() AccountService.UpdateMyProfile(name, email, contact))
        If IsDisposed Then Return
        ShowNotice(ntcProfile, If(result.Ok, MessageKind.Success, MessageKind.Error), result.Message)
        If result.Ok Then LoadAccount()
    End Sub

    Private Async Sub ChangePassword()
        If _busy OrElse _account Is Nothing Then Return
        HideNotice(ntcPassword)
        For Each t In {txtCurrent, txtNew, txtConfirm}
            t.HasError = False
        Next
        Dim cur As String = txtCurrent.Text, pw As String = txtNew.Text, confirm As String = txtConfirm.Text
        If cur.Length = 0 Then
            Fail(ntcPassword, txtCurrent, "Enter your current password.")
            Return
        End If
        Dim problem As String = _policy?.Problem(pw, _account.Username)
        If problem IsNot Nothing Then
            Fail(ntcPassword, txtNew, problem)
            Return
        End If
        If confirm <> pw Then
            Fail(ntcPassword, txtConfirm, "The two new passwords do not match.")
            Return
        End If
        Dim result As ActionResult = Await Run(Function() AccountService.ChangeMyPassword(cur, pw, confirm))
        If IsDisposed Then Return
        If result.Ok Then
            For Each t In {txtCurrent, txtNew, txtConfirm}
                t.Clear()
            Next
            mtrStrength.Evaluate("", _account.Username)
            ShowNotice(ntcPassword, MessageKind.Success, result.Message)
            LoadAccount()
        Else
            Dim box As RoundedTextBox = If(result.Message.Contains("current"), txtCurrent, txtNew)
            Fail(ntcPassword, box, result.Message)
        End If
    End Sub

    Private Async Function Run(work As Func(Of ActionResult)) As Task(Of ActionResult)
        _busy = True
        SetEnabled(True)
        UseWaitCursor = True
        Dim result As ActionResult
        Try
            result = Await Task.Run(work)
        Catch ex As ActionRefusedException
            result = ActionResult.Fail(ex.Message)
        Catch ex As MySqlException
            AppLog.Error("My Account save failed.", ex)
            result = ActionResult.Fail(Db.FriendlyMessage(ex))
        End Try
        _busy = False
        If Not IsDisposed Then
            UseWaitCursor = False
            SetEnabled(True)
        End If
        Return result
    End Function

    Private Sub Fail(notice As NoticeBar, box As RoundedTextBox, message As String)
        box.HasError = True
        box.Focus()
        ShowNotice(notice, MessageKind.Error, message)
    End Sub

    Private Sub ShowNotice(notice As NoticeBar, kind As MessageKind, message As String)
        notice.ShowMessage(kind, message)
        notice.Visible = True
        PerformLayout()
    End Sub

    Private Sub HideNotice(notice As NoticeBar)
        If Not notice.Visible Then Return
        notice.HideMessage()
        notice.Visible = False
        PerformLayout()
    End Sub

#End Region

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then tips.Dispose()
        MyBase.Dispose(disposing)
    End Sub

    Public Sub SetStudioName(studioName As String) Implements IStudioNameScreen.SetStudioName
        _studioName = If(studioName, "")
        pnlPage.Invalidate()
    End Sub

End Class
