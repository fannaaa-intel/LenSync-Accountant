Imports MySql.Data.MySqlClient

''' <summary>
''' Home screen, Option B "Bento Grid": a header (LENSYNC · studio, greeting, period switch, search) over a
''' 4-column grid of rounded tiles. Administrator:
'''   rows 1-2  navy Net Income tile (2×2) + Total Revenue, Total Expenses, Receivables (light gold), Payables
'''   row 3     Revenue vs Expenses trend (3 cols, last 6 months; click = the report for the selected period) + Top 3 services
'''   row 4     Recent transactions (2 cols) + Needs attention (2 cols)
''' Staff have no period switch: StaffDashboardGrid shows today and their own records (revision 4, S1).
''' Totals follow ReportRules (same as Financial Reports); receivables / payables come from the views.
''' Data loads off the UI thread; switching the period reloads every tile.
''' </summary>
Public Class ucDashboard
    Inherits UserControl

    ''' <summary>A tile or row asks to open a screen; context says what was clicked.</summary>
    Public Event NavigateRequested(screen As AppScreen, context As String)
    ''' <summary>Raised when a load finishes (whether it worked or not).</summary>
    Public Event DataLoaded As EventHandler

    Private Shared ReadOnly PeriodNames As String() = {"Today", "Week", "Month", "Year"}
    Private Const MinGridHeight96 As Integer = 800
    Private Const MinContentWidth96 As Integer = 980
    ''' <summary>The rows Settings > Notifications can turn off (the first four).</summary>
    Private Const AlertRows As Integer = 4

    ' Page: holds header, error notice and grid; sized in OnLayout so the UserControl can scroll it.
    Private ReadOnly pnlPage As New Panel()
    Private _scroller As ContentScroller   ' slim themed bars instead of AutoScroll

    ' Header
    Private ReadOnly pnlHeader As New Panel()
    Private ReadOnly swPeriod As New SegmentedSwitch()
    Private ReadOnly txtSearch As New RoundedTextBox()
    Private ReadOnly ntcError As New NoticeBar()

    ' Grid and tiles
    Private ReadOnly grid As New TableLayoutPanel()
    Private ReadOnly tileNet As New NetIncomeTile()
    Private ReadOnly kpiRevenue As New KpiTile()
    Private ReadOnly kpiExpenses As New KpiTile()
    Private ReadOnly kpiReceivables As New KpiTile()
    Private ReadOnly kpiPayables As New KpiTile()
    Private ReadOnly tileTrend As New DashboardTile()
    Private ReadOnly chartTrend As New ReportChart()
    Private ReadOnly tileTop As New DashboardTile()
    Private ReadOnly barsTop As New RankingBars()
    Private ReadOnly tileRecent As New DashboardTile()
    Private ReadOnly listRecent As New TransactionList()
    Private ReadOnly btnClearSearch As New RoundedButton()
    Private ReadOnly tileAttention As New DashboardTile()
    Private ReadOnly pnlAttention As New Panel()
    Private ReadOnly gridStaff As StaffDashboardGrid     ' Nothing for the administrator

    ' Needs attention
    Private ReadOnly rowBalances As New ActionRow()
    Private ReadOnly rowBills As New ActionRow()
    Private ReadOnly rowVerify As New ActionRow()
    Private ReadOnly rowDuplicates As New ActionRow()
    Private ReadOnly rowJournals As New ActionRow()
    Private ReadOnly rowDepreciation As New ActionRow()
    Private ReadOnly menuPending As ContextMenuStrip = ThemedMenu.Create()
    Private ReadOnly attentionRows As New List(Of ActionRow)
    ''' <summary>Rows turned off in Settings > Notifications (hidden and skipped by StackRows).</summary>
    Private ReadOnly _hiddenAttention As New HashSet(Of ActionRow)

    ' State
    Private ReadOnly _isAdmin As Boolean
    Private _data As DashboardData              ' administrator
    Private _staffData As StaffDashboardData    ' staff
    Private _studioName As String = ""
    Private _loadVersion As Integer
    Private _searchVersion As Integer
    Private _loading As Boolean
    Private _loadedAt As DateTime?
    Private _searchText As String = ""
    Private _searchResults As List(Of RecentTransaction)

    Public Sub New()
        _isAdmin = Session.IsAdmin
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        BackColor = UiTheme.PageBackground
        Font = UiTheme.FontBody
        DoubleBuffered = True
        _scroller = New ContentScroller(Me)
        Padding = Padding.Empty
        BuildHeader()
        BuildRecentTile()
        If _isAdmin Then
            BuildGrid()
            BuildRows()
        Else
            listRecent.ShowStatus = True
            gridStaff = New StaffDashboardGrid(tileRecent)
            AddHandler gridStaff.NavigateRequested, Sub(target, ctx) Go(target, ctx)
            AddHandler gridStaff.PendingClicked, Sub(anchor) OpenPending(anchor)
            AddHandler gridStaff.NoticeOpened,
                Sub(n) frmExpenseDetails.ShowFor(FindForm(), n.ExpenseId, If(n.IsBillPayment, ExpenseDetailsTab.Payments, ExpenseDetailsTab.Details))
        End If
        ' A docked Fill grid directly inside an AutoScroll control gets a scroll range that is too short
        ' (the bottom row was cut off at 1366×768). The page panel is not docked; OnLayout sizes it instead.
        pnlPage.Padding = New Padding(UiHelper.Dpi(16))
        pnlPage.BackColor = UiTheme.PageBackground
        pnlPage.Margin = Padding.Empty
        UiHelper.SetDoubleBuffered(pnlPage)
        pnlPage.Controls.Add(If(_isAdmin, CType(grid, Control), gridStaff))
        pnlPage.Controls.Add(ntcError)
        pnlPage.Controls.Add(pnlHeader)
        Controls.Add(pnlPage)
        ResumeLayout(False)
    End Sub

    ''' <summary>The staff dashboard's last loaded data (Nothing for the administrator). For tests.</summary>
    Public ReadOnly Property StaffData As StaffDashboardData
        Get
            Return _staffData
        End Get
    End Property

    ''' <summary>The administrator's last loaded data (Nothing before the first load, and for staff). For tests.</summary>
    Public ReadOnly Property Data As DashboardData
        Get
            Return _data
        End Get
    End Property

    Public ReadOnly Property IsLoading As Boolean
        Get
            Return _loading
        End Get
    End Property

    Public Property SelectedPeriod As DashboardPeriod
        Get
            Return CType(Math.Max(0, swPeriod.SelectedIndex), DashboardPeriod)
        End Get
        Set(value As DashboardPeriod)
            swPeriod.SelectedIndex = CInt(value)   ' raises SelectedIndexChanged → Reload
        End Set
    End Property

#Region "Build"

    Private Sub BuildHeader()
        pnlHeader.Dock = DockStyle.Top
        pnlHeader.Height = HeaderHeight()
        pnlHeader.BackColor = UiTheme.PageBackground
        UiHelper.SetDoubleBuffered(pnlHeader)
        AddHandler pnlHeader.Paint, AddressOf PaintHeader
        AddHandler pnlHeader.Layout, AddressOf LayoutHeader

        swPeriod.Items = PeriodNames
        swPeriod.SelectedIndex = CInt(If(_isAdmin, DashboardPeriod.Month, DashboardPeriod.Today))
        swPeriod.Visible = _isAdmin      ' staff: today only
        swPeriod.AccessibleName = "Period"
        AddHandler swPeriod.SelectedIndexChanged, Sub(s, e) OnPeriodChanged()

        txtSearch.PlaceholderText = "Search transactions (no., customer, supplier)"
        txtSearch.MaxLength = 100
        AddHandler txtSearch.KeyDown, AddressOf SearchKeyDown

        pnlHeader.Controls.Add(swPeriod)
        pnlHeader.Controls.Add(txtSearch)
        swPeriod.TabIndex = 0
        txtSearch.TabIndex = 1

        ntcError.Dock = DockStyle.Top
        ntcError.Visible = False
    End Sub

    ''' <summary>Both dashboards have this tile; search results show in it.</summary>
    Private Sub BuildRecentTile()
        listRecent.Dock = DockStyle.Fill
        listRecent.AccessibleName = "Recent transactions"
        AddHandler listRecent.RowActivated, AddressOf OpenRecord
        tileRecent.Controls.Add(listRecent)
        btnClearSearch.Text = "Clear search"
        btnClearSearch.ButtonStyle = RoundedButtonStyle.Secondary
        btnClearSearch.Font = UiTheme.FontSmall
        btnClearSearch.Visible = False
        btnClearSearch.Anchor = AnchorStyles.Top Or AnchorStyles.Right
        AddHandler btnClearSearch.Click, Sub(s, e) ClearSearch()
        tileRecent.Controls.Add(btnClearSearch)
        AddHandler tileRecent.Layout, Sub(s, e) PlaceClearButton()
        ShowRecentOrSearch()
    End Sub

    ''' <summary>The income or expense record of a row; a bill payment opens the bill's payments (with the reason when rejected).</summary>
    Private Sub OpenRecord(row As RecentTransaction)
        If row.IsRevenue Then
            frmRevenueDetails.ShowFor(FindForm(), row.Id, RevenueDetailsTab.Details)
        Else
            frmExpenseDetails.ShowFor(FindForm(), row.Id, If(row.IsBillPayment, ExpenseDetailsTab.Payments, ExpenseDetailsTab.Details))
        End If
    End Sub

    Private Sub BuildGrid()
        grid.Dock = DockStyle.Fill
        grid.BackColor = UiTheme.PageBackground
        grid.Margin = Padding.Empty
        grid.Padding = Padding.Empty
        grid.ColumnCount = 4
        grid.RowCount = 4
        For i As Integer = 0 To 3
            grid.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 25.0F))
        Next
        grid.RowStyles.Add(New RowStyle(SizeType.Percent, 20.0F))
        grid.RowStyles.Add(New RowStyle(SizeType.Percent, 20.0F))
        grid.RowStyles.Add(New RowStyle(SizeType.Percent, 26.0F))
        grid.RowStyles.Add(New RowStyle(SizeType.Percent, 34.0F))
        UiHelper.SetDoubleBuffered(grid)

        Dim gap As New Padding(UiHelper.Dpi(UiTheme.TileGap) \ 2)
        For Each c As Control In New Control() {tileNet, kpiRevenue, kpiExpenses, kpiReceivables, kpiPayables,
                                                 tileTrend, tileTop, tileRecent, tileAttention}
            c.Dock = DockStyle.Fill
            c.Margin = gap
        Next

        kpiRevenue.SetContent("Total Revenue", Icons.Income)
        kpiExpenses.SetContent("Total Expenses", Icons.Expenses)
        kpiReceivables.SetContent("Receivables", Icons.Document)
        kpiReceivables.Highlight = True
        kpiPayables.SetContent("Payables", Icons.Bell)
        AddHandler kpiRevenue.Click, Sub(s, e) Go(AppScreen.Income, NavContexts.WithPeriod(NavContexts.RevenueTile, SelectedPeriod))
        AddHandler kpiExpenses.Click, Sub(s, e) Go(AppScreen.Expenses, NavContexts.WithPeriod(NavContexts.ExpensesTile, SelectedPeriod))
        AddHandler kpiReceivables.Click, Sub(s, e) Go(AppScreen.Income, NavContexts.ReceivablesTile)
        AddHandler kpiPayables.Click, Sub(s, e) Go(AppScreen.Expenses, NavContexts.PayablesTile)

        tileTrend.Title = "Revenue vs Expenses"
        tileTrend.Note = "Last 6 months"
        chartTrend.Dock = DockStyle.Fill
        chartTrend.AccessibleName = "Revenue and expenses, last 6 months. Click to open the report."
        tileTrend.Controls.Add(chartTrend)
        For Each c As Control In New Control() {tileTrend, chartTrend}
            c.Cursor = Cursors.Hand
            AddHandler c.Click, Sub(s, e) OpenComparisonReport()
        Next

        tileTop.Title = "Top 3 services"
        barsTop.Dock = DockStyle.Fill
        tileTop.Controls.Add(barsTop)

        tileAttention.Title = "Needs attention"
        pnlAttention.Dock = DockStyle.Fill
        pnlAttention.BackColor = UiTheme.White
        AddHandler pnlAttention.Layout, Sub(s, e) StackRows(pnlAttention, attentionRows.Where(Function(r) Not _hiddenAttention.Contains(r)).ToList())
        tileAttention.Controls.Add(pnlAttention)

        grid.Controls.Add(tileNet, 0, 0)
        grid.SetColumnSpan(tileNet, 2)
        grid.SetRowSpan(tileNet, 2)
        grid.Controls.Add(kpiRevenue, 2, 0)
        grid.Controls.Add(kpiExpenses, 3, 0)
        grid.Controls.Add(kpiReceivables, 2, 1)
        grid.Controls.Add(kpiPayables, 3, 1)
        grid.Controls.Add(tileTrend, 0, 2)
        grid.SetColumnSpan(tileTrend, 3)
        grid.Controls.Add(tileTop, 3, 2)
        grid.Controls.Add(tileRecent, 0, 3)
        grid.SetColumnSpan(tileRecent, 2)
        grid.Controls.Add(tileAttention, 2, 3)
        grid.SetColumnSpan(tileAttention, 2)

        ' Tab order: KPI tiles first, then the actionable rows.
        kpiRevenue.TabIndex = 0 : kpiExpenses.TabIndex = 1 : kpiReceivables.TabIndex = 2 : kpiPayables.TabIndex = 3
        tileRecent.TabIndex = 4 : tileAttention.TabIndex = 5
    End Sub

    Private Sub BuildRows()
        attentionRows.AddRange({rowVerify, rowBalances, rowBills, rowDuplicates, rowJournals, rowDepreciation})
        For Each r In attentionRows
            pnlAttention.Controls.Add(r)
        Next
        For i As Integer = 0 To attentionRows.Count - 1
            attentionRows(i).TabIndex = i
        Next

        SetAttentionRows(Nothing)

        AddHandler rowBalances.Click, Sub(s, e) Go(AppScreen.Income, NavContexts.BalancesDue)
        AddHandler rowBills.Click, Sub(s, e) Go(AppScreen.Expenses, NavContexts.UnpaidSupplierBills)
        AddHandler rowVerify.Click, Sub(s, e) OpenPending(rowVerify)
        AddHandler rowDuplicates.Click,
            Sub(s, e)
                Dim a As AttentionCounts = If(_data?.Attention, New AttentionCounts())
                Dim target As AppScreen = If(a.DuplicateRevenue = 0 AndAlso a.DuplicateExpenses > 0, AppScreen.Expenses, AppScreen.Income)
                Go(target, NavContexts.LikelyDuplicates)
            End Sub
        AddHandler rowJournals.Click, Sub(s, e) Go(AppScreen.JournalEntries, NavContexts.JournalsToPost)
        AddHandler rowDepreciation.Click, Sub(s, e) Go(AppScreen.FixedAssets, NavContexts.DepreciationDue)
    End Sub

    ''' <summary>
    ''' Opens the filtered list of what is waiting for approval. Income, expenses and bill payments are separate lists, so
    ''' when more than one has something a small menu asks which.
    ''' </summary>
    Private Sub OpenPending(anchor As Control)
        Dim lists As List(Of Tuple(Of String, AppScreen, String)) = PendingLists(If(_data?.Attention, If(_staffData?.Waiting, New AttentionCounts())))
        If lists.Count = 1 Then
            Go(lists(0).Item2, lists(0).Item3)
            Return
        End If
        menuPending.Items.Clear()
        For Each l In lists
            Dim target = l
            ThemedMenu.AddItem(menuPending, l.Item1, If(l.Item2 = AppScreen.Income, Icons.Income, Icons.Expenses), Sub() Go(target.Item2, target.Item3))
        Next
        ThemedMenu.ShowBelow(menuPending, anchor)
    End Sub

    ''' <summary>Text, screen and context of each list that has something waiting; Receivables when nothing is.</summary>
    Public Shared Function PendingLists(a As AttentionCounts) As List(Of Tuple(Of String, AppScreen, String))
        Dim list As New List(Of Tuple(Of String, AppScreen, String))
        If a.UnverifiedRevenue > 0 Then list.Add(Tuple.Create($"Receivables: income ({a.UnverifiedRevenue})", AppScreen.Income, NavContexts.ImportsToVerify))
        If a.UnverifiedExpenses > 0 Then list.Add(Tuple.Create($"Payables: expenses ({a.UnverifiedExpenses})", AppScreen.Expenses, NavContexts.ImportsToVerify))
        If a.UnverifiedPayments > 0 Then list.Add(Tuple.Create($"Payables: bill payments ({a.UnverifiedPayments})", AppScreen.Expenses, NavContexts.PaymentsToVerify))
        If list.Count = 0 Then list.Add(Tuple.Create("Receivables", AppScreen.Income, NavContexts.ImportsToVerify))
        Return list
    End Function

    ''' <summary>The Revenue vs Expenses report for the dates the dashboard shows; it isn't saved (REPORT_RULES.md §5a).</summary>
    Private Sub OpenComparisonReport()
        If _data Is Nothing Then Return
        Go(AppScreen.Reports, NavContexts.RevenueVsExpensesFor(_data.Range.Start, _data.Range.EndExclusive.AddDays(-1)))
    End Sub

    Private Sub Go(screen As AppScreen, context As String)
        RaiseEvent NavigateRequested(screen, context)
    End Sub

#End Region

#Region "Layout"

    Private Shared Function HeaderHeight() As Integer
        Return UiTheme.FontCaption.Height + UiHelper.Dpi(6) + UiTheme.FontGreeting.Height + UiHelper.Dpi(4) +
               UiTheme.FontSmall.Height + UiHelper.Dpi(16)
    End Function

    Private ReadOnly Property HeaderInset As Integer
        Get
            Return UiHelper.Dpi(UiTheme.TileGap) \ 2
        End Get
    End Property

    Private Sub LayoutHeader(sender As Object, e As LayoutEventArgs)
        Dim inset As Integer = HeaderInset
        Dim h As Integer = UiHelper.Dpi(40)
        Dim top As Integer = (pnlHeader.Height - UiHelper.Dpi(16) - h) \ 2 + UiHelper.Dpi(2)
        Dim searchW As Integer = UiHelper.Dpi(300)
        txtSearch.Bounds = New Rectangle(pnlHeader.ClientSize.Width - inset - searchW, top, searchW, h)
        Dim switchW As Integer = Math.Max(swPeriod.PreferredWidth(), UiHelper.Dpi(300))
        swPeriod.Bounds = New Rectangle(txtSearch.Left - UiHelper.Dpi(12) - switchW, top, switchW, h)
    End Sub

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        If pnlPage Is Nothing Then
            MyBase.OnLayout(e)
            Return
        End If
        Dim before As Size = ClientSize
        LayoutPage()
        MyBase.OnLayout(e)   ' sets the scroll range from pnlPage's bounds
        ' Showing or hiding the scroll bar there changes the client size without another layout
        ' (e.g. restore → maximize): size the page again for the new view.
        If ClientSize <> before Then
            LayoutPage()
            MyBase.OnLayout(e)
        End If
    End Sub

    ''' <summary>
    ''' Sizes the page to fill the view, but never below the minimum size: below it the page scrolls
    ''' instead of squashing the tiles (e.g. 1366×768).
    ''' </summary>
    Private Sub LayoutPage()
        Dim minW As Integer = UiHelper.Dpi(MinContentWidth96)
        Dim viewW As Integer = ClientSize.Width
        Dim viewH As Integer = ClientSize.Height
        Dim minH As Integer = PageMinHeight(Math.Max(viewW, minW))
        pnlPage.Bounds = New Rectangle(0, 0, Math.Max(viewW, minW), Math.Max(viewH, minH))
        _scroller?.ContentArranged(pnlPage.Size)
    End Sub

    ''' <summary>Header + error notice (sized for this page width) + the grid's minimum height.</summary>
    Private Function PageMinHeight(pageWidth As Integer) As Integer
        Dim errH As Integer = 0
        If ntcError.Visible Then
            Dim w As Integer = Math.Max(UiHelper.Dpi(200), pageWidth - pnlPage.Padding.Horizontal)
            ntcError.Height = ntcError.PreferredHeightFor(w) + UiHelper.Dpi(8)
            errH = ntcError.Height
        End If
        Return pnlPage.Padding.Vertical + pnlHeader.Height + errH + UiHelper.Dpi(If(_isAdmin, MinGridHeight96, StaffDashboardGrid.MinHeight96))
    End Function

    ''' <summary>Action rows from the top, sharing the height (32-52 px each); two columns when the tile is wide enough.</summary>
    Private Shared Sub StackRows(host As Panel, rows As List(Of ActionRow))
        If rows.Count = 0 Then Return
        Dim columns As Integer = If(rows.Count > 3 AndAlso host.ClientSize.Width >= UiHelper.Dpi(520), 2, 1)
        Dim lines As Integer = (rows.Count + columns - 1) \ columns
        Dim h As Integer = Math.Max(UiHelper.Dpi(32), Math.Min(UiHelper.Dpi(52), host.ClientSize.Height \ lines))
        Dim gap As Integer = If(columns = 2, UiHelper.Dpi(12), 0)
        Dim w As Integer = (host.ClientSize.Width - gap) \ columns
        For i As Integer = 0 To rows.Count - 1
            rows(i).Bounds = New Rectangle((i Mod columns) * (w + gap), (i \ columns) * h, w, h)
        Next
    End Sub

    Private Sub PlaceClearButton()
        Dim pad As Integer = UiHelper.Dpi(14)
        Dim w As Integer = UiHelper.Dpi(104)
        Dim h As Integer = UiHelper.Dpi(28)
        btnClearSearch.Bounds = New Rectangle(tileRecent.Width - pad - w, pad, w, h)
        btnClearSearch.BringToFront()
    End Sub

    Private Sub PaintHeader(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        Dim x As Integer = HeaderInset
        Dim y As Integer = UiHelper.Dpi(4)
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Dim caption As String = AppInfo.ProductName.ToUpperInvariant() &
                                If(_studioName.Length > 0, "  ·  " & _studioName.ToUpperInvariant(), "")
        UiHelper.DrawSpaced(g, caption, UiTheme.FontCaption, UiTheme.DarkGold, x, y, UiHelper.Dpi(1.8F))
        y += UiTheme.FontCaption.Height + UiHelper.Dpi(6)
        Dim textW As Integer = Math.Max(0, If(_isAdmin, swPeriod.Left, txtSearch.Left) - x - UiHelper.Dpi(16))
        TextRenderer.DrawText(g, Greeting(), UiTheme.FontGreeting, New Rectangle(x - UiHelper.Dpi(2), y, textW, UiTheme.FontGreeting.Height),
                              UiTheme.TextPrimary, one)
        y += UiTheme.FontGreeting.Height + UiHelper.Dpi(4)
        TextRenderer.DrawText(g, Subline(), UiTheme.FontSmall, New Rectangle(x, y, textW, UiTheme.FontSmall.Height), UiTheme.TextMuted, one)
    End Sub

    Private Shared Function Greeting() As String
        Dim hour As Integer = DateTime.Now.Hour
        Dim part As String = If(hour < 12, "morning", If(hour < 18, "afternoon", "evening"))
        Dim name As String = If(Session.CurrentUser?.FirstName, "")
        Return $"Good {part}" & If(name.Length > 0, ", " & name, "")
    End Function

    Private Function Subline() As String
        Dim parts As New List(Of String)
        If _data IsNot Nothing Then
            Dim r As PeriodRange = _data.Range
            parts.Add(Formatters.DateRange(r.Start, r.EndExclusive.AddDays(-1)) & ", " & r.ComparisonCaption.Replace("vs ", "compared with "))
        Else
            parts.Add(Date.Today.ToString("dddd, MMMM d, yyyy", Formatters.Culture))
        End If
        If _loading Then
            parts.Add("Loading…")
        ElseIf _loadedAt.HasValue Then
            parts.Add("Updated " & _loadedAt.Value.ToString("h:mm tt", Formatters.Culture) & " (F5 to refresh)")
        End If
        Return String.Join("  ·  ", parts)
    End Function

#End Region

#Region "Loading"

    Protected Overrides Sub OnLoad(e As EventArgs)
        MyBase.OnLoad(e)
        Reload()
    End Sub

    Private Sub OnPeriodChanged()
        If _searchText.Length > 0 Then ClearSearch(reloadList:=False)
        Reload()
    End Sub

    ''' <summary>
    ''' Reloads every tile for the selected period on a worker thread. A newer reload makes older ones
    ''' drop their results, so clicking through the periods quickly never shows stale numbers.
    ''' </summary>
    Public Async Sub Reload()
        If Not IsHandleCreated AndAlso Not Created Then Return
        _loadVersion += 1
        Dim version As Integer = _loadVersion
        _loading = True
        pnlHeader.Invalidate()

        Dim period As DashboardPeriod = SelectedPeriod
        Dim includeAdmin As Boolean = Session.IsAdmin
        Dim userId As Integer = If(Session.IsLoggedIn, Session.CurrentUser.Id, 0)
        Dim today As Date = Date.Today
        Dim result As DashboardData = Nothing
        Dim staffResult As StaffDashboardData = Nothing
        Dim studio As String = Nothing
        Dim notify As StudioSettings = Nothing
        Dim failure As String = Nothing
        Try
            Dim loaded = Await Task.Run(
                Function()
                    Dim s As StudioSettings = AuthService.GetSettingsOrDefaults()
                    s.Logo?.Dispose()
                    Dim method As AccountingMethod = FinancialService.Basis(s.AccountingMethod)
                    If Not _isAdmin Then Return Tuple.Create(s, CType(Nothing, DashboardData), DashboardRepository.LoadStaff(method, today, userId))
                    Dim d As DashboardData = DashboardRepository.Load(New DashboardRepository.Options With {
                        .Period = period, .Today = today, .Method = method,
                        .FiscalStartMonth = s.FiscalYearStartMonth, .FiscalStartDay = s.FiscalYearStartDay, .IncludeAdminItems = includeAdmin})
                    Return Tuple.Create(s, d, CType(Nothing, StaffDashboardData))
                End Function)
            studio = loaded.Item1.StudioName
            notify = loaded.Item1
            result = loaded.Item2
            staffResult = loaded.Item3
        Catch ex As MySqlException
            AppLog.Error("Dashboard load failed.", ex)
            failure = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Dashboard load failed.", ex)
            failure = "The dashboard could not be loaded: " & ex.Message
        End Try
        If IsDisposed OrElse version <> _loadVersion Then Return

        _loading = False
        If failure Is Nothing Then
            ApplyNotifications(notify)
            _studioName = If(studio, "")
            _data = result
            _staffData = staffResult
            _loadedAt = DateTime.Now
            HideError()
            If _isAdmin Then
                ShowData()
            Else
                gridStaff.ShowData(_staffData)
                ShowRecentOrSearch()
            End If
        Else
            ShowError(failure)
            If _isAdmin Then
                If _data Is Nothing Then SetAttentionRows(Nothing, "Not loaded")
            ElseIf _staffData Is Nothing Then
                gridStaff.ShowPlaceholder("Not loaded")
            End If
        End If
        pnlHeader.Invalidate()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Private Sub ShowError(message As String)
        ntcError.ShowMessage(MessageKind.Error, message & "  Press F5 to try again.")
        ntcError.Visible = True
        PerformLayout()
    End Sub

    Private Sub HideError()
        If Not ntcError.Visible Then Return
        ntcError.HideMessage()
        ntcError.Visible = False
        PerformLayout()
    End Sub

    Private Sub ShowData()
        Dim d As DashboardData = _data
        Dim r As PeriodRange = d.Range
        tileNet.SetData(d)

        Dim revChange As Decimal? = Formatters.PercentChange(d.Current.Revenue, d.Previous.Revenue)
        kpiRevenue.SetValues(Formatters.Peso(d.Current.Revenue), Formatters.ChangeText(revChange, d.Current.Revenue),
                            ChangeColor(revChange, higherIsGood:=True), r.ComparisonCaption, asPill:=True)
        Dim expChange As Decimal? = Formatters.PercentChange(d.Current.Expenses, d.Previous.Expenses)
        kpiExpenses.SetValues(Formatters.Peso(d.Current.Expenses), Formatters.ChangeText(expChange, d.Current.Expenses),
                            ChangeColor(expChange, higherIsGood:=False), r.ComparisonCaption, asPill:=True)

        Dim a As AttentionCounts = d.Attention
        kpiReceivables.SetValues(Formatters.Peso(a.ReceivableBalance),
                                 Formatters.Count(a.InvoicesWithBalance, "open invoice", "open invoices"), UiTheme.DarkGold,
                                 If(a.OverdueReceivables > 0, Formatters.Peso(a.OverdueReceivables) & " overdue", "none overdue"),
                                 noteColor:=If(a.OverdueReceivables > 0, CType(UiTheme.Danger, Color?), Nothing))
        kpiPayables.SetValues(Formatters.Peso(a.PayableBalance),
                              Formatters.Count(a.UnpaidSupplierBills, "unpaid bill", "unpaid bills"), UiTheme.TextPrimary,
                                                         If(a.OverduePayables > 0, Formatters.Peso(a.OverduePayables) & " overdue", "none overdue"),
                              noteColor:=If(a.OverduePayables > 0, CType(UiTheme.Danger, Color?), Nothing))

        ' Last 6 months, ending with this month; the note says what a click opens.
        Dim thisMonth As Date = r.EndExclusive.AddDays(-1)
        thisMonth = New Date(thisMonth.Year, thisMonth.Month, 1)
        chartTrend.ShowBuckets(d.Trend.Select(
            Function(p, i) New ReportBucket With {
                .Label = p.Label, .First = thisMonth.AddMonths(i + 1 - d.Trend.Count), .ToExclusive = thisMonth.AddMonths(i + 2 - d.Trend.Count),
                .Revenue = p.Revenue, .Expenses = p.Expenses}).ToList())
        tileTrend.Note = $"Last 6 months  ·  click for the report, {r.Caption}"

        tileTop.Note = Capitalize(r.Caption)
        barsTop.SetItems(d.TopServices, $"No approved income {r.Caption}.")
        SetAttentionRows(a)
        ShowRecentOrSearch()
        tileTop.Invalidate()
    End Sub

    Private Shared Function ChangeColor(change As Decimal?, higherIsGood As Boolean) As Color
        If Not change.HasValue Then Return UiTheme.TextMuted
        Dim c As Decimal = Math.Round(change.Value, 1)
        If c = 0D Then Return UiTheme.TextMuted
        Return If((c > 0D) = higherIsGood, UiTheme.Success, UiTheme.Danger)
    End Function

    Private Shared Function Capitalize(text As String) As String
        If String.IsNullOrEmpty(text) Then Return text
        Return Char.ToUpper(text(0), Formatters.Culture) & text.Substring(1)
    End Function

    ''' <summary>
    ''' Settings > Notifications: shows or hides the four alert rows (balances due, unpaid supplier bills, items to
    ''' approve, likely duplicates). The administrator's journal / depreciation rows always show.
    ''' </summary>
    Public Sub ApplyNotifications(s As StudioSettings)
        If s Is Nothing OrElse Not _isAdmin Then Return
        Dim wanted As New Dictionary(Of ActionRow, Boolean) From {
            {rowBalances, s.NotifyCustomerBalances}, {rowBills, s.NotifySupplierPayables},
            {rowVerify, s.NotifyUnverified}, {rowDuplicates, s.NotifyDuplicates}}
        Dim changed As Boolean = False
        For Each kv In wanted
            Dim hidden As Boolean = Not kv.Value
            If hidden <> _hiddenAttention.Contains(kv.Key) Then
                changed = True
                If hidden Then _hiddenAttention.Add(kv.Key) Else _hiddenAttention.Remove(kv.Key)
            End If
            kv.Key.Visible = Not hidden
        Next
        tileAttention.Note = If(_hiddenAttention.Count = AlertRows, "Alerts are off (Settings > Notifications)", "")
        If changed Then
            pnlAttention.PerformLayout()
            tileAttention.Invalidate()
        End If
    End Sub

    ''' <summary>How many "Needs attention" rows are shown (tests and renders).</summary>
    Public ReadOnly Property AttentionRowsShown As Integer
        Get
            Return attentionRows.Count - _hiddenAttention.Count
        End Get
    End Property

    ''' <summary>Fills "Needs attention"; Nothing = not loaded (placeholder "Loading…", or "Not loaded" after a failure).</summary>
    Private Sub SetAttentionRows(a As AttentionCounts, Optional placeholder As String = "Loading…")
        If a Is Nothing Then
            rowBalances.SetContent("Receivables due", Icons.Document, placeholder, "", ActionRow.RowTone.Done)
            rowBills.SetContent("Payables due", Icons.Bell, placeholder, "", ActionRow.RowTone.Done)
            rowVerify.SetContent("Waiting for approval", Icons.CheckList, placeholder, "", ActionRow.RowTone.Done)
            rowDuplicates.SetContent("Likely duplicates", Icons.Copy, placeholder, "", ActionRow.RowTone.Done)
            rowJournals.SetContent("Journal entries to post", Icons.Journal, placeholder, "", ActionRow.RowTone.Done)
            rowDepreciation.SetContent("Depreciation", Icons.Equipment, placeholder, "", ActionRow.RowTone.Done)
            Return
        End If
        SetCountRow(rowBalances, "Receivables due", Icons.Document, a.InvoicesWithBalance,
                    If(a.InvoicesWithBalance > 0, OwedText(a.ReceivableBalance, a.OverdueReceivables, "to collect"), "Every invoice is paid"),
                    If(a.OverdueReceivables > 0, ActionRow.RowTone.Danger, ActionRow.RowTone.Warning))
        SetCountRow(rowBills, "Payables due", Icons.Bell, a.UnpaidSupplierBills,
                    If(a.UnpaidSupplierBills > 0,
                                             OwedText(a.PayableBalance, a.OverduePayables, "owed"),
                                            "Nothing owed"),
                    If(a.OverduePayables > 0, ActionRow.RowTone.Danger, ActionRow.RowTone.Warning))
        ' Pending income, expenses and bill payments: nothing counts until the administrator approves it.
        Dim unverified As Integer = a.WaitingForApproval
        SetCountRow(rowVerify, "Waiting for approval", Icons.CheckList, unverified,
                    If(unverified > 0, $"{a.UnverifiedRevenue} income · {a.UnverifiedExpenses} expense" &
                                       If(a.UnverifiedPayments > 0, $" · {a.UnverifiedPayments} payment" & If(a.UnverifiedPayments = 1, "", "s"), ""),
                       "Nothing is waiting"),
                    ActionRow.RowTone.Normal)
        Dim dups As Integer = a.DuplicateRevenue + a.DuplicateExpenses
        SetCountRow(rowDuplicates, "Likely duplicates", Icons.Copy, dups,
                                        If(dups > 0, $"{a.DuplicateRevenue} income · {a.DuplicateExpenses} expense", "None flagged"))
        SetCountRow(rowJournals, "Journal entries to post", Icons.Journal, a.DraftJournalEntries,
                    If(a.DraftJournalEntries > 0, "Drafts don't count until posted", "No drafts waiting"))
        If a.DepreciationDueMonth.HasValue Then
            rowDepreciation.SetContent("Depreciation not posted for " & FixedAssetRules.MonthName(a.DepreciationDueMonth.Value), Icons.Equipment,
                                       Formatters.Peso(a.DepreciationDueAmount) & " due", "!", ActionRow.RowTone.Warning)
        Else
            rowDepreciation.SetContent("Depreciation", Icons.Equipment, "Up to date", "0", ActionRow.RowTone.Done)
        End If
    End Sub

    ''' <summary>"₱4,500.00 overdue of ₱41,000.00", or "₱41,000.00 to collect" when nothing is past its due date.</summary>
    Private Shared Function OwedText(total As Decimal, overdue As Decimal, word As String) As String
        If overdue <= 0D Then Return Formatters.Peso(total) & " " & word
        Return Formatters.Peso(overdue) & " overdue of " & Formatters.Peso(total)
    End Function

    Private Shared Sub SetCountRow(row As ActionRow, title As String, glyph As String, count As Integer, detail As String,
                                   Optional tone As ActionRow.RowTone = ActionRow.RowTone.Warning)
        row.SetContent(title, glyph, detail, count.ToString("#,##0", Formatters.Culture),
                       If(count > 0, tone, ActionRow.RowTone.Done))
    End Sub

#End Region

#Region "Search"

    Private Sub SearchKeyDown(sender As Object, e As KeyEventArgs)
        Select Case e.KeyCode
            Case Keys.Enter
                e.SuppressKeyPress = True
                RunSearch()
            Case Keys.Escape
                e.SuppressKeyPress = True
                ClearSearch()
        End Select
    End Sub

    Private Async Sub RunSearch()
        Dim q As String = txtSearch.Text.Trim()
        If q.Length = 0 Then
            ClearSearch()
            Return
        End If
        _searchVersion += 1
        Dim version As Integer = _searchVersion
        _searchText = q
        tileRecent.Title = $"Searching for ""{q}""…"
        btnClearSearch.Visible = True
        Dim found As List(Of RecentTransaction) = Nothing
        Dim failure As String = Nothing
        Try
            found = Await Task.Run(Function() DashboardRepository.Search(q))
        Catch ex As MySqlException
            failure = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Dashboard search failed.", ex)
            failure = "Search failed: " & ex.Message
        End Try
        If IsDisposed OrElse version <> _searchVersion OrElse _searchText <> q Then Return
        If failure IsNot Nothing Then
            ShowError(failure)
            found = New List(Of RecentTransaction)
        End If
        _searchResults = found
        ShowRecentOrSearch()
    End Sub

    Private Sub ClearSearch(Optional reloadList As Boolean = True)
        _searchVersion += 1
        _searchText = ""
        _searchResults = Nothing
        txtSearch.Clear()
        btnClearSearch.Visible = False
        If reloadList Then ShowRecentOrSearch()
    End Sub

    Private Sub ShowRecentOrSearch()
        If _searchText.Length > 0 AndAlso _searchResults IsNot Nothing Then
            tileRecent.Title = $"Search results for ""{_searchText}"" ({_searchResults.Count})"
            tileRecent.Note = ""
            listRecent.SetRows(_searchResults, $"No transactions match ""{_searchText}"".")
        ElseIf _searchText.Length = 0 Then
            If _isAdmin Then
                tileRecent.Title = "Recent transactions"
                tileRecent.Note = If(_data Is Nothing, "", Capitalize(_data.Range.Caption))
                listRecent.SetRows(_data?.Recent, If(_data Is Nothing, "Loading…", $"No transactions {_data.Range.Caption}."))
            Else
                tileRecent.Title = "My recent transactions"
                tileRecent.Note = ""
                listRecent.SetRows(_staffData?.MyRecent, If(_staffData Is Nothing, "Loading…",
                    "Nothing here yet. Expenses you add and payments you record in Payables show here with their status."))
            End If
        End If
        tileRecent.Invalidate()
    End Sub

#End Region

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then menuPending.Dispose()
        MyBase.Dispose(disposing)
    End Sub

    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        Select Case keyData
            Case Keys.F5
                Reload()
                Return True
            Case Keys.Control Or Keys.F
                txtSearch.Focus()
                txtSearch.SelectAll()
                Return True
        End Select
        Return MyBase.ProcessCmdKey(msg, keyData)
    End Function

End Class
