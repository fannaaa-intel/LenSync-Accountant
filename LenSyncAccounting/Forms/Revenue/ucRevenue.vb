Imports System.ComponentModel
Imports MySql.Data.MySqlClient

''' <summary>
''' Receivables (Phase 4; called Income until Phase 11.4). Three views: Outstanding (opens first: one row per unpaid or
''' partly paid invoice, soonest due first), All transactions (every billing record, with all filters) and Breakdowns.
''' Payments imported from the Billing System through
''' IntegrationService: refresh, search and filter, approve, flag / unflag likely duplicates, resolve them
''' (administrator only), details / invoice / history, and revenue by service, package, method, customer.
''' Page (top to bottom): header (caption, title, subline; Outstanding | All transactions | Breakdowns, auto-sync indicator,
''' Export menu (Export, Print), Close icon), a notice bar, the summary row (one band with the four figures,
''' the Daily / Weekly / Monthly / Annual list beside it), then either the records card (status tabs and
''' Details / Approve / More; one filter bar; grid; counts) or the four breakdown tiles. Less used row actions
''' (invoice, history, flag, resolve) are in the More menu, which right-click on a row opens too.
''' Totals follow ReportRules (approved only), so they match the dashboard and Financial Reports.
''' Data loads off the UI thread; a newer load makes older ones drop their results.
''' </summary>
Public Class ucRevenue
    Inherits UserControl

    ''' <summary>Raised when a load finishes (whether it worked or not).</summary>
    Public Event DataLoaded As EventHandler

    ''' <summary>The date filter's presets, in the order of the drop-down.</summary>
    Public Enum DatePreset
        Today
        Week
        Month
        Year
        Last30Days
        AllDates
        Custom
    End Enum

    ''' <summary>The views, in the order of the switch in the header.</summary>
    Public Enum ListView
        Outstanding
        AllTransactions
        Breakdowns
    End Enum

    Private Shared ReadOnly ViewNames As String() = {"Outstanding", "All transactions", "Breakdowns"}
    Private Const SearchAll As String = "Search customer, invoice, transaction or reference no."
    Private Const SearchOutstanding As String = "Search customer, invoice, service or transaction"
    Private Shared ReadOnly PresetNames As String() =
        {"Today", "This week", "This month", "This year (fiscal)", "Last 30 days", "All dates", "Custom"}
    Private Shared ReadOnly StatusNames As String() = {"All", "Paid", "Partial", "Unpaid", "With balance"}
    ' Same order as RevenueReview.
    Private Shared ReadOnly ReviewNames As String() = {"All reviews", "Pending", "Approved", "Rejected", "Duplicates", "Resolved"}
    Private Shared ReadOnly BreakdownTitles As String() = {"By service", "By package", "By payment method", "By customer"}
    Private Shared ReadOnly BreakdownNouns As String()() = {
        New String() {"service", "services"}, New String() {"package", "packages"},
        New String() {"method", "methods"}, New String() {"customer", "customers"}}
    Private Const AllServices As String = "All services"
    Private Const AllMethods As String = "All methods"

    ' Sizes in logical (96 dpi) pixels.
    Private Const MinContentWidth96 As Integer = 1140
    Private Const PadX96 As Integer = 24
    Private Const TopPad96 As Integer = 18
    Private Const BottomPad96 As Integer = 18
    Private Const Gap96 As Integer = 16
    Private Const SummaryHeight96 As Integer = 136
    Private Const PeriodWidth96 As Integer = 290
    Private Const CardMinHeight96 As Integer = 340
    Private Const TilesMinHeight96 As Integer = 260
    Private Const CardPad96 As Integer = 16
    Private Const FieldHeight96 As Integer = 40
    Private Const FilterHeight96 As Integer = 44
    Private Const ToolbarHeight96 As Integer = 38

    ' Segments of the summary band.
    Private Const SegRevenue As Integer = 0
    Private Const SegOutstanding As Integer = 1
    Private Const SegPayments As Integer = 2
    Private Const SegReview As Integer = 3


    ' Page: sized in OnLayout so the UserControl scrolls it (same approach as ucDashboard).
    Private ReadOnly pnlPage As New Panel()
    Private _scroller As ContentScroller   ' slim themed bars instead of AutoScroll

    ' Header
    Private ReadOnly swView As New SegmentedSwitch()
    Private ReadOnly btnRefresh As New RoundedButton()
    Private ReadOnly btnExport As New RoundedButton()      ' opens mnuExport (Export, Print)

    Private ReadOnly mnuExport As ContextMenuStrip = ThemedMenu.Create()
    Private ReadOnly ntcNotice As New NoticeBar()

    ' Summary band and period totals
    Private ReadOnly bandSummary As New StatBand()
    Private ReadOnly stripTotals As New PeriodTotalsStrip()

    ' Records card: status tabs + actions, one filter bar, the grid.
    Private ReadOnly card As New RoundedPanel()
    Private ReadOnly barFilters As New FilterBar()
    Private ReadOnly txtSearch As New RoundedTextBox()
    Private ReadOnly cboDate As New RoundedDropDown()
    Private ReadOnly dtpFrom As New RoundedDatePicker()
    Private ReadOnly dtpTo As New RoundedDatePicker()
    Private ReadOnly cboService As New RoundedDropDown()
    Private ReadOnly cboMethod As New RoundedDropDown()
    Private ReadOnly cboReview As New RoundedDropDown()
    Private ReadOnly btnClear As New RoundedButton()
    ' Service / method / review live in one Filters panel (chips); the drop-downs above only hold the choice.
    Private ReadOnly btnFilters As New FilterFacetsButton()
    Private ReadOnly chipsActive As New ActiveFilterChips()
    Private ReadOnly swStatus As New SegmentedSwitch()
    Private ReadOnly btnDetails As New RoundedButton()
    Private ReadOnly btnApprove As New RoundedButton()     ' administrators only
    Private ReadOnly btnReject As New RoundedButton()      ' administrators only
    Private ReadOnly btnMore As New RoundedButton()        ' opens mnuActions without Details / Approve
    Private ReadOnly dgvRevenue As New ThemedGrid()
    Private ReadOnly dgvOutstanding As New ThemedGrid()    ' Outstanding view: one row per invoice

    ' Row actions: the More button and right-click on the grid.
    Private ReadOnly mnuActions As ContextMenuStrip = ThemedMenu.Create()
    Private mnuDetails As ToolStripMenuItem
    Private mnuApprove As ToolStripMenuItem              ' administrators only
    Private mnuReject As ToolStripMenuItem               ' administrators only
    Private mnuInvoice As ToolStripMenuItem
    Private mnuHistory As ToolStripMenuItem
    Private mnuFlag As ToolStripMenuItem
    Private mnuResolve As ToolStripMenuItem                ' administrators only
    Private _menuFromGrid As Boolean

    ' Breakdowns view
    Private ReadOnly breakdownTiles As New List(Of DashboardTile)
    Private ReadOnly breakdownBars As New List(Of RankingBars)

    Private ReadOnly tips As New ToolTip()
    Private ReadOnly searchTimer As New System.Windows.Forms.Timer() With {.Interval = 400}

    ' State
    Private ReadOnly _isAdmin As Boolean
    Private ReadOnly _context As String
    Private _studioName As String
    Private _data As RevenuePageData
    Private _filter As RevenueFilter
    Private _loadVersion As Integer
    Private _loading As Boolean
    Private _loadedAt As DateTime?
    Private _optionsLoaded As Boolean
    Private _refreshing As Boolean
    Private _busy As Boolean
    Private _autoRefreshPending As Boolean
    Private _autoRefreshAsked As Boolean   ' the pending refresh was asked for (dashboard link), so report the result
    Private _suppressFilterEvents As Boolean
    Private _customFrom As Date = Date.Today
    Private _customTo As Date = Date.Today
    Private _headerTextRight As Integer

    Public Sub New(Optional context As String = Nothing, Optional studioName As String = "")
        _isAdmin = Session.IsAdmin
        _context = If(context, "")
        _studioName = If(studioName, "")
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        BackColor = UiTheme.PageBackground
        Font = UiTheme.FontBody
        DoubleBuffered = True
        _scroller = New ContentScroller(Me)
        Padding = Padding.Empty

        pnlPage.BackColor = UiTheme.PageBackground
        pnlPage.Margin = Padding.Empty
        UiHelper.SetDoubleBuffered(pnlPage)
        AddHandler pnlPage.Paint, AddressOf PaintHeader

        BuildHeader()
        BuildSummary()
        BuildCard()
        BuildBreakdowns()
        Controls.Add(pnlPage)

        _suppressFilterEvents = True
        cboDate.SelectedIndex = CInt(DatePreset.Month)
        swStatus.SelectedIndex = 0
        cboReview.SelectedIndex = 0
        swView.SelectedIndex = 0
        _suppressFilterEvents = False
        ApplyContext()
        OnViewChanged()
        ArrangeTabOrder()
        AddHandler refreshTimer.Tick, AddressOf RefreshTick
        _autoRefreshPending = True   ' sync with Billing as soon as the screen opens
        ResumeLayout(False)
    End Sub

#Region "Public members (shell and render tool)"

    ''' <summary>The last loaded data (Nothing before the first load).</summary>
    Public ReadOnly Property Data As RevenuePageData
        Get
            Return _data
        End Get
    End Property

    ''' <summary>The filter of the last load.</summary>
    Public ReadOnly Property CurrentFilter As RevenueFilter
        Get
            Return _filter
        End Get
    End Property

    Public ReadOnly Property IsLoading As Boolean
        Get
            Return _loading
        End Get
    End Property

    Public ReadOnly Property SelectedPreset As DatePreset
        Get
            Return CType(Math.Max(0, cboDate.SelectedIndex), DatePreset)
        End Get
    End Property

    ''' <summary>Switches the date filter to a preset and reloads. Outstanding has no dates, so it goes to All transactions.</summary>
    Public Sub SetPreset(preset As DatePreset)
        If View = ListView.Outstanding Then View = ListView.AllTransactions
        SelectPreset(preset)
    End Sub

    ''' <summary>The view shown. Both lists are loaded together, so switching doesn't reload.</summary>
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property View As ListView
        Get
            Return CType(Math.Max(0, swView.SelectedIndex), ListView)
        End Get
        Set(value As ListView)
            swView.SelectedIndex = CInt(value)
        End Set
    End Property

    Private ReadOnly Property ShowOutstanding As Boolean
        Get
            Return View = ListView.Outstanding
        End Get
    End Property

    Private ReadOnly Property ActiveGrid As ThemedGrid
        Get
            Return If(ShowOutstanding, dgvOutstanding, dgvRevenue)
        End Get
    End Property

    ''' <summary>True = the Breakdowns view, False = All transactions.</summary>
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property ShowBreakdowns As Boolean
        Get
            Return View = ListView.Breakdowns
        End Get
        Set(value As Boolean)
            View = If(value, ListView.Breakdowns, ListView.AllTransactions)
        End Set
    End Property

#End Region

#Region "Build"

    Private Sub BuildHeader()
        swView.Items = ViewNames
        swView.AccessibleName = "View"
        AddHandler swView.SelectedIndexChanged, Sub(s, e) OnViewChanged()

        SetupButton(btnRefresh, SyncLabel, RoundedButtonStyle.Secondary,
                    "Import new payments from the Billing System (already imported ones are skipped)")
        btnRefresh.IconGlyph = Icons.Refresh
        btnRefresh.Interactive = False   ' status indicator, not a button: syncing is automatic
        btnRefresh.Spinning = True
        SetupButton(btnExport, "Export", RoundedButtonStyle.Secondary, "Export or print the list")
        btnExport.IconGlyph = Icons.Download
        btnExport.ShowChevron = True



        ThemedMenu.AddItem(mnuExport, "Export to Excel…", Icons.Download, Sub() RunExport(ExportFormat.Excel))
        ThemedMenu.AddItem(mnuExport, "Export to PDF…", Icons.Document, Sub() RunExport(ExportFormat.Pdf))
        ThemedMenu.AddSeparator(mnuExport)
        ThemedMenu.AddItem(mnuExport, "Print…", Icons.Print, Sub() RunPrint())
        AddHandler btnExport.Click, Sub(s, e) ThemedMenu.ShowBelow(mnuExport, btnExport)


        ntcNotice.Visible = False
        ntcNotice.Cursor = Cursors.Hand
        tips.SetToolTip(ntcNotice, "Click to dismiss")
        AddHandler ntcNotice.Click, Sub(s, e) HideNotice()

        pnlPage.Controls.AddRange(New Control() {swView, btnRefresh, btnExport, ntcNotice})
    End Sub

    Private Sub SetupButton(b As RoundedButton, text As String, style As RoundedButtonStyle, tip As String)
        b.Text = text
        b.ButtonStyle = style
        b.AccessibleName = text
        If Not String.IsNullOrEmpty(tip) Then tips.SetToolTip(b, tip)
    End Sub

    Private Sub BuildSummary()
        bandSummary.AddSegment("Revenue", Icons.Income, "Approved income for the dates (same as the dashboard's Revenue)")
        bandSummary.AddSegment("Outstanding", Icons.Document,
                               "Every open invoice, any date, approved or not (same as the dashboard's Receivables). Click to list them.",
                               clickable:=True)
        bandSummary.AddSegment("Payments", Icons.CheckList, "Approved payments that add to the total")
        bandSummary.AddSegment("Pending", Icons.Shield,
                               "Imported payments in these dates that are not in any total yet. Click to review them.",
                               clickable:=True)
        bandSummary.SetAll("—", "Loading…")
        AddHandler bandSummary.SegmentClicked,
            Sub(i)
                If i = SegOutstanding Then View = ListView.Outstanding
                If i = SegReview Then ShowUnverified()
            End Sub
        pnlPage.Controls.Add(bandSummary)

        stripTotals.Title = "Revenue totals"
        tips.SetToolTip(stripTotals, "Click a period to filter the list to it")
        AddHandler stripTotals.SegmentClicked, Sub(i) SetPreset(CType(i, DatePreset))
        pnlPage.Controls.Add(stripTotals)
    End Sub

    Private Sub BuildCard()
        card.BackColor = UiTheme.White
        card.Radius = UiTheme.RadiusTile
        UiHelper.SetDoubleBuffered(card)
        AddHandler card.Paint, AddressOf PaintCard

        ' One filter bar: search | dates (| from | to while Custom) | Filters (service, method, review in a panel).
        txtSearch.Borderless = True
        txtSearch.IconGlyph = Icons.Search
        txtSearch.PlaceholderText = SearchAll
        txtSearch.MaxLength = 100
        txtSearch.AccessibleName = "Search"
        AddHandler txtSearch.TextChanged,
            Sub(s, e)
                If _suppressFilterEvents Then Return
                searchTimer.Stop()
                searchTimer.Start()
            End Sub
        AddHandler txtSearch.KeyDown, AddressOf SearchKeyDown
        AddHandler searchTimer.Tick, Sub(s, e) Reload()   ' Reload stops the timer

        cboDate.Items = PresetNames
        cboDate.AccessibleName = "Dates"
        cboDate.IconGlyph = Icons.Calendar
        AddHandler cboDate.SelectedIndexChanged, Sub(s, e) OnPresetChanged()
        dtpFrom.AccessibleName = "From date"
        dtpTo.AccessibleName = "To date"
        AddHandler dtpFrom.ValuePicked, Sub(s, e) OnDatePicked(fromChanged:=True)
        AddHandler dtpTo.ValuePicked, Sub(s, e) OnDatePicked(fromChanged:=False)
        tips.SetToolTip(dtpFrom, "From")
        tips.SetToolTip(dtpTo, "To (inclusive)")

        cboService.Items = {AllServices}
        cboService.SelectedIndex = 0
        cboService.AccessibleName = "Service"
        cboService.IconGlyph = Icons.Tag
        cboMethod.Items = {AllMethods}
        cboMethod.SelectedIndex = 0
        cboMethod.AccessibleName = "Payment method"
        cboMethod.IconGlyph = Icons.Wallet
        cboReview.Items = ReviewNames
        cboReview.AccessibleName = "Review"
        cboReview.IconGlyph = Icons.Shield
        tips.SetToolTip(cboReview, "Pending and duplicate rows don't count in any total until they are approved")
        For Each c In New RoundedDropDown() {cboService, cboMethod, cboReview}
            c.HighlightActive = True
            AddHandler c.SelectedIndexChanged, Sub(s, e) OnFilterChanged()
        Next
        For Each f In New RoundedField() {cboDate, dtpFrom, dtpTo, cboService, cboMethod, cboReview}
            f.Borderless = True
        Next
        barFilters.AddSegment(txtSearch, 0)
        barFilters.AddSegment(cboDate, 200)
        barFilters.AddSegment(dtpFrom, 132)
        barFilters.AddSegment(dtpTo, 132)
        barFilters.AddSegment(btnFilters, btnFilters.PreferredWidth96())
        barFilters.SetSegmentVisible(dtpFrom, False)
        barFilters.SetSegmentVisible(dtpTo, False)
        btnFilters.AddFacet("Service", cboService)
        btnFilters.AddFacet("Payment method", cboMethod)
        btnFilters.AddFacet("Review", cboReview, "Pending and likely-duplicate records don't count in any total until they are approved.")
        btnFilters.ResetAction = AddressOf ResetFacets
        tips.SetToolTip(btnFilters, "Service, payment method and review")
        chipsActive.Bind(btnFilters)
        AddHandler btnFilters.ActiveChanged, Sub(s, e) ArrangeCard()
        For Each c In New RoundedDropDown() {cboService, cboMethod, cboReview}
            c.Visible = False   ' state only; chosen in the Filters panel
        Next
        SetupButton(btnClear, "Clear", RoundedButtonStyle.Ghost, "Clear search and filters (This month)")
        AddHandler btnClear.Click, Sub(s, e) ClearFilters()

        swStatus.Items = StatusNames
        swStatus.AccessibleName = "Payment status"
        tips.SetToolTip(swStatus, "Invoice payment status (With balance = partly paid or unpaid)")
        AddHandler swStatus.SelectedIndexChanged, Sub(s, e) OnFilterChanged()

        SetupButton(btnDetails, "Details", RoundedButtonStyle.Secondary, "Full record (Enter or double-click)")
        btnDetails.IconGlyph = Icons.Document
        SetupButton(btnApprove, "Approve", RoundedButtonStyle.Primary, "Approve the selected records so they count in the totals")
        btnApprove.IconGlyph = Icons.CheckList
        SetupButton(btnReject, "Reject…", RoundedButtonStyle.Secondary, "Send the selected Pending records back with a reason; they don't count in any total")
        btnReject.IconGlyph = Icons.Clear
        btnApprove.Visible = _isAdmin
        btnReject.Visible = _isAdmin
        SetupButton(btnMore, "More", RoundedButtonStyle.Secondary,
                    "Invoice, history, flag as duplicate" & If(_isAdmin, ", resolve", "") & " (or right-click a row)")
        btnMore.IconGlyph = Icons.More
        btnMore.ShowChevron = True
        AddHandler btnDetails.Click, Sub(s, e) OpenDetails(DetailsTab)
        AddHandler btnApprove.Click, Sub(s, e) ApproveSelected()
        AddHandler btnReject.Click, Sub(s, e) RejectSelected()
        AddHandler btnMore.Click,
            Sub(s, e)
                _menuFromGrid = False
                ThemedMenu.ShowBelow(mnuActions, btnMore)
            End Sub
        BuildActionMenu()

        BuildGrid()
        BuildOutstandingGrid()
        card.Controls.AddRange(New Control() {swStatus, btnDetails, btnApprove, btnReject, btnMore, barFilters, btnClear, chipsActive, dgvRevenue, dgvOutstanding,
                                              cboService, cboMethod, cboReview})
        pnlPage.Controls.Add(card)
    End Sub


    ''' <summary>Every row action. The More button shows it without Details / Approve (they have buttons).</summary>
    Private Sub BuildActionMenu()
        mnuDetails = ThemedMenu.AddItem(mnuActions, "Details", Icons.Document, Sub() OpenDetails(DetailsTab))
        mnuApprove = ThemedMenu.AddItem(mnuActions, "Approve", Icons.CheckList, Sub() ApproveSelected())
        mnuReject = ThemedMenu.AddItem(mnuActions, "Reject…", Icons.Clear, Sub() RejectSelected())
        mnuApprove.Available = _isAdmin
        mnuReject.Available = _isAdmin
        ThemedMenu.AddSeparator(mnuActions)
        mnuInvoice = ThemedMenu.AddItem(mnuActions, "Invoice payments", Icons.Income, Sub() OpenDetails(RevenueDetailsTab.Invoice))
        mnuHistory = ThemedMenu.AddItem(mnuActions, "History", Icons.Journal, Sub() OpenDetails(RevenueDetailsTab.History))
        ThemedMenu.AddSeparator(mnuActions)
        mnuFlag = ThemedMenu.AddItem(mnuActions, "Flag as duplicate…", Icons.Warning, Sub() FlagOrUnflagSelected())
        ThemedMenu.AddSeparator(mnuActions)
        mnuResolve = ThemedMenu.AddItem(mnuActions, "Resolve duplicate…", Icons.Clear, Sub() ResolveSelected(), danger:=True)
        mnuResolve.Available = _isAdmin
        mnuInvoice.ToolTipText = "Every payment of this invoice"
        mnuHistory.ToolTipText = "Who imported, approved or flagged it, and when"
        mnuResolve.ToolTipText = "Administrator: remove a confirmed duplicate (soft delete, with a reason)"
        mnuActions.ShowItemToolTips = True
        AddHandler mnuActions.Opening,
            Sub(s, e)
                mnuDetails.Available = _menuFromGrid
                mnuApprove.Available = _menuFromGrid AndAlso _isAdmin
                mnuReject.Available = _menuFromGrid AndAlso _isAdmin
                mnuResolve.Available = _isAdmin
                ThemedMenu.TidySeparators(mnuActions)
            End Sub
    End Sub

    Private Sub BuildGrid()
        Dim g As ThemedGrid = dgvRevenue
        g.AccessibleName = "Income records"
        ' Minimum widths fit the header (with its sort-glyph space) or the longest fixed value ("₱99,999.00",
        ' "Partially Paid", "Likely duplicate") and add up to 1164: the grid's width at 1366 × 768 even with
        ' the page scroll bar showing. Fixed-content columns have weights near their minimums, so extra
        ' width (1920) goes to Customer and Service / Package. At 1366 Method and Paid give their room to the
        ' credit terms and due date (FitColumns): they are in the tooltips, the details and every export.
        g.AddColumn("colNo", "Transaction ID", 104, 122)
        g.AddColumn("colInvoice", "Invoice No.", 92, 96)
        g.AddColumn("colCustomer", "Customer", 240, 100)
        g.AddColumn("colService", "Service / Package", 300, 106)
        g.AddColumn("colDate", "Payment Date", 104, 118, GetType(Date), "MMM d, yyyy")
        g.AddColumn("colMethod", "Method", 98, 84)
        g.AddColumn("colTerms", "Terms", 80, 80)
        g.AddColumn("colDue", "Due Date", 112, 112, GetType(Date), "MMM d, yyyy")
        g.AddColumn("colTotal", "Total", 96, 98, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        g.AddColumn("colPaid", "Paid", 96, 98, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        g.AddColumn("colBalance", "Balance", 96, 98, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        g.AddColumn("colStatus", "Status", 104, 110)
        g.AddColumn("colReview", "Review", 116, 124)
        g.Columns("colTerms").ToolTipText = "Credit terms: n/30 = 30 days to pay from the invoice date"
        g.Columns("colDue").ToolTipText = "Invoice date + terms (red = overdue)"
        g.Columns("colTotal").ToolTipText = "Invoice total"
        g.Columns("colPaid").ToolTipText = "Paid on the invoice so far (flagged and resolved rows left out)"
        g.Columns("colBalance").ToolTipText = "Still owed on the invoice"
        g.Columns("colStatus").ToolTipText = "Invoice status from its current balance"
        AddHandler g.CellFormatting, AddressOf GridCellFormatting
        AddHandler g.CellPainting, AddressOf GridCellPainting
        HookGrid(g)
    End Sub

    ''' <summary>Both grids: selection, double-click / right-click / menu key.</summary>
    Private Sub HookGrid(g As ThemedGrid)
        g.MultiSelect = True
        AddHandler g.SelectionChanged, Sub(s, e) UpdateActions()
        AddHandler g.CellDoubleClick, Sub(s, e) If e.RowIndex >= 0 Then OpenDetails(DetailsTab)
        AddHandler g.Sorted, Sub(s, e) card.Invalidate()
        AddHandler g.CellMouseDown, AddressOf GridRightMouseDown
        AddHandler g.CellMouseClick,
            Sub(s, e)
                If e.Button = MouseButtons.Right AndAlso e.RowIndex >= 0 Then ShowRowMenu(Cursor.Position)
            End Sub
        AddHandler g.KeyDown,
            Sub(s, e)
                If e.KeyCode = Keys.Apps OrElse (e.KeyCode = Keys.F10 AndAlso e.Shift) Then
                    e.Handled = True
                    ShowRowMenuAtCurrentRow()
                End If
            End Sub
    End Sub

    ''' <summary>Outstanding: one row per unpaid or partly paid invoice. Invoice Date and Paid give way on a narrow window.</summary>
    Private Sub BuildOutstandingGrid()
        Dim g As ThemedGrid = dgvOutstanding
        g.AccessibleName = "Outstanding invoices"
        g.AddColumn("colInvoice", "Invoice No.", 92, 96)
        g.AddColumn("colCustomer", "Customer", 220, 120)
        g.AddColumn("colService", "Service / Package", 260, 130)
        g.AddColumn("colInvoiceDate", "Invoice Date", 104, 112, GetType(Date), "MMM d, yyyy")
        g.AddColumn("colTerms", "Terms", 80, 80)
        g.AddColumn("colDue", "Due Date", 104, 112, GetType(Date), "MMM d, yyyy")
        g.AddColumn("colDays", "Days Overdue", 100, 120, GetType(Integer), "#,##0", rightAlign:=True)
        g.AddColumn("colTotal", "Total", 96, 98, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        g.AddColumn("colPaid", "Paid", 96, 98, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        g.AddColumn("colBalance", "Balance", 96, 98, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        g.AddColumn("colStatus", "Status", 104, 110)
        g.AddColumn("colReview", "Review", 96, 96)
        g.Columns("colTerms").ToolTipText = "Credit terms: n/30 = 30 days to pay from the invoice date"
        g.Columns("colDue").ToolTipText = "Invoice date + terms (red = overdue)"
        g.Columns("colDays").ToolTipText = "Days since the due date"
        g.Columns("colPaid").ToolTipText = "Paid so far, Pending payments included (rejected and flagged ones left out)"
        g.Columns("colBalance").ToolTipText = "Still to collect"
        g.Columns("colReview").ToolTipText = "Pending = a record of this invoice waits for the administrator"
        AddHandler g.CellFormatting, AddressOf OutstandingCellFormatting
        AddHandler g.CellPainting, AddressOf GridCellPainting
        AddHandler g.Sorted, Sub(s, e) card.Invalidate()
        HookGrid(g)
    End Sub

    Private Sub OutstandingCellFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 Then Return
        Dim inv As OutstandingInvoice = TryCast(dgvOutstanding.Rows(e.RowIndex).Tag, OutstandingInvoice)
        If inv Is Nothing Then Return
        If inv.PendingRecords > 0 Then e.CellStyle.BackColor = UiTheme.RowUnverified
        Dim name As String = dgvOutstanding.Columns(e.ColumnIndex).Name
        If name <> "colDue" AndAlso name <> "colDays" Then Return
        If e.Value Is Nothing OrElse IsDBNull(e.Value) Then
            e.Value = "—"
            e.FormattingApplied = True
        ElseIf inv.DaysOverdue.HasValue Then
            e.CellStyle.ForeColor = UiTheme.Danger
            e.CellStyle.SelectionForeColor = UiTheme.Danger
        End If
    End Sub

    ''' <summary>Right-click on a row that isn't selected selects only that row (like Explorer).</summary>
    Private Sub GridRightMouseDown(sender As Object, e As DataGridViewCellMouseEventArgs)
        If e.Button <> MouseButtons.Right OrElse e.RowIndex < 0 Then Return
        Dim row As DataGridViewRow = ActiveGrid.Rows(e.RowIndex)
        If row.Selected Then Return
        ActiveGrid.ClearSelection()
        ActiveGrid.CurrentCell = row.Cells(Math.Max(0, e.ColumnIndex))
        row.Selected = True
    End Sub

    Private Sub ShowRowMenu(screenPoint As Point)
        If SelectedRows().Count = 0 Then Return
        _menuFromGrid = True
        mnuActions.Show(screenPoint)
    End Sub

    Private Sub ShowRowMenuAtCurrentRow()
        Dim row As DataGridViewRow = ActiveGrid.CurrentRow
        If row Is Nothing Then Return
        Dim r As Rectangle = ActiveGrid.GetRowDisplayRectangle(row.Index, cutOverflow:=True)
        ShowRowMenu(ActiveGrid.PointToScreen(New Point(r.X + UiHelper.Dpi(24), r.Bottom)))
    End Sub

    Private Sub BuildBreakdowns()
        For i As Integer = 0 To BreakdownTitles.Length - 1
            Dim tile As New DashboardTile With {.Title = BreakdownTitles(i), .Visible = False}
            Dim bars As New RankingBars With {.Dock = DockStyle.Fill}
            Dim index As Integer = i
            AddHandler bars.ShownCountChanged, Sub(s, e) UpdateBreakdownNote(index)
            tile.Controls.Add(bars)
            breakdownTiles.Add(tile)
            breakdownBars.Add(bars)
            pnlPage.Controls.Add(tile)
        Next
    End Sub

    Private Sub ArrangeTabOrder()
        Dim order As Control() = {swView, btnRefresh, btnExport, bandSummary, stripTotals, card}
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
        Dim inCard As Control() = {swStatus, btnDetails, btnApprove, btnReject, btnMore, barFilters, btnClear, chipsActive, dgvRevenue, dgvOutstanding}
        For i As Integer = 0 To inCard.Length - 1
            inCard(i).TabIndex = i
        Next
        Dim inBar As Control() = {txtSearch, cboDate, dtpFrom, dtpTo, btnFilters}
        For i As Integer = 0 To inBar.Length - 1
            inBar(i).TabIndex = i
        Next
    End Sub

    ''' <summary>Sets the filters for where the screen was opened from (dashboard tile, row or quick action).</summary>
    Private Sub ApplyContext()
        Dim c As String = _context
        _suppressFilterEvents = True
        ' Outstanding is the default; links about records (a period's revenue, approvals, duplicates) need All transactions.
        If NavContexts.Is(c, NavContexts.ImportsToVerify) OrElse NavContexts.Is(c, NavContexts.LikelyDuplicates) OrElse
           NavContexts.Is(c, NavContexts.RevenueTile) Then View = ListView.AllTransactions
        If NavContexts.Is(c, NavContexts.ImportsToVerify) Then
            cboReview.SelectedIndex = CInt(RevenueReview.Pending)
            cboDate.SelectedIndex = CInt(DatePreset.AllDates)
            ShowNotice(MessageKind.Info, "Showing Pending imports from all dates. They don't count in any total yet. " &
                                         If(_isAdmin, "Check them, select them and press Approve or Reject.", "The administrator checks and approves them."))
        ElseIf NavContexts.Is(c, NavContexts.LikelyDuplicates) Then
            cboReview.SelectedIndex = CInt(RevenueReview.Duplicates)
            cboDate.SelectedIndex = CInt(DatePreset.AllDates)
            ShowNotice(MessageKind.Info, "Showing likely duplicates from all dates. Unflag a real payment so it can be approved" &
                                         If(_isAdmin, ", or Resolve a confirmed duplicate.", "; the administrator resolves confirmed duplicates."))
        ElseIf NavContexts.Is(c, NavContexts.RevenueTile) Then
            Dim p As DashboardPeriod? = NavContexts.PeriodOf(c)
            If p.HasValue Then cboDate.SelectedIndex = CInt(p.Value)   ' Today / Week / Month / Year line up with the presets
        ElseIf NavContexts.Is(c, NavContexts.RefreshFromBilling) Then
            _autoRefreshPending = True
            _autoRefreshAsked = True
        End If
        _suppressFilterEvents = False
    End Sub

#End Region

#Region "Layout"

    Private Shared Function Dpi(v As Integer) As Integer
        Return UiHelper.Dpi(v)
    End Function

    Private Shared Function HeaderHeight() As Integer
        Return UiTheme.FontCaption.Height + Dpi(6) + UiTheme.FontGreeting.Height + Dpi(4) + UiTheme.FontSmall.Height
    End Function

    Private Function NoticeHeight(contentWidth As Integer) As Integer
        Return If(ntcNotice.Visible, ntcNotice.PreferredHeightFor(Math.Max(Dpi(200), contentWidth)), 0)
    End Function

    ''' <summary>y where the card starts: header, notice and the summary row above it.</summary>
    Private Function CardTop(pageWidth As Integer) As Integer
        Dim cw As Integer = pageWidth - Dpi(PadX96) * 2
        Dim y As Integer = Dpi(TopPad96) + HeaderHeight() + Dpi(Gap96)
        If ntcNotice.Visible Then y += NoticeHeight(cw) + Dpi(Gap96)
        Return y + Dpi(SummaryHeight96) + Dpi(Gap96)
    End Function

    Private Shared Function BreakdownCardHeight() As Integer
        Return Dpi(CardPad96) + Dpi(FilterHeight96) + Dpi(10) + UiTheme.FontSmall.Height + Dpi(CardPad96)
    End Function

    Private Function PageMinHeight(pageWidth As Integer) As Integer
        Dim rest As Integer = If(ShowBreakdowns, BreakdownCardHeight() + Dpi(Gap96) + Dpi(TilesMinHeight96), Dpi(CardMinHeight96))
        Return CardTop(pageWidth) + rest + Dpi(BottomPad96)
    End Function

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

    ''' <summary>Fills the view, but never below the minimum size: below it the page scrolls.</summary>
    Private Sub LayoutPage()
        Dim minW As Integer = Dpi(MinContentWidth96)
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
        Dim x As Integer = Dpi(PadX96)
        Dim cw As Integer = w - x * 2
        Dim gap As Integer = Dpi(Gap96)
        Dim y As Integer = Dpi(TopPad96)

        ' Header, right to left and centred on the title block: close (icon), Export menu, the main action, view switch.
        Dim hh As Integer = HeaderHeight()
        Dim bh As Integer = Dpi(FieldHeight96)
        Dim by As Integer = y + (hh - bh) \ 2

        Dim right As Integer = x + cw
        For Each b In New RoundedButton() {btnExport, btnRefresh}
            Dim bw As Integer = b.PreferredWidth(Nothing)
            b.Bounds = New Rectangle(right - bw, by, bw, bh)
            right = b.Left - Dpi(8)
        Next
        Dim sw As Integer = Math.Max(swView.PreferredWidth(), Dpi(210))
        swView.Bounds = New Rectangle(right - Dpi(8) - sw, by, sw, bh)
        _headerTextRight = swView.Left - Dpi(16)
        y += hh + gap

        If ntcNotice.Visible Then
            ntcNotice.Bounds = New Rectangle(x, y, cw, NoticeHeight(cw))
            y += ntcNotice.Height + gap
        End If

        ' Summary: one band of figures, the period totals list on the right.
        Dim sh As Integer = Dpi(SummaryHeight96)
        Dim pw As Integer = Dpi(PeriodWidth96)
        bandSummary.Bounds = New Rectangle(x, y, cw - pw - gap, sh)
        stripTotals.Bounds = New Rectangle(x + cw - pw, y, pw, sh)
        y += sh + gap

        Dim tileGap As Integer = Dpi(UiTheme.TileGap)
        Dim bottom As Integer = h - Dpi(BottomPad96)
        If ShowBreakdowns Then
            card.Bounds = New Rectangle(x, y, cw, BreakdownCardHeight())
            y = card.Bottom + gap
            Dim tw As Integer = (cw - tileGap * 3) \ 4
            For i As Integer = 0 To breakdownTiles.Count - 1
                Dim left As Integer = x + i * (tw + tileGap)
                breakdownTiles(i).Bounds = New Rectangle(left, y, If(i = 3, x + cw - left, tw), Math.Max(Dpi(TilesMinHeight96), bottom - y))
            Next
        Else
            card.Bounds = New Rectangle(x, y, cw, Math.Max(Dpi(CardMinHeight96), bottom - y))
        End If
        ArrangeCard()
        pnlPage.Invalidate()
    End Sub

    Private ReadOnly Property FooterHeight As Integer
        Get
            Return UiTheme.FontSmall.Height
        End Get
    End Property

    ''' <summary>Right edge of the "n selected" text painted left of the action buttons.</summary>
    Private _selectionRight As Integer

    Private Sub ArrangeCard()
        Dim pad As Integer = Dpi(CardPad96)
        Dim inner As Integer = card.Width - pad * 2
        Dim records As Boolean = Not ShowBreakdowns
        Dim all As Boolean = View = ListView.AllTransactions
        swStatus.Visible = all
        dgvRevenue.Visible = all
        dgvOutstanding.Visible = ShowOutstanding
        btnDetails.Visible = records
        btnMore.Visible = records
        btnApprove.Visible = records AndAlso _isAdmin
        btnReject.Visible = records AndAlso _isAdmin
        Dim y As Integer = pad

        ' Row 1 (records): status tabs | n selected · Details · Approve · More
        If records Then
            Dim rh As Integer = Dpi(ToolbarHeight96)
            swStatus.Bounds = New Rectangle(pad, y, Math.Max(swStatus.PreferredWidth(), Dpi(380)), rh)
            Dim right As Integer = card.Width - pad
            For Each b In New RoundedButton() {btnMore, btnReject, btnApprove, btnDetails}
                If (b Is btnApprove OrElse b Is btnReject) AndAlso Not _isAdmin Then Continue For
                Dim bw As Integer = b.PreferredWidth(If(b Is btnApprove, "Approve (99)", Nothing))   ' Approve / Approve (12) keep one width
                b.Bounds = New Rectangle(right - bw, y, bw, rh)
                right = b.Left - Dpi(8)
            Next
            _selectionRight = right - Dpi(6)
            y += rh + Dpi(12)
        End If

        ' Row 2: the filter bar and Clear. In Breakdowns only the dates apply, so the bar shrinks to them.
        Dim fh As Integer = Dpi(FilterHeight96)
        Dim clearW As Integer = btnClear.PreferredWidth()
        Dim barW As Integer = inner - clearW - Dpi(8)
        If Not records Then barW = Math.Min(barW, barFilters.NaturalWidth())
        barFilters.Bounds = New Rectangle(pad, y, barW, fh)
        btnClear.Bounds = New Rectangle(barFilters.Right + Dpi(8), y + (fh - Dpi(ToolbarHeight96)) \ 2, clearW, Dpi(ToolbarHeight96))
        ' Row 3 (records, only while filters are in use): removable chips.
        chipsActive.Visible = all AndAlso chipsActive.HasChips
        Dim below As Integer = barFilters.Bottom
        If chipsActive.Visible Then
            chipsActive.Bounds = New Rectangle(pad, barFilters.Bottom + Dpi(10), inner, FilterChip.PreferredHeight())
            below = chipsActive.Bottom
        End If
        If records Then
            Dim gridTop As Integer = below + Dpi(14)
            Dim gridBottom As Integer = card.Height - pad - FooterHeight - Dpi(10)
            dgvRevenue.Bounds = New Rectangle(pad, gridTop, inner, Math.Max(Dpi(120), gridBottom - gridTop))
            dgvRevenue.FitColumns(New String() {}, "colMethod", "colPaid")
            dgvOutstanding.Bounds = dgvRevenue.Bounds
            dgvOutstanding.FitColumns(New String() {}, "colInvoiceDate", "colPaid")
        End If
        card.Invalidate()
    End Sub

    ''' <summary>Pickers only while Custom; the preset shows its range ("This month  Dec 1 – 4") otherwise.</summary>
    Private Sub UpdateDateSegment()
        Dim custom As Boolean = SelectedPreset = DatePreset.Custom AndAlso Not ShowOutstanding
        barFilters.SetSegmentVisible(dtpFrom, custom)
        barFilters.SetSegmentVisible(dtpTo, custom)
        cboDate.Note = If(custom OrElse SelectedPreset = DatePreset.AllDates OrElse _filter Is Nothing, "", RangeText())
        Dim w As Integer = cboDate.PreferredWidthFor(cboDate.SelectedItem, cboDate.Note)
        barFilters.SetSegmentWidth(cboDate, CInt(Math.Ceiling(w / UiHelper.DpiScale)))
        ArrangeCard()   ' in Breakdowns the bar is as wide as its segments
    End Sub

#End Region

#Region "Painting"

    Private Sub PaintHeader(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        Dim x As Integer = Dpi(PadX96)
        Dim y As Integer = Dpi(TopPad96)
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Dim caption As String = AppInfo.ProductName.ToUpperInvariant() &
                                If(_studioName.Length > 0, "  ·  " & _studioName.ToUpperInvariant(), "")
        UiHelper.DrawSpaced(g, caption, UiTheme.FontCaption, UiTheme.DarkGold, x, y, Dpi(1.8F))
        y += UiTheme.FontCaption.Height + Dpi(6)
        Dim textW As Integer = Math.Max(0, _headerTextRight - x)
        TextRenderer.DrawText(g, AppScreens.Title(AppScreen.Income), UiTheme.FontGreeting,
                              New Rectangle(x - Dpi(2), y, textW, UiTheme.FontGreeting.Height), UiTheme.TextPrimary, one)
        y += UiTheme.FontGreeting.Height + Dpi(4)
        TextRenderer.DrawText(g, Subline(), UiTheme.FontSmall, New Rectangle(x, y, textW, UiTheme.FontSmall.Height), UiTheme.TextMuted, one)
    End Sub

    Private Shared Function Dpi(v As Single) As Single
        Return UiHelper.Dpi(v)
    End Function

    Private Function Subline() As String
        Dim parts As New List(Of String)
        If _data IsNot Nothing Then
            parts.Add(If(_data.LastImportAt.HasValue,
                         "Last import " & _data.LastImportAt.Value.ToString("MMM d, yyyy h:mm tt", Formatters.Culture),
                         "Nothing imported yet"))
            parts.Add(If(_data.AccountingMethod = AccountingMethod.Accrual, "Accrual basis", "Cash basis"))
        End If
        If _refreshing Then
            parts.Add("Syncing with Billing…")
        ElseIf _loading Then
            parts.Add("Loading…")
        ElseIf _loadedAt.HasValue Then
            parts.Add("Updated " & _loadedAt.Value.ToString("h:mm tt", Formatters.Culture) & " · F5 to reload")
        End If
        Return String.Join("  ·  ", parts)
    End Function

    ''' <summary>Records: "n selected" by the actions and the counts footer. Breakdowns: what the tiles count.</summary>
    Private Sub PaintCard(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        Dim pad As Integer = Dpi(CardPad96)
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        If ShowBreakdowns Then
            Dim y As Integer = barFilters.Bottom + Dpi(10)
            Dim text As String = "Approved income only, " & RangeText() &
                                 ". Breakdowns follow the dates; search and the other filters apply to All transactions."
            TextRenderer.DrawText(g, text, UiTheme.FontSmall, New Rectangle(pad, y, card.Width - pad * 2, FooterHeight), UiTheme.TextMuted, one)
            Return
        End If
        Dim selected As Integer = ActiveGrid.SelectedRows.Count
        Dim left As Integer = swStatus.Right + Dpi(12)
        If ShowOutstanding Then
            Const heading As String = "Unpaid and partly paid invoices, soonest due first"
            TextRenderer.DrawText(g, heading, UiTheme.FontBodyBold, New Rectangle(pad, btnDetails.Top, Math.Max(0, _selectionRight - pad), btnDetails.Height),
                                  UiTheme.TextPrimary, one Or TextFormatFlags.VerticalCenter)
            left = pad + UiHelper.TextWidth(g, heading, UiTheme.FontBodyBold) + Dpi(12)
        End If
        If selected > 1 Then
            Dim text As String = Formatters.Count(selected, "row", "rows") & " selected"
            TextRenderer.DrawText(g, text, UiTheme.FontLabel, New Rectangle(left, btnDetails.Top, Math.Max(0, _selectionRight - left), btnDetails.Height),
                                  UiTheme.Navy, one Or TextFormatFlags.VerticalCenter Or TextFormatFlags.Right)
        End If
        Dim fy As Integer = card.Height - pad - FooterHeight
        TextRenderer.DrawText(g, FooterText(), UiTheme.FontSmall, New Rectangle(pad, fy, card.Width - pad * 2, FooterHeight), UiTheme.TextMuted, one)
    End Sub

    Private Function FooterText() As String
        If _data Is Nothing Then Return If(_loading, "Loading…", "")
        If ShowOutstanding Then Return OutstandingFooter()
        Dim rows As List(Of RevenueRow) = _data.Rows
        If rows.Count = 0 Then Return "Showing 0 records, " & RangeText()   ' the grid itself says why
        Dim parts As New List(Of String) From {"Showing " & Formatters.Count(rows.Count, "record", "records") & ", " & RangeText()}
        Dim unverified As Integer = rows.Where(Function(r) r.IsPending).Count()
        Dim dups As Integer = rows.Where(Function(r) r.IsDuplicate AndAlso Not r.IsDeleted).Count()
        If unverified > 0 Then parts.Add(unverified.ToString("#,##0", Formatters.Culture) & " pending (not in totals)")
        Dim rejected As Integer = rows.Where(Function(r) r.IsRejected AndAlso Not r.IsDuplicate AndAlso Not r.IsDeleted).Count()
        If rejected > 0 Then parts.Add(rejected.ToString("#,##0", Formatters.Culture) & " rejected")
        If dups > 0 Then parts.Add(Formatters.Count(dups, "likely duplicate", "likely duplicates"))
        If _data.Truncated Then parts.Add($"only the newest {RevenueRepository.RowLimit:#,##0} are listed: narrow the filters")
        Return String.Join("  ·  ", parts)
    End Function

    ''' <summary>"7 invoices · ₱41,000.00 to collect · ₱4,500.00 overdue · 3 with Pending records".</summary>
    Private Function OutstandingFooter() As String
        Dim list As List(Of OutstandingInvoice) = _data.Outstanding
        Dim parts As New List(Of String) From {
            If(list.Count < _data.Summary.OpenInvoices, $"Showing {list.Count:#,##0} of {Formatters.Count(_data.Summary.OpenInvoices, "invoice", "invoices")}",
               Formatters.Count(list.Count, "invoice", "invoices")),
            Formatters.Peso(list.Sum(Function(i) i.Newest.InvoiceBalance)) & " to collect"}
        Dim overdue As Decimal = list.Where(Function(i) i.DaysOverdue.HasValue).Sum(Function(i) i.Newest.InvoiceBalance)
        If overdue > 0D Then parts.Add(Formatters.Peso(overdue) & " overdue")
        Dim pending As Integer = list.Where(Function(i) i.PendingRecords > 0).Count()
        If pending > 0 Then parts.Add(pending.ToString("#,##0", Formatters.Culture) & " with Pending records")
        Return String.Join("  ·  ", parts)
    End Function

    ''' <summary>Shown inside the empty grid: points at the date range when that is the only filter.</summary>
    Private Function EmptyGridText() As String
        Dim f As RevenueFilter = _filter
        If f Is Nothing Then Return ""
        Dim onlyDates As Boolean = String.IsNullOrWhiteSpace(f.Search) AndAlso String.IsNullOrEmpty(f.ServiceName) AndAlso
                                   String.IsNullOrEmpty(f.MethodName) AndAlso f.Status = RevenueStatusFilter.All AndAlso
                                   f.Review = RevenueReview.All
        If onlyDates AndAlso f.FromDate > RevenueRepository.AllDatesFrom Then
            Return $"No income records for {RangeText()}. Choose a wider date range, such as This year."
        End If
        Return "No records match these filters. Press Clear to start over."
    End Function

    ''' <summary>"Dec 1 – 4" / "all dates" for the last loaded filter.</summary>
    Private Function RangeText() As String
        If _filter Is Nothing Then Return ""
        If _filter.FromDate <= RevenueRepository.AllDatesFrom Then Return "all dates"
        Return Formatters.DateRange(_filter.FromDate, _filter.ToExclusive.AddDays(-1))
    End Function

#End Region

#Region "Grid painting"

    Private Function RowAt(index As Integer) As RevenueRow
        If index < 0 OrElse index >= dgvRevenue.Rows.Count Then Return Nothing
        Return TryCast(dgvRevenue.Rows(index).Tag, RevenueRow)
    End Function

    Private Sub GridCellFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        Dim r As RevenueRow = RowAt(e.RowIndex)
        If r Is Nothing Then Return
        If r.IsDeleted Then
            e.CellStyle.ForeColor = UiTheme.TextDisabled
        ElseIf r.IsDuplicate Then
            e.CellStyle.BackColor = UiTheme.RowDuplicate
        ElseIf r.IsRejected Then
            e.CellStyle.BackColor = UiTheme.RowDuplicate
        ElseIf Not r.IsVerified Then
            e.CellStyle.BackColor = UiTheme.RowUnverified
        End If
        Select Case dgvRevenue.Columns(e.ColumnIndex).Name
            Case "colDate"
                If e.Value Is Nothing OrElse IsDBNull(e.Value) Then
                    e.Value = "— not paid"
                    e.CellStyle.ForeColor = UiTheme.TextMuted
                    e.FormattingApplied = True
                End If
            Case "colMethod"
                If String.IsNullOrEmpty(TryCast(e.Value, String)) Then
                    e.Value = "—"
                    e.FormattingApplied = True
                End If
            Case "colDue"
                If e.Value Is Nothing OrElse IsDBNull(e.Value) Then
                    e.Value = "—"
                    e.FormattingApplied = True
                ElseIf r.IsOverdue Then
                    e.CellStyle.ForeColor = UiTheme.Danger
                    e.CellStyle.SelectionForeColor = UiTheme.Danger
                End If
            Case "colBalance"
                If r.InvoiceBalance <= 0D AndAlso Not r.IsDeleted Then e.CellStyle.ForeColor = UiTheme.TextMuted
        End Select
    End Sub

    Private Sub GridCellPainting(sender As Object, e As DataGridViewCellPaintingEventArgs)
        If e.RowIndex < 0 OrElse e.ColumnIndex < 0 Then Return
        Dim name As String = DirectCast(sender, DataGridView).Columns(e.ColumnIndex).Name
        If name <> "colStatus" AndAlso name <> "colReview" Then Return
        Dim text As String = Convert.ToString(e.Value)
        Dim colors As Tuple(Of Color, Color) = ThemedGrid.PillColors(text)
        ThemedGrid.PaintPillCell(e, text, colors.Item1, colors.Item2)
        e.Handled = True
    End Sub

#End Region

#Region "Loading"

    Protected Overrides Sub OnLoad(e As EventArgs)
        MyBase.OnLoad(e)
        refreshTimer.Start()
        Reload()
    End Sub

    ''' <summary>What one background load returns.</summary>
    Private NotInheritable Class LoadResult
        Public Settings As StudioSettings
        Public Filter As RevenueFilter
        Public Page As RevenuePageData
        Public Options As Tuple(Of List(Of String), List(Of String))
    End Class

    ''' <summary>[from, toExclusive) for a preset. Shared so it can run on the worker thread.</summary>
    Public Shared Function PresetRange(preset As DatePreset, today As Date, fiscalMonth As Integer, fiscalDay As Integer,
                                       customFrom As Date, customTo As Date) As Tuple(Of Date, Date)
        today = today.Date
        Select Case preset
            Case DatePreset.Today, DatePreset.Week, DatePreset.Month, DatePreset.Year
                Dim r As PeriodRange = PeriodRange.For(CType(CInt(preset), DashboardPeriod), today, fiscalMonth, fiscalDay)
                Return Tuple.Create(r.Start, r.EndExclusive)
            Case DatePreset.Last30Days
                Return Tuple.Create(today.AddDays(-29), today.AddDays(1))
            Case DatePreset.AllDates
                Return Tuple.Create(RevenueRepository.AllDatesFrom, RevenueRepository.AllDatesTo)
            Case Else
                Dim a As Date = customFrom.Date, b As Date = customTo.Date
                If b < a Then
                    Dim t As Date = a : a = b : b = t
                End If
                Return Tuple.Create(a, b.AddDays(1))
        End Select
    End Function

    ''' <summary>
    ''' Reloads cards, totals, grid and breakdowns for the current filters on a worker thread. A newer reload
    ''' makes older ones drop their results.
    ''' </summary>
    Public Async Sub Reload()
        If Not IsHandleCreated AndAlso Not Created Then Return
        searchTimer.Stop()
        _loadVersion += 1
        Dim version As Integer = _loadVersion
        _loading = True
        pnlPage.Invalidate()

        Dim preset As DatePreset = SelectedPreset
        Dim customFrom As Date = _customFrom, customTo As Date = _customTo
        Dim filter As New RevenueFilter With {
            .Search = txtSearch.Text.Trim(),
            .ServiceName = If(cboService.SelectedIndex > 0, cboService.SelectedItem, ""),
            .MethodName = If(cboMethod.SelectedIndex > 0, cboMethod.SelectedItem, ""),
            .Status = CType(Math.Max(0, swStatus.SelectedIndex), RevenueStatusFilter),
            .Review = CType(Math.Max(0, cboReview.SelectedIndex), RevenueReview)}
        Dim needOptions As Boolean = Not _optionsLoaded
        Dim today As Date = Date.Today
        Dim result As LoadResult = Nothing
        Dim failure As String = Nothing
        Try
            result = Await Task.Run(
                Function()
                    Dim s As StudioSettings = AuthService.GetSettingsOrDefaults()
                    s.Logo?.Dispose()
                    s.Logo = Nothing
                    Dim range As Tuple(Of Date, Date) = PresetRange(preset, today, s.FiscalYearStartMonth, s.FiscalYearStartDay, customFrom, customTo)
                    filter.FromDate = range.Item1
                    filter.ToExclusive = range.Item2
                    Dim res As New LoadResult With {.Settings = s, .Filter = filter}
                    If needOptions Then res.Options = RevenueRepository.LoadFilterOptions()
                    res.Page = RevenueRepository.LoadPage(filter, New RevenueRepository.PageOptions With {
                        .Method = FinancialService.Basis(s.AccountingMethod), .Today = today,
                        .FiscalStartMonth = s.FiscalYearStartMonth, .FiscalStartDay = s.FiscalYearStartDay})
                    Return res
                End Function)
        Catch ex As MySqlException
            AppLog.Error("Receivables screen load failed.", ex)
            failure = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Receivables screen load failed.", ex)
            failure = "The income records could not be loaded: " & ex.Message
        End Try
        If IsDisposed OrElse version <> _loadVersion Then Return

        _loading = False
        If failure Is Nothing Then
            _studioName = If(result.Settings.StudioName, "")
            _filter = result.Filter
            _data = result.Page
            _loadedAt = DateTime.Now
            If result.Options IsNot Nothing Then
                SetOptions(result.Options.Item1, result.Options.Item2)
                _optionsLoaded = True
            End If
            If ntcNotice.Visible AndAlso ntcNotice.Kind = MessageKind.Error Then HideNotice()
            ShowData()
        Else
            ShowNotice(MessageKind.Error, failure & "  Press F5 to try again.")
            ' Nothing loaded yet: the tiles must not keep saying "Loading…" under the error.
            If _data Is Nothing Then bandSummary.SetAll("—", "Not loaded")
        End If
        pnlPage.Invalidate()
        card.Invalidate()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)

        If _autoRefreshPending AndAlso failure Is Nothing Then
            _autoRefreshPending = False
            RunRefresh(manual:=_autoRefreshAsked)
            _autoRefreshAsked = False
        End If
    End Sub

    ''' <summary>Fills the Service and Method lists, keeping the current choice when it is still there.</summary>
    Private Sub SetOptions(services As List(Of String), methods As List(Of String))
        _suppressFilterEvents = True
        Dim keepService As String = cboService.SelectedItem
        Dim keepMethod As String = cboMethod.SelectedItem
        cboService.Items = {AllServices}.Concat(services).ToArray()
        cboMethod.Items = {AllMethods}.Concat(methods).ToArray()
        cboService.SelectedIndex = Math.Max(0, Array.IndexOf(cboService.Items, keepService))
        cboMethod.SelectedIndex = Math.Max(0, Array.IndexOf(cboMethod.Items, keepMethod))
        _suppressFilterEvents = False
    End Sub

    Private Sub ShowData()
        Dim d As RevenuePageData = _data
        Dim s As RevenueSummary = d.Summary
        Dim cash As Boolean = d.AccountingMethod <> AccountingMethod.Accrual

        ' The pickers show the range in use (empty for All dates); a custom range is remembered.
        If _filter.FromDate <= RevenueRepository.AllDatesFrom Then
            dtpFrom.SetDate(Date.Today, empty:=True)
            dtpTo.SetDate(Date.Today, empty:=True)
        Else
            dtpFrom.SetDate(_filter.FromDate)
            dtpTo.SetDate(_filter.ToExclusive.AddDays(-1))
            _customFrom = _filter.FromDate
            _customTo = _filter.ToExclusive.AddDays(-1)
        End If

        Dim unverified As Integer = s.UnverifiedInRange
        bandSummary.SetValues(SegRevenue, Formatters.Peso(s.TotalRevenue), "Approved", UiTheme.Success,
                              If(s.JournalAdjustments <> 0D, "incl. " & Formatters.Peso(s.JournalAdjustments) & " adj.", RangeText()))
        Dim openInvoices As String = Formatters.Count(s.OpenInvoices, "open invoice", "open invoices")
        If s.OverdueReceivables > 0D Then
            bandSummary.SetValues(SegOutstanding, Formatters.Peso(s.Outstanding), Formatters.Peso(s.OverdueReceivables) & " overdue", UiTheme.DarkGold, openInvoices)
        Else
            bandSummary.SetValues(SegOutstanding, Formatters.Peso(s.Outstanding), openInvoices, UiTheme.DarkGold, "all dates")
        End If
        bandSummary.SetValues(SegPayments, s.Transactions.ToString("#,##0", Formatters.Culture), "Approved", UiTheme.Success,
                              If(cash, "payments received", "invoices issued"))
        bandSummary.SetValues(SegReview, unverified.ToString("#,##0", Formatters.Culture),
                              If(unverified > 0, "Needs review", "All clear"),
                              If(unverified > 0, UiTheme.DarkGold, UiTheme.Success), "not in totals yet")

        stripTotals.SetItems(d.PeriodTotals, "Approved · " & If(cash, "cash basis", "accrual basis"))
        stripTotals.SelectedIndex = If(SelectedPreset <= DatePreset.Year, CInt(SelectedPreset), -1)
        UpdateDateSegment()

        FillGrid(d.Rows)
        FillOutstanding(d.Outstanding)
        Dim empty As String = "No approved income " & If(RangeText() = "all dates", "yet.", "in " & RangeText() & ".")
        For i As Integer = 0 To breakdownBars.Count - 1
            Dim index As Integer = i
            Dim b As RevenueBreakdown = d.Breakdowns.FirstOrDefault(Function(x) CInt(x.Dimension) = index)
            breakdownBars(i).SetItems(If(b?.Items, New List(Of ServiceRevenue)), empty)
            UpdateBreakdownNote(i)
        Next
        UpdateActions()
    End Sub

    ''' <summary>Outstanding keeps the query's order (soonest due first) until a column header is clicked.</summary>
    Private Sub FillOutstanding(invoices As List(Of OutstandingInvoice))
        Dim g As ThemedGrid = dgvOutstanding
        Dim keep As New HashSet(Of String)(SelectedInvoices().Select(Function(i) i.InvoiceNo))
        Dim sortColumn As DataGridViewColumn = g.SortedColumn
        Dim sortOrder As SortOrder = g.SortOrder
        g.EmptyText = If(_data.Summary.OpenInvoices = 0, "Nothing outstanding: every invoice is paid.", "No open invoice matches the search.")
        g.SuspendLayout()
        g.Rows.Clear()
        For Each inv In invoices
            Dim r As RevenueRow = inv.Newest
            Dim row As DataGridViewRow = DirectCast(g.RowTemplate.Clone(), DataGridViewRow)
            row.CreateCells(g, r.InvoiceNo, r.CustomerName, r.ServicePackage, r.InvoiceDate, CreditTerms.Text(r.TermsDays),
                            If(r.DueDate.HasValue, CObj(r.DueDate.Value), Nothing), If(inv.DaysOverdue.HasValue, CObj(inv.DaysOverdue.Value), Nothing),
                            r.InvoiceTotal, r.InvoicePaid, r.InvoiceBalance, r.Status, inv.ReviewText)
            row.Tag = inv
            row.Cells(9).ToolTipText = $"Total {Formatters.Peso(r.InvoiceTotal)} · paid {Formatters.Peso(r.InvoicePaid)} · invoice dated " &
                                       r.InvoiceDate.ToString("MMM d, yyyy", Formatters.Culture)
            If inv.PendingRecords > 0 Then
                row.Cells(11).ToolTipText = Formatters.Count(inv.PendingRecords, "record waits", "records wait") & " for approval: " &
                                            String.Join(", ", inv.Records.Where(Function(x) x.IsPending).Select(Function(x) x.TransactionNo).Take(5))
            End If
            g.Rows.Add(row)
        Next
        If sortColumn IsNot Nothing AndAlso sortOrder <> SortOrder.None Then
            g.Sort(sortColumn, If(sortOrder = SortOrder.Descending, ListSortDirection.Descending, ListSortDirection.Ascending))
        End If
        g.ClearSelection()
        For Each row As DataGridViewRow In g.Rows
            row.Selected = keep.Contains(DirectCast(row.Tag, OutstandingInvoice).InvoiceNo)
        Next
        If g.Rows.Count > 0 AndAlso g.SelectedRows.Count = 0 Then
            g.CurrentCell = g.Rows(0).Cells(0)
            g.Rows(0).Selected = True
        End If
        g.ResumeLayout()
    End Sub

    Private Sub FillGrid(rows As List(Of RevenueRow))
        Dim keep As New HashSet(Of Integer)(RecordsSelectedInList().Select(Function(r) r.Id))
        Dim currentId As Integer? = RowAt(If(dgvRevenue.CurrentRow?.Index, -1))?.Id
        Dim sortColumn As DataGridViewColumn = dgvRevenue.SortedColumn
        Dim sortOrder As SortOrder = dgvRevenue.SortOrder

        dgvRevenue.EmptyText = EmptyGridText()
        dgvRevenue.SuspendLayout()
        dgvRevenue.Rows.Clear()
        Dim list As New List(Of DataGridViewRow)(rows.Count)
        For Each r In rows
            Dim row As DataGridViewRow = DirectCast(dgvRevenue.RowTemplate.Clone(), DataGridViewRow)   ' keeps the row height
            row.CreateCells(dgvRevenue, r.TransactionNo, r.InvoiceNo, r.CustomerName, r.ServicePackage,
                            If(r.PaymentDate.HasValue, CObj(r.PaymentDate.Value), Nothing), r.MethodName,
                            CreditTerms.Text(r.TermsDays), If(r.DueDate.HasValue, CObj(r.DueDate.Value), Nothing),
                            r.InvoiceTotal, r.InvoicePaid, r.InvoiceBalance, r.Status, r.ReviewText)
            If r.IsOverdue Then row.Cells(6).ToolTipText = "Overdue: " & Formatters.Peso(r.InvoiceBalance) & " still owed"
            row.Cells(9).ToolTipText = $"Paid so far {Formatters.Peso(r.InvoicePaid)}" & If(r.MethodName.Length > 0, " · this payment by " & r.MethodName, "")
            If r.IsRejected Then row.Cells(12).ToolTipText = "Rejected: " & r.RejectionReason
            row.Tag = r
            If Not r.PaymentDate.HasValue Then
                row.Cells(4).ToolTipText = $"Nothing paid in this transaction (invoice dated {r.TransactionDate.ToString("MMM d, yyyy", Formatters.Culture)})"
            End If
            list.Add(row)
        Next
        dgvRevenue.Rows.AddRange(list.ToArray())
        If sortColumn IsNot Nothing AndAlso sortOrder <> SortOrder.None Then
            dgvRevenue.Sort(sortColumn, If(sortOrder = SortOrder.Descending, ListSortDirection.Descending, ListSortDirection.Ascending))
        End If
        dgvRevenue.ClearSelection()
        If keep.Count > 0 Then
            For Each row As DataGridViewRow In dgvRevenue.Rows
                Dim r As RevenueRow = TryCast(row.Tag, RevenueRow)
                If r IsNot Nothing AndAlso r.Id = currentId.GetValueOrDefault(-1) Then
                    dgvRevenue.CurrentCell = row.Cells(0)
                End If
            Next
            For Each row As DataGridViewRow In dgvRevenue.Rows
                Dim r As RevenueRow = TryCast(row.Tag, RevenueRow)
                row.Selected = r IsNot Nothing AndAlso keep.Contains(r.Id)
            Next
        ElseIf dgvRevenue.Rows.Count > 0 Then
            ' Setting CurrentCell to the cell it already is selects nothing, so select the row explicitly.
            dgvRevenue.CurrentCell = dgvRevenue.Rows(0).Cells(0)
            dgvRevenue.Rows(0).Selected = True
        End If
        dgvRevenue.ResumeLayout()
    End Sub

    Private Sub UpdateBreakdownNote(i As Integer)
        Dim bars As RankingBars = breakdownBars(i)
        Dim nouns As String() = BreakdownNouns(i)
        breakdownTiles(i).Note = If(bars.TotalCount = 0, "",
                                    If(bars.ShownCount < bars.TotalCount, $"Top {bars.ShownCount} of {bars.TotalCount}",
                                       Formatters.Count(bars.TotalCount, nouns(0), nouns(1))))
    End Sub

#End Region

#Region "Filters"

    Private Sub OnFilterChanged()
        If _suppressFilterEvents Then Return
        Reload()
    End Sub

    Private Sub OnPresetChanged()
        If _suppressFilterEvents Then Return
        If SelectedPreset = DatePreset.Custom AndAlso _filter IsNot Nothing AndAlso _filter.FromDate <= RevenueRepository.AllDatesFrom Then
            ' Custom picked while showing all dates: start from this month so far.
            _customFrom = New Date(Date.Today.Year, Date.Today.Month, 1)
            _customTo = Date.Today
        End If
        UpdateDateSegment()
        Reload()
    End Sub

    Private Sub SelectPreset(preset As DatePreset)
        If cboDate.SelectedIndex = CInt(preset) Then
            Reload()
        Else
            cboDate.SelectedIndex = CInt(preset)   ' raises OnPresetChanged → Reload
        End If
    End Sub

    ''' <summary>The user picked a From or To date: switch to Custom (the other end defaults to the same day).</summary>
    Private Sub OnDatePicked(fromChanged As Boolean)
        If fromChanged Then
            _customFrom = dtpFrom.Value
            If dtpTo.IsEmpty Then _customTo = Date.Today Else _customTo = dtpTo.Value
            If _customTo < _customFrom Then _customTo = _customFrom
        Else
            _customTo = dtpTo.Value
            If dtpFrom.IsEmpty Then _customFrom = _customTo Else _customFrom = dtpFrom.Value
            If _customFrom > _customTo Then _customFrom = _customTo
        End If
        _suppressFilterEvents = True
        cboDate.SelectedIndex = CInt(DatePreset.Custom)
        _suppressFilterEvents = False
        Reload()
    End Sub

    ''' <summary>Filters panel "Reset all" / "Clear filters": service, method and review back to All, one reload.</summary>
    Private Sub ResetFacets()
        _suppressFilterEvents = True
        cboService.SelectedIndex = 0
        cboMethod.SelectedIndex = 0
        cboReview.SelectedIndex = 0
        _suppressFilterEvents = False
        Reload()
    End Sub

    Private Sub ClearFilters()
        _suppressFilterEvents = True
        txtSearch.Clear()
        cboDate.SelectedIndex = CInt(DatePreset.Month)
        cboService.SelectedIndex = 0
        cboMethod.SelectedIndex = 0
        cboReview.SelectedIndex = 0
        swStatus.SelectedIndex = 0
        _suppressFilterEvents = False
        HideNotice()
        Reload()
    End Sub

    Private Sub SearchKeyDown(sender As Object, e As KeyEventArgs)
        Select Case e.KeyCode
            Case Keys.Enter
                e.SuppressKeyPress = True
                Reload()
            Case Keys.Escape
                If txtSearch.Text.Length > 0 Then
                    e.SuppressKeyPress = True
                    txtSearch.Clear()   ' TextChanged starts the timer → reload
                End If
        End Select
    End Sub

    Private Sub ShowUnverified()
        _suppressFilterEvents = True
        cboReview.SelectedIndex = CInt(RevenueReview.Pending)
        swStatus.SelectedIndex = 0
        View = ListView.AllTransactions
        _suppressFilterEvents = False
        PerformLayout()
        Reload()
    End Sub

    Private Sub OnViewChanged()
        Dim breakdowns As Boolean = ShowBreakdowns
        For Each t In breakdownTiles
            t.Visible = breakdowns
        Next
        ' Breakdowns follow the dates only; Outstanding lists every open invoice, so only the search applies to it.
        barFilters.SetSegmentVisible(txtSearch, Not breakdowns)
        barFilters.SetSegmentVisible(btnFilters, View = ListView.AllTransactions)
        barFilters.SetSegmentVisible(cboDate, Not ShowOutstanding)
        txtSearch.PlaceholderText = If(ShowOutstanding, SearchOutstanding, SearchAll)
        UpdateDateSegment()
        UpdateActions()
        PerformLayout()
        card.Invalidate()
    End Sub

#End Region

#Region "Notices"

    Private Sub ShowNotice(kind As MessageKind, message As String)
        ntcNotice.Width = Math.Max(Dpi(200), pnlPage.Width - Dpi(PadX96) * 2)
        ntcNotice.ShowMessage(kind, message)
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

    ''' <summary>The Export menu (Excel, PDF, Print); public for the render tool.</summary>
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

    Private Function ReadyToExport() As Boolean
        If _data IsNot Nothing AndAlso Not _loading Then Return True
        frmMessage.ShowInfo(FindForm(), "Export", "Wait until the list has finished loading, then try again.")
        Return False
    End Function

    Private Sub RunExport(format As ExportFormat)
        If Not ReadyToExport() Then Return
        ExportUi.Export(Me, BuildExportTable(), format, ExportFileName())
    End Sub

    Private Sub RunPrint()
        If Not ReadyToExport() Then Return
        ExportUi.Print(Me, BuildExportTable())
    End Sub

    ''' <summary>"Receivables_2026-12-01_to_2026-12-07", "Receivables_Breakdowns_…", "Receivables_Outstanding_2026-12-14" (as of today).</summary>
    Public Function ExportFileName() As String
        If ShowOutstanding Then Return ExportService.SafeFileName($"Receivables_Outstanding_{Date.Today:yyyy-MM-dd}")
        Dim prefix As String = If(ShowBreakdowns, "Receivables_Breakdowns", "Receivables")
        If _filter Is Nothing Then Return prefix
        Return ExportService.DefaultFileName(prefix, _filter.FromDate, _filter.ToExclusive)
    End Function

    ''' <summary>
    ''' What the screen shows, for ExportService. Records: the grid (status tab, filters, search, sort and
    ''' visible columns of the last load), rows marked like the grid, a totals row that counts each invoice
    ''' once, and the summary band's figures. Breakdowns: the four rankings for the dates.
    ''' </summary>
    Public Function BuildExportTable() As ExportTable
        If ShowOutstanding Then Return BuildOutstandingExport()
        Dim t As ExportTable
        If ShowBreakdowns Then
            t = BuildBreakdownExport()
        Else
            t = ExportService.FromGrid(dgvRevenue, AppScreens.Title(AppScreen.Income) & " — All transactions", "Receivables", AddressOf RowMark)
            Dim invoices As List(Of RevenueRow) = InvoicesForTotals(_data.Rows)
            t.SetTotal("Total", invoices.Sum(Function(r) r.InvoiceTotal))
            t.SetTotal("Paid", invoices.Sum(Function(r) r.InvoicePaid))
            t.SetTotal("Balance", invoices.Sum(Function(r) r.InvoiceBalance))
            t.TotalsLabel = $"Total: {Formatters.Count(t.Rows.Count, "row", "rows")}, {Formatters.Count(invoices.Count, "invoice", "invoices")} (each invoice once)"
            t.Legend = "Gold rows: pending, not in any total yet.  Red-tinted rows: likely duplicate or rejected.  Grey text: resolved.  " &
                       "Total, Paid and Balance are the invoice's figures; the totals row counts each invoice once and leaves resolved rows out."
        End If
        t.SourceTable = "revenue_transactions"
        AddFilterLines(t)
        Dim s As RevenueSummary = _data.Summary
        t.AddSummary("Revenue (approved)", Formatters.Peso(s.TotalRevenue) &
                     If(s.JournalAdjustments <> 0D, " (incl. " & Formatters.Peso(s.JournalAdjustments) & " journal adjustments)", ""))
        t.AddSummary("Outstanding (all open invoices, any date)",
                     Formatters.Peso(s.Outstanding) & ", " & Formatters.Count(s.OpenInvoices, "open invoice", "open invoices") &
                     If(s.OverdueReceivables > 0D, ", " & Formatters.Peso(s.OverdueReceivables) & " overdue", ""))
        t.AddSummary("Payments (approved)", s.Transactions.ToString("#,##0", Formatters.Culture) &
                     If(_data.AccountingMethod = AccountingMethod.Accrual, " invoices issued", " payments received"))
        t.AddSummary("Pending (not in totals yet)", s.UnverifiedInRange.ToString("#,##0", Formatters.Culture))
        t.AddSummary("Basis", If(_data.AccountingMethod = AccountingMethod.Accrual, "Accrual", "Cash"))
        Return t
    End Function

    ''' <summary>One row per invoice among the listed rows (resolved rows left out): the export's totals row.</summary>
    Public Shared Function InvoicesForTotals(rows As IEnumerable(Of RevenueRow)) As List(Of RevenueRow)
        Return rows.Where(Function(r) Not r.IsDeleted).GroupBy(Function(r) r.InvoiceNo).Select(Function(g) g.First()).ToList()
    End Function

    Private Function RowMark(row As DataGridViewRow) As ExportRowMark
        Dim r As RevenueRow = TryCast(row.Tag, RevenueRow)
        If r Is Nothing Then Return ExportRowMark.None
        If r.IsDeleted Then Return ExportRowMark.Inactive
        If r.IsDuplicate OrElse r.IsRejected Then Return ExportRowMark.Duplicate
        Return If(r.IsVerified, ExportRowMark.None, ExportRowMark.Unverified)
    End Function

    ''' <summary>Outstanding: the open invoices as listed (search and sort), with their total to collect.</summary>
    Private Function BuildOutstandingExport() As ExportTable
        Dim t As ExportTable = ExportService.FromGrid(dgvOutstanding, AppScreens.Title(AppScreen.Income) & " — Outstanding", "Receivables Outstanding",
            Function(row) If(DirectCast(row.Tag, OutstandingInvoice).PendingRecords > 0, ExportRowMark.Unverified, ExportRowMark.None))
        Dim list As List(Of OutstandingInvoice) = _data.Outstanding
        t.SourceTable = "revenue_transactions"
        t.SetTotal("Total", list.Sum(Function(i) i.Newest.InvoiceTotal))
        t.SetTotal("Paid", list.Sum(Function(i) i.Newest.InvoicePaid))
        t.SetTotal("Balance", list.Sum(Function(i) i.Newest.InvoiceBalance))
        t.TotalsLabel = "Total: " & Formatters.Count(list.Count, "invoice", "invoices")
        t.Legend = "One row per unpaid or partly paid invoice.  Gold rows: a record of the invoice is Pending.  Days Overdue counts from the due date."
        t.FilterLines.Add("As of " & Date.Today.ToString("MMM d, yyyy", Formatters.Culture) & ", every invoice date")
        If _filter.Search.Length > 0 Then t.FilterLines.Add($"Search: ""{_filter.Search}""")
        Dim sort As String = ExportService.SortText(dgvOutstanding)
        t.FilterLines.Add(If(sort.Length > 0, sort, "Sorted by Due Date, soonest first"))
        Dim s As RevenueSummary = _data.Summary
        t.AddSummary("Receivables (all open invoices)", Formatters.Peso(s.Outstanding) & ", " & Formatters.Count(s.OpenInvoices, "invoice", "invoices"))
        t.AddSummary("Overdue", Formatters.Peso(s.OverdueReceivables))
        Return t
    End Function

    Private Function BuildBreakdownExport() As ExportTable
        Dim t As New ExportTable With {.Title = AppScreens.Title(AppScreen.Income) & " — Breakdowns", .ScreenName = "Receivables Breakdowns"}
        t.Columns.Add(New ExportColumn("Breakdown", ExportColumnKind.Text, weight:=120))
        t.Columns.Add(New ExportColumn("Name", ExportColumnKind.Text, weight:=300))
        t.Columns.Add(New ExportColumn("Approved Revenue", ExportColumnKind.Amount, weight:=120))
        t.Columns.Add(New ExportColumn("Transactions", ExportColumnKind.Number, weight:=90) With {.Format = "#,##0"})
        For i As Integer = 0 To BreakdownTitles.Length - 1
            Dim index As Integer = i
            Dim b As RevenueBreakdown = _data.Breakdowns.FirstOrDefault(Function(x) CInt(x.Dimension) = index)
            If b Is Nothing Then Continue For
            For Each item In b.Items
                t.Rows.Add(New ExportRow With {.Values = New Object() {BreakdownTitles(i), item.Name, item.Amount, CDec(item.Transactions)}})
            Next
        Next
        t.Legend = "Approved income only. Each breakdown adds up to the same total, so the four are not summed together."
        Return t
    End Function

    Private Sub AddFilterLines(t As ExportTable)
        Dim f As RevenueFilter = _filter
        t.FilterLines.Add(ExportService.PeriodLine(f.FromDate, f.ToExclusive, PresetNames(CInt(SelectedPreset))))
        If ShowBreakdowns Then
            t.FilterLines.Add("View: Breakdowns (they follow the dates only)")
            Return
        End If
        t.FilterLines.Add("Payment status tab: " & StatusNames(CInt(f.Status)))
        Dim parts As New List(Of String)
        If f.ServiceName.Length > 0 Then parts.Add("Service = " & f.ServiceName)
        If f.MethodName.Length > 0 Then parts.Add("Payment method = " & f.MethodName)
        If f.Review <> RevenueReview.All Then parts.Add("Review = " & ReviewNames(CInt(f.Review)))
        t.FilterLines.Add("Filters: " & If(parts.Count = 0, "none", String.Join(" · ", parts)))
        If f.Search.Length > 0 Then t.FilterLines.Add("Search: """ & f.Search & """")
        Dim sort As String = ExportService.SortText(dgvRevenue)
        If sort.Length > 0 Then t.FilterLines.Add(sort)
        If _data.Truncated Then t.FilterLines.Add($"Only the newest {RevenueRepository.RowLimit:#,##0} records are listed (as on screen): narrow the filters for the rest.")
    End Sub

#End Region

#Region "Refresh from Billing"

    ''' <summary>
    ''' Imports new Billing payments (IntegrationService, off the UI thread), shows the result, reloads.
    ''' Fully automatic: runs when the screen opens and every 30 seconds after. The header's sync indicator
    ''' spins the whole time and can't be clicked. Only imports and problems show a notice, and the list only
    ''' reloads when something changed, so the selection and scroll position aren't lost every 30 seconds.
    ''' </summary>
    Public Async Sub RunRefresh(Optional manual As Boolean = False)
        If _refreshing Then Return
        _refreshing = True
        pnlPage.Invalidate()
        Dim result As BillingImportResult = Nothing
        Dim failure As String = Nothing
        Try
            result = Await Task.Run(Function() IntegrationService.RefreshFromBilling())
        Catch ex As MySqlException
            AppLog.Error("Refresh from Billing failed.", ex)
            failure = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Refresh from Billing failed.", ex)
            failure = "Refresh from Billing failed: " & ex.Message
        End Try
        If IsDisposed Then Return
        _refreshing = False
        tips.SetToolTip(btnRefresh, SyncTip(failure Is Nothing))

        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
        Else
            Dim text As String = "Billing sync: " & result.Summary & "."
            If result.Imported > 0 Then
                text &= " New records are Pending: they count in the totals once the administrator approves them."
            Else
                text &= " Nothing new to import."
            End If
            If result.Flagged > 0 Then text &= " Flagged rows look like a payment already imported: check them (Review: Duplicates)."
            If result.NewCustomers > 0 Then text &= " " & Formatters.Count(result.NewCustomers, "new customer", "new customers") & " added."
            If result.Errors.Count > 0 Then text &= " Problems: " & String.Join(" ", result.Errors.Take(3))
            Dim kind As MessageKind = If(result.Failed > 0 OrElse result.Errors.Count > 0, MessageKind.Warning,
                                         If(result.Imported > 0, MessageKind.Success, MessageKind.Info))
            If manual OrElse kind <> MessageKind.Info Then ShowNotice(kind, text)
        End If
        Dim changed As Boolean = manual OrElse (failure Is Nothing AndAlso
                                 (result.Imported > 0 OrElse result.Flagged > 0 OrElse result.Failed > 0))
        If changed Then Reload() Else pnlPage.Invalidate()
    End Sub

#End Region

#Region "Actions"

    ''' <summary>The records the actions work on. Outstanding: every record behind the selected invoices' balances.</summary>
    Private Function SelectedRows() As List(Of RevenueRow)
        If ShowOutstanding Then Return SelectedInvoices().SelectMany(Function(i) i.Records).OrderBy(Function(r) r.Id).ToList()
        Return RecordsSelectedInList()
    End Function

    Private Function RecordsSelectedInList() As List(Of RevenueRow)
        Return dgvRevenue.SelectedRows.Cast(Of DataGridViewRow)().
               Select(Function(row) TryCast(row.Tag, RevenueRow)).Where(Function(r) r IsNot Nothing).
               OrderBy(Function(r) r.Id).ToList()
    End Function

    Private Function SelectedInvoices() As List(Of OutstandingInvoice)
        Return dgvOutstanding.SelectedRows.Cast(Of DataGridViewRow)().
               Select(Function(row) TryCast(row.Tag, OutstandingInvoice)).Where(Function(i) i IsNot Nothing).ToList()
    End Function

    ''' <summary>The one selected row, or Nothing when none or several are selected. Outstanding: the invoice's newest record.</summary>
    Private Function SingleSelected() As RevenueRow
        If ShowOutstanding Then
            Dim invoices As List(Of OutstandingInvoice) = SelectedInvoices()
            Return If(invoices.Count = 1, invoices(0).Newest, Nothing)
        End If
        Dim rows As List(Of RevenueRow) = RecordsSelectedInList()
        Return If(rows.Count = 1, rows(0), Nothing)
    End Function

    ''' <summary>What Details opens: the record, or in Outstanding the invoice with its payments.</summary>
    Private ReadOnly Property DetailsTab As RevenueDetailsTab
        Get
            Return If(ShowOutstanding, RevenueDetailsTab.Invoice, RevenueDetailsTab.Details)
        End Get
    End Property

    Private Sub UpdateActions()
        Dim rows As List(Of RevenueRow) = SelectedRows()
        Dim one As RevenueRow = SingleSelected()
        ' An invoice can have several records: a flag is put on one of them, from All transactions.
        Dim oneRecord As Boolean = Not ShowOutstanding OrElse rows.Count = 1
        Dim idle As Boolean = Not _busy
        Dim oneIdle As Boolean = idle AndAlso one IsNot Nothing
        btnDetails.Enabled = oneIdle
        mnuDetails.Enabled = oneIdle
        mnuInvoice.Enabled = oneIdle
        mnuHistory.Enabled = oneIdle
        Dim approvable As Integer = rows.Where(Function(r) r.CanApprove).Count()
        btnApprove.Enabled = idle AndAlso _isAdmin AndAlso approvable > 0
        btnApprove.Text = If(approvable > 1, $"Approve ({approvable})", "Approve")
        mnuApprove.Enabled = btnApprove.Enabled
        mnuApprove.Text = btnApprove.Text
        btnReject.Enabled = idle AndAlso _isAdmin AndAlso rows.Any(Function(r) r.IsPending)
        mnuReject.Enabled = btnReject.Enabled
        mnuFlag.Text = If(one IsNot Nothing AndAlso one.IsDuplicate, "Remove duplicate flag", "Flag as duplicate…")
        mnuFlag.Enabled = oneIdle AndAlso oneRecord AndAlso Not one.IsDeleted AndAlso (one.IsDuplicate OrElse one.CanFlag(_isAdmin))
        mnuFlag.ToolTipText = If(oneRecord, "", "This invoice has several records: flag the right one in All transactions")
        mnuResolve.Enabled = oneIdle AndAlso _isAdmin AndAlso one.IsDuplicate AndAlso Not one.IsDeleted
        btnMore.Enabled = oneIdle
        card.Invalidate()
    End Sub

    Private Sub OpenDetails(tab As RevenueDetailsTab)
        Dim r As RevenueRow = SingleSelected()
        If r Is Nothing Then Return
        frmRevenueDetails.ShowFor(FindForm(), r.Id, tab)
    End Sub

    Private Sub ApproveSelected()
        If Not AdminOnly("approve") Then Return
        Dim rows As List(Of RevenueRow) = SelectedRows().Where(Function(r) r.CanApprove).ToList()
        If rows.Count = 0 Then Return
        Dim what As String = If(rows.Count = 1, rows(0).TransactionNo & " (" & Formatters.Peso(rows(0).AmountPaid) & ")",
                                Formatters.Count(rows.Count, "record", "records") & " (" & Formatters.Peso(rows.Sum(Function(r) r.AmountPaid)) & ")")
        If Not frmMessage.Confirm(FindForm(), "Approve income",
                                  $"Approve {what}? Approved records count in the revenue totals, the dashboard and Financial Reports. " &
                                  "Check them against the Billing System first.", "Approve", "Cancel") Then Return
        Dim ids As List(Of Integer) = rows.Select(Function(r) r.Id).ToList()
        RunAction("Approve income",
            Function()
                Dim res As RevenueActionResult = RevenueRepository.Approve(ids)
                If res.Done.Count = 0 Then Throw New RevenueActionException(String.Join(Environment.NewLine, res.Refused))
                Dim text As String = "Approved " & String.Join(", ", res.Done.Take(5)) &
                                     If(res.Done.Count > 5, $" and {res.Done.Count - 5} more", "") & ": they now count in the totals."
                If res.Refused.Count > 0 Then
                    Return Tuple.Create(MessageKind.Warning, text & " Not approved: " & String.Join(" ", res.Refused))
                End If
                Return Tuple.Create(MessageKind.Success, text)
            End Function)
    End Sub

    ''' <summary>Reject (administrator): asks for the reason once, for every selected Pending record.</summary>
    Private Sub RejectSelected()
        If Not AdminOnly("reject") Then Return
        Dim rows As List(Of RevenueRow) = SelectedRows().Where(Function(r) r.IsPending).ToList()
        If rows.Count = 0 Then Return
        Dim what As String = If(rows.Count = 1, rows(0).TransactionNo, Formatters.Count(rows.Count, "record", "records")) &
                             " (" & Formatters.Peso(rows.Sum(Function(r) r.AmountPaid)) & ")"
        Dim reason As String = frmTextPrompt.Ask(FindForm(), "Receivables · " & If(rows.Count = 1, rows(0).TransactionNo, "Reject"), "Reject",
                                                 $"{what} will not count in any total. It stays in the list with your reason. Correct it in the Billing System if it is wrong there.",
                                                 "Reason", "e.g. No such payment in the OR booklet", "Reject", required:=True, destructive:=True)
        If reason Is Nothing Then Return
        Dim ids As List(Of Integer) = rows.Select(Function(r) r.Id).ToList()
        RunAction("Reject income",
            Function()
                Dim res As RevenueActionResult = RevenueRepository.Reject(ids, reason)
                If res.Done.Count = 0 Then Throw New RevenueActionException(String.Join(Environment.NewLine, res.Refused))
                Dim text As String = "Rejected " & String.Join(", ", res.Done.Take(5)) &
                                     If(res.Done.Count > 5, $" and {res.Done.Count - 5} more", "") & " (see Review: Rejected)."
                If res.Refused.Count > 0 Then Return Tuple.Create(MessageKind.Warning, text & " Not rejected: " & String.Join(" ", res.Refused))
                Return Tuple.Create(MessageKind.Success, text)
            End Function)
    End Sub

    Private Sub FlagOrUnflagSelected()
        Dim r As RevenueRow = SingleSelected()
        If r Is Nothing OrElse r.IsDeleted Then Return
        If r.IsDuplicate Then
            If Not frmMessage.Confirm(FindForm(), "Unflag duplicate",
                                      $"Remove the duplicate flag from {r.TransactionNo}? It stays Pending until the administrator approves it.",
                                      "Unflag", "Cancel") Then Return
            Dim id As Integer = r.Id
            RunAction("Unflag duplicate",
                Function()
                    RevenueRepository.UnflagDuplicate(id)
                    Return Tuple.Create(MessageKind.Success, $"Unflagged {r.TransactionNo}. The administrator can approve it if it is a real payment.")
                End Function)
        Else
            Dim note As String = frmTextPrompt.Ask(FindForm(), "Receivables · " & r.TransactionNo, "Flag as likely duplicate",
                                                   $"{r.TransactionNo} ({r.InvoiceNo}, {Formatters.Peso(r.AmountPaid)}) leaves the totals until " &
                                                   "it is unflagged and approved, or the administrator resolves it.",
                                                   "Note", "e.g. Same payment entered twice in Billing", "Flag")
            If note Is Nothing Then Return
            Dim id As Integer = r.Id
            RunAction("Flag duplicate",
                Function()
                    RevenueRepository.FlagDuplicate(id, note)
                    Return Tuple.Create(MessageKind.Success, $"Flagged {r.TransactionNo} as a likely duplicate. It doesn't count in any total now.")
                End Function)
        End If
    End Sub

    Private Function AdminOnly(what As String) As Boolean
        If Session.IsAdmin Then Return True
        frmMessage.ShowWarning(FindForm(), "Administrators only", $"Only the administrator (owner) can {what} income records.")
        Return False
    End Function

    Private Sub ResolveSelected()
        ' Admin only: the button is hidden for Staff, and checked again here and in the repository.
        If Not Session.IsAdmin Then
            frmMessage.ShowWarning(FindForm(), "Administrators only", "Only the administrator (owner) can resolve duplicates.")
            Return
        End If
        Dim r As RevenueRow = SingleSelected()
        If r Is Nothing OrElse Not r.IsDuplicate OrElse r.IsDeleted Then Return
        Dim reason As String = frmTextPrompt.Ask(FindForm(), "Receivables · " & r.TransactionNo, "Resolve duplicate",
                                                 $"{r.TransactionNo} will be removed from the list (soft delete: kept in the database and the audit " &
                                                 "trail with your name and reason). Do this only when it really is the same payment twice.",
                                                 "Reason", "e.g. Same OR number as REV-000116", "Resolve", required:=True, destructive:=True)
        If reason Is Nothing Then Return
        Dim id As Integer = r.Id
        RunAction("Resolve duplicate",
            Function()
                RevenueRepository.ResolveDuplicate(id, reason)
                Return Tuple.Create(MessageKind.Success, $"Resolved {r.TransactionNo}: removed as a duplicate (see Review: Resolved).")
            End Function)
    End Sub

    ''' <summary>
    ''' Runs a repository action off the UI thread. A RevenueActionException (closed period, wrong state,
    ''' admin only) shows its message in a warning box; success shows in the notice bar. Then reloads.
    ''' </summary>
    Private Async Sub RunAction(title As String, work As Func(Of Tuple(Of MessageKind, String)))
        If _busy Then Return
        _busy = True
        UpdateActions()
        UseWaitCursor = True
        Dim outcome As Tuple(Of MessageKind, String) = Nothing
        Dim refused As String = Nothing
        Dim failure As String = Nothing
        Try
            outcome = Await Task.Run(work)
        Catch ex As RevenueActionException
            refused = ex.Message
        Catch ex As MySqlException
            AppLog.Error(title & " failed.", ex)
            failure = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error(title & " failed.", ex)
            failure = title & " failed: " & ex.Message
        End Try
        If IsDisposed Then Return
        _busy = False
        UseWaitCursor = False
        UpdateActions()
        If refused IsNot Nothing Then
            frmMessage.ShowWarning(FindForm(), title, refused)
        ElseIf failure IsNot Nothing Then
            frmMessage.ShowError(FindForm(), title, failure)
        Else
            ShowNotice(outcome.Item1, outcome.Item2)
        End If
        Reload()
    End Sub

#End Region

#Region "Auto-sync"

    ''' <summary>Imports new Billing payments in the background every 30 seconds while the screen is open.</summary>
    Private ReadOnly refreshTimer As New System.Windows.Forms.Timer() With {.Interval = 30000}
    Private Const SyncLabel As String = "Auto-syncing with Billing"

    Private Shared Function SyncTip(ok As Boolean) As String
        Return "New Billing payments are imported automatically every 30 seconds (already imported ones are skipped)." &
               Environment.NewLine & If(ok, "Last synced ", "Last attempt failed at ") & Date.Now.ToString("h:mm:ss tt", Formatters.Culture)
    End Function

    Private Sub RefreshTick(sender As Object, e As EventArgs)
        If IsDisposed OrElse _busy OrElse _loading OrElse _refreshing Then Return
        RunRefresh()
    End Sub

#End Region

    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        Select Case keyData
            Case Keys.F5
                Reload()
                Return True
            Case Keys.Control Or Keys.F
                If Not ShowBreakdowns Then
                    txtSearch.Focus()
                    txtSearch.SelectAll()
                End If
                Return True
            Case Keys.Enter
                If ActiveGrid.Focused AndAlso SingleSelected() IsNot Nothing Then
                    OpenDetails(DetailsTab)
                    Return True
                End If
        End Select
        Return MyBase.ProcessCmdKey(msg, keyData)
    End Function

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            searchTimer.Dispose()
            refreshTimer.Dispose()
            tips.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub

End Class
