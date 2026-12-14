Imports System.Windows.Forms.DataVisualization.Charting
Imports MySql.Data.MySqlClient

''' <summary>
''' Home screen, Option B "Bento Grid": a header (LENSYNC · studio, greeting, period switch, search) over a
''' 4-column grid of rounded tiles:
'''   rows 1-2  navy Net Income tile (2×2) + Total Revenue, Total Expenses, Receivables (light gold), Payables
'''   row 3     Income vs Expenses trend (3 cols, last 6 months) + Top services
'''   row 4     Recent transactions (2 cols) + Needs attention + Quick actions
''' Totals follow ReportRules (same as Financial Reports); receivables / payables come from the views.
''' Data loads off the UI thread; switching the period reloads every tile.
''' </summary>
Public Class ucDashboard
    Inherits UserControl

    ''' <summary>A tile, row or quick action asks to open a screen; context says what was clicked.</summary>
    Public Event NavigateRequested(screen As AppScreen, context As String)
    ''' <summary>Raised when a load finishes (whether it worked or not).</summary>
    Public Event DataLoaded As EventHandler

    Private Shared ReadOnly PeriodNames As String() = {"Today", "Week", "Month", "Year"}
    Private Const MinGridHeight96 As Integer = 800
    Private Const MinContentWidth96 As Integer = 980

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
    Private ReadOnly chartTrend As New SafeChart()
    Private ReadOnly tileTop As New DashboardTile()
    Private ReadOnly barsTop As New RankingBars()
    Private ReadOnly tileRecent As New DashboardTile()
    Private ReadOnly listRecent As New TransactionList()
    Private ReadOnly btnClearSearch As New RoundedButton()
    Private ReadOnly tileAttention As New DashboardTile()
    Private ReadOnly pnlAttention As New Panel()
    Private ReadOnly tileActions As New DashboardTile()
    Private ReadOnly pnlActions As New Panel()

    ' Needs attention / quick actions
    Private ReadOnly rowBalances As New ActionRow()
    Private ReadOnly rowBills As New ActionRow()
    Private ReadOnly rowVerify As New ActionRow()
    Private ReadOnly rowDuplicates As New ActionRow()
    Private ReadOnly rowRejected As New ActionRow()      ' staff only: what the administrator sent back to them
    Private ReadOnly rowJournals As New ActionRow()      ' admin only
    Private ReadOnly rowDepreciation As New ActionRow()  ' admin only
    Private ReadOnly rowAddExpense As New ActionRow()
    Private ReadOnly rowRefreshBilling As New ActionRow()
    Private ReadOnly rowGenerateReport As New ActionRow() ' admin only
    Private ReadOnly attentionRows As New List(Of ActionRow)
    ''' <summary>Rows turned off in Settings > Notifications (hidden and skipped by StackRows).</summary>
    Private ReadOnly _hiddenAttention As New HashSet(Of ActionRow)
    Private ReadOnly actionRows As New List(Of ActionRow)

    ' State
    Private ReadOnly _isAdmin As Boolean
    Private _data As DashboardData
    Private _studioName As String = ""
    Private _loadVersion As Integer
    Private _searchVersion As Integer
    Private _loading As Boolean
    Private _loadedAt As DateTime?
    Private _searchText As String = ""
    Private _searchResults As List(Of RecentTransaction)
    Private ReadOnly _trendLabels As New List(Of String)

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
        BuildGrid()
        BuildRows()
        ' A docked Fill grid directly inside an AutoScroll control gets a scroll range that is too short
        ' (the bottom row was cut off at 1366×768). The page panel is not docked; OnLayout sizes it instead.
        pnlPage.Padding = New Padding(UiHelper.Dpi(16))
        pnlPage.BackColor = UiTheme.PageBackground
        pnlPage.Margin = Padding.Empty
        UiHelper.SetDoubleBuffered(pnlPage)
        pnlPage.Controls.Add(grid)
        pnlPage.Controls.Add(ntcError)
        pnlPage.Controls.Add(pnlHeader)
        Controls.Add(pnlPage)
        ResumeLayout(False)
    End Sub

    ''' <summary>The last loaded data (Nothing before the first load). For tests.</summary>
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
        swPeriod.SelectedIndex = CInt(DashboardPeriod.Month)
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
                                                 tileTrend, tileTop, tileRecent, tileAttention, tileActions}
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

        tileTrend.Title = "Income vs Expenses"
        tileTrend.Note = "Last 6 months"
        BuildChart()
        tileTrend.Controls.Add(chartTrend)

        tileTop.Title = "Top services"
        barsTop.Dock = DockStyle.Fill
        AddHandler barsTop.ShownCountChanged, Sub(s, e) UpdateTopTitle()
        tileTop.Controls.Add(barsTop)

        tileRecent.Title = "Recent transactions"
        listRecent.Dock = DockStyle.Fill
        tileRecent.Controls.Add(listRecent)
        btnClearSearch.Text = "Clear search"
        btnClearSearch.ButtonStyle = RoundedButtonStyle.Secondary
        btnClearSearch.Font = UiTheme.FontSmall
        btnClearSearch.Visible = False
        btnClearSearch.Anchor = AnchorStyles.Top Or AnchorStyles.Right
        AddHandler btnClearSearch.Click, Sub(s, e) ClearSearch()
        tileRecent.Controls.Add(btnClearSearch)
        AddHandler tileRecent.Layout, Sub(s, e) PlaceClearButton()

        tileAttention.Title = "Needs attention"
        tileAttention.Note = "Open items"
        pnlAttention.Dock = DockStyle.Fill
        pnlAttention.BackColor = UiTheme.White
        AddHandler pnlAttention.Layout, Sub(s, e) StackRows(pnlAttention, attentionRows.Where(Function(r) Not _hiddenAttention.Contains(r)).ToList())
        tileAttention.Controls.Add(pnlAttention)

        tileActions.Title = "Quick actions"
        pnlActions.Dock = DockStyle.Fill
        pnlActions.BackColor = UiTheme.White
        AddHandler pnlActions.Layout, Sub(s, e) StackRows(pnlActions, actionRows)
        tileActions.Controls.Add(pnlActions)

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
        grid.Controls.Add(tileActions, 3, 3)

        ' Tab order: KPI tiles first, then the actionable rows.
        kpiRevenue.TabIndex = 0 : kpiExpenses.TabIndex = 1 : kpiReceivables.TabIndex = 2 : kpiPayables.TabIndex = 3
        tileRecent.TabIndex = 4 : tileAttention.TabIndex = 5 : tileActions.TabIndex = 6
    End Sub

    Private Sub BuildChart()
        chartTrend.Dock = DockStyle.Fill
        chartTrend.BackColor = UiTheme.White
        chartTrend.AntiAliasing = AntiAliasingStyles.All
        chartTrend.TextAntiAliasingQuality = TextAntiAliasingQuality.High

        Dim area As New ChartArea("main") With {.BackColor = UiTheme.White}
        area.Position = New ElementPosition(0, 14, 100, 86)
        With area.AxisX
            .MajorGrid.Enabled = False
            .MajorTickMark.Enabled = False
            .LineColor = UiTheme.CardBorder
            .LabelStyle.Font = UiTheme.FontSmall
            .LabelStyle.ForeColor = UiTheme.TextMuted
            .Interval = 1
            .IsMarginVisible = True
        End With
        With area.AxisY
            .MajorGrid.LineColor = UiTheme.TrackOnWhite
            .MajorGrid.LineDashStyle = ChartDashStyle.Dash
            .MajorTickMark.Enabled = False
            .LineWidth = 0
            .IsStartedFromZero = True
            .LabelStyle.Font = UiTheme.FontSmall
            .LabelStyle.ForeColor = UiTheme.TextMuted
            .LabelStyle.Format = "₱#,##0"
        End With
        chartTrend.ChartAreas.Add(area)

        Dim legend As New Legend("legend") With {
            .Docking = Docking.Top, .Alignment = StringAlignment.Far, .BackColor = UiTheme.White,
            .Font = UiTheme.FontSmall, .ForeColor = UiTheme.TextMuted, .IsDockedInsideChartArea = False}
        legend.Position = New ElementPosition(40, 0, 60, 12)
        chartTrend.Legends.Add(legend)

        chartTrend.Series.Add(MakeSeries("Income", UiTheme.Navy))
        chartTrend.Series.Add(MakeSeries("Expenses", UiTheme.Gold))
        AddHandler chartTrend.GetToolTipText, AddressOf TrendToolTip
    End Sub

    Private Shared Function MakeSeries(name As String, color As Color) As Series
        Dim s As New Series(name) With {
            .ChartType = SeriesChartType.Column,
            .ChartArea = "main",
            .Legend = "legend",
            .color = color,
            .BorderColor = UiTheme.White,
            .BorderWidth = 2,
            .XValueType = ChartValueType.String}
        s("PointWidth") = "0.6"
        s("DrawSideBySide") = "True"
        Return s
    End Function

    ''' <summary>One tooltip per month: income, expenses and net.</summary>
    Private Sub TrendToolTip(sender As Object, e As ToolTipEventArgs)
        If e.HitTestResult.ChartElementType <> ChartElementType.DataPoint Then Return
        Dim i As Integer = e.HitTestResult.PointIndex
        Dim inc As Series = chartTrend.Series("Income")
        Dim exp As Series = chartTrend.Series("Expenses")
        If i < 0 OrElse i >= inc.Points.Count OrElse i >= exp.Points.Count Then Return
        Dim revenue As Decimal = CDec(inc.Points(i).YValues(0))
        Dim spent As Decimal = CDec(exp.Points(i).YValues(0))
        Dim label As String = If(i < _trendLabels.Count, _trendLabels(i), "")
        e.Text = label & vbLf &
                 "Income:    " & Formatters.Peso(revenue) & vbLf &
                 "Expenses:  " & Formatters.Peso(spent) & vbLf &
                 "Net:       " & Formatters.Peso(revenue - spent)
    End Sub

    Private Sub BuildRows()
        If Not _isAdmin Then attentionRows.Add(rowRejected)   ' first: it waits for this person
        attentionRows.AddRange({rowBalances, rowBills, rowVerify, rowDuplicates})
        If _isAdmin Then attentionRows.AddRange({rowJournals, rowDepreciation})
        actionRows.AddRange({rowAddExpense, rowRefreshBilling})
        If _isAdmin Then actionRows.Add(rowGenerateReport)
        For Each r In attentionRows
            pnlAttention.Controls.Add(r)
        Next
        For Each r In actionRows
            pnlActions.Controls.Add(r)
        Next
        For i As Integer = 0 To attentionRows.Count - 1
            attentionRows(i).TabIndex = i
        Next
        For i As Integer = 0 To actionRows.Count - 1
            actionRows(i).TabIndex = i
        Next

        SetAttentionRows(Nothing)
        rowAddExpense.SetContent("Add operating expense", Icons.Add, "Rent, utilities, salaries…")
        rowRefreshBilling.SetContent("Refresh from Billing", Icons.Refresh, "Import new payments")
        rowGenerateReport.SetContent("Generate report", Icons.Reports, "Income Statement")

        AddHandler rowBalances.Click, Sub(s, e) Go(AppScreen.Income, NavContexts.BalancesDue)
        AddHandler rowBills.Click, Sub(s, e) Go(AppScreen.Expenses, NavContexts.UnpaidSupplierBills)
        AddHandler rowVerify.Click,
            Sub(s, e)
                Dim a As AttentionCounts = If(_data?.Attention, New AttentionCounts())
                If a.UnverifiedRevenue = 0 AndAlso a.UnverifiedExpenses = 0 AndAlso a.UnverifiedPayments > 0 Then
                    Go(AppScreen.Expenses, NavContexts.PaymentsToVerify)
                    Return
                End If
                Dim target As AppScreen = If(a.UnverifiedRevenue = 0 AndAlso a.UnverifiedExpenses > 0, AppScreen.Expenses, AppScreen.Income)
                Go(target, NavContexts.ImportsToVerify)
            End Sub
        AddHandler rowDuplicates.Click,
            Sub(s, e)
                Dim a As AttentionCounts = If(_data?.Attention, New AttentionCounts())
                Dim target As AppScreen = If(a.DuplicateRevenue = 0 AndAlso a.DuplicateExpenses > 0, AppScreen.Expenses, AppScreen.Income)
                Go(target, NavContexts.LikelyDuplicates)
            End Sub
        AddHandler rowRejected.Click,
            Sub(s, e)
                Dim a As AttentionCounts = If(_data?.Attention, New AttentionCounts())
                Go(AppScreen.Expenses, If(a.MyRejectedExpenses = 0 AndAlso a.MyRejectedPayments > 0, NavContexts.MyRejectedPayments, NavContexts.MyRejectedExpenses))
            End Sub
        AddHandler rowJournals.Click, Sub(s, e) Go(AppScreen.JournalEntries, NavContexts.JournalsToPost)
        AddHandler rowDepreciation.Click, Sub(s, e) Go(AppScreen.FixedAssets, NavContexts.DepreciationDue)
        AddHandler rowAddExpense.Click, Sub(s, e) Go(AppScreen.Expenses, NavContexts.AddOperatingExpense)
        AddHandler rowRefreshBilling.Click, Sub(s, e) Go(AppScreen.Income, NavContexts.RefreshFromBilling)
        AddHandler rowGenerateReport.Click, Sub(s, e) Go(AppScreen.Reports, NavContexts.GenerateReport)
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
        Return pnlPage.Padding.Vertical + pnlHeader.Height + errH + UiHelper.Dpi(MinGridHeight96)
    End Function

    ''' <summary>Stacks action rows from the top, sharing the height (36-52 px each).</summary>
    Private Shared Sub StackRows(host As Panel, rows As List(Of ActionRow))
        If rows.Count = 0 Then Return
        Dim h As Integer = Math.Max(UiHelper.Dpi(32), Math.Min(UiHelper.Dpi(52), host.ClientSize.Height \ rows.Count))
        Dim y As Integer = 0
        For Each r In rows
            r.Bounds = New Rectangle(0, y, host.ClientSize.Width, h)
            y += h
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
        Dim textW As Integer = Math.Max(0, swPeriod.Left - x - UiHelper.Dpi(16))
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
        Dim userId As Integer? = If(Session.IsLoggedIn, Session.CurrentUser.Id, CType(Nothing, Integer?))
        Dim today As Date = Date.Today
        Dim result As DashboardData = Nothing
        Dim studio As String = Nothing
        Dim notify As StudioSettings = Nothing
        Dim failure As String = Nothing
        Try
            Dim loaded = Await Task.Run(
                Function()
                    Dim s As StudioSettings = AuthService.GetSettingsOrDefaults()
                    s.Logo?.Dispose()
                    Dim d As DashboardData = DashboardRepository.Load(New DashboardRepository.Options With {
                        .Period = period, .Today = today, .Method = FinancialService.Basis(s.AccountingMethod),
                        .FiscalStartMonth = s.FiscalYearStartMonth, .FiscalStartDay = s.FiscalYearStartDay,
                        .IncludeAdminItems = includeAdmin, .UserId = userId})
                    Return Tuple.Create(s, d)
                End Function)
            studio = loaded.Item1.StudioName
            notify = loaded.Item1
            result = loaded.Item2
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
            _loadedAt = DateTime.Now
            HideError()
            ShowData()
        Else
            ShowError(failure)
            If _data Is Nothing Then SetAttentionRows(Nothing, "Not loaded")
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

        ' Trend chart (last 6 months).
        Dim income As Series = chartTrend.Series("Income")
        Dim spent As Series = chartTrend.Series("Expenses")
        income.Points.Clear()
        spent.Points.Clear()
        _trendLabels.Clear()
        Dim peak As Decimal = 0D
        For Each p In d.Trend
            income.Points.AddXY(p.Label, p.Revenue)
            spent.Points.AddXY(p.Label, p.Expenses)
            _trendLabels.Add(p.Label)
            peak = Math.Max(peak, Math.Max(p.Revenue, p.Expenses))
        Next
        ' Thousands ("₱50K") only once amounts are large; small amounts show in full pesos.
        chartTrend.ChartAreas("main").AxisY.LabelStyle.Format = If(peak >= 10000D, "₱#,##0,K;-₱#,##0,K;₱0", "₱#,##0")

        tileTop.Note = Capitalize(r.Caption)
        barsTop.SetItems(d.TopServices, $"No approved income {r.Caption}.")
        UpdateTopTitle()
        SetAttentionRows(a)
        ShowRecentOrSearch()
        tileTop.Invalidate()
    End Sub

    ''' <summary>"Top services", or "Top 4 of 5 services" when the tile is too short for every bar.</summary>
    Private Sub UpdateTopTitle()
        tileTop.Title = If(barsTop.ShownCount < barsTop.TotalCount,
                           $"Top {barsTop.ShownCount} of {barsTop.TotalCount} services", "Top services")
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
        If s Is Nothing Then Return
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
        Dim shown As Integer = attentionRows.Count - _hiddenAttention.Count
        tileAttention.Note = If(shown = 0, "Alerts are off (Settings > Notifications)", "Open items")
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
            rowBalances.SetContent("Balances due", Icons.Document, placeholder, "", ActionRow.RowTone.Done)
            rowBills.SetContent("Unpaid supplier bills", Icons.Bell, placeholder, "", ActionRow.RowTone.Done)
            rowVerify.SetContent("Waiting for approval", Icons.CheckList, placeholder, "", ActionRow.RowTone.Done)
            rowRejected.SetContent("Rejected: please correct", Icons.Warning, placeholder, "", ActionRow.RowTone.Done)
            rowDuplicates.SetContent("Likely duplicates", Icons.Copy, placeholder, "", ActionRow.RowTone.Done)
            rowJournals.SetContent("Journal entries to post", Icons.Journal, placeholder, "", ActionRow.RowTone.Done)
            rowDepreciation.SetContent("Depreciation", Icons.Equipment, placeholder, "", ActionRow.RowTone.Done)
            Return
        End If
        SetCountRow(rowBalances, "Balances due", Icons.Document, a.InvoicesWithBalance,
                    If(a.InvoicesWithBalance > 0, OwedText(a.ReceivableBalance, a.OverdueReceivables, "to collect"), "Every invoice is paid"),
                    If(a.OverdueReceivables > 0, ActionRow.RowTone.Danger, ActionRow.RowTone.Warning))
        SetCountRow(rowBills, "Unpaid supplier bills", Icons.Bell, a.UnpaidSupplierBills,
                    If(a.UnpaidSupplierBills > 0,
                                             OwedText(a.PayableBalance, a.OverduePayables, "owed"),
                                            "Nothing owed"),
                    If(a.OverduePayables > 0, ActionRow.RowTone.Danger, ActionRow.RowTone.Warning))
        Dim rejected As Integer = a.MyRejectedExpenses + a.MyRejectedPayments
        SetCountRow(rowRejected, "Rejected: please correct", Icons.Warning, rejected,
                    If(rejected > 0, a.MyLatestRejection, "Nothing was sent back to you"), ActionRow.RowTone.Danger)
        ' Pending income, expenses and bill payments: nothing counts until the administrator approves it.
        Dim unverified As Integer = a.UnverifiedRevenue + a.UnverifiedExpenses + a.UnverifiedPayments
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
            tileRecent.Title = "Recent transactions"
            tileRecent.Note = If(_data Is Nothing, "", Capitalize(_data.Range.Caption))
            listRecent.SetRows(If(_data?.Recent, New List(Of RecentTransaction)),
                               If(_data Is Nothing, "Loading…", $"No transactions {_data.Range.Caption}."))
        End If
        tileRecent.Invalidate()
    End Sub

#End Region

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

    ''' <summary>
    ''' The WinForms Chart throws ("Width must be greater than 0px") if layout ever gives it a zero size,
    ''' which happens while the grid is first built or the window is minimized. Never go below 1 px.
    ''' </summary>
    Private NotInheritable Class SafeChart
        Inherits Chart

        Protected Overrides Sub SetBoundsCore(x As Integer, y As Integer, width As Integer, height As Integer, specified As BoundsSpecified)
            MyBase.SetBoundsCore(x, y, Math.Max(1, width), Math.Max(1, height), specified)
        End Sub
    End Class

End Class
