''' <summary>
''' Settings (Phase 9, administrator only): a header, a painted list of the nine sections on the left (navy active
''' item with a gold bar) and the chosen section on the right. Each section is its own control, created when first
''' opened and kept, so switching back keeps what was typed. Staff get a refusal card instead (the sidebar hides
''' Settings for them too; this is the second check).
''' </summary>
Public Class ucSettings
    Inherits UserControl
    Implements IStudioNameScreen

    Public Event CloseRequested As EventHandler
    ''' <summary>A section saved studio_settings: frmMain re-reads them (name, formats, auto-logout, dashboard rows).</summary>
    Public Event SettingsSaved As EventHandler
    ''' <summary>A backup was restored: frmMain logs out.</summary>
    Public Event LogoutRequested As EventHandler
    ''' <summary>The section shown changed (tests and the render tool).</summary>
    Public Event SectionChanged As EventHandler

    Private Const PadX96 As Integer = 24
    Private Const TopPad96 As Integer = 18
    Private Const NavWidth96 As Integer = 232
    Private Const ItemHeight96 As Integer = 44

    Private ReadOnly btnClose As New RoundedButton With {.Text = "Close", .ButtonStyle = RoundedButtonStyle.Secondary}
    Private ReadOnly nav As New SectionList()
    Private ReadOnly pnlHost As New Panel()
    Private ReadOnly cardRefused As New RoundedPanel()
    Private ReadOnly tips As New ToolTip()
    Private ReadOnly _views As New Dictionary(Of SettingsSection, Control)
    Private _studioName As String
    Private _section As SettingsSection
    Private _current As Control

    Public Sub New(Optional context As String = Nothing, Optional studioName As String = "")
        _studioName = If(studioName, "")
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        BackColor = UiTheme.PageBackground
        Font = UiTheme.FontBody
        DoubleBuffered = True
        tips.SetToolTip(btnClose, "Back to the dashboard")
        AddHandler btnClose.Click, Sub(s, e) RaiseEvent CloseRequested(Me, EventArgs.Empty)
        pnlHost.BackColor = UiTheme.PageBackground
        UiHelper.SetDoubleBuffered(pnlHost)
        AddHandler nav.SectionClicked, Sub(s, sec) ShowSection(sec)

        cardRefused.BackColor = UiTheme.White
        cardRefused.Radius = UiTheme.RadiusTile
        cardRefused.Visible = False
        AddHandler cardRefused.Paint, AddressOf PaintRefused

        Controls.AddRange(New Control() {btnClose, nav, pnlHost, cardRefused})
        ResumeLayout(False)

        If IsAllowed Then
            Dim start As SettingsSection? = SettingsRules.ParseSection(context)
            ShowSection(If(start, SettingsSection.General))
        Else
            AppLog.Warn($"{If(Session.CurrentUser?.Username, "?")} was refused Settings (administrators only).")
            nav.Visible = False
            pnlHost.Visible = False
            cardRefused.Visible = True
        End If
    End Sub

    ''' <summary>Checked when the screen opens: only the administrator (owner) may use Settings.</summary>
    Public ReadOnly Property IsAllowed As Boolean = Session.IsAdmin

    Public ReadOnly Property CurrentSection As SettingsSection
        Get
            Return _section
        End Get
    End Property

    Public ReadOnly Property CurrentPanel As Control
        Get
            Return _current
        End Get
    End Property

    Public Shared Function SectionNote(s As SettingsSection) As String
        Select Case s
            Case SettingsSection.General : Return "The studio's name, logo, address and contact details, and how dates and times are shown."
            Case SettingsSection.Accounting : Return "Accounting method, fiscal year, tax, categories and closing accounting periods."
            Case SettingsSection.UserAccess : Return "Password rules, sign-in lockout and automatic logout."
            Case SettingsSection.Notifications : Return "What the dashboard's Needs attention list shows."
            Case SettingsSection.Email : Return "The email server that sends password-reset codes."
            Case SettingsSection.Backup : Return "Back up the database and attachments, restore a backup, and the schedule."
            Case SettingsSection.AuditTrail : Return "Who changed what and when, and every sign-in."
            Case SettingsSection.SystemInfo : Return "Version, database connection, folders, about and help."
            Case Else : Return "Your own profile and password."
        End Select
    End Function

    Public Shared Function SectionIcon(s As SettingsSection) As String
        Select Case s
            Case SettingsSection.General : Return Icons.Settings
            Case SettingsSection.Accounting : Return Icons.Calculator
            Case SettingsSection.UserAccess : Return Icons.Shield
            Case SettingsSection.Notifications : Return Icons.Bell
            Case SettingsSection.Email : Return Icons.Mail
            Case SettingsSection.Backup : Return Icons.Save
            Case SettingsSection.AuditTrail : Return Icons.History
            Case SettingsSection.SystemInfo : Return Icons.Info
            Case Else : Return Icons.Account
        End Select
    End Function

    ''' <summary>Shows a section (created on first use).</summary>
    Public Sub ShowSection(section As SettingsSection)
        If Not IsAllowed Then Return
        If _current IsNot Nothing AndAlso section = _section Then Return
        Dim view As Control = Nothing
        If Not _views.TryGetValue(section, view) Then
            view = CreateSection(section)
            _views(section) = view
            view.Visible = False
            view.Dock = DockStyle.Fill
            pnlHost.Controls.Add(view)
        End If
        _section = section
        nav.Selected = section
        pnlHost.SuspendLayout()
        view.Visible = True
        view.BringToFront()
        If _current IsNot Nothing AndAlso _current IsNot view Then _current.Visible = False
        _current = view
        pnlHost.ResumeLayout(True)
        Invalidate(New Rectangle(0, 0, Width, HeaderHeight))
        RaiseEvent SectionChanged(Me, EventArgs.Empty)
    End Sub

    Private Function CreateSection(section As SettingsSection) As Control
        Select Case section
            Case SettingsSection.AuditTrail
                Return New ucUserManagement(Nothing, _studioName, True)
            Case SettingsSection.MyAccount
                Return New ucMyAccount(_studioName) With {.Embedded = True}
        End Select
        Dim p As SettingsPanelBase
        Select Case section
            Case SettingsSection.General : p = New ucSettingsGeneral()
            Case SettingsSection.Accounting : p = New ucSettingsAccounting()
            Case SettingsSection.UserAccess : p = New ucSettingsAccess()
            Case SettingsSection.Notifications : p = New ucSettingsNotifications()
            Case SettingsSection.Email : p = New ucSettingsEmail()
            Case SettingsSection.Backup
                Dim b As New ucSettingsBackup()
                AddHandler b.RestoreCompleted, Sub(s, e) RaiseEvent LogoutRequested(Me, EventArgs.Empty)
                p = b
            Case Else : p = New ucSettingsSystem()
        End Select
        AddHandler p.SettingsSaved, Sub(s, e) RaiseEvent SettingsSaved(Me, EventArgs.Empty)
        Return p
    End Function

    Public Sub SetStudioName(studioName As String) Implements IStudioNameScreen.SetStudioName
        _studioName = If(studioName, "")
        For Each v In _views.Values
            Dim named As IStudioNameScreen = TryCast(v, IStudioNameScreen)
            If named IsNot Nothing Then named.SetStudioName(_studioName)
        Next
        Invalidate()
    End Sub

#Region "Layout and painting"

    Private ReadOnly Property HeaderHeight As Integer
        Get
            Return UiHelper.Dpi(TopPad96) + UiTheme.FontCaption.Height + UiHelper.Dpi(6) + UiTheme.FontGreeting.Height + UiHelper.Dpi(4) +
                   UiTheme.FontSmall.Height + UiHelper.Dpi(18)
        End Get
    End Property

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        MyBase.OnLayout(e)
        If nav Is Nothing Then Return
        Dim pad As Integer = UiHelper.Dpi(PadX96)
        Dim top As Integer = HeaderHeight
        Dim bw As Integer = Math.Max(btnClose.PreferredWidth(Nothing), UiHelper.Dpi(96))
        btnClose.Bounds = New Rectangle(ClientSize.Width - pad - bw, UiHelper.Dpi(TopPad96) + UiHelper.Dpi(6), bw, UiHelper.Dpi(40))
        Dim navW As Integer = UiHelper.Dpi(NavWidth96)
        Dim bottom As Integer = ClientSize.Height - UiHelper.Dpi(18)
        nav.Bounds = New Rectangle(pad, top, navW, Math.Min(nav.PreferredHeight, Math.Max(0, bottom - top)))
        pnlHost.Bounds = New Rectangle(pad + navW + UiHelper.Dpi(20), top, Math.Max(0, ClientSize.Width - pad * 2 - navW - UiHelper.Dpi(16)), Math.Max(0, bottom - top))
        Dim cw As Integer = Math.Min(ClientSize.Width - pad * 2, UiHelper.Dpi(620))
        cardRefused.Bounds = New Rectangle(pad, top, Math.Max(0, cw), UiHelper.Dpi(150))
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g As Graphics = e.Graphics
        Dim x As Integer = UiHelper.Dpi(PadX96)
        Dim y As Integer = UiHelper.Dpi(TopPad96)
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Dim caption As String = AppInfo.ProductName.ToUpperInvariant() & If(_studioName.Length > 0, "  ·  " & _studioName.ToUpperInvariant(), "") &
                                If(Session.IsLoggedIn, "  ·  " & Session.CurrentUser.Role.ToUpperInvariant(), "")
        Dim textW As Integer = Math.Max(0, btnClose.Left - UiHelper.Dpi(16) - x)
        UiHelper.DrawSpaced(g, caption, UiTheme.FontCaption, UiTheme.DarkGold, x, y, UiHelper.Dpi(1.8F))
        y += UiTheme.FontCaption.Height + UiHelper.Dpi(6)
        Dim title As String = AppScreens.Title(AppScreen.Settings) & If(IsAllowed, "  ·  " & SettingsRules.SectionTitle(_section), "")
        TextRenderer.DrawText(g, title, UiTheme.FontGreeting, New Rectangle(x - UiHelper.Dpi(2), y, textW, UiTheme.FontGreeting.Height), UiTheme.TextPrimary, one)
        y += UiTheme.FontGreeting.Height + UiHelper.Dpi(4)
        Dim note As String = If(IsAllowed, SectionNote(_section), "Administrators only.")
        TextRenderer.DrawText(g, note, UiTheme.FontSmall, New Rectangle(x, y, textW, UiTheme.FontSmall.Height), UiTheme.TextMuted, one)
    End Sub

    Private Sub PaintRefused(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        Dim pad As Integer = UiHelper.Dpi(24)
        Using b As New SolidBrush(UiTheme.Gold)
            g.FillRectangle(b, pad, pad - UiHelper.Dpi(8), UiHelper.Dpi(28), UiHelper.Dpi(3))
        End Using
        TextRenderer.DrawText(g, Icons.Lock, UiTheme.FontIconLarge, New Point(pad, pad + UiHelper.Dpi(2)), UiTheme.DarkGold, TextFormatFlags.NoPrefix)
        Dim tx As Integer = pad + UiHelper.Dpi(34)
        TextRenderer.DrawText(g, "Settings are for the administrator", UiTheme.FontHeading, New Rectangle(tx, pad, cardRefused.Width - tx - pad, UiTheme.FontHeading.Height),
                              UiTheme.TextPrimary, TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis)
        TextRenderer.DrawText(g, "Only the studio's administrator (owner) can change the studio details, accounting options, email, " &
                              "backups and the audit trail. Your own profile and password are under My Account in the sidebar.",
                              UiTheme.FontBody, New Rectangle(tx, pad + UiTheme.FontHeading.Height + UiHelper.Dpi(10), cardRefused.Width - tx - pad, cardRefused.Height - pad * 2 - UiTheme.FontHeading.Height),
                              UiTheme.TextMuted, TextFormatFlags.NoPrefix Or TextFormatFlags.WordBreak)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then tips.Dispose()
        MyBase.Dispose(disposing)
    End Sub

#End Region

    ''' <summary>The painted list of sections (white rounded card; active item navy with a gold bar).</summary>
    Private NotInheritable Class SectionList
        Inherits Control

        Public Event SectionClicked As EventHandler(Of SettingsSection)

        Private _selected As SettingsSection
        Private _hover As Integer = -1
        Private ReadOnly _sections As SettingsSection() = DirectCast([Enum].GetValues(GetType(SettingsSection)), SettingsSection())

        Public Sub New()
            SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                     ControlStyles.ResizeRedraw Or ControlStyles.SupportsTransparentBackColor, True)
            BackColor = UiTheme.PageBackground
            Cursor = Cursors.Hand
            AccessibleRole = AccessibleRole.List
            AccessibleName = "Settings sections"
        End Sub

        Public Property Selected As SettingsSection
            Get
                Return _selected
            End Get
            Set(value As SettingsSection)
                _selected = value
                Invalidate()
            End Set
        End Property

        Private ReadOnly Property Pad As Integer
            Get
                Return UiHelper.Dpi(10)
            End Get
        End Property

        Public ReadOnly Property PreferredHeight As Integer
            Get
                ' a gap before My Account (it is about the user, not the studio)
                Return Pad * 2 + UiHelper.Dpi(ItemHeight96) * _sections.Length + UiHelper.Dpi(17)
            End Get
        End Property

        Private Function ItemRect(i As Integer) As Rectangle
            Dim h As Integer = UiHelper.Dpi(ItemHeight96)
            Dim y As Integer = Pad + i * h + If(_sections(i) = SettingsSection.MyAccount, UiHelper.Dpi(17), 0)
            Return New Rectangle(Pad, y, Width - Pad * 2, h)
        End Function

        Private Function HitTest(p As Point) As Integer
            For i As Integer = 0 To _sections.Length - 1
                If ItemRect(i).Contains(p) Then Return i
            Next
            Return -1
        End Function

        Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
            MyBase.OnMouseMove(e)
            Dim h As Integer = HitTest(e.Location)
            If h <> _hover Then
                _hover = h
                Invalidate()
            End If
        End Sub

        Protected Overrides Sub OnMouseLeave(e As EventArgs)
            MyBase.OnMouseLeave(e)
            _hover = -1
            Invalidate()
        End Sub

        Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
            MyBase.OnMouseClick(e)
            Dim h As Integer = HitTest(e.Location)
            If h >= 0 Then RaiseEvent SectionClicked(Me, _sections(h))
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.Clear(UiTheme.PageBackground)
            g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
            Using path = UiHelper.RoundedRect(New Rectangle(0, 0, Width - 1, Height - 1), UiHelper.Dpi(UiTheme.RadiusTile)),
                  fill As New SolidBrush(UiTheme.White), pen As New Pen(UiTheme.CardBorder)
                g.FillPath(fill, path)
                g.DrawPath(pen, path)
            End Using
            Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis Or TextFormatFlags.VerticalCenter
            For i As Integer = 0 To _sections.Length - 1
                Dim s As SettingsSection = _sections(i)
                Dim r As Rectangle = ItemRect(i)
                Dim active As Boolean = s = _selected
                If s = SettingsSection.MyAccount Then
                    Using p As New Pen(UiTheme.CardBorder)
                        g.DrawLine(p, r.Left + UiHelper.Dpi(8), r.Top - UiHelper.Dpi(9), r.Right - UiHelper.Dpi(8), r.Top - UiHelper.Dpi(9))
                    End Using
                End If
                If active OrElse i = _hover Then
                    Using path = UiHelper.RoundedRect(r, UiHelper.Dpi(UiTheme.RadiusInput)), b As New SolidBrush(If(active, UiTheme.Navy, UiTheme.RowHover))
                        g.FillPath(b, path)
                    End Using
                End If
                If active Then
                    Using b As New SolidBrush(UiTheme.Gold)
                        g.FillRectangle(b, r.Left, r.Top + UiHelper.Dpi(10), UiHelper.Dpi(3), r.Height - UiHelper.Dpi(20))
                    End Using
                End If
                Dim ix As Integer = r.Left + UiHelper.Dpi(14)
                TextRenderer.DrawText(g, SectionIcon(s), UiTheme.FontIcon, New Rectangle(ix, r.Top, UiHelper.Dpi(22), r.Height),
                                      If(active, UiTheme.Gold, UiTheme.SecondaryBlue), one Or TextFormatFlags.HorizontalCenter)
                Dim tx As Integer = ix + UiHelper.Dpi(32)
                TextRenderer.DrawText(g, SettingsRules.SectionTitle(s), If(active, UiTheme.FontBodyBold, UiTheme.FontBody),
                                      New Rectangle(tx, r.Top, r.Right - tx - UiHelper.Dpi(8), r.Height),
                                      If(active, UiTheme.White, UiTheme.TextPrimary), one)
            Next
        End Sub
    End Class

End Class
