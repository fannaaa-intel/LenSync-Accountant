Imports MySql.Data.MySqlClient

''' <summary>
''' User Management (administrator only), Phase 8. Three tabs in one card:
'''  * Registered users: Total / Active / Pending / Locked counts, search, role and status filters; Add, View,
'''    Edit (frmUserEditor) and the account actions Approve, Activate, Deactivate, Suspend, Unlock, Reset password
'''    and Delete (soft delete only).
'''  * Login &amp; security: open sessions (End session), login history (search, event, dates) and emailed reset-code
'''    requests.
'''  * Activity log: audit_log by user, action, date range and text, with the old → new values of the selected row.
''' Export / print of the users list, login history and activity log through ExportUi (administrator only).
''' The role is checked by frmMain, here, and again by UserManagementRepository on every call.
''' </summary>
Public Class ucUserManagement
    Inherits UserControl
    Implements IStudioNameScreen

    Public Event CloseRequested As EventHandler
    Public Event DataLoaded As EventHandler

    Public Enum Tab
        Users
        Security
        Activity
    End Enum

    Private Shared ReadOnly TabNames As String() = {"Registered users", "Login & security", "Activity log"}
    Private Shared ReadOnly RoleFilters As String() = {"All roles", UserRoles.Administrator, UserRoles.Staff}
    Private Shared ReadOnly StatusFilters As String() = {"All statuses", UserStatuses.Active, UserStatuses.Pending, UserStatuses.Inactive,
                                                          UserStatuses.Suspended, UserRules.FilterLocked, UserRules.FilterDeleted}
    Private Shared ReadOnly EventFilters As String() = {"All events", SecurityRepository.LoginEvents.Login, SecurityRepository.LoginEvents.Logout,
                                                         SecurityRepository.LoginEvents.FailedLogin, SecurityRepository.LoginEvents.Locked,
                                                         SecurityRepository.LoginEvents.Blocked, SecurityRepository.LoginEvents.AutoLogout,
                                                         SecurityRepository.LoginEvents.SessionEnded}

    Private Const MinContentWidth96 As Integer = 1140
    Private Const PadX96 As Integer = 24
    Private Const TopPad96 As Integer = 18
    Private Const BottomPad96 As Integer = 18
    Private Const Gap96 As Integer = 12
    Private Const KpiHeight96 As Integer = 112
    Private Const CardPad96 As Integer = 16
    Private Const FieldHeight96 As Integer = 40
    Private Const CardMinHeight96 As Integer = 440

    Private ReadOnly pnlPage As New Panel()
    Private ReadOnly btnClose As New RoundedButton()
    Private ReadOnly btnExport As New RoundedButton()
    Private ReadOnly mnuExport As ContextMenuStrip = ThemedMenu.Create()
    Private ReadOnly btnAdd As New RoundedButton()
    Private ReadOnly ntcNotice As New NoticeBar()
    Private ReadOnly kpiTotal As New KpiTile()
    Private ReadOnly kpiActive As New KpiTile()
    Private ReadOnly kpiPending As New KpiTile()
    Private ReadOnly kpiLocked As New KpiTile()
    Private ReadOnly card As New RoundedPanel()
    Private ReadOnly swTabs As New SegmentedSwitch()
    Private ReadOnly tips As New ToolTip()

    ' Registered users
    Private ReadOnly txtSearch As New RoundedTextBox()
    Private ReadOnly cboRole As New RoundedDropDown()
    Private ReadOnly cboStatus As New RoundedDropDown()
    Private ReadOnly btnView As New RoundedButton()
    Private ReadOnly btnEdit As New RoundedButton()
    Private ReadOnly btnApprove As New RoundedButton()
    Private ReadOnly btnActions As New RoundedButton()
    Private ReadOnly mnuActions As ContextMenuStrip = ThemedMenu.Create()
    Private ReadOnly dgvUsers As New ThemedGrid()
    Private miApprove, miActivate, miDeactivate, miSuspend, miUnlock, miReset, miDelete As ToolStripMenuItem

    ' Login & security
    Private ReadOnly btnEndSession As New RoundedButton()
    Private ReadOnly dgvSessions As New ThemedGrid()
    Private ReadOnly swSecView As New SegmentedSwitch()
    Private ReadOnly txtLogSearch As New RoundedTextBox()
    Private ReadOnly cboEvent As New RoundedDropDown()
    Private ReadOnly dtLogFrom As New RoundedDatePicker()
    Private ReadOnly dtLogTo As New RoundedDatePicker()
    Private ReadOnly dgvLogins As New ThemedGrid()
    Private ReadOnly dgvResets As New ThemedGrid()

    ' Activity log
    Private ReadOnly cboAuditUser As New RoundedDropDown()
    Private ReadOnly cboAuditAction As New RoundedDropDown()
    Private ReadOnly dtAudFrom As New RoundedDatePicker()
    Private ReadOnly dtAudTo As New RoundedDatePicker()
    Private ReadOnly txtAuditSearch As New RoundedTextBox()
    Private ReadOnly dgvAudit As New ThemedGrid()
    Private ReadOnly dgvChanges As New ThemedGrid()
    Private ReadOnly tmrSearch As New Timer With {.Interval = 450}

    Private ReadOnly _allowed As Boolean
    Private ReadOnly _context As String
    Private _studioName As String
    Private _data As UserPageData
    Private _users As New List(Of UserRow)
    Private _logins As New List(Of LoginEventRow)
    Private _resets As New List(Of PasswordResetInfo)
    Private _audit As AuditSearchResult
    Private _auditOptionsLoaded As Boolean
    Private _securityLoaded As Boolean
    Private _auditLoaded As Boolean
    Private _loadVersion, _securityVersion, _auditVersion As Integer
    Private _loading As Boolean
    Private _loadedAt As DateTime?
    Private _busy As Boolean
    Private _suppress As Boolean
    Private _headerTextRight As Integer
    Private _captionSessionsTop, _captionChangesTop As Integer

    Public Sub New(Optional context As String = Nothing, Optional studioName As String = "")
        _allowed = AppScreens.CanOpen(AppScreen.Users)
        _context = If(context, "")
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

        SetupButton(btnClose, "Close", RoundedButtonStyle.Secondary, "Back to the dashboard")
        AddHandler btnClose.Click, Sub(s, e) RaiseEvent CloseRequested(Me, EventArgs.Empty)
        SetupButton(btnExport, "Export", RoundedButtonStyle.Secondary, "Export or print the users list, login history or activity log")
        btnExport.IconGlyph = Icons.Download
        btnExport.ShowChevron = True
        ThemedMenu.AddItem(mnuExport, "Activity log to Excel…", Icons.Download, Sub() RunExport(Tab.Activity, ExportFormat.Excel))
        ThemedMenu.AddItem(mnuExport, "Activity log to PDF…", Icons.Document, Sub() RunExport(Tab.Activity, ExportFormat.Pdf))
        ThemedMenu.AddItem(mnuExport, "Print activity log…", Icons.Print, Sub() RunPrint(Tab.Activity))
        ThemedMenu.AddSeparator(mnuExport)
        ThemedMenu.AddItem(mnuExport, "Users list to Excel…", Icons.Download, Sub() RunExport(Tab.Users, ExportFormat.Excel))
        ThemedMenu.AddItem(mnuExport, "Users list to PDF…", Icons.Document, Sub() RunExport(Tab.Users, ExportFormat.Pdf))
        ThemedMenu.AddItem(mnuExport, "Print users list…", Icons.Print, Sub() RunPrint(Tab.Users))
        ThemedMenu.AddSeparator(mnuExport)
        ThemedMenu.AddItem(mnuExport, "Login history to Excel…", Icons.Download, Sub() RunExport(Tab.Security, ExportFormat.Excel))
        ThemedMenu.AddItem(mnuExport, "Login history to PDF…", Icons.Document, Sub() RunExport(Tab.Security, ExportFormat.Pdf))
        AddHandler btnExport.Click, Sub(s, e) ThemedMenu.ShowBelow(mnuExport, btnExport)
        SetupButton(btnAdd, "Add User", RoundedButtonStyle.Primary, "Create an account for an employee")
        btnAdd.IconGlyph = Icons.Add
        AddHandler btnAdd.Click, Sub(s, e) AddUser()
        ntcNotice.Visible = False
        ntcNotice.Cursor = Cursors.Hand
        AddHandler ntcNotice.Click, Sub(s, e) HideNotice()

        kpiTotal.SetContent("Total users", Icons.Users)
        kpiActive.SetContent("Active", Icons.CheckList)
        kpiPending.SetContent("Pending approval", Icons.Bell)
        kpiLocked.SetContent("Locked accounts", Icons.Lock)
        tips.SetToolTip(kpiTotal, "Show every account")
        tips.SetToolTip(kpiActive, "Show active accounts")
        tips.SetToolTip(kpiPending, "Sign-ups waiting for approval. Click to list them.")
        tips.SetToolTip(kpiLocked, "Accounts locked after too many failed log-ins. Click to list them.")
        AddHandler kpiTotal.Click, Sub(s, e) ShowStatus(0)
        AddHandler kpiActive.Click, Sub(s, e) ShowStatus(1)
        AddHandler kpiPending.Click, Sub(s, e) ShowStatus(2)
        AddHandler kpiLocked.Click, Sub(s, e) ShowStatus(5)
        For Each k In KpiTiles()
            k.SetValues("—", "Loading…", UiTheme.TextMuted)
        Next

        card.BackColor = UiTheme.White
        card.Radius = UiTheme.RadiusTile
        UiHelper.SetDoubleBuffered(card)
        AddHandler card.Paint, AddressOf PaintCard
        swTabs.Items = TabNames
        swTabs.AccessibleName = "Section"
        AddHandler swTabs.SelectedIndexChanged, Sub(s, e) If Not _suppress Then ShowTab()

        BuildUsersTab()
        BuildSecurityTab()
        BuildActivityTab()

        card.Controls.AddRange(New Control() {swTabs, txtSearch, cboRole, cboStatus, btnView, btnEdit, btnApprove, btnActions, dgvUsers,
                                              btnEndSession, dgvSessions, swSecView, txtLogSearch, cboEvent, dtLogFrom, dtLogTo, dgvLogins, dgvResets,
                                              cboAuditUser, cboAuditAction, dtAudFrom, dtAudTo, txtAuditSearch, dgvAudit, dgvChanges})
        pnlPage.Controls.AddRange(New Control() {btnAdd, btnExport, btnClose, ntcNotice, kpiTotal, kpiActive, kpiPending, kpiLocked, card})
        Controls.Add(pnlPage)

        _suppress = True
        swTabs.SelectedIndex = 0
        cboRole.SelectedIndex = 0
        cboStatus.SelectedIndex = 0
        cboEvent.SelectedIndex = 0
        swSecView.SelectedIndex = 0
        cboAuditUser.Items = {"All users"}
        cboAuditUser.SelectedIndex = 0
        cboAuditAction.Items = {"All actions"}
        cboAuditAction.SelectedIndex = 0
        For Each p In {dtLogFrom, dtAudFrom}
            p.SetDate(Date.Today.AddDays(-30))
        Next
        For Each p In {dtLogTo, dtAudTo}
            p.SetDate(Date.Today)
        Next
        _suppress = False

        If Not _allowed Then
            ShowNotice(MessageKind.Error, "User Management is available to the studio's administrator (owner) only.")
            card.Enabled = False
            btnExport.Visible = False
            btnAdd.Visible = False
        End If
        ShowTab()
        Dim order As Control() = {btnAdd, btnExport, btnClose, kpiPending, kpiLocked, card}
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
        ResumeLayout(False)
    End Sub

    Private Sub BuildUsersTab()
        txtSearch.PlaceholderText = "Search by name, username or email"
        txtSearch.IconGlyph = Icons.Search
        txtSearch.MaxLength = 100
        txtSearch.AccessibleName = "Search users"
        AddHandler txtSearch.TextChanged, Sub(s, e) If Not _suppress Then FillUsers()
        cboRole.Items = RoleFilters
        cboRole.HighlightActive = True
        cboRole.AccessibleName = "User role"
        AddHandler cboRole.SelectedIndexChanged, Sub(s, e) If Not _suppress Then FillUsers()
        cboStatus.Items = StatusFilters
        cboStatus.HighlightActive = True
        cboStatus.AccessibleName = "Account status"
        AddHandler cboStatus.SelectedIndexChanged, Sub(s, e) If Not _suppress Then FillUsers()
        SetupButton(btnView, "View", RoundedButtonStyle.Secondary, "Complete account information (double-click a row)")
        SetupButton(btnEdit, "Edit", RoundedButtonStyle.Secondary, "Name, username, email, contact number, role and status")
        SetupButton(btnApprove, "Approve", RoundedButtonStyle.Primary, "Approve this sign-up: the person can log in as Staff")
        SetupButton(btnActions, "Actions", RoundedButtonStyle.Secondary, "Activate, deactivate, suspend, unlock, reset password, delete")
        btnActions.ShowChevron = True
        AddHandler btnView.Click, Sub(s, e) OpenUser(UserEditorMode.View)
        AddHandler btnEdit.Click, Sub(s, e) OpenUser(UserEditorMode.Edit)
        AddHandler btnApprove.Click, Sub(s, e) Approve()
        AddHandler btnActions.Click, Sub(s, e) ThemedMenu.ShowBelow(mnuActions, btnActions)

        miApprove = ThemedMenu.AddItem(mnuActions, "Approve registration", Icons.CheckList, AddressOf Approve)
        miActivate = ThemedMenu.AddItem(mnuActions, "Activate account", Icons.CheckList, AddressOf Activate)
        miDeactivate = ThemedMenu.AddItem(mnuActions, "Deactivate account…", Icons.Clear, AddressOf Deactivate)
        miSuspend = ThemedMenu.AddItem(mnuActions, "Suspend account…", Icons.Warning, AddressOf Suspend)
        ThemedMenu.AddSeparator(mnuActions)
        miUnlock = ThemedMenu.AddItem(mnuActions, "Unlock account", Icons.Lock, AddressOf Unlock)
        miReset = ThemedMenu.AddItem(mnuActions, "Reset password…", Icons.Lock, AddressOf ResetPassword)
        ThemedMenu.AddSeparator(mnuActions)
        ThemedMenu.AddItem(mnuActions, "View user", Icons.View, Sub() OpenUser(UserEditorMode.View))
        ThemedMenu.AddItem(mnuActions, "Edit user…", Icons.Document, Sub() OpenUser(UserEditorMode.Edit))
        miDelete = ThemedMenu.AddItem(mnuActions, "Delete user…", Icons.Clear, AddressOf DeleteUser, danger:=True)
        AddHandler mnuActions.Opening, Sub(s, e) UpdateButtons()

        dgvUsers.AccessibleName = "Registered users"
        ' Minimums fit 1366 × 768 without truncating ids, numbers or dates; extra width at 1920 goes to name and email.
        dgvUsers.AddColumn("colId", "User ID", 10, 98)
        dgvUsers.AddColumn("colName", "Full Name", 60, 150)
        dgvUsers.AddColumn("colUsername", "Username", 10, 100)
        dgvUsers.AddColumn("colEmail", "Email Address", 60, 150)
        dgvUsers.AddColumn("colContact", "Contact No.", 10, 118)
        dgvUsers.AddColumn("colRole", "User Role", 10, 112)
        dgvUsers.AddColumn("colStatus", "Status", 10, 86)
        dgvUsers.AddColumn("colSecurity", "Log-in Security", 10, 120)
        dgvUsers.AddColumn("colLast", "Last Login", 10, 112, GetType(DateTime), "MMM d, yyyy")
        dgvUsers.AddColumn("colCreated", "Date Created", 10, 114, GetType(DateTime), "MMM d, yyyy")
        dgvUsers.Columns("colLast").ToolTipText = "Date of the last log-in (View shows the time)"
        dgvUsers.Columns("colSecurity").ToolTipText = "Locked accounts and failed log-in attempts since the last good log-in"
        AddHandler dgvUsers.SelectionChanged, Sub(s, e) UpdateButtons()
        AddHandler dgvUsers.CellPainting, AddressOf StatusPillPainting
        AddHandler dgvUsers.CellFormatting, AddressOf UserFormatting
        AddHandler dgvUsers.CellDoubleClick, Sub(s, e) If e.RowIndex >= 0 Then OpenUser(UserEditorMode.View)
        AddHandler dgvUsers.CellMouseDown,
            Sub(s, e)
                If e.Button <> MouseButtons.Right OrElse e.RowIndex < 0 Then Return
                Dim row As DataGridViewRow = dgvUsers.Rows(e.RowIndex)
                If row.Selected Then Return
                dgvUsers.ClearSelection()
                dgvUsers.CurrentCell = row.Cells(Math.Max(0, e.ColumnIndex))
                row.Selected = True
            End Sub
        AddHandler dgvUsers.CellMouseClick,
            Sub(s, e)
                If e.Button = MouseButtons.Right AndAlso e.RowIndex >= 0 AndAlso SelectedUser() IsNot Nothing Then mnuActions.Show(Cursor.Position)
            End Sub
    End Sub

    Private Sub BuildSecurityTab()
        SetupButton(btnEndSession, "End session", RoundedButtonStyle.Danger, "Log the selected session out (its PC logs out within half a minute)")
        AddHandler btnEndSession.Click, Sub(s, e) EndSelectedSession()
        dgvSessions.AccessibleName = "Open sessions"
        dgvSessions.EmptyText = "No one else is logged in."
        dgvSessions.AddColumn("colUser", "Username", 90, 90)
        dgvSessions.AddColumn("colName", "Full Name", 140, 130)
        dgvSessions.AddColumn("colRole", "Role", 90, 90)
        dgvSessions.AddColumn("colPc", "Computer", 110, 100)
        dgvSessions.AddColumn("colStarted", "Logged In", 120, 120, GetType(DateTime), "MMM d, yyyy h:mm tt")
        dgvSessions.AddColumn("colSeen", "Last Seen", 120, 120, GetType(DateTime), "MMM d, yyyy h:mm tt")
        dgvSessions.AddColumn("colNote", "Note", 120, 100)
        dgvSessions.Columns("colSeen").ToolTipText = "A running LenSync checks in every 30 seconds; a session not seen for long may be a PC that was switched off"
        AddHandler dgvSessions.SelectionChanged, Sub(s, e) UpdateButtons()

        swSecView.Items = {"Login history", "Password reset requests"}
        swSecView.AccessibleName = "History"
        AddHandler swSecView.SelectedIndexChanged, Sub(s, e) If Not _suppress Then ShowTab()
        txtLogSearch.PlaceholderText = "Search username, computer or details"
        txtLogSearch.IconGlyph = Icons.Search
        txtLogSearch.MaxLength = 100
        AddHandler txtLogSearch.TextChanged, Sub(s, e) If Not _suppress Then RestartSearchTimer()
        cboEvent.Items = EventFilters
        cboEvent.HighlightActive = True
        cboEvent.AccessibleName = "Event"
        AddHandler cboEvent.SelectedIndexChanged, Sub(s, e) If Not _suppress Then LoadSecurity()
        For Each p In {dtLogFrom, dtLogTo}
            AddHandler p.ValuePicked, Sub(s, e) If Not _suppress Then LoadSecurity()
        Next
        dtLogFrom.AccessibleName = "From"
        dtLogTo.AccessibleName = "To"

        dgvLogins.AccessibleName = "Login history"
        dgvLogins.EmptyText = "No log-in events match."
        dgvLogins.AddColumn("colWhen", "When", 130, 130, GetType(DateTime), "MMM d, yyyy h:mm:ss tt")
        dgvLogins.AddColumn("colUser", "Username", 100, 96)
        dgvLogins.AddColumn("colEvent", "Event", 100, 100)
        dgvLogins.AddColumn("colPc", "Computer", 110, 100)
        dgvLogins.AddColumn("colDetails", "Details", 300, 200)
        AddHandler dgvLogins.CellFormatting, AddressOf LoginFormatting

        dgvResets.AccessibleName = "Password reset requests"
        dgvResets.EmptyText = "No emailed reset codes were requested."
        dgvResets.AddColumn("colWhen", "Requested", 130, 130, GetType(DateTime), "MMM d, yyyy h:mm tt")
        dgvResets.AddColumn("colUser", "Username", 100, 96)
        dgvResets.AddColumn("colTo", "Sent To", 160, 140)
        dgvResets.AddColumn("colExpires", "Expires", 130, 130, GetType(DateTime), "MMM d, yyyy h:mm tt")
        dgvResets.AddColumn("colTries", "Wrong Codes", 80, 80, GetType(Integer), "0", rightAlign:=True)
        dgvResets.AddColumn("colState", "Status", 150, 130)
    End Sub

    Private Sub BuildActivityTab()
        cboAuditUser.HighlightActive = True
        cboAuditUser.AccessibleName = "User"
        cboAuditAction.HighlightActive = True
        cboAuditAction.AccessibleName = "Activity"
        AddHandler cboAuditUser.SelectedIndexChanged, Sub(s, e) If Not _suppress Then LoadAudit()
        AddHandler cboAuditAction.SelectedIndexChanged, Sub(s, e) If Not _suppress Then LoadAudit()
        For Each p In {dtAudFrom, dtAudTo}
            AddHandler p.ValuePicked, Sub(s, e) If Not _suppress Then LoadAudit()
        Next
        dtAudFrom.AccessibleName = "From"
        dtAudTo.AccessibleName = "To"
        txtAuditSearch.PlaceholderText = "Search description, table or record ID"
        txtAuditSearch.IconGlyph = Icons.Search
        txtAuditSearch.MaxLength = 100
        AddHandler txtAuditSearch.TextChanged, Sub(s, e) If Not _suppress Then RestartSearchTimer()
        AddHandler tmrSearch.Tick,
            Sub(s, e)
                tmrSearch.Stop()
                If CurrentTab = Tab.Activity Then LoadAudit() Else LoadSecurity()
            End Sub

        dgvAudit.AccessibleName = "Activity log"
        dgvAudit.EmptyText = "No activity matches these filters."
        dgvAudit.AddColumn("colWhen", "Date & Time", 130, 130, GetType(DateTime), "MMM d, yyyy h:mm:ss tt")
        dgvAudit.AddColumn("colUser", "User", 90, 86)
        dgvAudit.AddColumn("colAction", "Activity", 100, 100)
        dgvAudit.AddColumn("colTable", "Record", 140, 120)
        dgvAudit.AddColumn("colWhat", "Description", 380, 240)
        dgvAudit.AddColumn("colPc", "Computer", 90, 86)
        AddHandler dgvAudit.SelectionChanged, Sub(s, e) ShowChanges()

        dgvChanges.AccessibleName = "Old and new values of the selected activity"
        dgvChanges.EmptyText = "Select an activity to see what changed (old → new)."
        dgvChanges.AddColumn("colField", "Field", 120, 110)
        dgvChanges.AddColumn("colOld", "Old Value", 200, 140)
        dgvChanges.AddColumn("colNew", "New Value", 200, 140)
        AddHandler dgvChanges.CellFormatting,
            Sub(s, e)
                If e.RowIndex < 0 OrElse e.RowIndex >= dgvChanges.Rows.Count Then Return
                Dim c As AuditValueChange = TryCast(dgvChanges.Rows(e.RowIndex).Tag, AuditValueChange)
                If c IsNot Nothing AndAlso Not c.Changed Then e.CellStyle.ForeColor = UiTheme.TextMuted
            End Sub
    End Sub

    Private Sub SetupButton(b As RoundedButton, text As String, style As RoundedButtonStyle, tip As String)
        b.Text = text
        b.ButtonStyle = style
        b.AccessibleName = text
        tips.SetToolTip(b, tip)
    End Sub

    Private Function KpiTiles() As KpiTile()
        Return {kpiTotal, kpiActive, kpiPending, kpiLocked}
    End Function

#Region "Public surface (tests and the render tool)"

    Public ReadOnly Property IsAllowed As Boolean
        Get
            Return _allowed
        End Get
    End Property

    Public ReadOnly Property Data As UserPageData
        Get
            Return _data
        End Get
    End Property

    Public ReadOnly Property ListedUsers As List(Of UserRow)
        Get
            Return _users
        End Get
    End Property

    Public ReadOnly Property AuditRows As List(Of AuditLogRow)
        Get
            Return If(_audit Is Nothing, New List(Of AuditLogRow), _audit.Rows)
        End Get
    End Property

    Public Property CurrentTab As Tab
        Get
            Return CType(Math.Max(0, swTabs.SelectedIndex), Tab)
        End Get
        Set(value As Tab)
            swTabs.SelectedIndex = CInt(value)
        End Set
    End Property

    ''' <summary>Sets the status filter (index into StatusFilters) and shows the Users tab.</summary>
    Public Sub ShowStatus(index As Integer)
        If Not _allowed Then Return
        CurrentTab = Tab.Users
        cboStatus.SelectedIndex = index
    End Sub

    ''' <summary>Selects a user by username (render tool); True when found.</summary>
    Public Function SelectUser(username As String) As Boolean
        For Each row As DataGridViewRow In dgvUsers.Rows
            Dim u As UserRow = TryCast(row.Tag, UserRow)
            If u IsNot Nothing AndAlso u.Username = username Then
                dgvUsers.ClearSelection()
                dgvUsers.CurrentCell = row.Cells(0)
                row.Selected = True
                Return True
            End If
        Next
        Return False
    End Function

    ''' <summary>Raised when the current tab's data has arrived (render tool waits for it).</summary>
    Public Event TabLoaded As EventHandler

#End Region

#Region "Layout and painting"

    Private Shared Function Dpi(v As Integer) As Integer
        Return UiHelper.Dpi(v)
    End Function

    Private Shared Function HeaderHeight() As Integer
        Return UiTheme.FontCaption.Height + Dpi(6) + UiTheme.FontGreeting.Height + Dpi(4) + UiTheme.FontSmall.Height
    End Function

    Private Function PageMinHeight(pageWidth As Integer) As Integer
        Dim cw As Integer = pageWidth - Dpi(PadX96) * 2
        Dim y As Integer = Dpi(TopPad96) + HeaderHeight() + Dpi(Gap96) + Dpi(4)
        If ntcNotice.Visible Then y += ntcNotice.PreferredHeightFor(cw) + Dpi(Gap96)
        Return y + Dpi(KpiHeight96) + Dpi(Gap96) + Dpi(CardMinHeight96) + Dpi(BottomPad96)
    End Function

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
        Dim minW As Integer = Dpi(MinContentWidth96)
        Dim viewW As Integer = ClientSize.Width
        Dim viewH As Integer = ClientSize.Height
        Dim minH As Integer = PageMinHeight(Math.Max(viewW, minW))
        If minH > viewH AndAlso Not VerticalScroll.Visible Then
            viewW = Math.Max(0, viewW - SystemInformation.VerticalScrollBarWidth)
            minH = PageMinHeight(Math.Max(viewW, minW))
        End If
        Dim pos As Point = AutoScrollPosition
        Dim w As Integer = Math.Max(viewW, minW)
        Dim h As Integer = Math.Max(viewH, minH)
        pnlPage.Bounds = New Rectangle(pos.X, pos.Y, w, h)
        ArrangePage(w, h)
    End Sub

    Private Sub ArrangePage(w As Integer, h As Integer)
        Dim x As Integer = Dpi(PadX96)
        Dim cw As Integer = w - x * 2
        Dim gap As Integer = Dpi(Gap96)
        Dim y As Integer = Dpi(TopPad96)
        Dim hh As Integer = HeaderHeight()
        Dim bh As Integer = Dpi(FieldHeight96)
        Dim by As Integer = y + (hh - bh) \ 2
        Dim right As Integer = x + cw
        For Each b In New RoundedButton() {btnClose, btnExport, btnAdd}
            If Not b.Visible AndAlso b IsNot btnClose Then Continue For
            Dim bw As Integer = If(b Is btnClose, TextRenderer.MeasureText(b.Text, b.Font).Width + Dpi(30), b.PreferredWidth(Nothing))
            b.Bounds = New Rectangle(right - bw, by, bw, bh)
            right = b.Left - Dpi(8)
        Next
        _headerTextRight = right - Dpi(8)
        y += hh + gap + Dpi(4)
        If ntcNotice.Visible Then
            ntcNotice.Bounds = New Rectangle(x, y, cw, ntcNotice.PreferredHeightFor(cw))
            y = ntcNotice.Bottom + gap
        End If
        Dim kpis As KpiTile() = KpiTiles()
        Dim tg As Integer = Dpi(UiTheme.TileGap)
        Dim kw As Integer = (cw - tg * (kpis.Length - 1)) \ kpis.Length
        For i As Integer = 0 To kpis.Length - 1
            Dim left As Integer = x + i * (kw + tg)
            kpis(i).Bounds = New Rectangle(left, y, If(i = kpis.Length - 1, x + cw - left, kw), Dpi(KpiHeight96))
        Next
        y += Dpi(KpiHeight96) + gap
        card.Bounds = New Rectangle(x, y, cw, Math.Max(Dpi(CardMinHeight96), h - Dpi(BottomPad96) - y))
        ArrangeCard()
        pnlPage.Invalidate()
    End Sub

    ''' <summary>Lays out right-aligned buttons from the right edge; returns the left edge they reached.</summary>
    Private Function RightButtons(right As Integer, top As Integer, ParamArray buttons As RoundedButton()) As Integer
        Dim fh As Integer = Dpi(FieldHeight96)
        For Each b In buttons
            If Not b.Visible Then Continue For
            Dim bw As Integer = If(b.ShowChevron OrElse b.IconGlyph IsNot Nothing, b.PreferredWidth(Nothing), TextRenderer.MeasureText(b.Text, b.Font).Width + Dpi(28))
            b.Bounds = New Rectangle(right - bw, top, bw, fh)
            right = b.Left - Dpi(8)
        Next
        Return right
    End Function

    Private Sub ArrangeCard()
        Dim pad As Integer = Dpi(CardPad96)
        Dim fh As Integer = Dpi(FieldHeight96)
        Dim gap As Integer = Dpi(8)
        Dim inner As Integer = card.Width - pad * 2
        Dim bottom As Integer = card.Height - pad
        swTabs.Bounds = New Rectangle(pad, pad, Math.Max(swTabs.PreferredWidth(), Dpi(420)), fh)
        Dim row2 As Integer = pad + fh + Dpi(12)

        Select Case CurrentTab
            Case Tab.Users
                Dim right As Integer = RightButtons(card.Width - pad, pad, btnActions, btnEdit, btnView, btnApprove)
                Dim x As Integer = pad
                Dim fw As Integer = Dpi(170)
                txtSearch.Bounds = New Rectangle(x, row2, Math.Max(Dpi(220), inner - fw * 2 - gap * 2), fh)
                cboRole.Bounds = New Rectangle(txtSearch.Right + gap, row2, fw, fh)
                cboStatus.Bounds = New Rectangle(cboRole.Right + gap, row2, inner + pad - cboRole.Right - gap, fh)
                Dim top As Integer = row2 + fh + Dpi(12)
                dgvUsers.Bounds = New Rectangle(pad, top, inner, Math.Max(Dpi(120), bottom - top))
            Case Tab.Security
                Dim right As Integer = RightButtons(card.Width - pad, pad, btnEndSession)
                _captionSessionsTop = row2
                Dim captionH As Integer = UiTheme.FontLabel.Height + Dpi(8)
                Dim avail As Integer = bottom - row2 - captionH
                Dim sessH As Integer = Math.Max(Dpi(110), CInt(avail * 0.32))
                dgvSessions.Bounds = New Rectangle(pad, row2 + captionH, inner, sessH)
                Dim r3 As Integer = dgvSessions.Bottom + Dpi(14)
                swSecView.Bounds = New Rectangle(pad, r3, Math.Max(swSecView.PreferredWidth(), Dpi(320)), fh)
                Dim dw As Integer = Dpi(150)
                dtLogTo.Bounds = New Rectangle(card.Width - pad - dw, r3, dw, fh)
                dtLogFrom.Bounds = New Rectangle(dtLogTo.Left - gap - dw, r3, dw, fh)
                cboEvent.Bounds = New Rectangle(dtLogFrom.Left - gap - Dpi(160), r3, Dpi(160), fh)
                Dim sx As Integer = swSecView.Right + gap
                txtLogSearch.Bounds = New Rectangle(sx, r3, Math.Max(Dpi(140), cboEvent.Left - gap - sx), fh)
                Dim top As Integer = r3 + fh + Dpi(10)
                Dim gridRect As New Rectangle(pad, top, inner, Math.Max(Dpi(100), bottom - top))
                dgvLogins.Bounds = gridRect
                dgvResets.Bounds = gridRect
            Case Tab.Activity
                Dim dw As Integer = Dpi(150)
                Dim x As Integer = swTabs.Right + Dpi(16)
                dtAudTo.Bounds = New Rectangle(card.Width - pad - dw, pad, dw, fh)
                dtAudFrom.Bounds = New Rectangle(dtAudTo.Left - gap - dw, pad, dw, fh)
                Dim cw2 As Integer = Math.Max(Dpi(140), (dtAudFrom.Left - gap - x - gap) \ 2)
                cboAuditUser.Bounds = New Rectangle(x, pad, cw2, fh)
                cboAuditAction.Bounds = New Rectangle(cboAuditUser.Right + gap, pad, dtAudFrom.Left - gap - cboAuditUser.Right - gap, fh)
                txtAuditSearch.Bounds = New Rectangle(pad, row2, inner, fh)
                Dim top As Integer = row2 + fh + Dpi(12)
                Dim captionH As Integer = UiTheme.FontLabel.Height + Dpi(8)
                Dim avail As Integer = bottom - top
                Dim chH As Integer = Math.Max(Dpi(110), CInt(avail * 0.3))
                dgvAudit.Bounds = New Rectangle(pad, top, inner, Math.Max(Dpi(120), avail - chH - captionH - Dpi(12)))
                _captionChangesTop = dgvAudit.Bottom + Dpi(12)
                dgvChanges.Bounds = New Rectangle(pad, _captionChangesTop + captionH, inner, Math.Max(Dpi(70), bottom - _captionChangesTop - captionH))
        End Select
        card.Invalidate()
    End Sub

    Private Sub ShowTab()
        Dim t As Tab = CurrentTab
        Dim users As Control() = {txtSearch, cboRole, cboStatus, btnView, btnEdit, btnApprove, btnActions, dgvUsers}
        Dim sec As Control() = {btnEndSession, dgvSessions, swSecView, txtLogSearch, cboEvent, dtLogFrom, dtLogTo, dgvLogins, dgvResets}
        Dim act As Control() = {cboAuditUser, cboAuditAction, dtAudFrom, dtAudTo, txtAuditSearch, dgvAudit, dgvChanges}
        For Each c In users
            c.Visible = t = Tab.Users
        Next
        For Each c In sec
            c.Visible = t = Tab.Security
        Next
        For Each c In act
            c.Visible = t = Tab.Activity
        Next
        If t = Tab.Security Then
            Dim history As Boolean = swSecView.SelectedIndex <> 1
            dgvLogins.Visible = history
            dgvResets.Visible = Not history
            txtLogSearch.Enabled = history
            cboEvent.Enabled = history
            dtLogFrom.Enabled = history
            dtLogTo.Enabled = history
            If Not _securityLoaded Then LoadSecurity()
        ElseIf t = Tab.Activity Then
            If Not _auditLoaded Then LoadAudit()
        End If
        UpdateButtons()
        ArrangeCard()
        Dim order As Control() = If(t = Tab.Users, New Control() {swTabs, txtSearch, cboRole, cboStatus, dgvUsers, btnApprove, btnView, btnEdit, btnActions},
                                 If(t = Tab.Security, New Control() {swTabs, dgvSessions, btnEndSession, swSecView, txtLogSearch, cboEvent, dtLogFrom, dtLogTo, dgvLogins, dgvResets},
                                    New Control() {swTabs, cboAuditUser, cboAuditAction, dtAudFrom, dtAudTo, txtAuditSearch, dgvAudit, dgvChanges}))
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
    End Sub

    Private Sub PaintHeader(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        Dim x As Integer = Dpi(PadX96)
        Dim y As Integer = Dpi(TopPad96)
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Dim caption As String = AppInfo.ProductName.ToUpperInvariant() & If(_studioName.Length > 0, "  ·  " & _studioName.ToUpperInvariant(), "") &
                                "  ·  ADMINISTRATOR"
        Dim textW As Integer = Math.Max(0, _headerTextRight - x)
        UiHelper.DrawSpaced(g, caption, UiTheme.FontCaption, UiTheme.DarkGold, x, y, UiHelper.Dpi(1.8F))
        y += UiTheme.FontCaption.Height + Dpi(6)
        TextRenderer.DrawText(g, AppScreens.Title(AppScreen.Users), UiTheme.FontGreeting,
                              New Rectangle(x - Dpi(2), y, textW, UiTheme.FontGreeting.Height), UiTheme.TextPrimary, one)
        y += UiTheme.FontGreeting.Height + Dpi(4)
        Dim sub_ As String = "Manage registered users, roles, and system access."
        If _loading Then
            sub_ &= "  ·  Loading…"
        ElseIf _loadedAt.HasValue Then
            sub_ &= "  ·  Updated " & _loadedAt.Value.ToString("h:mm tt", Formatters.Culture) & " · F5 to reload"
        End If
        TextRenderer.DrawText(g, sub_, UiTheme.FontSmall, New Rectangle(x, y, textW, UiTheme.FontSmall.Height), UiTheme.TextMuted, one)
    End Sub

    Private Sub PaintCard(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        Dim pad As Integer = Dpi(CardPad96)
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Dim w As Integer = card.Width - pad * 2
        Select Case CurrentTab
            Case Tab.Security
                Dim n As Integer = If(_data Is Nothing, 0, _data.ActiveSessions.Count)
                TextRenderer.DrawText(g, $"Open sessions ({n})  ·  LenSync windows that are logged in now. End a suspicious one: that PC is logged out.",
                                      UiTheme.FontLabel, New Rectangle(pad, _captionSessionsTop, w, UiTheme.FontLabel.Height), UiTheme.TextPrimary, one)
            Case Tab.Activity
                Dim a As AuditLogRow = SelectedAudit()
                Dim text As String = If(a Is Nothing, "Changes (old → new)",
                    $"Changes (old → new)  ·  {a.Action} by {If(a.Username.Length > 0, a.Username, "—")} on " &
                    $"{a.CreatedAt.ToString("MMM d, yyyy h:mm tt", Formatters.Culture)}" & If(a.TableName.Length > 0, $"  ·  {a.TableName} #{a.RecordId}", ""))
                If _audit IsNot Nothing AndAlso _audit.Truncated Then text &= "   (newest " & _audit.Rows.Count.ToString("#,##0", Formatters.Culture) & " shown: narrow the filters)"
                TextRenderer.DrawText(g, text, UiTheme.FontLabel, New Rectangle(pad, _captionChangesTop, w, UiTheme.FontLabel.Height), UiTheme.TextPrimary, one)
        End Select
    End Sub

    ''' <summary>Pill colors for account statuses.</summary>
    Public Shared Function StatusColors(status As String) As Tuple(Of Color, Color)
        Select Case status
            Case UserStatuses.Active : Return Tuple.Create(UiTheme.SuccessSoft, UiTheme.Success)
            Case UserStatuses.Pending : Return Tuple.Create(UiTheme.LightGold, UiTheme.DarkGold)
            Case UserStatuses.Suspended : Return Tuple.Create(UiTheme.DangerSoft, UiTheme.Danger)
            Case Else : Return Tuple.Create(UiTheme.PageBackground, UiTheme.TextMuted)
        End Select
    End Function

    Private Sub StatusPillPainting(sender As Object, e As DataGridViewCellPaintingEventArgs)
        If e.RowIndex < 0 OrElse e.ColumnIndex < 0 Then Return
        If dgvUsers.Columns(e.ColumnIndex).Name <> "colStatus" Then Return
        Dim text As String = Convert.ToString(e.Value)
        Dim colors As Tuple(Of Color, Color) = StatusColors(text)
        ThemedGrid.PaintPillCell(e, text, colors.Item1, colors.Item2)
        e.Handled = True
    End Sub

    Private Sub UserFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 OrElse e.RowIndex >= dgvUsers.Rows.Count Then Return
        Dim u As UserRow = TryCast(dgvUsers.Rows(e.RowIndex).Tag, UserRow)
        If u Is Nothing Then Return
        Dim col As String = dgvUsers.Columns(e.ColumnIndex).Name
        If u.IsDeleted Then e.CellStyle.ForeColor = UiTheme.TextDisabled
        If col = "colSecurity" AndAlso u.IsLocked Then
            e.CellStyle.ForeColor = UiTheme.Danger
        ElseIf col = "colSecurity" AndAlso u.FailedLoginAttempts > 0 Then
            e.CellStyle.ForeColor = UiTheme.DarkGold
        End If
        If (col = "colLast" OrElse col = "colContact" OrElse col = "colSecurity") AndAlso (e.Value Is Nothing OrElse IsDBNull(e.Value) OrElse Convert.ToString(e.Value) = "") Then
            e.Value = If(col = "colLast", "Never", If(col = "colSecurity", "OK", "—"))
            e.FormattingApplied = True
        End If
        If col = "colName" AndAlso u.Id = Session.CurrentUser?.Id Then
            e.Value = u.FullName & "  (you)"
            e.FormattingApplied = True
        End If
    End Sub

    Private Sub LoginFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 OrElse e.RowIndex >= dgvLogins.Rows.Count Then Return
        Dim r As LoginEventRow = TryCast(dgvLogins.Rows(e.RowIndex).Tag, LoginEventRow)
        If r Is Nothing Then Return
        Select Case r.EventType
            Case SecurityRepository.LoginEvents.FailedLogin, SecurityRepository.LoginEvents.Locked, SecurityRepository.LoginEvents.Blocked
                e.CellStyle.ForeColor = UiTheme.Danger
            Case SecurityRepository.LoginEvents.SessionEnded
                e.CellStyle.ForeColor = UiTheme.DarkGold
        End Select
    End Sub

#End Region

#Region "Loading"

    Protected Overrides Sub OnLoad(e As EventArgs)
        MyBase.OnLoad(e)
        If _allowed Then Reload()
    End Sub

    ''' <summary>Reloads the users list and sessions, and the tab that is open.</summary>
    Public Async Sub Reload()
        If Not _allowed OrElse (Not IsHandleCreated AndAlso Not Created) Then Return
        _loadVersion += 1
        Dim version As Integer = _loadVersion
        _loading = True
        pnlPage.Invalidate()
        Dim data As UserPageData = Nothing
        Dim failure As String = Nothing
        Try
            data = Await Task.Run(Function() UserManagementRepository.LoadPage())
        Catch ex As ActionRefusedException
            failure = ex.Message
        Catch ex As MySqlException
            AppLog.Error("User Management load failed.", ex)
            failure = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("User Management load failed.", ex)
            failure = "The users could not be loaded: " & ex.Message
        End Try
        If IsDisposed OrElse version <> _loadVersion Then Return
        _loading = False
        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure & "  Press F5 to try again.")
        Else
            _loadedAt = DateTime.Now
            If ntcNotice.Visible AndAlso ntcNotice.Kind = MessageKind.Error Then HideNotice()
            _data = data
            ShowSummary()
            FillUsers()
            FillSessions()
            If CurrentTab = Tab.Security Then LoadSecurity()
            If CurrentTab = Tab.Activity Then LoadAudit()
            If _securityLoaded AndAlso CurrentTab <> Tab.Security Then _securityLoaded = False
            If _auditLoaded AndAlso CurrentTab <> Tab.Activity Then _auditLoaded = False
        End If
        pnlPage.Invalidate()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
        If CurrentTab = Tab.Users Then RaiseEvent TabLoaded(Me, EventArgs.Empty)
    End Sub

    Private Sub ShowSummary()
        Dim d As UserPageData = _data
        Dim admins As Integer = d.Users.Where(Function(u) Not u.IsDeleted AndAlso u.IsAdmin AndAlso u.Status = UserStatuses.Active).Count()
        Dim deleted As Integer = d.Users.Count - d.Total
        kpiTotal.SetValues(d.Total.ToString("#,##0", Formatters.Culture), Formatters.Count(admins, "active administrator", "active administrators"),
                           UiTheme.TextMuted, If(deleted > 0, "· " & deleted & " deleted", ""))
        Dim active As Integer = d.CountStatus(UserStatuses.Active)
        Dim other As Integer = d.CountStatus(UserStatuses.Inactive) + d.CountStatus(UserStatuses.Suspended)
        kpiActive.SetValues(active.ToString("#,##0", Formatters.Culture), Formatters.Count(d.ActiveSessions.Count, "logged in now", "logged in now"),
                            UiTheme.Success, If(other > 0, "· " & other & " inactive or suspended", ""))
        Dim pending As Integer = d.CountStatus(UserStatuses.Pending)
        kpiPending.Highlight = pending > 0
        kpiPending.SetValues(pending.ToString("#,##0", Formatters.Culture), If(pending > 0, "Waiting for approval", "No sign-ups waiting"),
                             If(pending > 0, UiTheme.DarkGold, UiTheme.TextMuted), If(pending > 0, "· click to review", ""))
        Dim locked As Integer = d.Locked
        kpiLocked.SetValues(locked.ToString("#,##0", Formatters.Culture), If(locked > 0, "Locked after failed log-ins", "None locked"),
                            If(locked > 0, UiTheme.Danger, UiTheme.TextMuted), If(locked > 0, "· click to unlock", ""))
    End Sub

    Private Sub FillUsers()
        If _data Is Nothing Then Return
        Dim keep As Integer = If(SelectedUser()?.Id, 0)
        Dim q As String = txtSearch.Text.Trim()
        Dim role As String = If(cboRole.SelectedIndex > 0, cboRole.SelectedItem, "")
        Dim status As String = If(cboStatus.SelectedIndex > 0, cboStatus.SelectedItem, "")
        _users = _data.Users.Where(
            Function(u)
                If role.Length > 0 AndAlso u.Role <> role Then Return False
                If Not u.MatchesStatus(status) Then Return False
                If q.Length = 0 Then Return True
                Return {u.FullName, u.Username, u.Email, u.UserCode}.Any(Function(t) t.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
            End Function).ToList()
        dgvUsers.EmptyText = If(_data.Users.Count = 0, "No users yet.", "No users match these filters.")
        dgvUsers.Rows.Clear()
        For Each u In _users
            Dim i As Integer = dgvUsers.Rows.Add(u.UserCode, u.FullName, u.Username, u.Email, u.ContactNo, u.Role, u.StatusText, u.SecurityText,
                                                 If(u.LastLoginAt.HasValue, CObj(u.LastLoginAt.Value), Nothing), u.CreatedAt)
            dgvUsers.Rows(i).Tag = u
        Next
        dgvUsers.ClearSelection()
        Dim target As DataGridViewRow = dgvUsers.Rows.Cast(Of DataGridViewRow)().FirstOrDefault(Function(row) CType(row.Tag, UserRow).Id = keep)
        If target Is Nothing AndAlso dgvUsers.Rows.Count > 0 Then target = dgvUsers.Rows(0)
        If target IsNot Nothing Then
            dgvUsers.CurrentCell = target.Cells(0)
            target.Selected = True
        End If
        UpdateButtons()
    End Sub

    Private Sub FillSessions()
        If _data Is Nothing Then Return
        Dim keep As Integer = If(SelectedSession()?.Id, 0)
        dgvSessions.Rows.Clear()
        For Each s In _data.ActiveSessions
            Dim note As String = If(s.IsCurrent, "This session (you)", If((DateTime.Now - s.LastActivityAt).TotalMinutes > 10, "Not seen for a while", ""))
            Dim i As Integer = dgvSessions.Rows.Add(s.Username, s.FullName, s.Role, s.MachineName, s.StartedAt, s.LastActivityAt, note)
            dgvSessions.Rows(i).Tag = s
        Next
        dgvSessions.ClearSelection()
        Dim target As DataGridViewRow = dgvSessions.Rows.Cast(Of DataGridViewRow)().FirstOrDefault(Function(row) CType(row.Tag, SessionRow).Id = keep)
        If target IsNot Nothing Then
            dgvSessions.CurrentCell = target.Cells(0)
            target.Selected = True
        End If
        UpdateButtons()
        card.Invalidate()
    End Sub

    ''' <summary>Login history or reset requests (Login &amp; security tab).</summary>
    Public Async Sub LoadSecurity()
        If Not _allowed Then Return
        _securityVersion += 1
        Dim version As Integer = _securityVersion
        _securityLoaded = True
        Dim f As New LoginHistoryFilter With {
            .Search = txtLogSearch.Text.Trim(),
            .EventType = If(cboEvent.SelectedIndex > 0, cboEvent.SelectedItem, ""),
            .FromDate = Min(dtLogFrom.Value, dtLogTo.Value),
            .ToExclusive = Max(dtLogFrom.Value, dtLogTo.Value).AddDays(1)}
        Dim logins As List(Of LoginEventRow) = Nothing
        Dim resets As List(Of PasswordResetInfo) = Nothing
        Dim failure As String = Nothing
        Try
            Dim r = Await Task.Run(Function() Tuple.Create(UserManagementRepository.GetLoginHistory(f), UserManagementRepository.GetPasswordResets()))
            logins = r.Item1
            resets = r.Item2
        Catch ex As ActionRefusedException
            failure = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Login history load failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed OrElse version <> _securityVersion Then Return
        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
        Else
            _logins = logins
            _resets = resets
            dgvLogins.Rows.Clear()
            For Each l In logins
                Dim i As Integer = dgvLogins.Rows.Add(l.OccurredAt, l.Username, l.EventType, l.MachineName, l.Details)
                dgvLogins.Rows(i).Tag = l
            Next
            dgvLogins.ClearSelection()
            dgvResets.Rows.Clear()
            For Each p In resets
                dgvResets.Rows.Add(p.RequestedAt, p.Username, p.SentTo, p.ExpiresAt, p.Attempts, p.State)
            Next
            dgvResets.ClearSelection()
        End If
        If CurrentTab = Tab.Security Then RaiseEvent TabLoaded(Me, EventArgs.Empty)
    End Sub

    ''' <summary>Activity log with the current filters.</summary>
    Public Async Sub LoadAudit()
        If Not _allowed Then Return
        _auditVersion += 1
        Dim version As Integer = _auditVersion
        _auditLoaded = True
        Dim f As New AuditFilter With {
            .Username = If(cboAuditUser.SelectedIndex > 0, cboAuditUser.SelectedItem, ""),
            .Action = If(cboAuditAction.SelectedIndex > 0, cboAuditAction.SelectedItem, ""),
            .FromDate = Min(dtAudFrom.Value, dtAudTo.Value),
            .ToExclusive = Max(dtAudFrom.Value, dtAudTo.Value).AddDays(1),
            .Search = txtAuditSearch.Text.Trim()}
        Dim needOptions As Boolean = Not _auditOptionsLoaded
        Dim result As AuditSearchResult = Nothing
        Dim options As Tuple(Of List(Of String), List(Of String)) = Nothing
        Dim failure As String = Nothing
        Try
            Dim r = Await Task.Run(Function() Tuple.Create(UserManagementRepository.SearchAudit(f),
                                                           If(needOptions, UserManagementRepository.GetAuditOptions(), Nothing)))
            result = r.Item1
            options = r.Item2
        Catch ex As ActionRefusedException
            failure = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Activity log load failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed OrElse version <> _auditVersion Then Return
        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
        Else
            If options IsNot Nothing Then
                _auditOptionsLoaded = True
                _suppress = True
                cboAuditUser.Items = {"All users"}.Concat(options.Item1).ToArray()
                cboAuditUser.SelectedIndex = 0
                cboAuditAction.Items = {"All actions"}.Concat(options.Item2).ToArray()
                cboAuditAction.SelectedIndex = 0
                _suppress = False
            End If
            _audit = result
            dgvAudit.Rows.Clear()
            For Each a In result.Rows
                Dim rec As String = If(a.TableName.Length = 0, "—", a.TableName & If(a.RecordId.HasValue, " #" & a.RecordId.Value.ToString(Formatters.Culture), ""))
                Dim i As Integer = dgvAudit.Rows.Add(a.CreatedAt, If(a.Username.Length > 0, a.Username, "—"), a.Action, rec, a.Description, a.MachineName)
                dgvAudit.Rows(i).Tag = a
            Next
            dgvAudit.ClearSelection()
            If dgvAudit.Rows.Count > 0 Then
                dgvAudit.CurrentCell = dgvAudit.Rows(0).Cells(0)
                dgvAudit.Rows(0).Selected = True
            End If
            ShowChanges()
        End If
        card.Invalidate()
        If CurrentTab = Tab.Activity Then RaiseEvent TabLoaded(Me, EventArgs.Empty)
    End Sub

    Private Sub ShowChanges()
        Dim a As AuditLogRow = SelectedAudit()
        dgvChanges.Rows.Clear()
        If a IsNot Nothing Then
            For Each c In UserRules.ValueChanges(a.OldValues, a.NewValues)
                Dim i As Integer = dgvChanges.Rows.Add(c.Field, c.OldValue, c.NewValue)
                dgvChanges.Rows(i).Tag = c
            Next
            dgvChanges.EmptyText = "This activity has no old / new values (see its description)."
        End If
        dgvChanges.ClearSelection()
        card.Invalidate()
    End Sub

    Private Sub RestartSearchTimer()
        tmrSearch.Stop()
        tmrSearch.Start()
    End Sub

    Private Shared Function Min(a As Date, b As Date) As Date
        Return If(a <= b, a, b)
    End Function

    Private Shared Function Max(a As Date, b As Date) As Date
        Return If(a >= b, a, b)
    End Function

#End Region

#Region "Selection and buttons"

    Private Function SelectedUser() As UserRow
        If dgvUsers.SelectedRows.Count = 0 Then Return Nothing
        Return TryCast(dgvUsers.SelectedRows(0).Tag, UserRow)
    End Function

    Private Function SelectedSession() As SessionRow
        If dgvSessions.SelectedRows.Count = 0 Then Return Nothing
        Return TryCast(dgvSessions.SelectedRows(0).Tag, SessionRow)
    End Function

    Private Function SelectedAudit() As AuditLogRow
        If dgvAudit.SelectedRows.Count = 0 Then Return Nothing
        Return TryCast(dgvAudit.SelectedRows(0).Tag, AuditLogRow)
    End Function

    Private Sub UpdateButtons()
        Dim u As UserRow = SelectedUser()
        Dim idle As Boolean = Not _busy AndAlso _allowed
        Dim live As Boolean = idle AndAlso u IsNot Nothing AndAlso Not u.IsDeleted
        Dim self As Boolean = u IsNot Nothing AndAlso Session.CurrentUser IsNot Nothing AndAlso u.Id = Session.CurrentUser.Id
        btnView.Enabled = idle AndAlso u IsNot Nothing
        btnEdit.Enabled = live
        btnActions.Enabled = idle AndAlso u IsNot Nothing
        btnApprove.Visible = CurrentTab = Tab.Users AndAlso u IsNot Nothing AndAlso Not u.IsDeleted AndAlso u.Status = UserStatuses.Pending
        btnApprove.Enabled = live
        btnAdd.Enabled = idle
        If miApprove IsNot Nothing Then
            miApprove.Enabled = live AndAlso u.Status = UserStatuses.Pending
            miActivate.Enabled = live AndAlso (u.Status = UserStatuses.Inactive OrElse u.Status = UserStatuses.Suspended)
            miDeactivate.Enabled = live AndAlso Not self AndAlso u.Status <> UserStatuses.Inactive
            miSuspend.Enabled = live AndAlso Not self AndAlso u.Status = UserStatuses.Active
            miUnlock.Enabled = live AndAlso (u.IsLocked OrElse u.FailedLoginAttempts > 0)
            miReset.Enabled = live AndAlso Not self
            miDelete.Enabled = live AndAlso Not self
        End If
        Dim s As SessionRow = SelectedSession()
        btnEndSession.Enabled = idle AndAlso s IsNot Nothing AndAlso Not s.IsCurrent
        If CurrentTab = Tab.Users Then ArrangeCard()
    End Sub

#End Region

#Region "Actions"

    Private Sub AddUser()
        If Not _allowed OrElse _busy Then Return
        If frmUserEditor.ShowFor(FindForm(), UserEditorMode.Add) Then
            ShowNotice(MessageKind.Success, "The user was added. They must change the temporary password at the first log-in.")
            Reload()
        End If
    End Sub

    Private Sub OpenUser(mode As UserEditorMode)
        Dim u As UserRow = SelectedUser()
        If u Is Nothing OrElse _busy Then Return
        If frmUserEditor.ShowFor(FindForm(), mode, u.Id) Then
            ShowNotice(MessageKind.Success, $"{u.Username} was saved.")
            Reload()
        End If
    End Sub

    Private Sub Approve()
        Dim u As UserRow = SelectedUser()
        If u Is Nothing OrElse u.Status <> UserStatuses.Pending Then Return
        If Not frmMessage.Confirm(FindForm(), "Approve registration",
                                  $"Approve {u.FullName} ({u.Username})? They can log in as {u.Role} right away.", "Approve", "Cancel") Then Return
        RunAction(Sub() UserManagementRepository.ChangeStatus(u.Id, AuditService.Actions.Approve), $"{u.Username} was approved and can log in now.")
    End Sub

    Private Sub Activate()
        Dim u As UserRow = SelectedUser()
        If u Is Nothing Then Return
        If Not frmMessage.Confirm(FindForm(), "Activate account", $"Let {u.Username} log in again?", "Activate", "Cancel") Then Return
        RunAction(Sub() UserManagementRepository.ChangeStatus(u.Id, AuditService.Actions.Activate), $"{u.Username} is active again.")
    End Sub

    Private Sub Deactivate()
        Dim u As UserRow = SelectedUser()
        If u Is Nothing Then Return
        Dim reason As String = frmTextPrompt.Ask(FindForm(), "User Management", "Deactivate account",
            $"{u.FullName} ({u.Username}) won't be able to log in until the account is activated again" &
            If(u.ActiveSessions > 0, ", and is logged out now.", "."), "Reason", "e.g. no longer working at the studio",
            "Deactivate", required:=False, destructive:=True)
        If reason Is Nothing Then Return
        RunAction(Sub() UserManagementRepository.ChangeStatus(u.Id, AuditService.Actions.Deactivate, reason), $"{u.Username} was deactivated.")
    End Sub

    Private Sub Suspend()
        Dim u As UserRow = SelectedUser()
        If u Is Nothing Then Return
        Dim reason As String = frmTextPrompt.Ask(FindForm(), "User Management", "Suspend account",
            $"Block {u.FullName} ({u.Username}) for a security concern. They can't log in until the account is activated again" &
            If(u.ActiveSessions > 0, ", and are logged out now.", "."), "Reason", "e.g. suspicious log-ins",
            "Suspend", required:=True, destructive:=True)
        If reason Is Nothing Then Return
        RunAction(Sub() UserManagementRepository.ChangeStatus(u.Id, AuditService.Actions.Suspend, reason), $"{u.Username} was suspended.")
    End Sub

    Private Sub Unlock()
        Dim u As UserRow = SelectedUser()
        If u Is Nothing Then Return
        If Not frmMessage.Confirm(FindForm(), "Unlock account",
                                  $"Unlock {u.Username} and clear {Formatters.Count(u.FailedLoginAttempts, "failed attempt", "failed attempts")}? " &
                                  "They can log in with their current password.", "Unlock", "Cancel") Then Return
        RunAction(Sub() UserManagementRepository.Unlock(u.Id), $"{u.Username} was unlocked.")
    End Sub

    Private Sub ResetPassword()
        Dim u As UserRow = SelectedUser()
        If u Is Nothing OrElse _busy Then Return
        If frmResetUserPassword.ShowFor(FindForm(), u) Then
            ShowNotice(MessageKind.Success, $"{u.Username} has a temporary password and must change it at the next log-in.")
            Reload()
        End If
    End Sub

    Private Sub DeleteUser()
        Dim u As UserRow = SelectedUser()
        If u Is Nothing Then Return
        Dim reason As String = frmTextPrompt.Ask(FindForm(), "User Management", "Delete user",
            $"{u.FullName} ({u.Username}) can no longer log in and is hidden from the list (filter: Deleted). The account is kept for the " &
            "records: its activity, log-ins and transactions stay, and the username and email can't be reused.",
            "Reason", "e.g. left the studio", "Delete", required:=False, destructive:=True)
        If reason Is Nothing Then Return
        RunAction(Sub() UserManagementRepository.DeleteUser(u.Id, reason), $"{u.Username} was deleted (kept for the records).")
    End Sub

    Private Sub EndSelectedSession()
        Dim s As SessionRow = SelectedSession()
        If s Is Nothing Then Return
        If Not frmMessage.Confirm(FindForm(), "End session",
                                  $"End {s.Username}'s session on {If(s.MachineName.Length > 0, s.MachineName, "that PC")}? " &
                                  "LenSync there logs out within half a minute (unsaved work in an open dialog is lost).",
                                  "End session", "Cancel", destructive:=True) Then Return
        RunAction(Sub() UserManagementRepository.EndSession(s.Id), $"{s.Username}'s session was ended.")
    End Sub

    Private Async Sub RunAction(work As Action, successText As String)
        If _busy OrElse Not _allowed Then Return
        _busy = True
        UpdateButtons()
        UseWaitCursor = True
        Dim failure As String = Nothing
        Dim refused As Boolean
        Try
            Await Task.Run(work)
        Catch ex As ActionRefusedException
            failure = ex.Message
            refused = True
        Catch ex As MySqlException
            AppLog.Error("User Management action failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        _busy = False
        UseWaitCursor = False
        UpdateButtons()
        If failure IsNot Nothing Then
            If refused Then
                frmMessage.ShowWarning(FindForm(), "Not allowed", failure)
            Else
                frmMessage.ShowError(FindForm(), "User Management", failure)
            End If
            Return
        End If
        ShowNotice(MessageKind.Success, successText)
        Reload()
    End Sub

    Private Sub ShowNotice(kind As MessageKind, message As String)
        ntcNotice.ShowMessage(kind, message)
        ntcNotice.Visible = True
        PerformLayout()
    End Sub

    Private Sub HideNotice()
        If Not ntcNotice.Visible Then Return
        ntcNotice.HideMessage()
        ntcNotice.Visible = False
        PerformLayout()
    End Sub

#End Region

#Region "Export and print"

    Public ReadOnly Property ExportMenu As ContextMenuStrip
        Get
            Return mnuExport
        End Get
    End Property

    Public ReadOnly Property ExportButton As Control
        Get
            Return btnExport
        End Get
    End Property

    ''' <summary>The selected user's Actions menu and its button (render tool).</summary>
    Public ReadOnly Property ActionsMenu As ContextMenuStrip
        Get
            Return mnuActions
        End Get
    End Property

    Public ReadOnly Property ActionsButton As Control
        Get
            Return btnActions
        End Get
    End Property

    Private Function ReadyToExport(which As Tab) As Boolean
        If Not _allowed OrElse Not Session.IsAdmin Then
            frmMessage.ShowWarning(FindForm(), "Export", "User Management can be exported and printed by the studio's administrator (owner) only.")
            Return False
        End If
        If _data Is Nothing OrElse _loading Then
            frmMessage.ShowInfo(FindForm(), "Export", "Wait until the list has finished loading, then try again.")
            Return False
        End If
        If which = Tab.Activity AndAlso Not _auditLoaded Then
            CurrentTab = Tab.Activity
            frmMessage.ShowInfo(FindForm(), "Export", "The activity log is loading. Set the filters, then export again.")
            Return False
        End If
        If which = Tab.Security AndAlso Not _securityLoaded Then
            CurrentTab = Tab.Security
            frmMessage.ShowInfo(FindForm(), "Export", "The login history is loading. Set the filters, then export again.")
            Return False
        End If
        Return True
    End Function

    Private Sub RunExport(which As Tab, format As ExportFormat)
        If Not ReadyToExport(which) Then Return
        ExportUi.Export(Me, BuildExportTable(which), format, ExportFileName(which))
    End Sub

    Private Sub RunPrint(which As Tab)
        If Not ReadyToExport(which) Then Return
        ExportUi.Print(Me, BuildExportTable(which))
    End Sub

    Public Function ExportFileName(which As Tab) As String
        Dim stamp As String = Date.Today.ToString("yyyy-MM-dd", Globalization.CultureInfo.InvariantCulture)
        Select Case which
            Case Tab.Activity
                Return $"Activity_Log_{Min(dtAudFrom.Value, dtAudTo.Value):yyyy-MM-dd}_to_{Max(dtAudFrom.Value, dtAudTo.Value):yyyy-MM-dd}"
            Case Tab.Security
                Return $"Login_History_{Min(dtLogFrom.Value, dtLogTo.Value):yyyy-MM-dd}_to_{Max(dtLogFrom.Value, dtLogTo.Value):yyyy-MM-dd}"
            Case Else
                Return "Users_" & stamp
        End Select
    End Function

    ''' <summary>The list as shown (filters, sort, visible columns). Administrator only; audited by ExportUi.</summary>
    Public Function BuildExportTable(which As Tab) As ExportTable
        Dim t As ExportTable
        Dim range = Function(a As RoundedDatePicker, b As RoundedDatePicker) Formatters.DateRange(Min(a.Value, b.Value), Max(a.Value, b.Value))
        Select Case which
            Case Tab.Activity
                t = ExportService.FromGrid(dgvAudit, "Activity Log", AppScreens.Title(AppScreen.Users) & " – Activity log")
                t.SourceTable = "audit_log"
                t.FilterLines.Add("Dates: " & range(dtAudFrom, dtAudTo))
                t.FilterLines.Add("User: " & cboAuditUser.SelectedItem & "  ·  Activity: " & cboAuditAction.SelectedItem)
                If txtAuditSearch.Text.Trim().Length > 0 Then t.FilterLines.Add("Search: """ & txtAuditSearch.Text.Trim() & """")
                t.TotalsLabel = "Total: " & Formatters.Count(dgvAudit.Rows.Count, "activity", "activities")
                t.Legend = "From the audit log (append-only). Old → new values of each change are in the Activity log screen."
                If _audit IsNot Nothing AndAlso _audit.Truncated Then t.Legend &= "  Only the newest rows are included: narrow the filters for the rest."
            Case Tab.Security
                t = ExportService.FromGrid(dgvLogins, "Login History", AppScreens.Title(AppScreen.Users) & " – Login history")
                t.SourceTable = "login_history"
                t.FilterLines.Add("Dates: " & range(dtLogFrom, dtLogTo))
                t.FilterLines.Add("Event: " & cboEvent.SelectedItem)
                If txtLogSearch.Text.Trim().Length > 0 Then t.FilterLines.Add("Search: """ & txtLogSearch.Text.Trim() & """")
                t.TotalsLabel = "Total: " & Formatters.Count(dgvLogins.Rows.Count, "event", "events")
            Case Else
                t = ExportService.FromGrid(dgvUsers, "Registered Users", AppScreens.Title(AppScreen.Users),
                    Function(row)
                        Dim u As UserRow = TryCast(row.Tag, UserRow)
                        Return If(u IsNot Nothing AndAlso (u.IsDeleted OrElse u.Status <> UserStatuses.Active), ExportRowMark.Inactive, ExportRowMark.None)
                    End Function)
                t.SourceTable = UserRules.Table
                t.FilterLines.Add("Role: " & cboRole.SelectedItem & "  ·  Status: " & cboStatus.SelectedItem)
                If txtSearch.Text.Trim().Length > 0 Then t.FilterLines.Add("Search: """ & txtSearch.Text.Trim() & """")
                t.TotalsLabel = "Total: " & Formatters.Count(_users.Count, "user", "users")
                t.Legend = "Grey text: not active (pending, inactive, suspended or deleted). Passwords are never exported."
                If _data IsNot Nothing Then
                    t.AddSummary("Active", _data.CountStatus(UserStatuses.Active).ToString(Formatters.Culture))
                    t.AddSummary("Pending approval", _data.CountStatus(UserStatuses.Pending).ToString(Formatters.Culture))
                    t.AddSummary("Locked", _data.Locked.ToString(Formatters.Culture))
                End If
        End Select
        t.RequiresAdmin = True
        Dim sortGrid As DataGridView = If(which = Tab.Activity, dgvAudit, If(which = Tab.Security, CType(dgvLogins, DataGridView), dgvUsers))
        Dim sort As String = ExportService.SortText(sortGrid)
        If sort.Length > 0 Then t.FilterLines.Add(sort)
        Return t
    End Function

#End Region

    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        Select Case keyData
            Case Keys.F5
                Reload()
                Return True
            Case Keys.Control Or Keys.F
                Dim box As RoundedTextBox = If(CurrentTab = Tab.Activity, txtAuditSearch, If(CurrentTab = Tab.Security, txtLogSearch, txtSearch))
                box.Focus()
                box.SelectAll()
                Return True
        End Select
        Return MyBase.ProcessCmdKey(msg, keyData)
    End Function

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            tips.Dispose()
            tmrSearch.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub

    Public Sub SetStudioName(studioName As String) Implements IStudioNameScreen.SetStudioName
        _studioName = If(studioName, "")
        pnlPage.Invalidate()
    End Sub

End Class
