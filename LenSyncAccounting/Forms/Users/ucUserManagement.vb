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
    Private Const PadX96 As Integer = 28
    Private Const TopPad96 As Integer = 22
    Private Const BottomPad96 As Integer = 22
    Private Const Gap96 As Integer = 16
    Private Const KpiHeight96 As Integer = 116
    Private Const CardPad96 As Integer = 22
    Private Const UserRowHeight96 As Integer = 60
    Private Const FieldHeight96 As Integer = 40
    Private Const CardMinHeight96 As Integer = 440
    Private Const ActivityCardMinHeight96 As Integer = 640   ' list + details panel with its "What changed" table

    ''' <summary>Smallest card height for the current tab (the page scrolls below it).</summary>
    Private Function CardMinHeight() As Integer
        Return Dpi(If(CurrentTab = Tab.Activity, ActivityCardMinHeight96, CardMinHeight96))
    End Function

    Private ReadOnly pnlPage As New Panel()
    Private _scroller As ContentScroller   ' slim themed bars instead of AutoScroll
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
    Private ReadOnly swAuditType As New SegmentedSwitch()
    Private ReadOnly cboAuditUser As New RoundedDropDown()
    Private ReadOnly cboAuditAction As New RoundedDropDown()
    Private ReadOnly dtAudFrom As New RoundedDatePicker()
    Private ReadOnly dtAudTo As New RoundedDatePicker()
    Private ReadOnly txtAuditSearch As New RoundedTextBox()
    Private ReadOnly dgvAudit As New ThemedGrid()
    Private ReadOnly dgvChanges As New ThemedGrid()
    Private ReadOnly pnlAuditDetail As New RoundedPanel()
    Private ReadOnly tmrSearch As New Timer With {.Interval = 450}

    Private ReadOnly _allowed As Boolean
    Private ReadOnly _auditMode As Boolean
    Private Shared ReadOnly AuditTabNames As String() = {"Activity log", "Login history"}
    Private ReadOnly _context As String
    Private _studioName As String
    Private _data As UserPageData
    Private _users As New List(Of UserRow)
    Private _logins As New List(Of LoginEventRow)
    Private _resets As New List(Of PasswordResetInfo)
    Private _audit As AuditSearchResult
    Private _auditOptionsLoaded As Boolean
    Private _auditActions As New List(Of String)   ' every action found in the log
    Private _securityLoaded As Boolean
    Private _auditLoaded As Boolean
    Private _loadVersion, _securityVersion, _auditVersion As Integer
    Private _loading As Boolean
    Private _loadedAt As DateTime?
    Private _busy As Boolean
    Private _suppress As Boolean
    Private _headerTextRight As Integer
    Private _hintTop As Integer             ' y of the one-line hint next to the Security view switch
    Private _detailChangesTop As Integer    ' y (in pnlAuditDetail) of the "What changed" caption

    Public Sub New(Optional context As String = Nothing, Optional studioName As String = "")
        Me.New(context, studioName, False)
    End Sub

    ''' <summary>
    ''' auditTrail = True: the Settings > Audit Trail view of the same screen. Only the activity log and the login
    ''' history (no KPI tiles, no user actions, no Add User); export offers only those two lists.
    ''' </summary>
    Public Sub New(context As String, studioName As String, auditTrail As Boolean)
        _auditMode = auditTrail
        _allowed = AppScreens.CanOpen(If(auditTrail, AppScreen.Settings, AppScreen.Users))
        _context = If(context, "")
        _studioName = If(studioName, "")
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        BackColor = UiTheme.PageBackground
        Font = UiTheme.FontBody
        DoubleBuffered = True
        _scroller = New ContentScroller(Me)

        pnlPage.BackColor = UiTheme.PageBackground
        UiHelper.SetDoubleBuffered(pnlPage)
        AddHandler pnlPage.Paint, AddressOf PaintHeader

        SetupButton(btnExport, "Export", RoundedButtonStyle.Secondary, "Export or print the users list, login history or activity log")
        btnExport.IconGlyph = Icons.Download
        btnExport.ShowChevron = True
        ThemedMenu.AddItem(mnuExport, "Activity log to Excel…", Icons.Download, Sub() RunExport(Tab.Activity, ExportFormat.Excel))
        ThemedMenu.AddItem(mnuExport, "Activity log to PDF…", Icons.Document, Sub() RunExport(Tab.Activity, ExportFormat.Pdf))
        ThemedMenu.AddItem(mnuExport, "Print activity log…", Icons.Print, Sub() RunPrint(Tab.Activity))
        ThemedMenu.AddSeparator(mnuExport)
        If Not _auditMode Then
            ThemedMenu.AddItem(mnuExport, "Users list to Excel…", Icons.Download, Sub() RunExport(Tab.Users, ExportFormat.Excel))
            ThemedMenu.AddItem(mnuExport, "Users list to PDF…", Icons.Document, Sub() RunExport(Tab.Users, ExportFormat.Pdf))
            ThemedMenu.AddItem(mnuExport, "Print users list…", Icons.Print, Sub() RunPrint(Tab.Users))
            ThemedMenu.AddSeparator(mnuExport)
        End If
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
        swTabs.Items = If(_auditMode, AuditTabNames, TabNames)
        swTabs.AccessibleName = "Section"
        AddHandler swTabs.SelectedIndexChanged, Sub(s, e) If Not _suppress Then ShowTab()

        BuildUsersTab()
        BuildSecurityTab()
        BuildActivityTab()

        card.Controls.AddRange(New Control() {swTabs, txtSearch, cboRole, cboStatus, btnView, btnEdit, btnApprove, btnActions, dgvUsers,
                                              btnEndSession, dgvSessions, swSecView, txtLogSearch, cboEvent, dtLogFrom, dtLogTo, dgvLogins, dgvResets,
                                              swAuditType, cboAuditUser, cboAuditAction, dtAudFrom, dtAudTo, txtAuditSearch, dgvAudit, pnlAuditDetail})
        pnlPage.Controls.AddRange(New Control() {btnAdd, btnExport, ntcNotice, kpiTotal, kpiActive, kpiPending, kpiLocked, card})
        Controls.Add(pnlPage)

        _suppress = True
        swTabs.SelectedIndex = 0
        cboRole.SelectedIndex = 0
        cboStatus.SelectedIndex = 0
        cboEvent.SelectedIndex = 0
        swSecView.SelectedIndex = If(_auditMode, 1, 0)
        swAuditType.SelectedIndex = 0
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

        If _auditMode Then
            btnAdd.Visible = False
            For Each k In KpiTiles()
                k.Visible = False
            Next
            tips.SetToolTip(btnExport, "Export or print the activity log or the login history")
        End If
        If Not _allowed Then
            ShowNotice(MessageKind.Error, If(_auditMode, "The audit trail", "User Management") & " is available to the studio's administrator (owner) only.")
            card.Enabled = False
            btnExport.Visible = False
            btnAdd.Visible = False
        End If
        ShowTab()
        Dim order As Control() = {btnAdd, btnExport, kpiPending, kpiLocked, card}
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
        ' Two-line rows with room to breathe: "User" shows an initials badge, the full name and @username;
        ' "Contact" shows the email over the phone number. Username and Contact No. stay as hidden columns
        ' (sorting / data), so 7 columns show instead of 9 and nothing is squeezed at 1366 × 768.
        ' Locked accounts and failed tries: View user, the Locked tile and the Locked filter.
        ' Minimums add up to about 972; extra width at 1920 goes to User and Contact.
        dgvUsers.RowTemplate.Height = Dpi(UserRowHeight96)
        dgvUsers.ColumnHeadersHeight = Dpi(46)
        Dim roomy As New Padding(Dpi(14), 0, Dpi(14), 0)
        dgvUsers.DefaultCellStyle.Padding = roomy
        dgvUsers.ColumnHeadersDefaultCellStyle.Padding = roomy
        dgvUsers.AddColumn("colId", "User ID", 9, 100)
        dgvUsers.AddColumn("colName", "User", 34, 210)
        dgvUsers.AddColumn("colUsername", "Username", 1, 10).Visible = False
        dgvUsers.AddColumn("colEmail", "Contact", 28, 190)
        dgvUsers.AddColumn("colContact", "Contact No.", 1, 10).Visible = False
        dgvUsers.AddColumn("colRole", "Role", 11, 116)
        dgvUsers.AddColumn("colStatus", "Status", 9, 100)
        dgvUsers.AddColumn("colLast", "Last Login", 11, 122, GetType(DateTime), "MMM d, yyyy")
        dgvUsers.AddColumn("colCreated", "Created", 11, 124, GetType(DateTime), "MMM d, yyyy")
        dgvUsers.Columns("colId").DefaultCellStyle.ForeColor = UiTheme.TextMuted
        dgvUsers.Columns("colCreated").DefaultCellStyle.ForeColor = UiTheme.TextMuted
        dgvUsers.Columns("colLast").ToolTipText = "Date of the last log-in (View shows the time)"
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

    ''' <summary>Grid look shared by the Security and Activity tables: tall rows and wide cell padding.</summary>
    Private Shared Sub MakeRoomy(g As ThemedGrid, rowHeight96 As Integer)
        g.RowTemplate.Height = Dpi(rowHeight96)
        g.ColumnHeadersHeight = Dpi(46)
        Dim pad As New Padding(Dpi(14), 0, Dpi(14), 0)
        g.DefaultCellStyle.Padding = pad
        g.ColumnHeadersDefaultCellStyle.Padding = pad
    End Sub

    ''' <summary>
    ''' Login &amp; security: one table at a time, picked with a second switch (Open sessions | Login history |
    ''' Reset requests), so each gets the full card height instead of two half-height grids.
    ''' </summary>
    Private Sub BuildSecurityTab()
        SetupButton(btnEndSession, "End session", RoundedButtonStyle.Danger, "Log the selected session out (its PC logs out within half a minute)")
        btnEndSession.IconGlyph = Icons.Logout
        AddHandler btnEndSession.Click, Sub(s, e) EndSelectedSession()

        swSecView.Items = SecViewNames(0)
        swSecView.AccessibleName = "Security view"
        AddHandler swSecView.SelectedIndexChanged, Sub(s, e) If Not _suppress Then ShowTab()

        dgvSessions.AccessibleName = "Open sessions"
        dgvSessions.EmptyText = "No one else is logged in."
        MakeRoomy(dgvSessions, 60)
        dgvSessions.AddColumn("colName", "User", 34, 230)
        dgvSessions.AddColumn("colPc", "Computer", 20, 160)
        dgvSessions.AddColumn("colStarted", "Logged in", 16, 140, GetType(DateTime), "MMM d, yyyy h:mm tt")
        dgvSessions.AddColumn("colSeen", "Last activity", 16, 140, GetType(DateTime), "MMM d, yyyy h:mm tt")
        dgvSessions.AddColumn("colNote", "Status", 14, 130)
        dgvSessions.Columns("colSeen").ToolTipText = "A running LenSync checks in every 30 seconds; a session not seen for long may be a PC that was switched off"
        AddHandler dgvSessions.SelectionChanged, Sub(s, e) UpdateButtons()
        AddHandler dgvSessions.CellPainting, AddressOf SessionPainting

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
        dgvLogins.EmptyText = "No log-in events match these filters."
        MakeRoomy(dgvLogins, 56)
        dgvLogins.AddColumn("colWhen", "When", 16, 140, GetType(DateTime), "MMM d, yyyy h:mm:ss tt")
        dgvLogins.AddColumn("colUser", "Username", 16, 130)
        dgvLogins.AddColumn("colEvent", "Event", 16, 140)
        dgvLogins.AddColumn("colPc", "Computer", 18, 150)
        dgvLogins.AddColumn("colDetails", "Details", 34, 200)
        dgvLogins.Columns("colDetails").DefaultCellStyle.ForeColor = UiTheme.TextMuted
        AddHandler dgvLogins.CellPainting, AddressOf LoginPainting

        dgvResets.AccessibleName = "Password reset requests"
        dgvResets.EmptyText = "No emailed reset codes were requested."
        MakeRoomy(dgvResets, 56)
        dgvResets.AddColumn("colWhen", "Requested", 16, 140, GetType(DateTime), "MMM d, yyyy h:mm tt")
        dgvResets.AddColumn("colUser", "Username", 14, 120)
        dgvResets.AddColumn("colTo", "Sent to", 26, 190)
        dgvResets.AddColumn("colExpires", "Expires", 16, 140, GetType(DateTime), "MMM d, yyyy h:mm tt")
        dgvResets.AddColumn("colTries", "Wrong codes", 10, 110, GetType(Integer), "0", rightAlign:=True)
        dgvResets.AddColumn("colState", "Status", 18, 170)
        AddHandler dgvResets.CellPainting, AddressOf ResetPainting
    End Sub

    ''' <summary>Security switch labels; the first carries the open-session count.</summary>
    Private Shared Function SecViewNames(sessions As Integer) As String()
        Return {If(sessions > 0, $"Open sessions  {sessions}", "Open sessions"), "Login history", "Reset requests"}
    End Function

    ''' <summary>
    ''' Activity log: filters in one row, then the list on the left and the selected activity's details on the
    ''' right (who, when, where, which record, and the old → new values), so nothing has to squeeze under the list.
    ''' </summary>
    Private Sub BuildActivityTab()
        swAuditType.Items = AuditGroups.Names
        tips.SetToolTip(swAuditType, "Add: new records, imports, payments and sign-ups  ·  Edit: changes, adjustments and passwords  ·  " &
                                     "Delete: deleted and voided  ·  Other: approvals, posting, reports, backups and the rest")
        AddHandler swAuditType.SelectedIndexChanged,
            Sub(s, e)
                If _suppress Then Return
                FillAuditActions()
                LoadAudit()
            End Sub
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
        txtAuditSearch.PlaceholderText = "Search description or record"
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
        MakeRoomy(dgvAudit, 60)
        ' Minimum widths add up to ~500 so the grid still fits inside Settings > Audit Trail at 1366×768.
        dgvAudit.AddColumn("colWhen", "When", 18, 116, GetType(DateTime), "MMM d, yyyy h:mm:ss tt")
        dgvAudit.AddColumn("colUser", "User", 18, 118)
        dgvAudit.AddColumn("colAction", "Activity", 15, 100)
        ' Record and Computer show in the details panel; hidden here but still exported (Tag "export").
        dgvAudit.AddColumn("colTable", "Record", 1, 10).Visible = False
        dgvAudit.Columns("colTable").Tag = "export"
        dgvAudit.AddColumn("colWhat", "Description", 49, 160)
        dgvAudit.AddColumn("colPc", "Computer", 1, 10).Visible = False
        dgvAudit.Columns("colPc").Tag = "export"
        AddHandler dgvAudit.SelectionChanged, Sub(s, e) ShowChanges()
        AddHandler dgvAudit.CellPainting, AddressOf AuditPainting

        pnlAuditDetail.BackColor = UiTheme.InputSoftFill
        pnlAuditDetail.Radius = UiTheme.RadiusInput + 4
        UiHelper.SetDoubleBuffered(pnlAuditDetail)
        AddHandler pnlAuditDetail.Paint, AddressOf PaintAuditDetail
        AddHandler pnlAuditDetail.Resize, Sub(s, e) ArrangeAuditDetail()
        pnlAuditDetail.Controls.Add(dgvChanges)

        dgvChanges.AccessibleName = "Old and new values of the selected activity"
        dgvChanges.EmptyText = "Select an activity to see what changed."
        dgvChanges.RowTemplate.Height = Dpi(40)
        dgvChanges.ColumnHeadersHeight = Dpi(38)
        dgvChanges.AddColumn("colField", "Field", 30, 90)
        dgvChanges.AddColumn("colOld", "Before", 35, 90)
        dgvChanges.AddColumn("colNew", "After", 35, 90)
        AddHandler dgvChanges.CellFormatting,
            Sub(s, e)
                If e.RowIndex < 0 OrElse e.RowIndex >= dgvChanges.Rows.Count Then Return
                Dim c As AuditValueChange = TryCast(dgvChanges.Rows(e.RowIndex).Tag, AuditValueChange)
                If c Is Nothing Then Return
                Dim col As String = dgvChanges.Columns(e.ColumnIndex).Name
                If Not c.Changed OrElse col = "colOld" Then
                    e.CellStyle.ForeColor = UiTheme.TextMuted
                ElseIf col = "colNew" Then
                    e.CellStyle.ForeColor = UiTheme.Success
                End If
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
            If _auditMode Then Return If(swTabs.SelectedIndex = 1, Tab.Security, Tab.Activity)
            Return CType(Math.Max(0, swTabs.SelectedIndex), Tab)
        End Get
        Set(value As Tab)
            If _auditMode Then
                swTabs.SelectedIndex = If(value = Tab.Security, 1, 0)
            Else
                swTabs.SelectedIndex = CInt(value)
            End If
        End Set
    End Property

    ''' <summary>The activity log's All / Add / Edit / Delete / Other filter.</summary>
    Public Property AuditType As String
        Get
            Return AuditGroups.Names(Math.Max(0, swAuditType.SelectedIndex))
        End Get
        Set(value As String)
            swAuditType.SelectedIndex = Math.Max(0, Array.IndexOf(AuditGroups.Names, value))
        End Set
    End Property

    ''' <summary>True for the Settings > Audit Trail view.</summary>
    Public ReadOnly Property IsAuditTrail As Boolean
        Get
            Return _auditMode
        End Get
    End Property

    ''' <summary>Sets the status filter (index into StatusFilters) and shows the Users tab.</summary>
    Public Sub ShowStatus(index As Integer)
        If Not _allowed OrElse _auditMode Then Return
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

    ''' <summary>Inside Settings (audit mode) the Settings header already names the screen: one line (subtitle + Export), no outer padding.</summary>
    Private Function HeaderHeight() As Integer
        If _auditMode Then Return Math.Max(UiTheme.FontSmall.Height, Dpi(FieldHeight96))
        Return UiTheme.FontCaption.Height + Dpi(6) + UiTheme.FontGreeting.Height + Dpi(4) + UiTheme.FontSmall.Height
    End Function

    Private ReadOnly Property PadX As Integer
        Get
            Return If(_auditMode, 0, Dpi(PadX96))
        End Get
    End Property

    ' Inside Settings: the same 8 px right and bottom gutter as the other Settings panels (clear of the scroll bar).
    Private ReadOnly Property PadRight As Integer
        Get
            Return If(_auditMode, Dpi(8), Dpi(PadX96))
        End Get
    End Property

    Private ReadOnly Property BottomPad As Integer
        Get
            Return Dpi(If(_auditMode, 8, BottomPad96))
        End Get
    End Property

    Private ReadOnly Property TopPad As Integer
        Get
            Return If(_auditMode, 0, Dpi(TopPad96))
        End Get
    End Property

    Private Function PageMinHeight(pageWidth As Integer) As Integer
        Dim cw As Integer = pageWidth - PadX - PadRight
        Dim y As Integer = TopPad + HeaderHeight() + Dpi(Gap96) + Dpi(4)
        If ntcNotice.Visible Then y += ntcNotice.PreferredHeightFor(cw) + Dpi(Gap96)
        If Not _auditMode Then y += Dpi(KpiHeight96) + Dpi(Gap96)
        Return y + CardMinHeight() + BottomPad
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
        Dim minW As Integer = Dpi(If(_auditMode, 900, MinContentWidth96))
        Dim viewW As Integer = ClientSize.Width
        Dim viewH As Integer = ClientSize.Height
        Dim minH As Integer = PageMinHeight(Math.Max(viewW, minW))
        Dim w As Integer = Math.Max(viewW, minW)
        Dim h As Integer = Math.Max(viewH, minH)
        pnlPage.Bounds = New Rectangle(0, 0, w, h)
        _scroller?.ContentArranged(pnlPage.Size)
        ArrangePage(w, h)
    End Sub

    Private Sub ArrangePage(w As Integer, h As Integer)
        Dim x As Integer = PadX
        Dim cw As Integer = w - x - PadRight
        Dim gap As Integer = Dpi(Gap96)
        Dim y As Integer = TopPad
        Dim hh As Integer = HeaderHeight()
        Dim bh As Integer = Dpi(FieldHeight96)
        Dim by As Integer = y + (hh - bh) \ 2
        Dim right As Integer = x + cw
        For Each b In New RoundedButton() {btnExport, btnAdd}
            If Not b.Visible Then Continue For
            Dim bw As Integer = b.PreferredWidth(Nothing)
            b.Bounds = New Rectangle(right - bw, by, bw, bh)
            right = b.Left - Dpi(8)
        Next
        _headerTextRight = right - Dpi(8)
        y += hh + gap + Dpi(4)
        If ntcNotice.Visible Then
            ntcNotice.Bounds = New Rectangle(x, y, cw, ntcNotice.PreferredHeightFor(cw))
            y = ntcNotice.Bottom + gap
        End If
        If Not _auditMode Then
            Dim kpis As KpiTile() = KpiTiles()
            Dim tg As Integer = Dpi(UiTheme.TileGap)
            Dim kw As Integer = (cw - tg * (kpis.Length - 1)) \ kpis.Length
            For i As Integer = 0 To kpis.Length - 1
                Dim left As Integer = x + i * (kw + tg)
                kpis(i).Bounds = New Rectangle(left, y, If(i = kpis.Length - 1, x + cw - left, kw), Dpi(KpiHeight96))
            Next
            y += Dpi(KpiHeight96) + gap
        End If
        card.Bounds = New Rectangle(x, y, cw, Math.Max(CardMinHeight(), h - BottomPad - y))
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
        Dim gap As Integer = Dpi(10)
        Dim inner As Integer = card.Width - pad * 2
        Dim bottom As Integer = card.Height - pad
        swTabs.Bounds = New Rectangle(pad, pad, Math.Max(swTabs.PreferredWidth(), Dpi(420)), fh)
        Dim row2 As Integer = pad + fh + Dpi(16)

        Select Case CurrentTab
            Case Tab.Users
                Dim right As Integer = RightButtons(card.Width - pad, pad, btnActions, btnEdit, btnView, btnApprove)
                Dim x As Integer = pad
                Dim fw As Integer = Dpi(170)
                txtSearch.Bounds = New Rectangle(x, row2, Math.Max(Dpi(220), inner - fw * 2 - gap * 2), fh)
                cboRole.Bounds = New Rectangle(txtSearch.Right + gap, row2, fw, fh)
                cboStatus.Bounds = New Rectangle(cboRole.Right + gap, row2, inner + pad - cboRole.Right - gap, fh)
                Dim top As Integer = row2 + fh + Dpi(16)
                dgvUsers.Bounds = New Rectangle(pad, top, inner, Math.Max(Dpi(120), bottom - top))
            Case Tab.Security
                RightButtons(card.Width - pad, pad, btnEndSession)
                swSecView.Bounds = New Rectangle(pad, row2, Math.Max(swSecView.PreferredWidth(), Dpi(420)), fh)
                _hintTop = row2 + (fh - UiTheme.FontSmall.Height) \ 2
                If swSecView.SelectedIndex = 1 Then
                    ' Login history filters fill the rest of the row, right-aligned.
                    Dim dw As Integer = Dpi(150)
                    dtLogTo.Bounds = New Rectangle(card.Width - pad - dw, row2, dw, fh)
                    dtLogFrom.Bounds = New Rectangle(dtLogTo.Left - gap - dw, row2, dw, fh)
                    cboEvent.Bounds = New Rectangle(dtLogFrom.Left - gap - Dpi(160), row2, Dpi(160), fh)
                    Dim sx As Integer = If(_auditMode, pad, swSecView.Right + Dpi(16))
                    txtLogSearch.Bounds = New Rectangle(sx, row2, Math.Max(Dpi(160), cboEvent.Left - gap - sx), fh)
                End If
                Dim top As Integer = row2 + fh + Dpi(18)
                Dim gridRect As New Rectangle(pad, top, inner, Math.Max(Dpi(160), bottom - top))
                dgvSessions.Bounds = gridRect
                dgvLogins.Bounds = gridRect
                dgvResets.Bounds = gridRect
            Case Tab.Activity
                ' The kinds of activity, on the right of the tabs (above the log).
                Dim tw As Integer = swAuditType.PreferredWidth()
                swAuditType.Bounds = New Rectangle(card.Width - pad - tw, pad, tw, fh)
                Dim dw As Integer = Dpi(150)
                Dim cw2 As Integer = Dpi(170)
                dtAudTo.Bounds = New Rectangle(card.Width - pad - dw, row2, dw, fh)
                dtAudFrom.Bounds = New Rectangle(dtAudTo.Left - gap - dw, row2, dw, fh)
                cboAuditAction.Bounds = New Rectangle(dtAudFrom.Left - gap - cw2, row2, cw2, fh)
                cboAuditUser.Bounds = New Rectangle(cboAuditAction.Left - gap - cw2, row2, cw2, fh)
                txtAuditSearch.Bounds = New Rectangle(pad, row2, Math.Max(Dpi(180), cboAuditUser.Left - gap - pad), fh)
                Dim top As Integer = row2 + fh + Dpi(18)
                Dim h As Integer = Math.Max(Dpi(200), bottom - top)
                Dim detailW As Integer = Math.Max(Dpi(360), CInt(inner * 0.34))
                Dim colGap As Integer = Dpi(18)
                dgvAudit.Bounds = New Rectangle(pad, top, inner - detailW - colGap, h)
                pnlAuditDetail.Bounds = New Rectangle(dgvAudit.Right + colGap, top, detailW, h)
                ArrangeAuditDetail()
        End Select
        card.Invalidate()
    End Sub

    Private Sub ShowTab()
        Dim t As Tab = CurrentTab
        Dim users As Control() = {txtSearch, cboRole, cboStatus, btnView, btnEdit, btnApprove, btnActions, dgvUsers}
        Dim sec As Control() = {btnEndSession, dgvSessions, swSecView, txtLogSearch, cboEvent, dtLogFrom, dtLogTo, dgvLogins, dgvResets}
        Dim act As Control() = {swAuditType, cboAuditUser, cboAuditAction, dtAudFrom, dtAudTo, txtAuditSearch, dgvAudit, pnlAuditDetail}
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
            Dim view As Integer = swSecView.SelectedIndex
            dgvSessions.Visible = view = 0
            btnEndSession.Visible = view = 0
            dgvLogins.Visible = view = 1
            dgvResets.Visible = view = 2
            For Each c As Control In New Control() {txtLogSearch, cboEvent, dtLogFrom, dtLogTo}
                c.Visible = view = 1
            Next
            If _auditMode Then swSecView.Visible = False
            If Not _securityLoaded Then LoadSecurity()
        ElseIf t = Tab.Activity Then
            If Not _auditLoaded Then LoadAudit()
        End If
        UpdateButtons()
        LayoutPage()   ' the Activity tab needs a taller card than the others
        Dim order As Control() = If(t = Tab.Users, New Control() {swTabs, txtSearch, cboRole, cboStatus, dgvUsers, btnApprove, btnView, btnEdit, btnActions},
                                 If(t = Tab.Security, New Control() {swTabs, swSecView, txtLogSearch, cboEvent, dtLogFrom, dtLogTo, dgvSessions, dgvLogins, dgvResets, btnEndSession},
                                    New Control() {swTabs, swAuditType, txtAuditSearch, cboAuditUser, cboAuditAction, dtAudFrom, dtAudTo, dgvAudit, pnlAuditDetail}))
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
    End Sub

    Private Sub PaintHeader(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        Dim x As Integer = PadX
        Dim y As Integer = TopPad
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Dim caption As String = AppInfo.ProductName.ToUpperInvariant() & If(_studioName.Length > 0, "  ·  " & _studioName.ToUpperInvariant(), "") &
                                "  ·  ADMINISTRATOR"
        Dim textW As Integer = Math.Max(0, _headerTextRight - x)
        If _auditMode Then
            y += (HeaderHeight() - UiTheme.FontSmall.Height) \ 2   ' Settings' own header names the screen
        Else
            UiHelper.DrawSpaced(g, caption, UiTheme.FontCaption, UiTheme.DarkGold, x, y, UiHelper.Dpi(1.8F))
            y += UiTheme.FontCaption.Height + Dpi(6)
            TextRenderer.DrawText(g, AppScreens.Title(AppScreen.Users), UiTheme.FontGreeting,
                                  New Rectangle(x - Dpi(2), y, textW, UiTheme.FontGreeting.Height), UiTheme.TextPrimary, one)
            y += UiTheme.FontGreeting.Height + Dpi(4)
        End If
        Dim sub_ As String = If(_auditMode, "Who did what and when (read-only), and every log-in. Export to Excel or PDF.",
                                "Manage registered users, roles, and system access.")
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
                Dim hint As String = Nothing
                Select Case swSecView.SelectedIndex
                    Case 0 : hint = "LenSync windows logged in right now. End a session you don't recognise to log that PC out."
                    Case 2 : hint = "Emailed password reset codes. The codes themselves are never shown."
                End Select
                If hint IsNot Nothing Then
                    Dim hx As Integer = swSecView.Right + Dpi(20)
                    TextRenderer.DrawText(g, hint, UiTheme.FontSmall, New Rectangle(hx, _hintTop, Math.Max(0, card.Width - pad - hx), UiTheme.FontSmall.Height),
                                          UiTheme.TextMuted, one)
                End If
            Case Tab.Activity
                If _audit IsNot Nothing AndAlso _audit.Truncated Then
                    ' Between the tabs and the type filter; the short form when there is little room.
                    Dim room As Integer = swAuditType.Left - swTabs.Right - Dpi(24)
                    Dim note As String = "Newest " & _audit.Rows.Count.ToString("#,##0", Formatters.Culture) & " shown"
                    Dim longNote As String = note & ": narrow the filters for older activity."
                    If UiHelper.TextWidth(g, longNote, UiTheme.FontSmall) + Dpi(4) <= room Then note = longNote
                    Dim nw As Integer = Math.Min(room - Dpi(4), UiHelper.TextWidth(g, note, UiTheme.FontSmall))
                    TextRenderer.DrawText(g, note, UiTheme.FontSmall,
                                          New Rectangle(swAuditType.Left - Dpi(12) - nw - Dpi(4), pad + (Dpi(FieldHeight96) - UiTheme.FontSmall.Height) \ 2, nw + Dpi(4), UiTheme.FontSmall.Height),
                                          UiTheme.DarkGold, one)
                End If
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
        Select Case dgvUsers.Columns(e.ColumnIndex).Name
            Case "colName" : PaintUserCell(e) : Return
            Case "colEmail" : PaintContactCell(e) : Return
            Case "colStatus"
            Case Else : Return
        End Select
        Dim text As String = Convert.ToString(e.Value)
        Dim colors As Tuple(Of Color, Color) = StatusColors(text)
        ThemedGrid.PaintPillCell(e, text, colors.Item1, colors.Item2)
        e.Handled = True
    End Sub

    ''' <summary>Initials badge, then the full name (semibold) over @username (muted).</summary>
    Private Sub PaintUserCell(e As DataGridViewCellPaintingEventArgs)
        Dim u As UserRow = TryCast(dgvUsers.Rows(e.RowIndex).Tag, UserRow)
        If u Is Nothing Then Return
        e.PaintBackground(e.CellBounds, (e.State And DataGridViewElementStates.Selected) <> 0)
        Dim g As Graphics = e.Graphics
        Dim b As Rectangle = e.CellBounds
        Dim pad As Integer = Dpi(14)
        Dim d As Integer = Dpi(34)
        Dim badge As New Rectangle(b.X + pad, b.Y + (b.Height - d) \ 2, d, d)
        Dim oldMode = g.SmoothingMode
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
        Dim admin As Boolean = u.IsAdmin
        Using br As New SolidBrush(If(admin, UiTheme.Navy, UiTheme.LightGold))
            g.FillEllipse(br, badge)
        End Using
        g.SmoothingMode = oldMode
        TextRenderer.DrawText(g, Initials(u.FullName, u.Username), UiTheme.FontCaption, badge,
                              If(admin, UiTheme.Gold, UiTheme.DarkGold),
                              TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding)
        Dim name As String = u.FullName
        Dim sub2 As String = "@" & u.Username & If(u.Id = Session.CurrentUser?.Id, "  ·  you", "")
        Dim fore As Color = If(u.IsDeleted, UiTheme.TextDisabled, UiTheme.TextPrimary)
        PaintTwoLines(g, New Rectangle(badge.Right + Dpi(12), b.Y, b.Right - badge.Right - Dpi(12) - pad, b.Height),
                      name, UiTheme.FontLabel, fore, sub2)
        e.Handled = True
    End Sub

    ''' <summary>Email over the contact number (or "No phone" muted).</summary>
    Private Sub PaintContactCell(e As DataGridViewCellPaintingEventArgs)
        Dim u As UserRow = TryCast(dgvUsers.Rows(e.RowIndex).Tag, UserRow)
        If u Is Nothing Then Return
        e.PaintBackground(e.CellBounds, (e.State And DataGridViewElementStates.Selected) <> 0)
        Dim b As Rectangle = e.CellBounds
        Dim pad As Integer = Dpi(14)
        Dim fore As Color = If(u.IsDeleted, UiTheme.TextDisabled, UiTheme.TextPrimary)
        PaintTwoLines(e.Graphics, New Rectangle(b.X + pad, b.Y, b.Width - pad * 2, b.Height),
                      If(u.Email.Length > 0, u.Email, "—"), UiTheme.FontBody, fore,
                      If(String.IsNullOrWhiteSpace(u.ContactNo), "No phone number", u.ContactNo))
        e.Handled = True
    End Sub

    ''' <summary>A main line and a smaller muted line under it, centred vertically as one block.</summary>
    Private Shared Sub PaintTwoLines(g As Graphics, r As Rectangle, main As String, mainFont As Font, mainColor As Color, second As String)
        If r.Width <= 0 Then Return
        Dim h1 As Integer = mainFont.Height, h2 As Integer = UiTheme.FontSmall.Height
        Dim gap As Integer = Dpi(2)
        Dim top As Integer = r.Y + (r.Height - h1 - gap - h2) \ 2
        Const flags As TextFormatFlags = TextFormatFlags.Left Or TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or
                                         TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding
        TextRenderer.DrawText(g, main, mainFont, New Rectangle(r.X, top, r.Width, h1), mainColor, flags)
        TextRenderer.DrawText(g, second, UiTheme.FontSmall, New Rectangle(r.X, top + h1 + gap, r.Width, h2), UiTheme.TextMuted, flags)
    End Sub

    ''' <summary>Up to two initials from the full name (first and last word), else from the username.</summary>
    Private Shared Function Initials(fullName As String, username As String) As String
        Dim words As String() = If(fullName, "").Split({" "c}, StringSplitOptions.RemoveEmptyEntries)
        If words.Length >= 2 Then Return (words(0).Substring(0, 1) & words(words.Length - 1).Substring(0, 1)).ToUpperInvariant()
        If words.Length = 1 Then Return words(0).Substring(0, Math.Min(2, words(0).Length)).ToUpperInvariant()
        Return If(username, "?").Substring(0, Math.Min(2, If(username, "?").Length)).ToUpperInvariant()
    End Function

#Region "Security and activity painting"

    Private Const SessionThis As String = "This computer"
    Private Const SessionOnline As String = "Online"
    Private Const SessionIdle As String = "Idle"

    Private Shared Function SessionState(s As SessionRow) As String
        If s.IsCurrent Then Return SessionThis
        Return If((DateTime.Now - s.LastActivityAt).TotalMinutes > 10, SessionIdle, SessionOnline)
    End Function

    ''' <summary>"Just now", "4 min ago", "2 h ago", else the date.</summary>
    Private Shared Function Ago(t As DateTime) As String
        Dim span As TimeSpan = DateTime.Now - t
        If span.TotalMinutes < 1 Then Return "Just now"
        If span.TotalMinutes < 60 Then Return CInt(Math.Floor(span.TotalMinutes)).ToString(Formatters.Culture) & " min ago"
        If span.TotalHours < 24 Then Return CInt(Math.Floor(span.TotalHours)).ToString(Formatters.Culture) & " h ago"
        Return t.ToString("MMM d, yyyy", Formatters.Culture)
    End Function

    Private Shared Function IsSelectedCell(e As DataGridViewCellPaintingEventArgs) As Boolean
        Return (e.State And DataGridViewElementStates.Selected) <> 0
    End Function

    ''' <summary>Date (main line) over the time (muted).</summary>
    Private Shared Sub PaintWhenCell(e As DataGridViewCellPaintingEventArgs, t As DateTime, Optional withSeconds As Boolean = False)
        e.PaintBackground(e.CellBounds, IsSelectedCell(e))
        Dim pad As Integer = Dpi(14)
        PaintTwoLines(e.Graphics, New Rectangle(e.CellBounds.X + pad, e.CellBounds.Y, e.CellBounds.Width - pad * 2, e.CellBounds.Height),
                      t.ToString("MMM d, yyyy", Formatters.Culture), UiTheme.FontBody, UiTheme.TextPrimary,
                      t.ToString(If(withSeconds, "h:mm:ss tt", "h:mm tt"), Formatters.Culture))
        e.Handled = True
    End Sub

    ''' <summary>Initials badge plus one or two lines (sessions and activity tables).</summary>
    Private Shared Sub PaintPersonCell(e As DataGridViewCellPaintingEventArgs, fullName As String, username As String, second As String,
                                       admin As Boolean, Optional badge96 As Integer = 34)
        e.PaintBackground(e.CellBounds, IsSelectedCell(e))
        Dim g As Graphics = e.Graphics
        Dim b As Rectangle = e.CellBounds
        Dim pad As Integer = Dpi(14)
        Dim d As Integer = Dpi(badge96)
        Dim badge As New Rectangle(b.X + pad, b.Y + (b.Height - d) \ 2, d, d)
        Dim oldMode = g.SmoothingMode
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
        Using br As New SolidBrush(If(admin, UiTheme.Navy, UiTheme.LightGold))
            g.FillEllipse(br, badge)
        End Using
        g.SmoothingMode = oldMode
        TextRenderer.DrawText(g, Initials(fullName, username), UiTheme.FontCaption, badge, If(admin, UiTheme.Gold, UiTheme.DarkGold),
                              TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding)
        Dim main As String = If(String.IsNullOrWhiteSpace(fullName), username, fullName)
        Dim r As New Rectangle(badge.Right + Dpi(12), b.Y, b.Right - badge.Right - Dpi(12) - pad, b.Height)
        If String.IsNullOrEmpty(second) Then
            TextRenderer.DrawText(g, main, UiTheme.FontLabel, r, UiTheme.TextPrimary,
                                  TextFormatFlags.Left Or TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or
                                  TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding)
        Else
            PaintTwoLines(g, r, main, UiTheme.FontLabel, UiTheme.TextPrimary, second)
        End If
        e.Handled = True
    End Sub

    Private Sub SessionPainting(sender As Object, e As DataGridViewCellPaintingEventArgs)
        If e.RowIndex < 0 OrElse e.ColumnIndex < 0 Then Return
        Dim s As SessionRow = TryCast(dgvSessions.Rows(e.RowIndex).Tag, SessionRow)
        If s Is Nothing Then Return
        Select Case dgvSessions.Columns(e.ColumnIndex).Name
            Case "colName"
                PaintPersonCell(e, s.FullName, s.Username, "@" & s.Username & "  ·  " & s.Role, s.Role = UserRoles.Administrator)
            Case "colStarted"
                PaintWhenCell(e, s.StartedAt)
            Case "colSeen"
                e.PaintBackground(e.CellBounds, IsSelectedCell(e))
                Dim pad As Integer = Dpi(14)
                PaintTwoLines(e.Graphics, New Rectangle(e.CellBounds.X + pad, e.CellBounds.Y, e.CellBounds.Width - pad * 2, e.CellBounds.Height),
                              Ago(s.LastActivityAt), UiTheme.FontBody, UiTheme.TextPrimary, s.LastActivityAt.ToString("h:mm tt", Formatters.Culture))
                e.Handled = True
            Case "colNote"
                Dim st As String = SessionState(s)
                Select Case st
                    Case SessionThis : ThemedGrid.PaintPillCell(e, st, UiTheme.InfoSoft, UiTheme.SecondaryBlue)
                    Case SessionIdle : ThemedGrid.PaintPillCell(e, st, UiTheme.LightGold, UiTheme.DarkGold)
                    Case Else : ThemedGrid.PaintPillCell(e, st, UiTheme.SuccessSoft, UiTheme.Success)
                End Select
                e.Handled = True
        End Select
    End Sub

    ''' <summary>Pill colors for login events: good green, failures red, forced ends gold, the rest grey.</summary>
    Private Shared Function EventColors(ev As String) As Tuple(Of Color, Color)
        Select Case ev
            Case SecurityRepository.LoginEvents.Login : Return Tuple.Create(UiTheme.SuccessSoft, UiTheme.Success)
            Case SecurityRepository.LoginEvents.FailedLogin, SecurityRepository.LoginEvents.Locked, SecurityRepository.LoginEvents.Blocked
                Return Tuple.Create(UiTheme.DangerSoft, UiTheme.Danger)
            Case SecurityRepository.LoginEvents.AutoLogout, SecurityRepository.LoginEvents.SessionEnded
                Return Tuple.Create(UiTheme.LightGold, UiTheme.DarkGold)
            Case Else : Return Tuple.Create(UiTheme.PageBackground, UiTheme.TextMuted)
        End Select
    End Function

    Private Sub LoginPainting(sender As Object, e As DataGridViewCellPaintingEventArgs)
        If e.RowIndex < 0 OrElse e.ColumnIndex < 0 Then Return
        Dim l As LoginEventRow = TryCast(dgvLogins.Rows(e.RowIndex).Tag, LoginEventRow)
        If l Is Nothing Then Return
        Select Case dgvLogins.Columns(e.ColumnIndex).Name
            Case "colWhen" : PaintWhenCell(e, l.OccurredAt, withSeconds:=True)
            Case "colEvent"
                Dim c = EventColors(l.EventType)
                ThemedGrid.PaintPillCell(e, l.EventType, c.Item1, c.Item2)
                e.Handled = True
        End Select
    End Sub

    Private Sub ResetPainting(sender As Object, e As DataGridViewCellPaintingEventArgs)
        If e.RowIndex < 0 OrElse e.ColumnIndex < 0 Then Return
        Dim p As PasswordResetInfo = TryCast(dgvResets.Rows(e.RowIndex).Tag, PasswordResetInfo)
        If p Is Nothing Then Return
        Select Case dgvResets.Columns(e.ColumnIndex).Name
            Case "colWhen" : PaintWhenCell(e, p.RequestedAt)
            Case "colExpires" : PaintWhenCell(e, p.ExpiresAt)
            Case "colState"
                Dim st As String = p.State
                Dim back As Color = UiTheme.PageBackground, fore As Color = UiTheme.TextMuted
                If p.UsedAt.HasValue Then
                    back = UiTheme.SuccessSoft : fore = UiTheme.Success
                ElseIf st.StartsWith("Too many", StringComparison.Ordinal) Then
                    back = UiTheme.DangerSoft : fore = UiTheme.Danger
                ElseIf st.StartsWith("Waiting", StringComparison.Ordinal) OrElse st = "Verified" Then
                    back = UiTheme.LightGold : fore = UiTheme.DarkGold
                End If
                ThemedGrid.PaintPillCell(e, st, back, fore)
                e.Handled = True
        End Select
    End Sub

    ''' <summary>Pill colors for audit actions: adds/imports green, deletes/voids red, edits gold, the rest blue.</summary>
    Private Shared Function ActionColors(action As String) As Tuple(Of Color, Color)
        Select Case action
            Case AuditService.Actions.Add, AuditService.Actions.Import, AuditService.Actions.Verify, AuditService.Actions.Post,
                 AuditService.Actions.SignUp, AuditService.Actions.RecordPayment
                Return Tuple.Create(UiTheme.SuccessSoft, UiTheme.Success)
            Case AuditService.Actions.Delete, AuditService.Actions.Void, AuditService.Actions.Reverse, AuditService.Actions.Lock,
                 AuditService.Actions.FlagDuplicate, AuditService.Actions.Dispose
                Return Tuple.Create(UiTheme.DangerSoft, UiTheme.Danger)
            Case AuditService.Actions.Edit, AuditService.Actions.Adjust, AuditService.Actions.ChangePassword, AuditService.Actions.ResetPassword
                Return Tuple.Create(UiTheme.LightGold, UiTheme.DarkGold)
            Case Else : Return Tuple.Create(UiTheme.InfoSoft, UiTheme.SecondaryBlue)
        End Select
    End Function

    Private Shared Function RecordText(a As AuditLogRow) As String
        If a.TableName.Length = 0 Then Return ""
        Return a.TableName & If(a.RecordId.HasValue, " #" & a.RecordId.Value.ToString(Formatters.Culture), "")
    End Function

    Private Sub AuditPainting(sender As Object, e As DataGridViewCellPaintingEventArgs)
        If e.RowIndex < 0 OrElse e.ColumnIndex < 0 Then Return
        Dim a As AuditLogRow = TryCast(dgvAudit.Rows(e.RowIndex).Tag, AuditLogRow)
        If a Is Nothing Then Return
        Select Case dgvAudit.Columns(e.ColumnIndex).Name
            Case "colWhen" : PaintWhenCell(e, a.CreatedAt, withSeconds:=True)
            Case "colUser"
                If a.Username.Length = 0 Then Return
                PaintPersonCell(e, "", a.Username, Nothing, AuditUserIsAdmin(a.Username), badge96:=28)
            Case "colAction"
                Dim c = ActionColors(a.Action)
                ThemedGrid.PaintPillCell(e, a.Action, c.Item1, c.Item2)
                e.Handled = True
            Case "colWhat"
                e.PaintBackground(e.CellBounds, IsSelectedCell(e))
                Dim pad As Integer = Dpi(14)
                Dim rec As String = RecordText(a)
                PaintTwoLines(e.Graphics, New Rectangle(e.CellBounds.X + pad, e.CellBounds.Y, e.CellBounds.Width - pad * 2, e.CellBounds.Height),
                              If(a.Description.Length > 0, a.Description, "—"), UiTheme.FontBody, UiTheme.TextPrimary,
                              If(rec.Length > 0, rec, "No record"))
                e.Handled = True
        End Select
    End Sub

    ''' <summary>Navy badge for administrators in the activity list (from the loaded users list).</summary>
    Private Function AuditUserIsAdmin(username As String) As Boolean
        If _data Is Nothing Then Return False
        Dim u As UserRow = _data.Users.FirstOrDefault(Function(x) String.Equals(x.Username, username, StringComparison.OrdinalIgnoreCase))
        Return u IsNot Nothing AndAlso u.IsAdmin
    End Function

    ''' <summary>Details panel geometry: text block on top (measured), then "What changed" and its table.</summary>
    Private Sub ArrangeAuditDetail()
        If pnlAuditDetail.Width <= 0 Then Return
        Dim pad As Integer = Dpi(20)
        Dim w As Integer = pnlAuditDetail.Width - pad * 2
        _detailChangesTop = DetailTextBottom(w)
        Dim top As Integer = _detailChangesTop + UiTheme.FontLabel.Height + Dpi(10)
        dgvChanges.Bounds = New Rectangle(pad, top, w, Math.Max(Dpi(80), pnlAuditDetail.Height - pad - top))
    End Sub

    ''' <summary>Where the details text ends (same measurements PaintAuditDetail uses).</summary>
    Private Function DetailTextBottom(w As Integer) As Integer
        Dim y As Integer = Dpi(20)
        Dim a As AuditLogRow = SelectedAudit()
        If a Is Nothing Then Return y + UiTheme.FontBody.Height + Dpi(20)
        y += Dpi(24) + Dpi(14)                            ' action pill
        y += DescriptionHeight(a, w) + Dpi(16)            ' description
        y += (UiTheme.FontSmall.Height + Dpi(12)) * 4     ' four detail lines
        Return y + Dpi(10)
    End Function

    Private Shared Function DescriptionHeight(a As AuditLogRow, w As Integer) As Integer
        Dim text As String = If(a.Description.Length > 0, a.Description, "—")
        Dim h As Integer = TextRenderer.MeasureText(text, UiTheme.FontBodyBold, New Size(Math.Max(1, w), Integer.MaxValue),
                                                    TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding).Height
        Return Math.Min(h, UiTheme.FontBodyBold.Height * 4)
    End Function

    Private Sub PaintAuditDetail(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        Dim pad As Integer = Dpi(20)
        Dim w As Integer = pnlAuditDetail.Width - pad * 2
        Dim y As Integer = pad
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Dim a As AuditLogRow = SelectedAudit()
        If a Is Nothing Then
            TextRenderer.DrawText(g, "Select an activity to see its details.", UiTheme.FontBody, New Rectangle(pad, y, w, UiTheme.FontBody.Height),
                                  UiTheme.TextMuted, one)
        Else
            ' Action pill, log number on the right
            Dim c = ActionColors(a.Action)
            Dim pillW As Integer = UiHelper.TextWidth(g, a.Action, UiTheme.FontSmall) + Dpi(22)
            ThemedGrid.DrawPill(g, New Rectangle(pad, y, pillW, Dpi(24)), a.Action, UiTheme.FontSmall, c.Item1, c.Item2)
            Dim idText As String = "Log #" & a.Id.ToString(Formatters.Culture)
            Dim idW As Integer = UiHelper.TextWidth(g, idText, UiTheme.FontSmall)
            TextRenderer.DrawText(g, idText, UiTheme.FontSmall, New Rectangle(pad + w - idW, y, idW + Dpi(2), Dpi(24)), UiTheme.TextMuted,
                                  one Or TextFormatFlags.VerticalCenter)
            y += Dpi(24) + Dpi(14)
            ' Description, wrapped
            Dim dh As Integer = DescriptionHeight(a, w)
            TextRenderer.DrawText(g, If(a.Description.Length > 0, a.Description, "—"), UiTheme.FontBodyBold, New Rectangle(pad, y, w, dh),
                                  UiTheme.TextPrimary, TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.EndEllipsis)
            y += dh + Dpi(16)
            ' Label / value lines
            Dim labelW As Integer = Dpi(86)
            Dim rec As String = RecordText(a)
            Dim lines As String()() = {
                New String() {"By", If(a.Username.Length > 0, a.Username, "System")},
                New String() {"When", a.CreatedAt.ToString("ddd, MMM d, yyyy  ·  h:mm:ss tt", Formatters.Culture)},
                New String() {"Computer", If(a.MachineName.Length > 0, a.MachineName, "—")},
                New String() {"Record", If(rec.Length > 0, rec, "—")}}
            For Each ln In lines
                TextRenderer.DrawText(g, ln(0), UiTheme.FontSmall, New Rectangle(pad, y, labelW, UiTheme.FontSmall.Height), UiTheme.TextMuted, one)
                TextRenderer.DrawText(g, ln(1), UiTheme.FontSmall, New Rectangle(pad + labelW, y, w - labelW, UiTheme.FontSmall.Height), UiTheme.TextPrimary, one)
                y += UiTheme.FontSmall.Height + Dpi(12)
            Next
            Using pen As New Pen(UiTheme.CardBorder)
                g.DrawLine(pen, pad, _detailChangesTop - Dpi(10), pad + w, _detailChangesTop - Dpi(10))
            End Using
        End If
        Dim n As Integer = dgvChanges.Rows.Count
        TextRenderer.DrawText(g, "What changed" & If(n > 0, "  ·  " & Formatters.Count(n, "field", "fields"), ""), UiTheme.FontLabel,
                              New Rectangle(pad, _detailChangesTop, w, UiTheme.FontLabel.Height), UiTheme.TextPrimary, one)
    End Sub

#End Region


    Private Sub UserFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 OrElse e.RowIndex >= dgvUsers.Rows.Count Then Return
        Dim u As UserRow = TryCast(dgvUsers.Rows(e.RowIndex).Tag, UserRow)
        If u Is Nothing Then Return
        Dim col As String = dgvUsers.Columns(e.ColumnIndex).Name
        If u.IsDeleted Then e.CellStyle.ForeColor = UiTheme.TextDisabled
        If (col = "colLast" OrElse col = "colContact") AndAlso (e.Value Is Nothing OrElse IsDBNull(e.Value) OrElse Convert.ToString(e.Value) = "") Then
            e.Value = If(col = "colLast", "Never", "—")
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
            Dim i As Integer = dgvUsers.Rows.Add(u.UserCode, u.FullName, u.Username, u.Email, u.ContactNo, u.Role, u.StatusText,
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
            Dim i As Integer = dgvSessions.Rows.Add(s.FullName, s.MachineName, s.StartedAt, s.LastActivityAt, SessionState(s))
            dgvSessions.Rows(i).Tag = s
        Next
        dgvSessions.ClearSelection()
        Dim target As DataGridViewRow = dgvSessions.Rows.Cast(Of DataGridViewRow)().FirstOrDefault(Function(row) CType(row.Tag, SessionRow).Id = keep)
        If target IsNot Nothing Then
            dgvSessions.CurrentCell = target.Cells(0)
            target.Selected = True
        End If
        _suppress = True
        swSecView.Items = SecViewNames(_data.ActiveSessions.Count)
        _suppress = False
        UpdateButtons()
        If CurrentTab = Tab.Security Then ArrangeCard()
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
                Dim i As Integer = dgvResets.Rows.Add(p.RequestedAt, p.Username, p.SentTo, p.ExpiresAt, p.Attempts, p.State)
                dgvResets.Rows(i).Tag = p
            Next
            dgvResets.ClearSelection()
        End If
        If CurrentTab = Tab.Security Then RaiseEvent TabLoaded(Me, EventArgs.Empty)
    End Sub

    ''' <summary>The Activity drop-down lists only the actions of the chosen type; keeps the choice when it still fits.</summary>
    Private Sub FillAuditActions()
        Dim keep As String = cboAuditAction.SelectedItem
        Dim items As String() = {"All actions"}.Concat(_auditActions.Where(Function(a) AuditGroups.Matches(AuditType, a))).ToArray()
        Dim was As Boolean = _suppress
        _suppress = True
        cboAuditAction.Items = items
        cboAuditAction.SelectedIndex = Math.Max(0, Array.IndexOf(items, keep))
        _suppress = was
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
            .Group = AuditType,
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
                _suppress = False
                _auditActions = options.Item2
                FillAuditActions()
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
            dgvChanges.EmptyText = "No before / after values for this activity."
        Else
            dgvChanges.EmptyText = "Select an activity to see what changed."
        End If
        dgvChanges.ClearSelection()
        ArrangeAuditDetail()
        pnlAuditDetail.Invalidate()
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
                t = ExportService.FromGrid(dgvAudit, "Activity Log", If(_auditMode, "Audit Trail", AppScreens.Title(AppScreen.Users)) & " – Activity log")
                t.SourceTable = "audit_log"
                t.FilterLines.Add("Dates: " & range(dtAudFrom, dtAudTo))
                t.FilterLines.Add("Type: " & AuditType & "  ·  User: " & cboAuditUser.SelectedItem & "  ·  Activity: " & cboAuditAction.SelectedItem)
                If txtAuditSearch.Text.Trim().Length > 0 Then t.FilterLines.Add("Search: """ & txtAuditSearch.Text.Trim() & """")
                t.TotalsLabel = "Total: " & Formatters.Count(dgvAudit.Rows.Count, "activity", "activities")
                t.Legend = "From the audit log (append-only). Old → new values of each change are in the Activity log screen."
                If _audit IsNot Nothing AndAlso _audit.Truncated Then t.Legend &= "  Only the newest rows are included: narrow the filters for the rest."
            Case Tab.Security
                t = ExportService.FromGrid(dgvLogins, "Login History", If(_auditMode, "Audit Trail", AppScreens.Title(AppScreen.Users)) & " – Login history")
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
