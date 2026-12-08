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
    Private ReadOnly badgeStudio As New StudioBadge()
    ''' <summary>Every 60 s: runs a scheduled backup when one is due (BackupService.RunScheduledIfDue).</summary>
    Private ReadOnly backupTimer As New Timer With {.Interval = 60000}
    Private _backupRunning As Boolean
    Private _backupRetryAfter As DateTime = DateTime.MinValue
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
        AddHandler backupTimer.Tick, AddressOf RunScheduledBackup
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
        tips.SetToolTip(badgeStudio, "Studio")
        pnlSidebar.Controls.Add(badgeStudio)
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
        Dim sb As Integer = UiHelper.Dpi(40)
        badgeStudio.Bounds = New Rectangle((w - sb) \ 2, avatar.Top - UiHelper.Dpi(10) - sb, sb, sb)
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
        ElseIf screen = AppScreen.Settings OrElse (screen = AppScreen.MyAccount AndAlso Session.IsAdmin) Then
            ' The administrator's My Account lives inside Settings.
            If screen = AppScreen.MyAccount Then context = SettingsRules.SectionTitle(SettingsSection.MyAccount)
            screen = AppScreen.Settings
            Dim open As ucSettings = TryCast(_current, ucSettings)
            Dim section As SettingsSection? = SettingsRules.ParseSection(context)
            If open IsNot Nothing Then
                If section.HasValue Then open.ShowSection(section.Value)
                Return
            End If
            Dim settings As New ucSettings(context, _studioName)
            AddHandler settings.CloseRequested, Sub(s, e) Navigate(AppScreen.Dashboard)
            AddHandler settings.SettingsSaved, Sub(s, e) ReloadStudioSettings()
            AddHandler settings.LogoutRequested, Sub(s, e) FinishLogout(LogoutKind.AfterRestore)
            view = settings
        ElseIf screen = AppScreen.MyAccount Then
            If TypeOf _current Is ucMyAccount Then Return
            Dim account As New ucMyAccount(_studioName)
            AddHandler account.CloseRequested, Sub(s, e) Navigate(AppScreen.Dashboard)
            view = account
        Else
            Dim placeholder As New ucPlaceholder(screen, context, _studioName)
            AddHandler placeholder.BackRequested, Sub(s, e) Navigate(AppScreen.Dashboard)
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
        backupTimer.Start()
        Await ReloadStudioSettingsAsync()
    End Sub

    ''' <summary>Settings were saved: apply the studio's name, logo, formats, auto-logout and dashboard rows at once.</summary>
    Private Async Sub ReloadStudioSettings()
        Await ReloadStudioSettingsAsync()
    End Sub

    Private Async Function ReloadStudioSettingsAsync() As Task
        Dim s As StudioSettings
        Try
            s = Await Task.Run(Function() AuthService.GetSettingsOrDefaults())
        Catch ex As Exception
            AppLog.Warn("Could not read the studio settings: " & ex.Message)
            Return
        End Try
        If IsDisposed Then
            s.Logo?.Dispose()
            Return
        End If
        _studioName = If(s.StudioName, "")
        Text = AppInfo.ProductTitle & If(_studioName.Length > 0, "  ·  " & _studioName, "")
        Formatters.ApplyStudioFormats(s.DateFormat, s.TimeFormat)
        badgeStudio.SetStudio(_studioName, s.Logo)   ' takes the image
        s.Logo = Nothing
        tips.SetToolTip(badgeStudio, If(_studioName.Length > 0, _studioName, "Studio name not set (Settings > General)"))
        ' A screen opened before the settings arrived (e.g. straight to Reports) got "" for the studio name.
        Dim named As IStudioNameScreen = TryCast(_current, IStudioNameScreen)
        If named IsNot Nothing Then named.SetStudioName(_studioName)
        _dashboard?.ApplyNotifications(s)
        If idle.Minutes <> s.AutoLogoutMinutes Then
            idle.Minutes = s.AutoLogoutMinutes
            AppLog.Info($"Auto-logout after {If(s.AutoLogoutMinutes > 0, s.AutoLogoutMinutes & " minutes", "never (off)")} of inactivity.")
        End If
    End Function

    ''' <summary>
    ''' Scheduled backups: every minute, off the UI thread, BackupService decides whether one is due (and skips when
    ''' another PC holds the lock or mysqldump is missing). After a failure it waits an hour before trying again.
    ''' </summary>
    Private Async Sub RunScheduledBackup(sender As Object, e As EventArgs)
        If _backupRunning OrElse _loggingOut OrElse LoggedOut OrElse DateTime.Now < _backupRetryAfter Then Return
        _backupRunning = True
        Try
            Dim result As BackupResult = Await Task.Run(Function() BackupService.RunScheduledIfDue(DateTime.Now))
            If result IsNot Nothing Then
                If result.Ok Then
                    AppLog.Info("Scheduled backup: " & result.FilePath)
                Else
                    AppLog.Warn("Scheduled backup failed: " & result.Message)
                    _backupRetryAfter = DateTime.Now.AddHours(1)
                End If
            End If
        Catch ex As Exception
            AppLog.Warn("Scheduled backup failed: " & ex.Message)
            _backupRetryAfter = DateTime.Now.AddHours(1)
        Finally
            _backupRunning = False
        End Try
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
        backupTimer.Stop()
        UseWaitCursor = True
        Await Task.Run(Sub() AuthService.Logout(kind))
        LogoutReason = kind
        LoggedOut = True
        Close()
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        idle.Stop()
        sessionWatch.Stop()
        backupTimer.Stop()
        ' Closed with the X (or Windows shutting down) while still logged in: record the session end.
        If Not LoggedOut Then AuthService.Logout(LogoutKind.AppClosed)
        MyBase.OnFormClosed(e)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            idle.Dispose()
            sessionWatch.Dispose()
            backupTimer.Dispose()
            tips.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub

#End Region

#Region "Sidebar drawing"

    ''' <summary>Navy sidebar with the LenSync logo at the top and a divider line on its right edge.</summary>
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
            Dim s As Single = UiHelper.Dpi(44.0F)
            Dim r As New RectangleF((Width - s) / 2.0F, (BrandHeight - s) / 2.0F - UiHelper.Dpi(4.0F), s, s)
            AppInfo.DrawLogo(g, r)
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

    ''' <summary>The studio's logo in a white rounded square (camera glyph when there is no logo); tooltip = studio name.</summary>
    Private NotInheritable Class StudioBadge
        Inherits Control

        Private _logo As Image

        Public Sub New()
            SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or
                     ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
            SetStyle(ControlStyles.Selectable, False)
            BackColor = UiTheme.Navy
            AccessibleName = "Studio"
        End Sub

        ''' <summary>Shows the studio's logo; the badge owns (and disposes) the image.</summary>
        Public Sub SetStudio(name As String, logo As Image)
            _logo?.Dispose()
            _logo = logo
            AccessibleName = If(String.IsNullOrEmpty(name), "Studio", name)
            Invalidate()
        End Sub

        Public ReadOnly Property HasLogo As Boolean
            Get
                Return _logo IsNot Nothing
            End Get
        End Property

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.Clear(UiTheme.Navy)
            g.SmoothingMode = SmoothingMode.AntiAlias
            Dim r As New Rectangle(0, 0, Width - 1, Height - 1)
            Using path = UiHelper.RoundedRect(r, UiHelper.Dpi(10.0F))
                Using b As New SolidBrush(If(_logo Is Nothing, UiTheme.NavyHover, UiTheme.White))
                    g.FillPath(b, path)
                End Using
                If _logo IsNot Nothing Then
                    Dim inner As Rectangle = Rectangle.Inflate(r, -UiHelper.Dpi(4), -UiHelper.Dpi(4))
                    Dim scale As Single = Math.Min(inner.Width / CSng(_logo.Width), inner.Height / CSng(_logo.Height))
                    Dim w As Single = _logo.Width * scale, h As Single = _logo.Height * scale
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic
                    g.DrawImage(_logo, inner.X + (inner.Width - w) / 2.0F, inner.Y + (inner.Height - h) / 2.0F, w, h)
                Else
                    TextRenderer.DrawText(g, Icons.Camera, UiTheme.FontIcon, ClientRectangle, UiTheme.Gold,
                                          TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix)
                End If
                Using p As New Pen(UiTheme.NavyBorder, 1.0F)
                    g.DrawPath(p, path)
                End Using
            End Using
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then _logo?.Dispose()
            MyBase.Dispose(disposing)
        End Sub
    End Class

#End Region

End Class
