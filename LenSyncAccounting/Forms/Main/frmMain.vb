Imports System.Drawing.Drawing2D

''' <summary>
''' Main window (maximized shell), opened by frmLogin after a successful log-in: a slim 88 px navy icon
''' sidebar and a content panel that shows one screen (UserControl) at a time.
''' Sidebar by role (CLAUDE.md): Admin = Dashboard, Income, Expenses, Reports, Users, Settings, Logout;
''' Staff = Dashboard, Income, Expenses, My Account, Logout. Admin-only screens are hidden for Staff AND
''' re-checked against Session when they open. Logs out on Logout or after the studio's inactivity limit.
''' </summary>
Public Class frmMain
    Inherits frmBaseWindow

    Private Const SidebarWidth96 As Integer = 88

    Private ReadOnly pnlSidebar As New SidebarPanel()
    Private ReadOnly pnlContent As New Panel()
    Private ReadOnly navButtons As New Dictionary(Of AppScreen, SidebarButton)
    Private ReadOnly navOrder As New List(Of SidebarButton)
    Private ReadOnly btnLogout As New SidebarButton()
    Private ReadOnly avatar As New AvatarBadge()
    Private ReadOnly tips As New ToolTip()
    Private ReadOnly idle As New IdleWatcher()
    ''' <summary>Checks the session every 30 s: an administrator may have ended it or changed the account.</summary>
    Private ReadOnly sessionWatch As New Timer With {.Interval = 30000}
    Private _checkingSession As Boolean

    Private _dashboard As ucDashboard
    Private _current As Control
    Private _currentScreen As AppScreen = AppScreen.Dashboard
    Private _studioName As String = ""
    Private _loggingOut As Boolean

    ''' <summary>True when closed by logging out (frmLogin shows itself again); False = the app is closing.</summary>
    Public Property LoggedOut As Boolean
    ''' <summary>How the user was logged out (frmLogin words its message from it).</summary>
    Public Property LogoutReason As LogoutKind = LogoutKind.UserLogout
    ''' <summary>Inactivity limit in minutes, from studio_settings (0 = off).</summary>
    Public ReadOnly Property AutoLogoutMinutes As Integer
        Get
            Return idle.Minutes
        End Get
    End Property

    ''' <summary>The dashboard screen (created on first use).</summary>
    Public ReadOnly Property Dashboard As ucDashboard
        Get
            Return _dashboard
        End Get
    End Property

    ''' <summary>The screen shown in the content panel (the dashboard, ucRevenue, a placeholder...).</summary>
    Public ReadOnly Property CurrentView As Control
        Get
            Return _current
        End Get
    End Property

    ''' <summary>Which screen is shown.</summary>
    Public ReadOnly Property CurrentScreen As AppScreen
        Get
            Return _currentScreen
        End Get
    End Property

    Public Sub New()
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None   ' every size below goes through UiHelper.Dpi
        Text = AppInfo.ProductTitle
        BuildSidebar()
        pnlContent.Dock = DockStyle.Fill
        pnlContent.BackColor = UiTheme.PageBackground
        UiHelper.SetDoubleBuffered(pnlContent)
        Controls.Add(pnlContent)
        Controls.Add(pnlSidebar)
        AddHandler idle.TimedOut, AddressOf OnIdleTimeout
        AddHandler sessionWatch.Tick, AddressOf CheckSession
        ResumeLayout(False)
        Navigate(AppScreen.Dashboard)
    End Sub

#Region "Sidebar"

    Private Sub BuildSidebar()
        pnlSidebar.Dock = DockStyle.Left
        pnlSidebar.Width = UiHelper.Dpi(SidebarWidth96)
        AddHandler pnlSidebar.Layout, Sub(s, e) LayoutSidebar()

        AddNav(AppScreen.Dashboard, "Dashboard", Icons.Home)
        AddNav(AppScreen.Income, "Income", Icons.Income)
        AddNav(AppScreen.Expenses, "Expenses", Icons.Expenses)
        If Session.IsAdmin Then
            AddNav(AppScreen.Reports, "Reports", Icons.Reports)
            AddNav(AppScreen.Users, "Users", Icons.Users)
            AddNav(AppScreen.Settings, "Settings", Icons.Settings)
        Else
            AddNav(AppScreen.MyAccount, "My Account", Icons.Account)
        End If

        btnLogout.Text = "Logout"
        btnLogout.Glyph = Icons.Logout
        btnLogout.TabIndex = navOrder.Count + 1
        tips.SetToolTip(btnLogout, "Log out of " & AppInfo.ProductName)
        AddHandler btnLogout.Click, Sub(s, e) LogOut()
        pnlSidebar.Controls.Add(btnLogout)

        If Session.IsLoggedIn Then
            avatar.SetUser(Session.CurrentUser.FullName)
            tips.SetToolTip(avatar, $"{Session.CurrentUser.FullName}  ·  {Session.CurrentUser.Role}")
        End If
        pnlSidebar.Controls.Add(avatar)
    End Sub

    Private Sub AddNav(screen As AppScreen, label As String, glyph As String)
        Dim b As New SidebarButton With {.Text = label, .Glyph = glyph, .TabIndex = navOrder.Count, .AccessibleName = AppScreens.Title(screen)}
        tips.SetToolTip(b, AppScreens.Title(screen))
        AddHandler b.Click, Sub(s, e) Navigate(screen)
        navButtons(screen) = b
        navOrder.Add(b)
        pnlSidebar.Controls.Add(b)
    End Sub

    Private Sub LayoutSidebar()
        Dim w As Integer = pnlSidebar.ClientSize.Width
        Dim h As Integer = pnlSidebar.ClientSize.Height
        Dim pad As Integer = UiHelper.Dpi(8)
        Dim bw As Integer = w - pad * 2
        Dim bh As Integer = UiHelper.Dpi(62)
        Dim y As Integer = SidebarPanel.BrandHeight
        For Each b In navOrder
            b.Bounds = New Rectangle(pad, y, bw, bh)
            y += bh + UiHelper.Dpi(6)
        Next
        btnLogout.Bounds = New Rectangle(pad, Math.Max(y + UiHelper.Dpi(56), h - pad - bh), bw, bh)
        Dim a As Integer = UiHelper.Dpi(36)
        avatar.Bounds = New Rectangle((w - a) \ 2, btnLogout.Top - UiHelper.Dpi(10) - a, a, a)
    End Sub

#End Region

#Region "Navigation"

    ''' <summary>
    ''' Shows a screen. Admin-only screens are refused for Staff here too (not only hidden in the sidebar).
    ''' Screens that later phases build show the placeholder for now.
    ''' </summary>
    Public Sub Navigate(screen As AppScreen, Optional context As String = Nothing)
        If Not AppScreens.CanOpen(screen) Then
            AppLog.Warn($"{If(Session.CurrentUser?.Username, "?")} was refused {AppScreens.Title(screen)} (administrators only).")
            frmMessage.ShowWarning(Me, "Administrators only",
                                   $"{AppScreens.Title(screen)} is available to the studio's administrator (owner) only.")
            Return
        End If

        Dim view As Control
        Dim returningToDashboard As Boolean = False
        If screen = AppScreen.Dashboard Then
            If _dashboard Is Nothing Then
                _dashboard = New ucDashboard()
                AddHandler _dashboard.NavigateRequested, Sub(target, ctx) Navigate(target, ctx)
            Else
                returningToDashboard = _current IsNot _dashboard
            End If
            view = _dashboard
        ElseIf screen = AppScreen.Income Then
            ' Sidebar click while already on Income: keep the screen (and its filters) as it is.
            If TypeOf _current Is ucRevenue AndAlso String.IsNullOrEmpty(context) Then Return
            Dim income As New ucRevenue(context, _studioName)
            AddHandler income.CloseRequested, Sub(s, e) Navigate(AppScreen.Dashboard)
            view = income
        ElseIf screen = AppScreen.Expenses Then
            If TypeOf _current Is ucExpenses AndAlso String.IsNullOrEmpty(context) Then Return
            Dim expenses As New ucExpenses(context, _studioName)
            AddHandler expenses.CloseRequested, Sub(s, e) Navigate(AppScreen.Dashboard)
            AddHandler expenses.JournalRequested, Sub(s, e) Navigate(AppScreen.JournalEntries)
            AddHandler expenses.FixedAssetsRequested, Sub(s, e) Navigate(AppScreen.FixedAssets)
            view = expenses
        ElseIf screen = AppScreen.JournalEntries Then
            If TypeOf _current Is ucJournalEntries AndAlso String.IsNullOrEmpty(context) Then Return
            Dim journal As New ucJournalEntries(context, _studioName)
            AddHandler journal.CloseRequested, Sub(s, e) Navigate(AppScreen.Dashboard)
            AddHandler journal.BackRequested, Sub(s, e) Navigate(AppScreen.Expenses)
            view = journal
        ElseIf screen = AppScreen.FixedAssets Then
            If TypeOf _current Is ucFixedAssets AndAlso String.IsNullOrEmpty(context) Then Return
            Dim assets As New ucFixedAssets(context, _studioName)
            AddHandler assets.CloseRequested, Sub(s, e) Navigate(AppScreen.Dashboard)
            AddHandler assets.BackRequested, Sub(s, e) Navigate(AppScreen.Expenses)
            AddHandler assets.JournalRequested, Sub(s, e) Navigate(AppScreen.JournalEntries)
            view = assets
        ElseIf screen = AppScreen.Reports Then
            If TypeOf _current Is ucFinancialReports AndAlso String.IsNullOrEmpty(context) Then Return
            Dim reports As New ucFinancialReports(context, _studioName)
            AddHandler reports.BackRequested, Sub(s, e) Navigate(AppScreen.Dashboard)
            view = reports
        ElseIf screen = AppScreen.Users Then
            If TypeOf _current Is ucUserManagement AndAlso String.IsNullOrEmpty(context) Then Return
            Dim users As New ucUserManagement(context, _studioName)
            AddHandler users.CloseRequested, Sub(s, e) Navigate(AppScreen.Dashboard)
            view = users
        ElseIf screen = AppScreen.MyAccount Then
            If TypeOf _current Is ucMyAccount Then Return
            Dim account As New ucMyAccount(_studioName)
            AddHandler account.CloseRequested, Sub(s, e) Navigate(AppScreen.Dashboard)
            view = account
        Else
            Dim placeholder As New ucPlaceholder(screen, context, _studioName)
            AddHandler placeholder.BackRequested, Sub(s, e) Navigate(AppScreen.Dashboard)
            AddHandler placeholder.MyAccountRequested, Sub(s, e) Navigate(AppScreen.MyAccount)
            view = placeholder
        End If

        If _current IsNot view Then
            pnlContent.SuspendLayout()
            view.Dock = DockStyle.Fill
            If view.Parent Is Nothing Then pnlContent.Controls.Add(view)
            view.Visible = True
            view.BringToFront()
            Dim old As Control = _current
            _current = view
            If old IsNot Nothing Then
                If old Is _dashboard Then
                    old.Visible = False          ' kept: remembers the period and search
                Else
                    pnlContent.Controls.Remove(old)
                    old.Dispose()
                End If
            End If
            pnlContent.ResumeLayout()
        End If

        _currentScreen = screen
        ' Journal Entries and Fixed Assets have no sidebar button: they are opened from Expenses, so Expenses stays lit.
        ' The administrator reaches My Account from Settings, so Settings stays lit.
        Dim lit As AppScreen = If(screen = AppScreen.JournalEntries OrElse screen = AppScreen.FixedAssets, AppScreen.Expenses, screen)
        If screen = AppScreen.MyAccount AndAlso Not navButtons.ContainsKey(AppScreen.MyAccount) Then lit = AppScreen.Settings
        For Each kv In navButtons
            kv.Value.IsActive = kv.Key = lit
        Next
        If returningToDashboard Then _dashboard.Reload()
    End Sub

#End Region

#Region "Start-up, logout, auto-logout"

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        idle.Start()
        If Session.SessionId <> 0 Then sessionWatch.Start()
        Dim s As StudioSettings = Await Task.Run(Function() AuthService.GetSettingsOrDefaults())
        s.Logo?.Dispose()
        If IsDisposed Then Return
        _studioName = s.StudioName
        If _studioName.Length > 0 Then Text = AppInfo.ProductTitle & "  ·  " & _studioName
        ' A screen opened before the settings arrived (e.g. straight to Reports) got "" for the studio name.
        Dim named As IStudioNameScreen = TryCast(_current, IStudioNameScreen)
        If named IsNot Nothing Then named.SetStudioName(_studioName)
        idle.Minutes = s.AutoLogoutMinutes
        AppLog.Info($"Auto-logout after {If(s.AutoLogoutMinutes > 0, s.AutoLogoutMinutes & " minutes", "never (off)")} of inactivity.")
    End Sub

    Private Sub LogOut()
        If _loggingOut Then Return
        If Not frmMessage.Confirm(Me, "Log out", "Log out of " & AppInfo.ProductName & "?", "Log out", "Cancel") Then Return
        FinishLogout(LogoutKind.UserLogout)
    End Sub

    ''' <summary>
    ''' Session watcher: stamps the session's last activity and logs this PC out when an administrator ended the
    ''' session or deactivated, suspended, deleted or re-roled the account (User Management).
    ''' </summary>
    Private Async Sub CheckSession(sender As Object, e As EventArgs)
        If _checkingSession OrElse _loggingOut OrElse LoggedOut OrElse Not Session.IsLoggedIn OrElse Session.SessionId = 0 Then Return
        _checkingSession = True
        Dim sid As Integer = Session.SessionId
        Dim role As String = Session.CurrentUser.Role
        Dim state As SessionState = Nothing
        Try
            state = Await Task.Run(Function() SecurityRepository.CheckSession(sid))
        Catch ex As Exception
            ' The database may be briefly unreachable: try again next time.
            AppLog.Warn("Session check failed: " & ex.Message)
        End Try
        _checkingSession = False
        If state Is Nothing OrElse IsDisposed OrElse _loggingOut OrElse Not state.MustLogOut(role) Then Return
        AppLog.Info($"Session {sid} was ended or the account was changed by an administrator: logging out.")
        For Each f As Form In Application.OpenForms.Cast(Of Form)().ToList()
            If f IsNot Me AndAlso f.Modal Then f.Close()
        Next
        BeginInvoke(New Action(Sub() FinishLogout(LogoutKind.EndedByAdmin)))
    End Sub

    Private Sub OnIdleTimeout(sender As Object, e As EventArgs)
        If _loggingOut OrElse LoggedOut Then Return
        AppLog.Info($"No activity for {idle.Minutes} minutes: logging out.")
        ' Close any dialog open on top of the main window first, then log out.
        For Each f As Form In Application.OpenForms.Cast(Of Form)().ToList()
            If f IsNot Me AndAlso f.Modal Then f.Close()
        Next
        BeginInvoke(New Action(Sub() FinishLogout(LogoutKind.AutoLogout)))
    End Sub

    ''' <summary>Records the logout (login_history + user_sessions) off the UI thread, then closes.</summary>
    Private Async Sub FinishLogout(kind As LogoutKind)
        If _loggingOut OrElse IsDisposed Then Return
        _loggingOut = True
        idle.Stop()
        sessionWatch.Stop()
        UseWaitCursor = True
        Await Task.Run(Sub() AuthService.Logout(kind))
        LogoutReason = kind
        LoggedOut = True
        Close()
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        idle.Stop()
        sessionWatch.Stop()
        ' Closed with the X (or Windows shutting down) while still logged in: record the session end.
        If Not LoggedOut Then AuthService.Logout(LogoutKind.AppClosed)
        MyBase.OnFormClosed(e)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            idle.Dispose()
            sessionWatch.Dispose()
            tips.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub

#End Region

#Region "Sidebar drawing"

    ''' <summary>Navy sidebar with the LenSync lens mark at the top and a divider line on its right edge.</summary>
    Private NotInheritable Class SidebarPanel
        Inherits Panel

        Public Shared ReadOnly Property BrandHeight As Integer
            Get
                Return UiHelper.Dpi(80)
            End Get
        End Property

        Public Sub New()
            SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or
                     ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
            BackColor = UiTheme.Navy
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.Clear(UiTheme.Navy)
            g.SmoothingMode = SmoothingMode.AntiAlias
            Dim s As Single = UiHelper.Dpi(34.0F)
            Dim r As New RectangleF((Width - s) / 2.0F, (BrandHeight - s) / 2.0F - UiHelper.Dpi(4.0F), s, s)
            Dim stroke As Single = UiHelper.Dpi(1.8F)
            ' Lens mark: gold viewfinder corners around two white rings (same mark as the login screen).
            Dim arm As Single = r.Width * 0.28F
            Using p As New Pen(UiTheme.Gold, stroke) With {.StartCap = LineCap.Square, .EndCap = LineCap.Square}
                g.DrawLines(p, {New PointF(r.Left, r.Top + arm), New PointF(r.Left, r.Top), New PointF(r.Left + arm, r.Top)})
                g.DrawLines(p, {New PointF(r.Right - arm, r.Top), New PointF(r.Right, r.Top), New PointF(r.Right, r.Top + arm)})
                g.DrawLines(p, {New PointF(r.Right, r.Bottom - arm), New PointF(r.Right, r.Bottom), New PointF(r.Right - arm, r.Bottom)})
                g.DrawLines(p, {New PointF(r.Left + arm, r.Bottom), New PointF(r.Left, r.Bottom), New PointF(r.Left, r.Bottom - arm)})
            End Using
            Using p As New Pen(UiTheme.White, stroke)
                Dim cx As Single = r.X + r.Width / 2, cy As Single = r.Y + r.Height / 2
                Dim d1 As Single = r.Width * 0.52F, d2 As Single = r.Width * 0.24F
                g.DrawEllipse(p, cx - d1 / 2, cy - d1 / 2, d1, d1)
                g.DrawEllipse(p, cx - d2 / 2, cy - d2 / 2, d2, d2)
            End Using
            Using p As New Pen(UiTheme.NavyBorder, 1.0F)
                Dim lineY As Integer = BrandHeight - UiHelper.Dpi(8)
                g.DrawLine(p, UiHelper.Dpi(20), lineY, Width - UiHelper.Dpi(20), lineY)
                g.DrawLine(p, Width - 1, 0, Width - 1, Height)
            End Using
        End Sub
    End Class

    ''' <summary>Round badge with the user's initials (tooltip: name and role).</summary>
    Private NotInheritable Class AvatarBadge
        Inherits Control

        Private _initials As String = ""

        Public Sub New()
            SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or
                     ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
            SetStyle(ControlStyles.Selectable, False)
            BackColor = UiTheme.Navy
        End Sub

        Public Sub SetUser(fullName As String)
            ' First letters of the first and last names: "Liza Ramirez" → "LR".
            Dim words As String() = If(fullName, "").Split({" "c}, StringSplitOptions.RemoveEmptyEntries)
            _initials = ""
            If words.Length > 0 Then _initials = Char.ToUpperInvariant(words(0)(0)).ToString()
            If words.Length > 1 Then _initials &= Char.ToUpperInvariant(words(words.Length - 1)(0))
            AccessibleName = fullName
            Invalidate()
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.Clear(UiTheme.Navy)
            g.SmoothingMode = SmoothingMode.AntiAlias
            Using b As New SolidBrush(UiTheme.NavyHover)
                g.FillEllipse(b, 0, 0, Width - 1, Height - 1)
            End Using
            Using p As New Pen(UiTheme.Gold, 1.0F)
                g.DrawEllipse(p, 0, 0, Width - 1, Height - 1)
            End Using
            TextRenderer.DrawText(g, _initials, UiTheme.FontLabel, ClientRectangle, UiTheme.White,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix)
        End Sub
    End Class

#End Region

End Class
