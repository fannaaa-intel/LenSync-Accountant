Imports System.ComponentModel
Imports MySql.Data.MySqlClient

''' <summary>
''' Expense Monitoring, Phase 5. Purchases imported from the Inventory System (IntegrationService) and
''' operating expenses entered here. Page (top to bottom): header (caption, title, subline; Add Operating
''' Expense, auto-sync indicator, Journal Entries (admin), Export menu (Export, Print), Close icon), a
''' notice bar, the summary row (one band with the seven figures, the Daily / Weekly / Monthly / Annual list
''' beside it), then the records card: All / Inventory / Operating tabs with Details / Approve / More, one
''' filter bar (search, dates, category, method, payment status, review), the grid and its counts.
''' Actions: Details and Approve as buttons; Source (purchase record or receipt), History, Flag / Unflag for
''' everyone and Edit, Adjust, Delete for the administrator only (hidden for Staff AND re-checked by the
''' repository) in the More menu, which right-click on a row opens too.
''' Totals follow ReportRules (approved + posted journal lines), so they match the dashboard; Unpaid uses
''' v_supplier_payables like the dashboard's Payables tile. Loads off the UI thread.
''' </summary>
Public Class ucExpenses
    Inherits UserControl

    ''' <summary>Journal Entries was pressed (administrator).</summary>
    Public Event JournalRequested As EventHandler
    ''' <summary>Fixed Assets was pressed (administrators).</summary>
    Public Event FixedAssetsRequested As EventHandler
    Public Event DataLoaded As EventHandler

    ''' <summary>The views, in the order of the switch on the card. Payables opens on Outstanding (Phase 11.4).</summary>
    Public Enum ListView
        Outstanding
        AllTransactions
    End Enum

    Private Shared ReadOnly ViewNames As String() = {"Outstanding", "All transactions"}
    Private Shared ReadOnly PresetNames As String() =
        {"Today", "This week", "This month", "This year (fiscal)", "Last 30 days", "All dates", "Custom"}
    Private Shared ReadOnly StatusNames As String() = {"All statuses", "Paid", "Partial", "Unpaid", "With balance", "Payment to approve", "Payment rejected"}
    Private Shared ReadOnly ReviewNames As String() = {"All reviews", "Pending", "Approved", "Rejected", "Duplicates", "Deleted"}
    Private Shared ReadOnly SourceNames As String() = {"All expenses", "Inventory purchases", "Operating expenses"}
    Private Shared ReadOnly SourceLabels As String() = {"All", "Inventory", "Operating"}   ' on the switch; SourceNames in exports
    Private Const AllCategories As String = "All categories"
    Private Const AllMethods As String = "All methods"

    Private Const MinContentWidth96 As Integer = 1140
    Private Const PadX96 As Integer = 24
    Private Const TopPad96 As Integer = 18
    Private Const BottomPad96 As Integer = 18
    Private Const Gap96 As Integer = 16
    Private Const SummaryHeight96 As Integer = 136
    Private Const PeriodWidth96 As Integer = 290
    Private Const CardMinHeight96 As Integer = 340
    Private Const CardPad96 As Integer = 16
    Private Const FieldHeight96 As Integer = 40
    Private Const FilterHeight96 As Integer = 44
    Private Const ToolbarHeight96 As Integer = 38

    ' Segments of the summary band.
    Private Const SegTotal As Integer = 0
    Private Const SegPaid As Integer = 1
    Private Const SegPartial As Integer = 2
    Private Const SegUnpaid As Integer = 3
    Private Const SegTransactions As Integer = 4
    Private Const SegCategory As Integer = 5

    Private ReadOnly pnlPage As New Panel()
    Private _scroller As ContentScroller   ' slim themed bars instead of AutoScroll

    ' Header
    Private ReadOnly btnAdd As New RoundedButton()
    Private ReadOnly btnRefresh As New RoundedButton()
    Private ReadOnly btnJournal As New RoundedButton()   ' administrators only
    Private ReadOnly btnAssets As New RoundedButton()    ' administrators only
    Private ReadOnly btnExport As New RoundedButton()    ' opens mnuExport (Export, Print)

    Private ReadOnly mnuExport As ContextMenuStrip = ThemedMenu.Create()
    Private ReadOnly ntcNotice As New NoticeBar()

    ' Summary band and period totals
    Private ReadOnly bandSummary As New StatBand()
    Private ReadOnly stripTotals As New PeriodTotalsStrip()

    ' Records card: source tabs + actions, one filter bar, the grid.
    Private ReadOnly card As New RoundedPanel()
    Private ReadOnly swView As New SegmentedSwitch()
    Private ReadOnly swSource As New SegmentedSwitch()     ' All transactions only
    Private ReadOnly barFilters As New FilterBar()
    Private ReadOnly txtSearch As New RoundedTextBox()
    Private ReadOnly cboDate As New RoundedDropDown()
    Private ReadOnly dtpFrom As New RoundedDatePicker()
    Private ReadOnly dtpTo As New RoundedDatePicker()
    Private ReadOnly cboCategory As New RoundedDropDown()
    Private ReadOnly cboMethod As New RoundedDropDown()
    Private ReadOnly cboStatus As New RoundedDropDown()
    Private ReadOnly cboReview As New RoundedDropDown()
    Private ReadOnly btnClear As New RoundedButton()
    ' Category / method / status / review live in one Filters panel (chips); the drop-downs above only hold the choice.
    Private ReadOnly btnFilters As New FilterFacetsButton()
    Private ReadOnly chipsActive As New ActiveFilterChips()
    Private ReadOnly btnDetails As New RoundedButton()
    Private ReadOnly btnApprove As New RoundedButton()     ' administrators only
    Private ReadOnly btnReject As New RoundedButton()      ' administrators only
    Private ReadOnly btnMore As New RoundedButton()      ' opens mnuActions without Details / Approve
    Private ReadOnly dgvExpenses As New ThemedGrid()
    Private ReadOnly dgvOutstanding As New ThemedGrid()    ' Outstanding view: unpaid and partly paid bills

    ' Row actions: the More button and right-click on the grid.
    Private ReadOnly mnuActions As ContextMenuStrip = ThemedMenu.Create()
    Private mnuDetails As ToolStripMenuItem
    Private mnuApprove As ToolStripMenuItem              ' administrators only
    Private mnuReject As ToolStripMenuItem               ' administrators only
    Private mnuSource As ToolStripMenuItem
    Private mnuHistory As ToolStripMenuItem
    Private mnuFlag As ToolStripMenuItem
    Private mnuEdit As ToolStripMenuItem                 ' staff: only their own Pending / Rejected expense
    Private mnuAdjust As ToolStripMenuItem               ' administrators only
    Private mnuCapitalise As ToolStripMenuItem           ' administrators only
    Private mnuPay As ToolStripMenuItem
    Private mnuPayments As ToolStripMenuItem
    Private mnuDelete As ToolStripMenuItem               ' administrators only
    Private _menuFromGrid As Boolean
    Private _selectionRight As Integer

    Private ReadOnly tips As New ToolTip()
    Private ReadOnly searchTimer As New System.Windows.Forms.Timer() With {.Interval = 400}

    Private ReadOnly _isAdmin As Boolean
    Private ReadOnly _context As String
    Private _studioName As String
    Private _data As ExpensePageData
    Private _filter As ExpenseFilter
    Private _loadVersion As Integer
    Private _loading As Boolean
    Private _loadedAt As DateTime?
    Private _optionsLoaded As Boolean
    Private _refreshing As Boolean
    Private _busy As Boolean
    Private _autoRefreshPending As Boolean
    Private _autoRefreshAsked As Boolean   ' the pending refresh was asked for (dashboard link), so report the result
    Private _autoAddPending As Boolean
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
        Controls.Add(pnlPage)

        _suppressFilterEvents = True
        cboDate.SelectedIndex = CInt(ucRevenue.DatePreset.Month)
        cboStatus.SelectedIndex = 0
        cboReview.SelectedIndex = 0
        swSource.SelectedIndex = 0
        _suppressFilterEvents = False
        swView.SelectedIndex = 0
        ApplyContext()
        ApplySourceColumns()
        OnViewChanged()
        ArrangeTabOrder()
        AddHandler refreshTimer.Tick, AddressOf RefreshTick
        _autoRefreshPending = True   ' sync with Inventory as soon as the screen opens
        ResumeLayout(False)
    End Sub

#Region "Public members (shell, tests and render tool)"

    Public ReadOnly Property Data As ExpensePageData
        Get
            Return _data
        End Get
    End Property

    Public ReadOnly Property CurrentFilter As ExpenseFilter
        Get
            Return _filter
        End Get
    End Property

    Public ReadOnly Property IsLoading As Boolean
        Get
            Return _loading
        End Get
    End Property

    Public ReadOnly Property SelectedPreset As ucRevenue.DatePreset
        Get
            Return CType(Math.Max(0, cboDate.SelectedIndex), ucRevenue.DatePreset)
        End Get
    End Property

    ''' <summary>Switches the date filter to a preset and reloads. Outstanding has no dates, so it goes to All transactions.</summary>
    Public Sub SetPreset(preset As ucRevenue.DatePreset)
        View = ListView.AllTransactions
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
            Return If(ShowOutstanding, dgvOutstanding, dgvExpenses)
        End Get
    End Property

    ''' <summary>All / Inventory / Operating tab of All transactions (setting it shows that view).</summary>
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property SourceTab As ExpenseSource
        Get
            Return CType(Math.Max(0, swSource.SelectedIndex), ExpenseSource)
        End Get
        Set(value As ExpenseSource)
            View = ListView.AllTransactions
            swSource.SelectedIndex = CInt(value)
        End Set
    End Property

    ''' <summary>Selects the grid row of an expense (render tool), True when found.</summary>
    Public Function SelectRecord(transactionNo As String) As Boolean
        For Each row As DataGridViewRow In ActiveGrid.Rows
            Dim r As ExpenseRow = TryCast(row.Tag, ExpenseRow)
            If r IsNot Nothing AndAlso r.TransactionNo = transactionNo Then
                ActiveGrid.ClearSelection()
                ActiveGrid.CurrentCell = row.Cells(0)
                row.Selected = True
                Return True
            End If
        Next
        Return False
    End Function

#End Region

#Region "Build"

    Private Sub BuildHeader()
        SetupButton(btnAdd, "Add Operating Expense", RoundedButtonStyle.Primary,
                    "Record rent, utilities, salaries and other costs that aren't in the Inventory System (Ctrl+N)")
        btnAdd.IconGlyph = Icons.Add
        SetupButton(btnRefresh, SyncLabel, RoundedButtonStyle.Secondary,
                    "Import new purchases from the Inventory System (already imported ones are skipped)")
        btnRefresh.IconGlyph = Icons.Refresh
        btnRefresh.Interactive = False   ' status indicator, not a button: syncing is automatic
        btnRefresh.Spinning = True
        SetupButton(btnJournal, "Journal Entries", RoundedButtonStyle.Secondary, "Administrator: post, reverse or void adjustment entries")
        btnJournal.IconGlyph = Icons.Journal
        SetupButton(btnAssets, "Fixed Assets", RoundedButtonStyle.Secondary, "Administrator: capitalised equipment and monthly depreciation")
        btnAssets.IconGlyph = Icons.Equipment
        SetupButton(btnExport, "Export", RoundedButtonStyle.Secondary, "Export or print the list")
        btnExport.IconGlyph = Icons.Download
        btnExport.ShowChevron = True


        ThemedMenu.AddItem(mnuExport, "Export to Excel…", Icons.Download, Sub() RunExport(ExportFormat.Excel))
        ThemedMenu.AddItem(mnuExport, "Export to PDF…", Icons.Document, Sub() RunExport(ExportFormat.Pdf))
        ThemedMenu.AddSeparator(mnuExport)
        ThemedMenu.AddItem(mnuExport, "Print…", Icons.Print, Sub() RunPrint())
        AddHandler btnAdd.Click, Sub(s, e) AddExpense()
        AddHandler btnJournal.Click, Sub(s, e) OpenJournal()
        AddHandler btnAssets.Click, Sub(s, e) OpenFixedAssets()
        AddHandler btnExport.Click, Sub(s, e) ThemedMenu.ShowBelow(mnuExport, btnExport)

        btnJournal.Visible = _isAdmin
        btnAssets.Visible = _isAdmin

        ntcNotice.Visible = False
        ntcNotice.Cursor = Cursors.Hand
        tips.SetToolTip(ntcNotice, "Click to dismiss")
        AddHandler ntcNotice.Click, Sub(s, e) HideNotice()

        pnlPage.Controls.AddRange(New Control() {btnAdd, btnRefresh, btnJournal, btnAssets, btnExport, ntcNotice})
    End Sub

    Private Sub SetupButton(b As RoundedButton, text As String, style As RoundedButtonStyle, tip As String)
        b.Text = text
        b.ButtonStyle = style
        b.AccessibleName = text
        If Not String.IsNullOrEmpty(tip) Then tips.SetToolTip(b, tip)
    End Sub

    Private Sub BuildSummary()
        bandSummary.AddSegment("Total Expenses", Icons.Expenses,
                               "Approved expenses plus posted journal adjustments for the dates (same as the dashboard's Expenses)")
        bandSummary.AddSegment("Paid", Icons.CheckList, "Approved, fully paid bills dated in the range (their full amount)")
        bandSummary.AddSegment("Partially Paid", Icons.Document, "Approved, partly paid bills dated in the range (full amount; still owed in the detail)")
        bandSummary.AddSegment("Payables", Icons.Bell,
                               "Everything still owed on approved bills, any date (same as the dashboard's Payables). Click to list the bills.",
                               clickable:=True, highlight:=True)
        bandSummary.AddSegment("Transactions", Icons.ArrowOut, "Approved expense transactions that add to the total, and the average expense per transaction")
        bandSummary.AddSegment("Top Category", Icons.Reports, "Category with the most expenses in the range (journal adjustments included)")
        bandSummary.SetAll("—", "Loading…")
        AddHandler bandSummary.SegmentClicked,
            Sub(i)
                If i = SegUnpaid Then View = ListView.Outstanding
            End Sub
        pnlPage.Controls.Add(bandSummary)

        stripTotals.Title = "Expense totals"
        tips.SetToolTip(stripTotals, "Click a period to filter the list to it")
        AddHandler stripTotals.SegmentClicked, Sub(i) SetPreset(CType(i, ucRevenue.DatePreset))
        pnlPage.Controls.Add(stripTotals)
    End Sub

    Private Sub BuildCard()
        card.BackColor = UiTheme.White
        card.Radius = UiTheme.RadiusTile
        UiHelper.SetDoubleBuffered(card)
        AddHandler card.Paint, AddressOf PaintCard

        swView.Items = ViewNames
        swView.AccessibleName = "View"
        tips.SetToolTip(swView, "Outstanding: unpaid and partly paid bills. All transactions: every expense, with all filters")
        AddHandler swView.SelectedIndexChanged, Sub(s, e) OnViewChanged()
        swSource.Items = SourceLabels
        swSource.AccessibleName = "Source"
        tips.SetToolTip(swSource, "Inventory purchases come from the Inventory System (corrected with Adjust); " &
                                  "operating expenses are entered here (Edit until approved, Adjust after)")
        AddHandler swSource.SelectedIndexChanged,
            Sub(s, e)
                ApplySourceColumns()
                OnFilterChanged()
            End Sub

        ' One filter bar: search | dates (| from | to while Custom) | category | method | status | review.
        txtSearch.Borderless = True
        txtSearch.IconGlyph = Icons.Search
        txtSearch.PlaceholderText = "Search supplier, transaction ID, reference or item"
        txtSearch.MaxLength = 100
        txtSearch.AccessibleName = "Search"
        AddHandler txtSearch.TextChanged,
            Sub(s, e)
                If _suppressFilterEvents Then Return
                searchTimer.Stop()
                searchTimer.Start()
            End Sub
        AddHandler txtSearch.KeyDown, AddressOf SearchKeyDown
        AddHandler searchTimer.Tick, Sub(s, e) Reload()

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

        cboCategory.Items = {AllCategories}
        cboCategory.SelectedIndex = 0
        cboCategory.AccessibleName = "Category"
        cboCategory.IconGlyph = Icons.Tag
        cboMethod.Items = {AllMethods}
        cboMethod.SelectedIndex = 0
        cboMethod.AccessibleName = "Payment method"
        cboMethod.IconGlyph = Icons.Wallet
        cboStatus.Items = StatusNames
        cboStatus.AccessibleName = "Payment status"
        cboStatus.IconGlyph = Icons.CheckList
        tips.SetToolTip(cboStatus, "Payment status (With balance = everything still owed: the Payables)")
        cboReview.Items = ReviewNames
        cboReview.AccessibleName = "Review"
        cboReview.IconGlyph = Icons.Shield
        tips.SetToolTip(cboReview, "Pending and duplicate rows don't count in any total until they are approved")
        For Each c In New RoundedDropDown() {cboCategory, cboMethod, cboStatus, cboReview}
            c.HighlightActive = True
            AddHandler c.SelectedIndexChanged, Sub(s, e) OnFilterChanged()
        Next
        For Each f In New RoundedField() {cboDate, dtpFrom, dtpTo, cboCategory, cboMethod, cboStatus, cboReview}
            f.Borderless = True
        Next
        barFilters.AddSegment(txtSearch, 0)
        barFilters.AddSegment(cboDate, 200)
        barFilters.AddSegment(dtpFrom, 124)
        barFilters.AddSegment(dtpTo, 124)
        barFilters.AddSegment(btnFilters, btnFilters.PreferredWidth96())
        barFilters.SetSegmentVisible(dtpFrom, False)
        barFilters.SetSegmentVisible(dtpTo, False)
        btnFilters.AddFacet("Category", cboCategory)
        btnFilters.AddFacet("Payment method", cboMethod)
        btnFilters.AddFacet("Payment status", cboStatus, "With balance = everything still owed (the Payables).")
        btnFilters.AddFacet("Review", cboReview, "Pending and likely-duplicate records don't count in any total until they are approved.")
        btnFilters.ResetAction = AddressOf ResetFacets
        tips.SetToolTip(btnFilters, "Category, payment method, payment status and review")
        chipsActive.Bind(btnFilters)
        AddHandler btnFilters.ActiveChanged, Sub(s, e) ArrangeCard()
        For Each c In New RoundedDropDown() {cboCategory, cboMethod, cboStatus, cboReview}
            c.Visible = False   ' state only; chosen in the Filters panel
        Next
        SetupButton(btnClear, "Clear", RoundedButtonStyle.Ghost, "Clear search and filters (This month)")
        AddHandler btnClear.Click, Sub(s, e) ClearFilters()

        SetupButton(btnDetails, "Details", RoundedButtonStyle.Secondary, "Full record (Enter or double-click)")
        btnDetails.IconGlyph = Icons.Document
        SetupButton(btnApprove, "Approve", RoundedButtonStyle.Primary, "Approve the selected records so they count in the totals")
        btnApprove.IconGlyph = Icons.CheckList
        SetupButton(btnReject, "Reject…", RoundedButtonStyle.Secondary, "Send the selected Pending records back with a reason; they don't count in any total")
        btnReject.IconGlyph = Icons.Clear
        btnApprove.Visible = _isAdmin
        btnReject.Visible = _isAdmin
        SetupButton(btnMore, "More", RoundedButtonStyle.Secondary,
                    "Source or receipt, history, flag as duplicate" & If(_isAdmin, ", edit, adjust, delete", ", edit your own") & " (or right-click a row)")
        btnMore.IconGlyph = Icons.More
        btnMore.ShowChevron = True
        AddHandler btnDetails.Click, Sub(s, e) OpenDetails(ExpenseDetailsTab.Details)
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
        card.Controls.AddRange(New Control() {swView, swSource, btnDetails, btnApprove, btnReject, btnMore, barFilters, btnClear, chipsActive, dgvExpenses, dgvOutstanding,
                                              cboCategory, cboMethod, cboStatus, cboReview})
        pnlPage.Controls.Add(card)
    End Sub


    ''' <summary>Every row action. The More button shows it without Details / Approve (they have buttons).</summary>
    Private Sub BuildActionMenu()
        mnuDetails = ThemedMenu.AddItem(mnuActions, "Details", Icons.Document, Sub() OpenDetails(ExpenseDetailsTab.Details))
        mnuApprove = ThemedMenu.AddItem(mnuActions, "Approve", Icons.CheckList, Sub() ApproveSelected())
        mnuReject = ThemedMenu.AddItem(mnuActions, "Reject…", Icons.Clear, Sub() RejectSelected())
        mnuApprove.Available = _isAdmin
        mnuReject.Available = _isAdmin
        ThemedMenu.AddSeparator(mnuActions)
        mnuSource = ThemedMenu.AddItem(mnuActions, "Inventory record", Icons.Copy, Sub() OpenDetails(ExpenseDetailsTab.Source))
        mnuHistory = ThemedMenu.AddItem(mnuActions, "History", Icons.Journal, Sub() OpenDetails(ExpenseDetailsTab.History))
        ThemedMenu.AddSeparator(mnuActions)
        mnuPay = ThemedMenu.AddItem(mnuActions, "Record payment…", Icons.Wallet, Sub() RecordPaymentSelected())
        mnuPayments = ThemedMenu.AddItem(mnuActions, "Payments", Icons.CheckList, Sub() OpenDetails(ExpenseDetailsTab.Payments))
        mnuPay.ToolTipText = "Record a payment against this bill (partial payments are fine)"
        mnuPayments.ToolTipText = If(_isAdmin, "Every payment of this bill: approve, reject or void them", "Every payment of this bill and its status")
        ThemedMenu.AddSeparator(mnuActions)
        mnuFlag = ThemedMenu.AddItem(mnuActions, "Flag as duplicate…", Icons.Warning, Sub() FlagOrUnflagSelected())
        ThemedMenu.AddSeparator(mnuActions)
        mnuEdit = ThemedMenu.AddItem(mnuActions, "Edit…", Icons.Document, Sub() EditSelected())
        mnuAdjust = ThemedMenu.AddItem(mnuActions, "Adjust…", Icons.Journal, Sub() AdjustSelected())
        mnuCapitalise = ThemedMenu.AddItem(mnuActions, "Capitalise as fixed asset…", Icons.Equipment, Sub() CapitaliseSelected())
        mnuDelete = ThemedMenu.AddItem(mnuActions, "Delete…", Icons.Clear, Sub() DeleteSelected(), danger:=True)
        For Each m In New ToolStripMenuItem() {mnuAdjust, mnuCapitalise, mnuDelete}
            m.Available = _isAdmin
        Next
        mnuHistory.ToolTipText = "Who added, approved, flagged or adjusted it, and when"
        mnuDelete.ToolTipText = "Administrator: remove a record that isn't in the books (soft delete, with a reason)"
        mnuActions.ShowItemToolTips = True
        AddHandler mnuActions.Opening,
            Sub(s, e)
                mnuDetails.Available = _menuFromGrid
                mnuApprove.Available = _menuFromGrid AndAlso _isAdmin
                mnuReject.Available = _menuFromGrid AndAlso _isAdmin
                For Each m In New ToolStripMenuItem() {mnuAdjust, mnuCapitalise, mnuDelete}
                    m.Available = _isAdmin
                Next
                ThemedMenu.TidySeparators(mnuActions)
            End Sub
    End Sub

    Private Sub BuildGrid()
        Dim g As ThemedGrid = dgvExpenses
        g.AccessibleName = "Expense records"
        ' Minimum widths fit the header (plus its sort arrow) or the longest fixed value ("₱99,999.00",
        ' "Partially Paid", "Likely duplicate"). Per tab they add up to at most 1164, the grid's width at
        ' 1366 × 768 even with the page scroll bar showing; spare width goes to supplier and description. When they
        ' don't fit, Method and one more give way (ApplySourceColumns); tooltips, details and exports keep them.
        g.AddColumn("colNo", "Transaction ID", 100, 122)
        g.AddColumn("colSource", "Source", 88, 96)
        g.AddColumn("colRef", "Reference", 92, 92)
        g.AddColumn("colSupplier", "Supplier / Payee", 210, 100)
        g.AddColumn("colItem", "Description", 260, 108)
        g.AddColumn("colCategory", "Category", 150, 100)
        g.AddColumn("colDate", "Date", 100, 112, GetType(Date), "MMM d, yyyy")
        g.AddColumn("colQty", "Qty × Price", 110, 104)
        g.AddColumn("colTerms", "Terms", 80, 80)
        g.AddColumn("colDue", "Due Date", 112, 112, GetType(Date), "MMM d, yyyy")
        g.AddColumn("colTotal", "Total", 96, 98, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        g.AddColumn("colMethod", "Method", 90, 84)
        g.AddColumn("colStatus", "Status", 104, 110)
        g.AddColumn("colReview", "Review", 116, 124)
        g.Columns("colDate").ToolTipText = "Purchase date (Inventory) or expense date (Operating)"
        g.Columns("colTerms").ToolTipText = "Credit terms: n/30 = 30 days to pay from the date of the bill"
        g.Columns("colDue").ToolTipText = "When it must be paid (red = overdue)"
        g.Columns("colTotal").ToolTipText = "Total amount of the bill"
        g.Columns("colStatus").ToolTipText = "Payment status (the cell tooltip shows what is still owed)"
        AddHandler g.CellFormatting, AddressOf GridCellFormatting
        AddHandler g.CellPainting, AddressOf GridCellPainting
        HookGrid(g)
    End Sub

    ''' <summary>Both grids: selection, double-click / right-click / menu key.</summary>
    Private Sub HookGrid(g As ThemedGrid)
        g.MultiSelect = True
        AddHandler g.SelectionChanged, Sub(s, e) UpdateActions()
        AddHandler g.CellDoubleClick, Sub(s, e) If e.RowIndex >= 0 Then OpenDetails(ExpenseDetailsTab.Details)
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

    ''' <summary>Outstanding: one row per unpaid or partly paid bill. Category, Date and Paid give way on a narrow window.</summary>
    Private Sub BuildOutstandingGrid()
        Dim g As ThemedGrid = dgvOutstanding
        g.AccessibleName = "Outstanding bills"
        g.AddColumn("colNo", "Transaction ID", 100, 122)
        g.AddColumn("colSupplier", "Paid To", 200, 110)
        g.AddColumn("colItem", "Description", 240, 112)
        g.AddColumn("colCategory", "Category", 150, 100)
        g.AddColumn("colDate", "Date", 100, 112, GetType(Date), "MMM d, yyyy")
        g.AddColumn("colTerms", "Terms", 80, 80)
        g.AddColumn("colDue", "Due Date", 104, 112, GetType(Date), "MMM d, yyyy")
        g.AddColumn("colDays", "Days Overdue", 100, 120, GetType(Integer), "#,##0", rightAlign:=True)
        g.AddColumn("colTotal", "Total", 96, 98, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        g.AddColumn("colPaid", "Paid", 96, 98, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        g.AddColumn("colBalance", "Balance", 96, 98, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        g.AddColumn("colStatus", "Status", 104, 110)
        g.AddColumn("colReview", "Review", 96, 96)
        g.Columns("colTerms").ToolTipText = "Credit terms: n/30 = 30 days to pay from the date of the bill"
        g.Columns("colDue").ToolTipText = "When it must be paid (red = overdue)"
        g.Columns("colDays").ToolTipText = "Days since the due date"
        g.Columns("colBalance").ToolTipText = "Still to pay. A Pending bill isn't in the Payables amount until it is approved"
        AddHandler g.CellFormatting, AddressOf OutstandingCellFormatting
        AddHandler g.CellPainting, AddressOf GridCellPainting
        HookGrid(g)
    End Sub

    Private Sub OutstandingCellFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 Then Return
        Dim r As ExpenseRow = TryCast(dgvOutstanding.Rows(e.RowIndex).Tag, ExpenseRow)
        If r Is Nothing Then Return
        If Not r.IsVerified Then e.CellStyle.BackColor = UiTheme.RowUnverified
        Select Case dgvOutstanding.Columns(e.ColumnIndex).Name
            Case "colSupplier"
                If String.IsNullOrEmpty(TryCast(e.Value, String)) Then
                    e.Value = "—"
                    e.FormattingApplied = True
                End If
            Case "colDue", "colDays"
                If e.Value Is Nothing OrElse IsDBNull(e.Value) Then
                    e.Value = "—"
                    e.FormattingApplied = True
                ElseIf r.DaysOverdue.HasValue Then
                    e.CellStyle.ForeColor = UiTheme.Danger
                    e.CellStyle.SelectionForeColor = UiTheme.Danger
                End If
        End Select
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

    ''' <summary>Columns and headers for the tab: All shows Source; Inventory shows Qty × Price. Every tab shows Terms and Due Date.</summary>
    Private Sub ApplySourceColumns()
        Dim tab As ExpenseSource = SourceTab
        Dim g As ThemedGrid = dgvExpenses
        Select Case tab
            Case ExpenseSource.Inventory
                g.Columns("colSupplier").HeaderText = "Supplier"
                g.Columns("colItem").HeaderText = "Item"
                g.Columns("colRef").HeaderText = "Purchase Ref."
                g.Columns("colSupplier").MinimumWidth = UiHelper.Dpi(100)
            Case ExpenseSource.Operating
                g.Columns("colSupplier").HeaderText = "Paid To"
                g.Columns("colItem").HeaderText = "Expense Name"
                g.Columns("colRef").HeaderText = "Receipt No."
                g.Columns("colSupplier").MinimumWidth = UiHelper.Dpi(100)
            Case Else
                g.Columns("colSupplier").HeaderText = "Paid To"
                g.Columns("colItem").HeaderText = "Description"
                g.Columns("colRef").HeaderText = "Reference"
                g.Columns("colSupplier").MinimumWidth = UiHelper.Dpi(100)
        End Select
        FitGridColumns()
    End Sub

    ''' <summary>Shows the tab's columns; on a narrow window Method gives way first, then Reference / Qty × Price.</summary>
    Private Sub FitGridColumns()
        Select Case SourceTab
            Case ExpenseSource.Inventory : dgvExpenses.FitColumns({"colSource"}, "colMethod", "colQty", "colRef")
            Case ExpenseSource.Operating : dgvExpenses.FitColumns({"colSource", "colQty"}, "colMethod", "colRef")
            Case Else : dgvExpenses.FitColumns({"colQty"}, "colMethod", "colRef")
        End Select
    End Sub

    Private Sub ArrangeTabOrder()
        Dim order As Control() = {btnAdd, btnRefresh, btnJournal, btnAssets, btnExport, bandSummary, stripTotals, card}
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
        Dim inCard As Control() = {swView, swSource, btnDetails, btnApprove, btnReject, btnMore, barFilters, btnClear, chipsActive, dgvExpenses, dgvOutstanding}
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
        ' Outstanding is the default; links about records (a period's expenses, approvals, rejections) need All transactions.
        If {NavContexts.ImportsToVerify, NavContexts.LikelyDuplicates, NavContexts.PaymentsToVerify, NavContexts.MyRejectedExpenses,
            NavContexts.MyRejectedPayments, NavContexts.ExpensesTile}.Any(Function(x) NavContexts.Is(c, x)) Then View = ListView.AllTransactions
        If NavContexts.Is(c, NavContexts.ImportsToVerify) Then
            cboReview.SelectedIndex = CInt(ExpenseReview.Pending)
            cboDate.SelectedIndex = CInt(ucRevenue.DatePreset.AllDates)
            ShowNotice(MessageKind.Info, "Showing Pending expenses from all dates. They don't count in any total yet. " &
                                         If(_isAdmin, "Check them, select them and press Approve or Reject.", "The administrator checks and approves them."))
        ElseIf NavContexts.Is(c, NavContexts.LikelyDuplicates) Then
            cboReview.SelectedIndex = CInt(ExpenseReview.Duplicates)
            cboDate.SelectedIndex = CInt(ucRevenue.DatePreset.AllDates)
            ShowNotice(MessageKind.Info, "Showing likely duplicates from all dates. Unflag a real purchase so it can be approved" &
                                         If(_isAdmin, ", or Delete a confirmed duplicate.", "; the administrator deletes confirmed duplicates."))
        ElseIf NavContexts.Is(c, NavContexts.PaymentsToVerify) Then
            cboStatus.SelectedIndex = CInt(ExpenseStatusFilter.PaymentToVerify)
            cboDate.SelectedIndex = CInt(ucRevenue.DatePreset.AllDates)
            ShowNotice(MessageKind.Info, "Showing bills with a Pending payment, from all dates. " &
                                         If(_isAdmin, "Open Payments (right-click), check each payment against its receipt and approve or reject it.",
                                            "The administrator checks and approves them."))
        ElseIf NavContexts.Is(c, NavContexts.MyRejectedExpenses) Then
            cboReview.SelectedIndex = CInt(ExpenseReview.Rejected)
            cboDate.SelectedIndex = CInt(ucRevenue.DatePreset.AllDates)
            ShowNotice(MessageKind.Info, "Showing rejected expenses from all dates. Open Details for the reason, then Edit your own expense to correct it: " &
                                         "it goes back to Pending.")
        ElseIf NavContexts.Is(c, NavContexts.MyRejectedPayments) Then
            cboStatus.SelectedIndex = CInt(ExpenseStatusFilter.PaymentRejected)
            cboDate.SelectedIndex = CInt(ucRevenue.DatePreset.AllDates)
            ShowNotice(MessageKind.Info, "Showing bills with a rejected payment, from all dates. Open Payments for the reason, then record the right payment.")
        ElseIf NavContexts.Is(c, NavContexts.ExpensesTile) Then
            Dim p As DashboardPeriod? = NavContexts.PeriodOf(c)
            If p.HasValue Then cboDate.SelectedIndex = CInt(p.Value)
        ElseIf NavContexts.Is(c, NavContexts.AddOperatingExpense) Then
            _autoAddPending = True
        ElseIf NavContexts.Is(c, NavContexts.RefreshFromInventory) Then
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

    Private Shared Function Dpi(v As Single) As Single
        Return UiHelper.Dpi(v)
    End Function

    Private Shared Function HeaderHeight() As Integer
        Return UiTheme.FontCaption.Height + Dpi(6) + UiTheme.FontGreeting.Height + Dpi(4) + UiTheme.FontSmall.Height
    End Function

    Private Function NoticeHeight(contentWidth As Integer) As Integer
        Return If(ntcNotice.Visible, ntcNotice.PreferredHeightFor(Math.Max(Dpi(200), contentWidth)), 0)
    End Function

    Private Function CardTop(pageWidth As Integer) As Integer
        Dim cw As Integer = pageWidth - Dpi(PadX96) * 2
        Dim y As Integer = Dpi(TopPad96) + HeaderHeight() + Dpi(Gap96)
        If ntcNotice.Visible Then y += NoticeHeight(cw) + Dpi(Gap96)
        Return y + Dpi(SummaryHeight96) + Dpi(Gap96)
    End Function

    Private Function PageMinHeight(pageWidth As Integer) As Integer
        Return CardTop(pageWidth) + Dpi(CardMinHeight96) + Dpi(BottomPad96)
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

        ' Header, right to left and centred on the title block: close (icon), Export menu, Journal Entries
        ' (admin), Refresh, then the main action.
        Dim hh As Integer = HeaderHeight()
        Dim bh As Integer = Dpi(FieldHeight96)

        Dim right As Integer = x + cw
        For Each b In New RoundedButton() {btnExport, btnAssets, btnJournal, btnRefresh, btnAdd}
            If (b Is btnJournal OrElse b Is btnAssets) AndAlso Not _isAdmin Then Continue For
            Dim bw As Integer = b.PreferredWidth(Nothing)
            b.Bounds = New Rectangle(right - bw, y, bw, bh)
            right = b.Left - Dpi(8)
        Next
        _headerTextRight = right - Dpi(8)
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

        Dim bottom As Integer = h - Dpi(BottomPad96)
        card.Bounds = New Rectangle(x, y, cw, Math.Max(Dpi(CardMinHeight96), bottom - y))
        ArrangeCard()
        pnlPage.Invalidate()
    End Sub

    Private ReadOnly Property FooterHeight As Integer
        Get
            Return UiTheme.FontSmall.Height
        End Get
    End Property

    Private Sub ArrangeCard()
        Dim pad As Integer = Dpi(CardPad96)
        Dim inner As Integer = card.Width - pad * 2

        ' Row 1: source tabs | n selected · Details · Approve · More
        Dim rh As Integer = Dpi(ToolbarHeight96)
        Dim y As Integer = pad
        Dim all As Boolean = Not ShowOutstanding
        swView.Bounds = New Rectangle(pad, y, Math.Max(swView.PreferredWidth(), Dpi(240)), rh)
        swSource.Bounds = New Rectangle(swView.Right + Dpi(12), y, Math.Max(swSource.PreferredWidth(), Dpi(240)), rh)
        swSource.Visible = all
        dgvExpenses.Visible = all
        dgvOutstanding.Visible = ShowOutstanding
        Dim right As Integer = card.Width - pad
        For Each b In New RoundedButton() {btnMore, btnReject, btnApprove, btnDetails}
            If (b Is btnApprove OrElse b Is btnReject) AndAlso Not _isAdmin Then Continue For
            Dim bw As Integer = b.PreferredWidth(If(b Is btnApprove, "Approve (99)", Nothing))   ' Approve / Approve (12) keep one width
            b.Bounds = New Rectangle(right - bw, y, bw, rh)
            right = b.Left - Dpi(8)
        Next
        _selectionRight = right - Dpi(6)
        y += rh + Dpi(12)

        ' Row 2: the filter bar and Clear.
        Dim fh As Integer = Dpi(FilterHeight96)
        Dim clearW As Integer = btnClear.PreferredWidth()
        barFilters.Bounds = New Rectangle(pad, y, inner - clearW - Dpi(8), fh)
        btnClear.Bounds = New Rectangle(barFilters.Right + Dpi(8), y + (fh - rh) \ 2, clearW, rh)

        ' Row 3 (only while filters are in use): removable chips.
        chipsActive.Visible = all AndAlso chipsActive.HasChips
        Dim below As Integer = barFilters.Bottom
        If chipsActive.Visible Then
            chipsActive.Bounds = New Rectangle(pad, barFilters.Bottom + Dpi(10), inner, FilterChip.PreferredHeight())
            below = chipsActive.Bottom
        End If
        Dim gridTop As Integer = below + Dpi(14)
        Dim gridBottom As Integer = card.Height - pad - FooterHeight - Dpi(10)
        dgvExpenses.Bounds = New Rectangle(pad, gridTop, inner, Math.Max(Dpi(120), gridBottom - gridTop))
        FitGridColumns()
        dgvOutstanding.Bounds = dgvExpenses.Bounds
        dgvOutstanding.FitColumns(New String() {}, "colCategory", "colDate", "colPaid")
        card.Invalidate()
    End Sub

    ''' <summary>Pickers only while Custom; the preset shows its range ("This month  Dec 1 – 4") otherwise.</summary>
    Private Sub UpdateDateSegment()
        Dim custom As Boolean = SelectedPreset = ucRevenue.DatePreset.Custom AndAlso Not ShowOutstanding
        barFilters.SetSegmentVisible(dtpFrom, custom)
        barFilters.SetSegmentVisible(dtpTo, custom)
        cboDate.Note = If(custom OrElse SelectedPreset = ucRevenue.DatePreset.AllDates OrElse _filter Is Nothing, "", RangeText())
        Dim w As Integer = cboDate.PreferredWidthFor(cboDate.SelectedItem, cboDate.Note)
        barFilters.SetSegmentWidth(cboDate, CInt(Math.Ceiling(w / UiHelper.DpiScale)))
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
        Dim textW As Integer = Math.Max(0, _headerTextRight - x)
        UiHelper.DrawSpaced(g, caption, UiTheme.FontCaption, UiTheme.DarkGold, x, y, Dpi(1.8F))
        y += UiTheme.FontCaption.Height + Dpi(6)
        TextRenderer.DrawText(g, AppScreens.Title(AppScreen.Expenses), UiTheme.FontGreeting,
                              New Rectangle(x - Dpi(2), y, textW, UiTheme.FontGreeting.Height), UiTheme.TextPrimary, one)
        y += UiTheme.FontGreeting.Height + Dpi(4)
        TextRenderer.DrawText(g, Subline(), UiTheme.FontSmall, New Rectangle(x, y, textW, UiTheme.FontSmall.Height), UiTheme.TextMuted, one)
    End Sub

    Private Function Subline() As String
        Dim parts As New List(Of String)
        If _data IsNot Nothing Then
            parts.Add(If(_data.LastImportAt.HasValue,
                         "Last import " & _data.LastImportAt.Value.ToString("MMM d, yyyy h:mm tt", Formatters.Culture),
                         "Nothing imported yet"))
            parts.Add(If(_data.AccountingMethod = AccountingMethod.Accrual, "Accrual basis", "Cash basis"))
        End If
        If _refreshing Then
            parts.Add("Syncing with Inventory…")
        ElseIf _loading Then
            parts.Add("Loading…")
        ElseIf _loadedAt.HasValue Then
            parts.Add("Updated " & _loadedAt.Value.ToString("h:mm tt", Formatters.Culture) & " · F5 to reload")
        End If
        Return String.Join("  ·  ", parts)
    End Function

    ''' <summary>"n selected" by the actions, and the counts footer.</summary>
    Private Sub PaintCard(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        Dim pad As Integer = Dpi(CardPad96)
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Dim selected As Integer = ActiveGrid.SelectedRows.Count
        If selected > 1 Then
            Dim text As String = Formatters.Count(selected, "row", "rows") & " selected"
            Dim left As Integer = If(ShowOutstanding, swView.Right, swSource.Right) + Dpi(12)
            TextRenderer.DrawText(g, text, UiTheme.FontLabel, New Rectangle(left, swSource.Top, Math.Max(0, _selectionRight - left), swSource.Height),
                                  UiTheme.Navy, one Or TextFormatFlags.VerticalCenter Or TextFormatFlags.Right)
        End If
        Dim fy As Integer = card.Height - pad - FooterHeight
        TextRenderer.DrawText(g, FooterText(), UiTheme.FontSmall, New Rectangle(pad, fy, card.Width - pad * 2, FooterHeight), UiTheme.TextMuted, one)
    End Sub

    Private Function FooterText() As String
        If _data Is Nothing Then Return If(_loading, "Loading…", "")
        If ShowOutstanding Then Return OutstandingFooter()
        Dim rows As List(Of ExpenseRow) = _data.Rows
        If rows.Count = 0 Then Return "Showing 0 records, " & RangeText()
        Dim parts As New List(Of String) From {"Showing " & Formatters.Count(rows.Count, "record", "records") & ", " & RangeText()}
        Dim unverified As Integer = rows.Where(Function(r) r.IsPending).Count()
        Dim dups As Integer = rows.Where(Function(r) r.IsDuplicate AndAlso Not r.IsDeleted).Count()
        Dim owed As Decimal = rows.Where(Function(r) Not r.IsDeleted AndAlso Not r.IsDuplicate AndAlso Not r.IsRejected).Sum(Function(r) r.Balance)
        If unverified > 0 Then parts.Add(unverified.ToString("#,##0", Formatters.Culture) & " pending (not in totals)")
        Dim rejected As Integer = rows.Where(Function(r) r.IsRejected AndAlso Not r.IsDuplicate AndAlso Not r.IsDeleted).Count()
        If rejected > 0 Then parts.Add(rejected.ToString("#,##0", Formatters.Culture) & " rejected")
        If dups > 0 Then parts.Add(Formatters.Count(dups, "likely duplicate", "likely duplicates"))
        If owed > 0D Then parts.Add(Formatters.Peso(owed) & " still owed on these")
        If _data.Truncated Then parts.Add($"only the newest {ExpenseRepository.RowLimit:#,##0} are listed: narrow the filters")
        Return String.Join("  ·  ", parts)
    End Function

    ''' <summary>"2 bills · ₱5,800.00 to pay · ₱2,350.00 overdue · 3 Pending (₱7,600.00, not in Payables yet)".</summary>
    Private Function OutstandingFooter() As String
        Dim approved As List(Of ExpenseRow) = _data.Outstanding.Where(Function(r) r.IsVerified).ToList()
        Dim pending As List(Of ExpenseRow) = _data.Outstanding.Where(Function(r) Not r.IsVerified).ToList()
        Dim parts As New List(Of String) From {
            If(approved.Count < _data.Summary.OpenBills, $"Showing {approved.Count:#,##0} of {Formatters.Count(_data.Summary.OpenBills, "bill", "bills")}",
               Formatters.Count(approved.Count, "bill", "bills")),
            Formatters.Peso(approved.Sum(Function(r) r.Balance)) & " to pay"}
        Dim overdue As Decimal = approved.Where(Function(r) r.DaysOverdue.HasValue).Sum(Function(r) r.Balance)
        If overdue > 0D Then parts.Add(Formatters.Peso(overdue) & " overdue")
        If pending.Count > 0 Then parts.Add($"{pending.Count:#,##0} Pending ({Formatters.Peso(pending.Sum(Function(r) r.OutstandingBalance))}, not in Payables yet)")
        Return String.Join("  ·  ", parts)
    End Function

    Private Function EmptyGridText() As String
        Dim f As ExpenseFilter = _filter
        If f Is Nothing Then Return ""
        Dim onlyDates As Boolean = String.IsNullOrWhiteSpace(f.Search) AndAlso String.IsNullOrEmpty(f.CategoryName) AndAlso
                                   String.IsNullOrEmpty(f.MethodName) AndAlso f.Status = ExpenseStatusFilter.All AndAlso
                                   f.Review = ExpenseReview.All
        If onlyDates AndAlso f.FromDate > RevenueRepository.AllDatesFrom Then
            Dim what As String = If(f.Source = ExpenseSource.Inventory, "Inventory purchases",
                                    If(f.Source = ExpenseSource.Operating, "operating expenses", "expense records"))
            Return $"No {what} for {RangeText()}. Choose a wider date range, such as This year."
        End If
        Return "No records match these filters. Press Clear to start over."
    End Function

    Private Function RangeText() As String
        If _filter Is Nothing Then Return ""
        If _filter.FromDate <= RevenueRepository.AllDatesFrom Then Return "all dates"
        Return Formatters.DateRange(_filter.FromDate, _filter.ToExclusive.AddDays(-1))
    End Function

#End Region

#Region "Grid painting"

    Private Function RowAt(index As Integer) As ExpenseRow
        If index < 0 OrElse index >= dgvExpenses.Rows.Count Then Return Nothing
        Return TryCast(dgvExpenses.Rows(index).Tag, ExpenseRow)
    End Function

    Private Sub GridCellFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        Dim r As ExpenseRow = RowAt(e.RowIndex)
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
        Select Case dgvExpenses.Columns(e.ColumnIndex).Name
            Case "colRef", "colMethod", "colSupplier"
                If String.IsNullOrEmpty(TryCast(e.Value, String)) Then
                    e.Value = "—"
                    e.FormattingApplied = True
                End If
            Case "colDue"
                If e.Value Is Nothing OrElse IsDBNull(e.Value) Then
                    e.Value = "—"
                    e.FormattingApplied = True
                ElseIf CreditTerms.IsOverdue(r.DueDate, r.Balance) AndAlso Not r.IsDeleted Then
                    e.CellStyle.ForeColor = UiTheme.Danger
                    e.CellStyle.SelectionForeColor = UiTheme.Danger
                End If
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

    Private NotInheritable Class LoadResult
        Public Settings As StudioSettings
        Public Filter As ExpenseFilter
        Public Page As ExpensePageData
        Public Options As Tuple(Of List(Of String), List(Of String))
    End Class

    Public Async Sub Reload()
        If Not IsHandleCreated AndAlso Not Created Then Return
        searchTimer.Stop()
        _loadVersion += 1
        Dim version As Integer = _loadVersion
        _loading = True
        pnlPage.Invalidate()

        Dim preset As ucRevenue.DatePreset = SelectedPreset
        Dim customFrom As Date = _customFrom, customTo As Date = _customTo
        Dim filter As New ExpenseFilter With {
            .Search = txtSearch.Text.Trim(),
            .CategoryName = If(cboCategory.SelectedIndex > 0, cboCategory.SelectedItem, ""),
            .MethodName = If(cboMethod.SelectedIndex > 0, cboMethod.SelectedItem, ""),
            .Status = CType(Math.Max(0, cboStatus.SelectedIndex), ExpenseStatusFilter),
            .Review = CType(Math.Max(0, cboReview.SelectedIndex), ExpenseReview),
            .Source = SourceTab}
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
                    Dim range As Tuple(Of Date, Date) = ucRevenue.PresetRange(preset, today, s.FiscalYearStartMonth, s.FiscalYearStartDay, customFrom, customTo)
                    filter.FromDate = range.Item1
                    filter.ToExclusive = range.Item2
                    Dim res As New LoadResult With {.Settings = s, .Filter = filter}
                    If needOptions Then res.Options = ExpenseRepository.LoadFilterOptions()
                    res.Page = ExpenseRepository.LoadPage(filter, New RevenueRepository.PageOptions With {
                        .Method = FinancialService.Basis(s.AccountingMethod), .Today = today,
                        .FiscalStartMonth = s.FiscalYearStartMonth, .FiscalStartDay = s.FiscalYearStartDay})
                    Return res
                End Function)
        Catch ex As MySqlException
            AppLog.Error("Payables screen load failed.", ex)
            failure = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Payables screen load failed.", ex)
            failure = "The expense records could not be loaded: " & ex.Message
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

        If failure Is Nothing Then
            If _autoAddPending Then
                _autoAddPending = False
                BeginInvoke(New Action(AddressOf AddExpense))
            End If
            If _autoRefreshPending Then
                _autoRefreshPending = False
                RunRefresh(manual:=_autoRefreshAsked)
                _autoRefreshAsked = False
            End If
        End If
    End Sub

    Private Sub SetOptions(categories As List(Of String), methods As List(Of String))
        _suppressFilterEvents = True
        Dim keepCategory As String = cboCategory.SelectedItem
        Dim keepMethod As String = cboMethod.SelectedItem
        cboCategory.Items = {AllCategories}.Concat(categories).ToArray()
        cboMethod.Items = {AllMethods}.Concat(methods).ToArray()
        cboCategory.SelectedIndex = Math.Max(0, Array.IndexOf(cboCategory.Items, keepCategory))
        cboMethod.SelectedIndex = Math.Max(0, Array.IndexOf(cboMethod.Items, keepMethod))
        _suppressFilterEvents = False
    End Sub

    Private Sub ShowData()
        Dim d As ExpensePageData = _data
        Dim s As ExpenseSummary = d.Summary
        Dim cash As Boolean = d.AccountingMethod <> AccountingMethod.Accrual

        If _filter.FromDate <= RevenueRepository.AllDatesFrom Then
            dtpFrom.SetDate(Date.Today, empty:=True)
            dtpTo.SetDate(Date.Today, empty:=True)
        Else
            dtpFrom.SetDate(_filter.FromDate)
            dtpTo.SetDate(_filter.ToExclusive.AddDays(-1))
            _customFrom = _filter.FromDate
            _customTo = _filter.ToExclusive.AddDays(-1)
        End If

        bandSummary.SetValues(SegTotal, Formatters.Peso(s.TotalExpenses), "Approved", UiTheme.Success,
                              If(s.JournalAdjustments <> 0D, "incl. " & Formatters.Peso(s.JournalAdjustments) & " adj.",
                                 If(s.UnverifiedInRange > 0, s.UnverifiedInRange.ToString("#,##0", Formatters.Culture) & " pending", RangeText())))
        bandSummary.SetValues(SegPaid, Formatters.Peso(s.PaidAmount), Formatters.Count(s.PaidCount, "bill", "bills"), UiTheme.Success)
        ' Money first: when the segment is narrow only the first part of the caption shows.
        Dim partialBills As String = Formatters.Count(s.PartialCount, "bill", "bills")
        If s.PartialOwed > 0D Then
            bandSummary.SetValues(SegPartial, Formatters.Peso(s.PartialAmount), Formatters.Peso(s.PartialOwed) & " owed", UiTheme.DarkGold, partialBills)
        Else
            bandSummary.SetValues(SegPartial, Formatters.Peso(s.PartialAmount), partialBills, UiTheme.DarkGold)
        End If
        Dim openBills As String = Formatters.Count(s.OpenBills, "open bill", "open bills")
        If s.OverduePayables > 0D Then
            bandSummary.SetValues(SegUnpaid, Formatters.Peso(s.Payables), Formatters.Peso(s.OverduePayables) & " overdue", UiTheme.DarkGold, openBills)
        Else
            bandSummary.SetValues(SegUnpaid, Formatters.Peso(s.Payables), openBills, UiTheme.DarkGold, "all dates")
        End If
        bandSummary.SetValues(SegTransactions, s.Transactions.ToString("#,##0", Formatters.Culture),
                              "avg " & Formatters.Peso(s.AveragePerTransaction), UiTheme.TextPrimary)
        If s.HighestCategory.Length > 0 Then
            bandSummary.SetValues(SegCategory, s.HighestCategory, Formatters.Peso(s.HighestCategoryAmount), UiTheme.Danger,
                                  "of " & s.CategoryCount.ToString("#,##0", Formatters.Culture))
        Else
            bandSummary.SetValues(SegCategory, "—", "Nothing approved", UiTheme.TextMuted)
        End If

        stripTotals.SetItems(d.PeriodTotals, "Approved · " & If(cash, "cash basis", "accrual basis"))
        stripTotals.SelectedIndex = If(SelectedPreset <= ucRevenue.DatePreset.Year, CInt(SelectedPreset), -1)
        UpdateDateSegment()

        FillGrid(d.Rows)
        FillOutstanding(d.Outstanding)
        UpdateActions()
    End Sub

    ''' <summary>Outstanding keeps the query's order (soonest due first) until a column header is clicked.</summary>
    Private Sub FillOutstanding(rows As List(Of ExpenseRow))
        Dim g As ThemedGrid = dgvOutstanding
        Dim keep As New HashSet(Of Integer)(SelectedIn(g).Select(Function(r) r.Id))
        Dim sortColumn As DataGridViewColumn = g.SortedColumn
        Dim sortOrder As SortOrder = g.SortOrder
        g.EmptyText = If(_filter.Search.Length = 0, "Nothing outstanding: every bill is paid.", "No unpaid bill matches the search.")
        g.SuspendLayout()
        g.Rows.Clear()
        For Each r In rows
            Dim row As DataGridViewRow = DirectCast(g.RowTemplate.Clone(), DataGridViewRow)
            row.CreateCells(g, r.TransactionNo, r.SupplierName, r.ExpenseName, r.CategoryName, r.ExpenseDate, CreditTerms.Text(r.TermsDays),
                            If(r.DueDate.HasValue, CObj(r.DueDate.Value), Nothing), If(r.DaysOverdue.HasValue, CObj(r.DaysOverdue.Value), Nothing),
                            r.TotalAmount, r.TotalAmount - r.OutstandingBalance, r.OutstandingBalance, r.StatusText, r.ReviewText)
            row.Tag = r
            row.Cells(10).ToolTipText = $"Total {Formatters.Peso(r.TotalAmount)} · paid {Formatters.Peso(r.TotalAmount - r.OutstandingBalance)}" &
                                        If(r.IsVerified, If(r.PendingAmount > 0D, $" · {Formatters.Peso(r.PendingAmount)} more waits for approval", ""),
                                           " · not in the Payables amount until it is approved")
            g.Rows.Add(row)
        Next
        If sortColumn IsNot Nothing AndAlso sortOrder <> SortOrder.None Then
            g.Sort(sortColumn, If(sortOrder = SortOrder.Descending, ListSortDirection.Descending, ListSortDirection.Ascending))
        End If
        g.ClearSelection()
        For Each row As DataGridViewRow In g.Rows
            row.Selected = keep.Contains(DirectCast(row.Tag, ExpenseRow).Id)
        Next
        If g.Rows.Count > 0 AndAlso g.SelectedRows.Count = 0 Then
            g.CurrentCell = g.Rows(0).Cells(0)
            g.Rows(0).Selected = True
        End If
        g.ResumeLayout()
    End Sub

    Private Sub FillGrid(rows As List(Of ExpenseRow))
        Dim keep As New HashSet(Of Integer)(SelectedIn(dgvExpenses).Select(Function(r) r.Id))
        Dim currentId As Integer? = RowAt(If(dgvExpenses.CurrentRow?.Index, -1))?.Id
        Dim sortColumn As DataGridViewColumn = dgvExpenses.SortedColumn
        Dim sortOrder As SortOrder = dgvExpenses.SortOrder

        dgvExpenses.EmptyText = EmptyGridText()
        dgvExpenses.SuspendLayout()
        dgvExpenses.Rows.Clear()
        Dim list As New List(Of DataGridViewRow)(rows.Count)
        For Each r In rows
            Dim row As DataGridViewRow = DirectCast(dgvExpenses.RowTemplate.Clone(), DataGridViewRow)   ' keeps the row height
            Dim qty As String = If(r.IsOperating, "—",
                                   r.Quantity.ToString("#,##0.##", Formatters.Culture) & " × " & Formatters.Peso(r.UnitPrice))
            row.CreateCells(dgvExpenses, r.TransactionNo, r.Source, r.ReferenceNo, r.SupplierName, r.ExpenseName, r.CategoryName,
                            r.ExpenseDate, qty, CreditTerms.Text(r.TermsDays), If(r.DueDate.HasValue, CObj(r.DueDate.Value), Nothing), r.TotalAmount, r.MethodName,
                            r.StatusText, r.ReviewText)
            row.Tag = r
            row.Cells(12).ToolTipText = $"Total {Formatters.Peso(r.TotalAmount)} · paid (approved) {Formatters.Peso(r.AmountPaid)}" &
                                        If(r.PendingAmount > 0D, $" · pending {Formatters.Peso(r.PendingAmount)}", "") &
                                        $" · still owed {Formatters.Peso(r.Balance)}" &
                                        If(r.DueDate.HasValue, " · due " & r.DueDate.Value.ToString("MMM d, yyyy", Formatters.Culture), "") &
                                        If(r.IsVerified, "", " · status as recorded: the bill isn't approved yet") &
                                        If(r.IsCapitalised, " · capitalised as " & r.AssetNo, "") &
                                        If(r.MethodName.Length > 0, " · " & r.MethodName, "")
            If r.PostedAdjustments > 0 OrElse r.DraftAdjustments > 0 Then
                row.Cells(13).ToolTipText = If(r.DraftAdjustments > 0, "An adjustment waits to be posted", "Adjusted by a posted journal entry")
            End If
            If r.IsRejected Then row.Cells(13).ToolTipText = "Rejected: " & r.RejectionReason
            list.Add(row)
        Next
        dgvExpenses.Rows.AddRange(list.ToArray())
        If sortColumn IsNot Nothing AndAlso sortOrder <> SortOrder.None AndAlso sortColumn.Visible Then
            dgvExpenses.Sort(sortColumn, If(sortOrder = SortOrder.Descending, ListSortDirection.Descending, ListSortDirection.Ascending))
        End If
        dgvExpenses.ClearSelection()
        If keep.Count > 0 Then
            For Each row As DataGridViewRow In dgvExpenses.Rows
                Dim r As ExpenseRow = TryCast(row.Tag, ExpenseRow)
                If r IsNot Nothing AndAlso r.Id = currentId.GetValueOrDefault(-1) Then dgvExpenses.CurrentCell = row.Cells(0)
            Next
            For Each row As DataGridViewRow In dgvExpenses.Rows
                Dim r As ExpenseRow = TryCast(row.Tag, ExpenseRow)
                row.Selected = r IsNot Nothing AndAlso keep.Contains(r.Id)
            Next
        ElseIf dgvExpenses.Rows.Count > 0 Then
            dgvExpenses.CurrentCell = dgvExpenses.Rows(0).Cells(0)
            dgvExpenses.Rows(0).Selected = True
        End If
        dgvExpenses.ResumeLayout()
    End Sub

#End Region

#Region "Filters"

    Private Sub OnFilterChanged()
        If _suppressFilterEvents Then Return
        Reload()
    End Sub

    Private Sub OnPresetChanged()
        If _suppressFilterEvents Then Return
        If SelectedPreset = ucRevenue.DatePreset.Custom AndAlso _filter IsNot Nothing AndAlso _filter.FromDate <= RevenueRepository.AllDatesFrom Then
            _customFrom = New Date(Date.Today.Year, Date.Today.Month, 1)
            _customTo = Date.Today
        End If
        UpdateDateSegment()
        Reload()
    End Sub

    Private Sub SelectPreset(preset As ucRevenue.DatePreset)
        If cboDate.SelectedIndex = CInt(preset) Then
            Reload()
        Else
            cboDate.SelectedIndex = CInt(preset)
        End If
    End Sub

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
        cboDate.SelectedIndex = CInt(ucRevenue.DatePreset.Custom)
        _suppressFilterEvents = False
        Reload()
    End Sub

    ''' <summary>Filters panel "Reset all" / "Clear filters": category, method, status and review back to All, one reload.</summary>
    Private Sub ResetFacets()
        _suppressFilterEvents = True
        cboCategory.SelectedIndex = 0
        cboMethod.SelectedIndex = 0
        cboStatus.SelectedIndex = 0
        cboReview.SelectedIndex = 0
        _suppressFilterEvents = False
        Reload()
    End Sub

    Private Sub ClearFilters()
        _suppressFilterEvents = True
        txtSearch.Clear()
        cboDate.SelectedIndex = CInt(ucRevenue.DatePreset.Month)
        cboCategory.SelectedIndex = 0
        cboMethod.SelectedIndex = 0
        cboReview.SelectedIndex = 0
        cboStatus.SelectedIndex = 0
        _suppressFilterEvents = False
        HideNotice()
        Reload()
    End Sub

    ''' <summary>Outstanding lists every unpaid bill, so only the search applies to it.</summary>
    Private Sub OnViewChanged()
        barFilters.SetSegmentVisible(cboDate, Not ShowOutstanding)
        barFilters.SetSegmentVisible(btnFilters, Not ShowOutstanding)
        UpdateDateSegment()
        UpdateActions()
        ArrangeCard()
    End Sub

    Private Sub SearchKeyDown(sender As Object, e As KeyEventArgs)
        Select Case e.KeyCode
            Case Keys.Enter
                e.SuppressKeyPress = True
                Reload()
            Case Keys.Escape
                If txtSearch.Text.Length > 0 Then
                    e.SuppressKeyPress = True
                    txtSearch.Clear()
                End If
        End Select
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

    ''' <summary>"Payables_2026-12-01_to_2026-12-07", "Payables_Operating_…", "Payables_Outstanding_2026-12-14" (as of today).</summary>
    Public Function ExportFileName() As String
        If ShowOutstanding Then Return ExportService.SafeFileName($"Payables_Outstanding_{Date.Today:yyyy-MM-dd}")
        Dim prefix As String = "Payables" & If(_filter Is Nothing OrElse _filter.Source = ExpenseSource.All, "", "_" & _filter.Source.ToString())
        If _filter Is Nothing Then Return prefix
        Return ExportService.DefaultFileName(prefix, _filter.FromDate, _filter.ToExclusive)
    End Function

    ''' <summary>
    ''' What the screen shows, for ExportService: the grid of the current tab (filters, search, sort and the
    ''' tab's visible columns), rows marked like the grid, a totals row (deleted rows left out) and the
    ''' summary band's figures.
    ''' </summary>
    Public Function BuildExportTable() As ExportTable
        If ShowOutstanding Then Return BuildOutstandingExport()
        Dim t As ExportTable = ExportService.FromGrid(dgvExpenses, AppScreens.Title(AppScreen.Expenses) & " — All transactions", "Payables", AddressOf RowMark)
        t.SourceTable = "expense_transactions"
        Dim counted As List(Of ExpenseRow) = _data.Rows.Where(Function(r) Not r.IsDeleted).ToList()
        t.SetTotal("Total", counted.Sum(Function(r) r.TotalAmount))
        t.TotalsLabel = $"Total: {Formatters.Count(t.Rows.Count, "row", "rows")}" &
                        If(counted.Count < _data.Rows.Count, " (deleted rows left out)", "")
        t.Legend = "Gold rows: pending, not in any total yet.  Red-tinted rows: likely duplicate or rejected.  Grey text: deleted."

        Dim f As ExpenseFilter = _filter
        t.FilterLines.Add(ExportService.PeriodLine(f.FromDate, f.ToExclusive, PresetNames(CInt(SelectedPreset))))
        t.FilterLines.Add("Tab: " & SourceNames(CInt(f.Source)))
        Dim parts As New List(Of String)
        If f.CategoryName.Length > 0 Then parts.Add("Category = " & f.CategoryName)
        If f.MethodName.Length > 0 Then parts.Add("Payment method = " & f.MethodName)
        If f.Status <> ExpenseStatusFilter.All Then parts.Add("Payment status = " & StatusNames(CInt(f.Status)))
        If f.Review <> ExpenseReview.All Then parts.Add("Review = " & ReviewNames(CInt(f.Review)))
        t.FilterLines.Add("Filters: " & If(parts.Count = 0, "none", String.Join(" · ", parts)))
        If f.Search.Length > 0 Then t.FilterLines.Add("Search: """ & f.Search & """")
        Dim sort As String = ExportService.SortText(dgvExpenses)
        If sort.Length > 0 Then t.FilterLines.Add(sort)
        If _data.Truncated Then t.FilterLines.Add($"Only the newest {ExpenseRepository.RowLimit:#,##0} records are listed (as on screen): narrow the filters for the rest.")

        Dim s As ExpenseSummary = _data.Summary
        t.AddSummary("Total Expenses (approved)", Formatters.Peso(s.TotalExpenses) &
                     If(s.JournalAdjustments <> 0D, " (incl. " & Formatters.Peso(s.JournalAdjustments) & " posted adjustments)", ""))
        t.AddSummary("Paid", Formatters.Peso(s.PaidAmount) & ", " & Formatters.Count(s.PaidCount, "bill", "bills"))
        t.AddSummary("Partially paid", Formatters.Peso(s.PartialAmount) & ", " & Formatters.Count(s.PartialCount, "bill", "bills") &
                     If(s.PartialOwed > 0D, ", " & Formatters.Peso(s.PartialOwed) & " owed", ""))
        t.AddSummary("Payables (all open bills, any date)", Formatters.Peso(s.Payables) & ", " & Formatters.Count(s.OpenBills, "open bill", "open bills") &
                     If(s.OverduePayables > 0D, ", " & Formatters.Peso(s.OverduePayables) & " overdue", ""))
        t.AddSummary("Transactions (approved)", s.Transactions.ToString("#,##0", Formatters.Culture) & ", average " & Formatters.Peso(s.AveragePerTransaction))
        t.AddSummary("Top category", If(s.HighestCategory.Length > 0, s.HighestCategory & ", " & Formatters.Peso(s.HighestCategoryAmount), "—"))
        t.AddSummary("Pending (not in totals yet)", s.UnverifiedInRange.ToString("#,##0", Formatters.Culture))
        t.AddSummary("Basis", If(_data.AccountingMethod = AccountingMethod.Accrual, "Accrual", "Cash"))
        Return t
    End Function

    ''' <summary>Outstanding: the unpaid bills as listed. The totals row adds up approved bills only, like the Payables amount.</summary>
    Private Function BuildOutstandingExport() As ExportTable
        Dim t As ExportTable = ExportService.FromGrid(dgvOutstanding, AppScreens.Title(AppScreen.Expenses) & " — Outstanding", "Payables Outstanding", AddressOf RowMark)
        Dim approved As List(Of ExpenseRow) = _data.Outstanding.Where(Function(r) r.IsVerified).ToList()
        t.SourceTable = "expense_transactions"
        t.SetTotal("Total", approved.Sum(Function(r) r.TotalAmount))
        t.SetTotal("Paid", approved.Sum(Function(r) r.AmountPaid))
        t.SetTotal("Balance", approved.Sum(Function(r) r.Balance))
        t.TotalsLabel = "Total: " & Formatters.Count(approved.Count, "approved bill", "approved bills")
        t.Legend = "Unpaid and partly paid bills.  Gold rows: Pending, not in the totals row or the Payables amount yet.  Days Overdue counts from the due date."
        t.FilterLines.Add("As of " & Date.Today.ToString("MMM d, yyyy", Formatters.Culture) & ", every bill date")
        If _filter.Search.Length > 0 Then t.FilterLines.Add($"Search: ""{_filter.Search}""")
        Dim sort As String = ExportService.SortText(dgvOutstanding)
        t.FilterLines.Add(If(sort.Length > 0, sort, "Sorted by Due Date, soonest first"))
        Dim s As ExpenseSummary = _data.Summary
        t.AddSummary("Payables (all approved open bills)", Formatters.Peso(s.Payables) & ", " & Formatters.Count(s.OpenBills, "bill", "bills"))
        t.AddSummary("Overdue", Formatters.Peso(s.OverduePayables))
        Return t
    End Function

    Private Function RowMark(row As DataGridViewRow) As ExportRowMark
        Dim r As ExpenseRow = TryCast(row.Tag, ExpenseRow)
        If r Is Nothing Then Return ExportRowMark.None
        If r.IsDeleted Then Return ExportRowMark.Inactive
        If r.IsDuplicate OrElse r.IsRejected Then Return ExportRowMark.Duplicate
        Return If(r.IsVerified, ExportRowMark.None, ExportRowMark.Unverified)
    End Function

#End Region

    Private Sub OpenJournal()
        ' Admin only: the button is hidden for Staff, and frmMain / the screen check again.
        If Not Session.IsAdmin Then Return
        RaiseEvent JournalRequested(Me, EventArgs.Empty)
    End Sub

    Private Sub OpenFixedAssets()
        If Not Session.IsAdmin Then Return
        RaiseEvent FixedAssetsRequested(Me, EventArgs.Empty)
    End Sub

#End Region

#Region "Refresh from Inventory"

    ''' <summary>
    ''' Imports new Inventory purchases (IntegrationService, off the UI thread), shows the result, reloads.
    ''' Fully automatic: runs when the screen opens and every 30 seconds after. The header's sync indicator
    ''' spins the whole time and can't be clicked. Only imports and problems show a notice, and the list only
    ''' reloads when something changed, so the selection and scroll position aren't lost every 30 seconds.
    ''' </summary>
    Public Async Sub RunRefresh(Optional manual As Boolean = False)
        If _refreshing Then Return
        _refreshing = True
        pnlPage.Invalidate()
        Dim result As InventoryImportResult = Nothing
        Dim failure As String = Nothing
        Try
            result = Await Task.Run(Function() IntegrationService.RefreshFromInventory())
        Catch ex As MySqlException
            AppLog.Error("Refresh from Inventory failed.", ex)
            failure = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Refresh from Inventory failed.", ex)
            failure = "Refresh from Inventory failed: " & ex.Message
        End Try
        If IsDisposed Then Return
        _refreshing = False
        tips.SetToolTip(btnRefresh, SyncTip(failure Is Nothing))

        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
        Else
            Dim text As String = "Inventory sync: " & result.Summary & "."
            If result.Imported > 0 Then
                text &= " New purchases are Pending: they count in the totals once the administrator approves them."
            Else
                text &= " Nothing new to import."
            End If
            If result.Flagged > 0 Then text &= " Flagged rows look like a purchase already imported: check them (Review: Duplicates)."
            If result.NewSuppliers > 0 Then text &= " " & Formatters.Count(result.NewSuppliers, "new supplier", "new suppliers") & " added."
            If result.UnknownCategories > 0 Then
                text &= " " & Formatters.Count(result.UnknownCategories, "purchase was", "purchases were") &
                        " filed under Other Operating Expenses (category not set up in Settings > Categories)."
            End If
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

    Private Function SelectedRows() As List(Of ExpenseRow)
        Return SelectedIn(ActiveGrid)
    End Function

    Private Shared Function SelectedIn(grid As ThemedGrid) As List(Of ExpenseRow)
        Return grid.SelectedRows.Cast(Of DataGridViewRow)().
               Select(Function(row) TryCast(row.Tag, ExpenseRow)).Where(Function(r) r IsNot Nothing).
               OrderBy(Function(r) r.Id).ToList()
    End Function

    Private Function SingleSelected() As ExpenseRow
        Dim rows As List(Of ExpenseRow) = SelectedRows()
        Return If(rows.Count = 1, rows(0), Nothing)
    End Function

    Private Sub UpdateActions()
        Dim rows As List(Of ExpenseRow) = SelectedRows()
        Dim one As ExpenseRow = If(rows.Count = 1, rows(0), Nothing)
        Dim idle As Boolean = Not _busy
        Dim oneIdle As Boolean = idle AndAlso one IsNot Nothing
        btnDetails.Enabled = oneIdle
        mnuDetails.Enabled = oneIdle
        mnuSource.Enabled = oneIdle
        mnuSource.Text = If(one IsNot Nothing AndAlso one.IsOperating, "Receipt", "Inventory record")
        mnuSource.ToolTipText = If(one IsNot Nothing AndAlso one.IsOperating, "The receipt attached to this operating expense",
                                   "The purchase record in the Inventory System")
        mnuHistory.Enabled = oneIdle
        Dim approvable As Integer = rows.Where(Function(r) r.CanApprove).Count()
        btnApprove.Enabled = idle AndAlso _isAdmin AndAlso approvable > 0
        btnApprove.Text = If(approvable > 1, $"Approve ({approvable})", "Approve")
        mnuApprove.Enabled = btnApprove.Enabled
        mnuApprove.Text = btnApprove.Text
        btnReject.Enabled = idle AndAlso _isAdmin AndAlso rows.Any(Function(r) r.IsPending)
        mnuReject.Enabled = btnReject.Enabled
        mnuFlag.Text = If(one IsNot Nothing AndAlso one.IsDuplicate, "Remove duplicate flag", "Flag as duplicate…")
        mnuFlag.Enabled = oneIdle AndAlso Not one.IsDeleted AndAlso (one.IsDuplicate OrElse one.CanFlag(_isAdmin))
        mnuEdit.Enabled = oneIdle AndAlso CanEditRow(one)
        mnuAdjust.Enabled = oneIdle AndAlso _isAdmin AndAlso one.CanAdjust
        mnuDelete.Enabled = oneIdle AndAlso _isAdmin AndAlso one.CanDelete
        mnuPay.Enabled = oneIdle AndAlso one.CanRecordPayment
        mnuPayments.Enabled = oneIdle
        mnuCapitalise.Enabled = oneIdle AndAlso _isAdmin AndAlso one.CanCapitalise
        mnuCapitalise.Text = If(one IsNot Nothing AndAlso one.IsCapitalised, "Capitalised as " & one.AssetNo, "Capitalise as fixed asset…")
        If one IsNot Nothing Then
            mnuEdit.ToolTipText = If(CanEditRow(one), If(one.IsRejected, "Correct it and send it back for approval", "Change this operating expense (it isn't approved yet)"),
                                     If(Not one.IsOperating, "Imported purchases are corrected with Adjust, never edited",
                                        If(one.IsVerified, "Approved records are corrected with Adjust",
                                           If(one.IsDuplicate, "Flagged as a duplicate: only the administrator can edit it", "You can edit only the expenses you added"))))
            mnuAdjust.ToolTipText = If(one.CanAdjust, "Correct the category or amount with a journal entry",
                                       If(one.DraftAdjustments > 0, "An adjustment already waits to be posted (Journal Entries)",
                                          If(one.IsCapitalised, "Capitalised as a fixed asset: no longer an expense", "Only approved records can be adjusted")))
            mnuCapitalise.ToolTipText = If(one.CanCapitalise, "Turn this equipment purchase into a fixed asset depreciated monthly",
                                           If(one.IsCapitalised, "Already a fixed asset (Fixed Assets screen)",
                                              If(Not one.CategoryCanCapitalise, "Only categories that can be capitalised (such as Equipment)",
                                                 "Only approved records can be capitalised")))
        End If
        btnMore.Enabled = oneIdle
        card.Invalidate()
    End Sub

    Private Sub OpenDetails(tab As ExpenseDetailsTab)
        Dim r As ExpenseRow = SingleSelected()
        If r Is Nothing Then Return
        If frmExpenseDetails.ShowFor(FindForm(), r.Id, tab) Then Reload()
    End Sub

    ''' <summary>Add Operating Expense (Admin and Staff).</summary>
    Public Sub AddExpense()
        If _busy OrElse IsDisposed Then Return
        Dim no As String = frmAddOperatingExpense.ShowAdd(FindForm())
        If no Is Nothing Then Return
        ShowNotice(MessageKind.Success, $"Saved {no}. It is Pending: it counts in the totals once the administrator approves it." &
                                        If(ShowOutstanding, " A fully paid expense is listed under All transactions.", ""))
        Reload()
    End Sub

    Private Sub ApproveSelected()
        If Not AdminOnly("approve") Then Return
        Dim rows As List(Of ExpenseRow) = SelectedRows().Where(Function(r) r.CanApprove).ToList()
        If rows.Count = 0 Then Return
        Dim what As String = If(rows.Count = 1, rows(0).TransactionNo & " (" & Formatters.Peso(rows(0).TotalAmount) & ")",
                                Formatters.Count(rows.Count, "record", "records") & " (" & Formatters.Peso(rows.Sum(Function(r) r.TotalAmount)) & ")")
        If Not frmMessage.Confirm(FindForm(), "Approve expenses",
                                  $"Approve {what}? Approved records count in the expense totals, the dashboard and Financial Reports. " &
                                  "Check them against the receipt or the Inventory System first.", "Approve", "Cancel") Then Return
        Dim ids As List(Of Integer) = rows.Select(Function(r) r.Id).ToList()
        RunAction("Approve expenses",
            Function()
                Dim res As ExpenseActionResult = ExpenseRepository.Approve(ids)
                If res.Done.Count = 0 Then Throw New ExpenseActionException(String.Join(Environment.NewLine, res.Refused))
                Dim text As String = "Approved " & String.Join(", ", res.Done.Take(5)) &
                                     If(res.Done.Count > 5, $" and {res.Done.Count - 5} more", "") & ": they now count in the totals."
                If res.Refused.Count > 0 Then Return Tuple.Create(MessageKind.Warning, text & " Not approved: " & String.Join(" ", res.Refused))
                Return Tuple.Create(MessageKind.Success, text)
            End Function)
    End Sub

    ''' <summary>Reject (administrator): asks for the reason once, for every selected Pending record.</summary>
    Private Sub RejectSelected()
        If Not AdminOnly("reject") Then Return
        Dim rows As List(Of ExpenseRow) = SelectedRows().Where(Function(r) r.IsPending).ToList()
        If rows.Count = 0 Then Return
        Dim what As String = If(rows.Count = 1, rows(0).TransactionNo, Formatters.Count(rows.Count, "record", "records")) &
                             " (" & Formatters.Peso(rows.Sum(Function(r) r.TotalAmount)) & ")"
        Dim reason As String = frmTextPrompt.Ask(FindForm(), "Payables · " & If(rows.Count = 1, rows(0).TransactionNo, "Reject"), "Reject",
                                                 $"{what} will not count in any total. Whoever added an operating expense sees your reason, corrects it, and it comes back as Pending.",
                                                 "Reason", "e.g. No receipt attached", "Reject", required:=True, destructive:=True)
        If reason Is Nothing Then Return
        Dim ids As List(Of Integer) = rows.Select(Function(r) r.Id).ToList()
        RunAction("Reject expenses",
            Function()
                Dim res As ExpenseActionResult = ExpenseRepository.Reject(ids, reason)
                If res.Done.Count = 0 Then Throw New ExpenseActionException(String.Join(Environment.NewLine, res.Refused))
                Dim text As String = "Rejected " & String.Join(", ", res.Done.Take(5)) &
                                     If(res.Done.Count > 5, $" and {res.Done.Count - 5} more", "") & " (see Review: Rejected)."
                If res.Refused.Count > 0 Then Return Tuple.Create(MessageKind.Warning, text & " Not rejected: " & String.Join(" ", res.Refused))
                Return Tuple.Create(MessageKind.Success, text)
            End Function)
    End Sub

    Private Sub FlagOrUnflagSelected()
        Dim r As ExpenseRow = SingleSelected()
        If r Is Nothing OrElse r.IsDeleted Then Return
        If r.IsDuplicate Then
            If Not frmMessage.Confirm(FindForm(), "Unflag duplicate",
                                      $"Remove the duplicate flag from {r.TransactionNo}? It stays Pending until the administrator approves it.",
                                      "Unflag", "Cancel") Then Return
            Dim id As Integer = r.Id
            RunAction("Unflag duplicate",
                Function()
                    ExpenseRepository.UnflagDuplicate(id)
                    Return Tuple.Create(MessageKind.Success, $"Unflagged {r.TransactionNo}. The administrator can approve it if it is a real expense.")
                End Function)
        Else
            Dim note As String = frmTextPrompt.Ask(FindForm(), "Payables · " & r.TransactionNo, "Flag as likely duplicate",
                                                   $"{r.TransactionNo} ({r.ExpenseName}, {Formatters.Peso(r.TotalAmount)}) leaves the totals until " &
                                                   "it is unflagged and approved, or the administrator deletes it.",
                                                   "Note", "e.g. Same purchase recorded twice in Inventory", "Flag")
            If note Is Nothing Then Return
            Dim id As Integer = r.Id
            RunAction("Flag duplicate",
                Function()
                    ExpenseRepository.FlagDuplicate(id, note)
                    Return Tuple.Create(MessageKind.Success, $"Flagged {r.TransactionNo} as a likely duplicate. It doesn't count in any total now.")
                End Function)
        End If
    End Sub

    Private Function AdminOnly(what As String) As Boolean
        If Session.IsAdmin Then Return True
        frmMessage.ShowWarning(FindForm(), "Administrators only", $"Only the administrator (owner) can {what} expense records.")
        Return False
    End Function

    Private Shared Function CanEditRow(r As ExpenseRow) As Boolean
        Return Session.IsLoggedIn AndAlso r.CanEditBy(Session.IsAdmin, Session.CurrentUser.Id)
    End Function

    Private Sub EditSelected()
        Dim r As ExpenseRow = SingleSelected()
        If r Is Nothing Then Return
        If r.CanEdit AndAlso Not CanEditRow(r) Then
            frmMessage.ShowInfo(FindForm(), "Edit", If(r.IsDuplicate, ExpenseRules.DuplicateNotEditable, ExpenseRules.NotYourExpense))
            Return
        End If
        If Not r.CanEdit Then
            frmMessage.ShowInfo(FindForm(), "Edit", If(r.IsOperating,
                $"{r.TransactionNo} is approved (or deleted), so it can't be edited. Correct an approved record with Adjust.",
                $"{r.TransactionNo} was imported from the Inventory System, so it is never edited here. Correct it with Adjust once it is approved."))
            Return
        End If
        If frmAddOperatingExpense.ShowEdit(FindForm(), r.Id) Then
            ShowNotice(MessageKind.Success, $"Saved the changes to {r.TransactionNo}. " &
                                            If(r.IsRejected, "It is Pending again: the administrator checks it next.", "Old and new values are in its History."))
            Reload()
        End If
    End Sub

    Private Sub AdjustSelected()
        If Not AdminOnly("adjust") Then Return
        Dim r As ExpenseRow = SingleSelected()
        If r Is Nothing OrElse Not r.CanAdjust Then Return
        Dim entryNo As String = frmExpenseAdjustment.ShowFor(FindForm(), r.Id)
        If entryNo Is Nothing Then Return
        ShowNotice(MessageKind.Success, $"Created Draft {entryNo} for {r.TransactionNo}. Nothing changes until it is posted: " &
                                        "open Journal Entries to review and post it.")
        Reload()
    End Sub

    Private Sub RecordPaymentSelected()
        Dim r As ExpenseRow = SingleSelected()
        If r Is Nothing OrElse Not r.CanRecordPayment Then Return
        Dim no As String = frmRecordPayment.ShowFor(FindForm(), r.Id)
        If no Is Nothing Then Return
        ShowNotice(MessageKind.Success, $"Recorded {no} against {r.TransactionNo}. It counts as paid once the administrator approves it (Payments).")
        Reload()
    End Sub

    Private Sub CapitaliseSelected()
        If Not AdminOnly("capitalise") Then Return
        Dim r As ExpenseRow = SingleSelected()
        If r Is Nothing OrElse Not r.CanCapitalise Then Return
        Dim assetNo As String = frmCapitaliseExpense.ShowFor(FindForm(), r.Id)
        If assetNo Is Nothing Then Return
        ShowNotice(MessageKind.Success, $"{r.TransactionNo} is now fixed asset {assetNo}. It no longer counts as an expense; " &
                                        "post its monthly depreciation from Fixed Assets.")
        Reload()
    End Sub

    Private Sub DeleteSelected()
        If Not AdminOnly("delete") Then Return
        Dim r As ExpenseRow = SingleSelected()
        If r Is Nothing OrElse Not r.CanDelete Then Return
        Dim reason As String = frmTextPrompt.Ask(FindForm(), "Payables · " & r.TransactionNo, "Delete expense record",
                                                 $"{r.TransactionNo} ({r.ExpenseName}, {Formatters.Peso(r.TotalAmount)}) will be removed from the list " &
                                                 "(soft delete: kept in the database and the audit trail with your name and reason).",
                                                 "Reason", "e.g. Entered twice; same receipt as EXP-000041", "Delete", required:=True, destructive:=True)
        If reason Is Nothing Then Return
        Dim id As Integer = r.Id
        RunAction("Delete expense",
            Function()
                ExpenseRepository.SoftDelete(id, reason)
                Return Tuple.Create(MessageKind.Success, $"Deleted {r.TransactionNo} (see Review: Deleted).")
            End Function)
    End Sub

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
        Catch ex As ActionRefusedException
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

    ''' <summary>Imports new Inventory purchases in the background every 30 seconds while the screen is open.</summary>
    Private ReadOnly refreshTimer As New System.Windows.Forms.Timer() With {.Interval = 30000}
    Private Const SyncLabel As String = "Auto-syncing with Inventory"

    Private Shared Function SyncTip(ok As Boolean) As String
        Return "New Inventory purchases are imported automatically every 30 seconds (already imported ones are skipped)." &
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
                txtSearch.Focus()
                txtSearch.SelectAll()
                Return True
            Case Keys.Control Or Keys.N
                AddExpense()
                Return True
            Case Keys.Enter
                If ActiveGrid.Focused AndAlso SingleSelected() IsNot Nothing Then
                    OpenDetails(ExpenseDetailsTab.Details)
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
