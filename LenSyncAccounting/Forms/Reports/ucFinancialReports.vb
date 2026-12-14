Imports MySql.Data.MySqlClient

''' <summary>
''' Financial Reports (administrator only): the Income Statement (Phase 7) or Revenue vs Expenses (Phase 11.6) for a
''' period (docs/REPORT_RULES.md §5 and §5a). Both are built, saved, reopened, exported and printed the same way.
''' Revenue vs Expenses adds the totals side by side, a chart and the list of transactions (double-click opens the record).
''' Opened with NavContexts.RevenueVsExpensesFor(first, last) it shows that report at once without saving it.
''' Filters: report type, period (Daily / Monthly / fiscal Quarterly / fiscal Annual / Custom) that fills Start and
''' End, and the basis (Cash; Accrual greyed out with the reason). Generate computes the statement off the UI thread
''' through FinancialService and saves it to report_history (RPT-…). The statement shows Revenue → Cost of Services →
''' Gross Profit → Operating Expenses → Net Income / Loss with % of revenue, a warning for what was left out
''' (pending, likely duplicates, draft journals) and a closed-period badge. Double-click a line for the
''' transactions and journal lines behind it. Preview, Print, Export PDF / Excel go through ExportUi. View Report
''' History reopens a saved report exactly as saved; "Regenerate with current data" saves a new one linked to it.
''' The role is checked by the sidebar, frmMain, here, and FinancialService.
''' </summary>
Public Class ucFinancialReports
    Inherits UserControl
    Implements IStudioNameScreen

    ''' <summary>Back was pressed (to the dashboard).</summary>
    Public Event BackRequested As EventHandler
    ''' <summary>Settings loaded, a report shown, or a load / generate failed.</summary>
    Public Event DataLoaded As EventHandler

    Private Shared ReadOnly ReportTypes As String() = {IncomeStatement.ReportTypeName, IncomeStatement.ComparisonTypeName}
    Private Shared ReadOnly BasisNames As String() = {"Cash", "Accrual"}

    Private Const MinContentWidth96 As Integer = 1100
    Private Const PadX96 As Integer = 24
    Private Const TopPad96 As Integer = 18
    Private Const BottomPad96 As Integer = 18
    Private Const Gap96 As Integer = 12
    Private Const CardPad96 As Integer = 16
    Private Const FieldHeight96 As Integer = 40
    Private Const ButtonHeight96 As Integer = 36
    Private Const ReportMinHeight96 As Integer = 380
    Private Const TotalsHeight96 As Integer = 104
    Private Const FactRowsShown As Integer = 12

    Private ReadOnly pnlPage As New Panel()
    Private _scroller As ContentScroller   ' slim themed bars instead of AutoScroll
    Private ReadOnly btnHistory As New RoundedButton()
    Private ReadOnly ntcNotice As New NoticeBar()

    Private ReadOnly cardFilters As New RoundedPanel()
    Private ReadOnly cboType As New RoundedDropDown()
    Private ReadOnly cboPeriod As New RoundedDropDown()
    Private ReadOnly dtpStart As New RoundedDatePicker()
    Private ReadOnly dtpEnd As New RoundedDatePicker()
    Private ReadOnly swBasis As New SegmentedSwitch()
    Private ReadOnly btnGenerate As New RoundedButton()
    Private ReadOnly btnClear As New RoundedButton()

    Private ReadOnly cardReport As New RoundedPanel()
    Private ReadOnly btnPreview As New RoundedButton()
    Private ReadOnly btnPrint As New RoundedButton()
    Private ReadOnly btnPdf As New RoundedButton()
    Private ReadOnly btnExcel As New RoundedButton()
    Private ReadOnly ntcHistory As New NoticeBar()
    Private ReadOnly btnRegenerate As New RoundedButton()
    Private ReadOnly ntcExcluded As New NoticeBar()
    Private ReadOnly btnExcluded As New RoundedButton()
    Private ReadOnly dgvStatement As New ThemedGrid()
    ' Revenue vs Expenses only
    Private ReadOnly bandTotals As New StatBand()
    Private ReadOnly chartReport As New ReportChart()
    Private ReadOnly dgvFacts As New ThemedGrid()
    Private ReadOnly tips As New ToolTip()

    Private ReadOnly _allowed As Boolean
    Private ReadOnly _context As String
    Private _studioName As String
    Private _fiscalMonth As Integer = 1
    Private _fiscalDay As Integer = 1
    Private _requestedMethod As String = "Cash"
    Private _settingsLoaded As Boolean
    Private _statement As IncomeStatement
    Private _busy As Boolean
    Private _suppress As Boolean
    Private _version As Integer
    Private _headerTextRight As Integer
    Private _filtersLabelTop As Integer
    Private _noteTop As Integer
    Private _reportHeaderTextRight As Integer
    Private _hintTop As Integer
    Private _partsCaptionTop As Integer
    Private _factsCaptionTop As Integer
    Private _openDates As Tuple(Of Date, Date)      ' show Revenue vs Expenses for these once the settings are loaded

    Public Sub New(Optional context As String = Nothing, Optional studioName As String = "")
        ' Administrator only: the sidebar hides it and frmMain refuses it; check again here.
        _allowed = AppScreens.CanOpen(AppScreen.Reports) AndAlso Session.IsAdmin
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

        SetupButton(btnHistory, "View Report History", RoundedButtonStyle.Secondary, "Reports generated before, shown exactly as they were saved")
        btnHistory.IconGlyph = Icons.Document
        AddHandler btnHistory.Click, Sub(s, e) ShowHistory()
        ntcNotice.Visible = False
        ntcNotice.Cursor = Cursors.Hand
        AddHandler ntcNotice.Click, Sub(s, e) HideNotice()

        ' Filters
        cardFilters.BackColor = UiTheme.White
        cardFilters.Radius = UiTheme.RadiusTile
        UiHelper.SetDoubleBuffered(cardFilters)
        AddHandler cardFilters.Paint, AddressOf PaintFilters
        cboType.Items = ReportTypes
        cboType.AccessibleName = "Report type"
        AddHandler cboType.SelectedIndexChanged, Sub(s, e) If _statement Is Nothing Then cardReport.Invalidate()
        cboPeriod.Items = ReportPeriods.Names
        cboPeriod.AccessibleName = "Report period"
        AddHandler cboPeriod.SelectedIndexChanged, Sub(s, e) If Not _suppress Then ApplyPeriod(dtpStart.Value)
        dtpStart.AccessibleName = "Start date"
        dtpEnd.AccessibleName = "End date"
        AddHandler dtpStart.ValuePicked, Sub(s, e) StartPicked()
        AddHandler dtpEnd.ValuePicked, Sub(s, e) EndPicked()
        swBasis.Items = BasisNames
        swBasis.AccessibleName = "Basis"
        swBasis.SelectedIndex = 0
        swBasis.SetItemEnabled(1, FinancialService.AccrualAvailable)
        AddHandler swBasis.DisabledClicked, Sub(s, e) ShowNotice(MessageKind.Info, FinancialService.AccrualUnavailableNote & " Reports use the cash basis.")
        tips.SetToolTip(swBasis, FinancialService.AccrualUnavailableNote)
        SetupButton(btnGenerate, "Generate", RoundedButtonStyle.Primary, "Compute the report for these dates and save it to Report History")
        SetupButton(btnClear, "Clear", RoundedButtonStyle.Ghost, "Back to this month and clear the report")
        AddHandler btnGenerate.Click, Sub(s, e) GenerateReport()
        AddHandler btnClear.Click, Sub(s, e) ClearAll()
        cardFilters.Controls.AddRange(New Control() {cboType, cboPeriod, dtpStart, dtpEnd, swBasis, btnGenerate, btnClear})

        ' Statement
        cardReport.BackColor = UiTheme.White
        cardReport.Radius = UiTheme.RadiusTile
        UiHelper.SetDoubleBuffered(cardReport)
        AddHandler cardReport.Paint, AddressOf PaintReport
        SetupButton(btnPreview, "Preview", RoundedButtonStyle.Secondary, "Print preview of the report")
        btnPreview.IconGlyph = Icons.View
        SetupButton(btnPrint, "Print", RoundedButtonStyle.Secondary, "Choose a printer and print the report")
        btnPrint.IconGlyph = Icons.Print
        SetupButton(btnPdf, "Export PDF", RoundedButtonStyle.Secondary, "Save the report as a PDF file")
        btnPdf.IconGlyph = Icons.Document
        SetupButton(btnExcel, "Export Excel", RoundedButtonStyle.Secondary, "Save the report as an Excel workbook")
        btnExcel.IconGlyph = Icons.Download
        AddHandler btnPreview.Click, Sub(s, e) RunPrint(preview:=True)
        AddHandler btnPrint.Click, Sub(s, e) RunPrint(preview:=False)
        AddHandler btnPdf.Click, Sub(s, e) RunExport(ExportFormat.Pdf)
        AddHandler btnExcel.Click, Sub(s, e) RunExport(ExportFormat.Excel)
        ntcHistory.Visible = False
        SetupButton(btnRegenerate, "Regenerate with current data", RoundedButtonStyle.Secondary,
                    "Run the same period again with today's data and save it as a new report (this one stays as it is)")
        btnRegenerate.IconGlyph = Icons.Refresh
        btnRegenerate.Visible = False
        AddHandler btnRegenerate.Click, Sub(s, e) Regenerate()
        ntcExcluded.Visible = False
        ntcExcluded.Cursor = Cursors.Hand
        AddHandler ntcExcluded.Click, Sub(s, e) ShowExcluded()
        SetupButton(btnExcluded, "Show items", RoundedButtonStyle.Secondary, "List the transactions and journal entries left out of this report")
        btnExcluded.Visible = False
        AddHandler btnExcluded.Click, Sub(s, e) ShowExcluded()

        dgvStatement.AccessibleName = "Report lines"
        dgvStatement.EmptyText = "Choose a period and press Generate. Each report is saved to Report History."
        dgvStatement.RowTemplate.Height = UiHelper.Dpi(32)
        dgvStatement.AddColumn("colLine", "Line", 62, 260)
        dgvStatement.AddColumn("colAmount", "Amount", 22, 150, rightAlign:=True)
        dgvStatement.AddColumn("colPct", "% of Revenue", 16, 110, rightAlign:=True)
        For Each c As DataGridViewColumn In dgvStatement.Columns
            c.SortMode = DataGridViewColumnSortMode.NotSortable
        Next
        AddHandler dgvStatement.CellFormatting, AddressOf StatementFormatting
        AddHandler dgvStatement.CellDoubleClick, Sub(s, e) If e.RowIndex >= 0 Then OpenLine(e.RowIndex)
        AddHandler dgvStatement.KeyDown,
            Sub(s, e)
                If e.KeyCode = Keys.Enter AndAlso dgvStatement.CurrentRow IsNot Nothing Then
                    OpenLine(dgvStatement.CurrentRow.Index)
                    e.Handled = True
                End If
            End Sub
        bandTotals.AddSegment("Total Revenue", "", "Approved payments received and posted journal entries")
        bandTotals.AddSegment("Total Expenses", "", "Cost of Services + Operating Expenses")
        bandTotals.AddSegment("Difference", "", "Revenue − Expenses: the Net Income of the Income Statement", highlight:=True)
        chartReport.AccessibleName = "Revenue and expenses chart"
        dgvFacts.AccessibleName = "Transactions in this report"
        dgvFacts.EmptyText = "No approved transactions or posted journal entries in this period."
        dgvFacts.RowTemplate.Height = UiHelper.Dpi(36)
        dgvFacts.AddColumn("colDate", "Date", 10, 104, GetType(Date), "MMM d, yyyy")
        dgvFacts.AddColumn("colNo", "Number", 10, 104)
        dgvFacts.AddColumn("colDesc", "Description", 38, 220)
        dgvFacts.AddColumn("colCategory", "Category", 20, 160)
        dgvFacts.AddColumn("colType", "Type", 8, 84)
        dgvFacts.AddColumn("colAmount", "Amount", 14, 120, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        AddHandler dgvFacts.CellFormatting, AddressOf FactFormatting
        AddHandler dgvFacts.CellDoubleClick, Sub(s, e) If e.RowIndex >= 0 Then OpenFact(e.RowIndex)
        AddHandler dgvFacts.KeyDown,
            Sub(s, e)
                If e.KeyCode = Keys.Enter AndAlso dgvFacts.CurrentRow IsNot Nothing Then
                    OpenFact(dgvFacts.CurrentRow.Index)
                    e.Handled = True
                End If
            End Sub
        For Each c As Control In New Control() {bandTotals, chartReport, dgvFacts}
            c.Visible = False
        Next
        cardReport.Controls.AddRange(New Control() {btnPreview, btnPrint, btnPdf, btnExcel, ntcHistory, btnRegenerate, ntcExcluded, btnExcluded, bandTotals,
                                                    dgvStatement, chartReport, dgvFacts})

        pnlPage.Controls.AddRange(New Control() {btnHistory, ntcNotice, cardFilters, cardReport})
        Controls.Add(pnlPage)

        _suppress = True
        cboType.SelectedIndex = 0
        cboPeriod.SelectedIndex = CInt(ReportPeriodType.Monthly)
        ApplyPeriod(Date.Today)
        _suppress = False

        If Not _allowed Then
            ShowNotice(MessageKind.Error, "Financial Reports are available to the studio's administrator (owner) only.")
            cardFilters.Enabled = False
            cardReport.Enabled = False
            btnHistory.Visible = False
        ElseIf NavContexts.Is(_context, NavContexts.GenerateReport) Then
            ShowNotice(MessageKind.Info, "Choose the report and period, then press Generate. Only approved transactions and posted journal entries are counted.")
        Else
            _openDates = NavContexts.ReportDatesOf(_context)
            If _openDates IsNot Nothing Then
                ReportType = IncomeStatement.ComparisonTypeName
                SetFilters(ReportPeriodType.Custom, _openDates.Item1, _openDates.Item2)
            End If
        End If
        Dim order As Control() = {cardFilters, cardReport, btnHistory}
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
        Dim inFilters As Control() = {cboType, cboPeriod, dtpStart, dtpEnd, swBasis, btnGenerate, btnClear}
        For i As Integer = 0 To inFilters.Length - 1
            inFilters(i).TabIndex = i
        Next
        Dim inReport As Control() = {dgvStatement, dgvFacts, btnPreview, btnPrint, btnPdf, btnExcel, btnRegenerate, btnExcluded}
        For i As Integer = 0 To inReport.Length - 1
            inReport(i).TabIndex = i
        Next
        UpdateButtons()
        ResumeLayout(False)
    End Sub

    Private Sub SetupButton(b As RoundedButton, text As String, style As RoundedButtonStyle, tip As String)
        b.Text = text
        b.ButtonStyle = style
        b.AccessibleName = text
        tips.SetToolTip(b, tip)
    End Sub

#Region "Public surface (tests and the render tool)"

    ''' <summary>The statement on screen (generated or opened from history), or Nothing.</summary>
    Public ReadOnly Property Statement As IncomeStatement
        Get
            Return _statement
        End Get
    End Property

    Public ReadOnly Property IsAllowed As Boolean
        Get
            Return _allowed
        End Get
    End Property

    Public ReadOnly Property Grid As DataGridView
        Get
            Return dgvStatement
        End Get
    End Property

    ''' <summary>The transactions of Revenue vs Expenses.</summary>
    Public ReadOnly Property FactsGrid As DataGridView
        Get
            Return dgvFacts
        End Get
    End Property

    ''' <summary>The Report Type filter (IncomeStatement.ReportTypeName or ComparisonTypeName).</summary>
    Public Property ReportType As String
        Get
            Return ReportTypes(Math.Max(0, cboType.SelectedIndex))
        End Get
        Set(value As String)
            cboType.SelectedIndex = Math.Max(0, Array.IndexOf(ReportTypes, value))
        End Set
    End Property

    ''' <summary>
    ''' Shows Revenue vs Expenses for these dates (last day included) without saving it to Report History. Another screen
    ''' opens it with Navigate(AppScreen.Reports, NavContexts.RevenueVsExpensesFor(first, last)).
    ''' </summary>
    Public Sub ShowRevenueVsExpenses(first As Date, last As Date)
        If Not _allowed OrElse _busy Then Return
        ReportType = IncomeStatement.ComparisonTypeName
        SetFilters(ReportPeriodType.Custom, first, last)
        RunReport(Nothing, save:=False)
    End Sub

    ''' <summary>Sets the filters as a user would (period type, then the dates).</summary>
    Public Sub SetFilters(period As ReportPeriodType, startDate As Date, Optional endDate As Date? = Nothing)
        _suppress = True
        cboPeriod.SelectedIndex = CInt(period)
        _suppress = False
        If period = ReportPeriodType.Custom Then
            dtpStart.SetDate(startDate.Date)
            dtpEnd.SetDate(If(endDate, startDate).Date)
        Else
            ApplyPeriod(startDate)
        End If
    End Sub

    Public ReadOnly Property StartDate As Date
        Get
            Return dtpStart.Value.Date
        End Get
    End Property

    Public ReadOnly Property EndDate As Date
        Get
            Return dtpEnd.Value.Date
        End Get
    End Property

    Public ReadOnly Property PeriodType As ReportPeriodType
        Get
            Return CType(Math.Max(0, cboPeriod.SelectedIndex), ReportPeriodType)
        End Get
    End Property

    ''' <summary>Generate as the button does (raises DataLoaded when done).</summary>
    Public Sub GenerateNow()
        GenerateReport()
    End Sub

    ''' <summary>Opens a saved report as View Report History does.</summary>
    Public Sub OpenSaved(historyId As Integer)
        OpenHistoryReport(historyId)
    End Sub

    ''' <summary>Selects the statement line with this key (render tool); True when found.</summary>
    Public Function SelectLine(key As String) As Boolean
        For Each row As DataGridViewRow In dgvStatement.Rows
            Dim l As StatementLine = TryCast(row.Tag, StatementLine)
            If l IsNot Nothing AndAlso l.Key = key Then
                dgvStatement.ClearSelection()
                dgvStatement.CurrentCell = row.Cells(0)
                row.Selected = True
                Return True
            End If
        Next
        Return False
    End Function

#End Region

#Region "Layout and painting"

    Private Shared Function Dpi(v As Integer) As Integer
        Return UiHelper.Dpi(v)
    End Function

    Private Shared Function HeaderHeight() As Integer
        Return UiTheme.FontCaption.Height + Dpi(6) + UiTheme.FontGreeting.Height + Dpi(4) + UiTheme.FontSmall.Height
    End Function

    Private Shared Function FiltersHeight() As Integer
        Return Dpi(CardPad96) + UiTheme.FontLabel.Height + Dpi(6) + Dpi(FieldHeight96) + Dpi(10) + UiTheme.FontSmall.Height + Dpi(CardPad96) - Dpi(2)
    End Function

    Private Shared Function ReportHeaderHeight() As Integer
        Return UiTheme.FontHeading.Height + Dpi(4) + UiTheme.FontSmall.Height + Dpi(2) + UiTheme.FontSmall.Height
    End Function

    Private Function PageMinHeight(pageWidth As Integer) As Integer
        Dim cw As Integer = pageWidth - Dpi(PadX96) * 2
        Dim y As Integer = Dpi(TopPad96) + HeaderHeight() + Dpi(Gap96) + Dpi(4)
        If ntcNotice.Visible Then y += ntcNotice.PreferredHeightFor(cw) + Dpi(Gap96)
        Return y + FiltersHeight() + Dpi(Gap96) + ReportNeededHeight(cw) + Dpi(BottomPad96)
    End Function

    ''' <summary>
    ''' Height of the report card that shows every statement line without the grid scrolling
    ''' (header + banners + column header + rows + hint); the page scrolls instead. Mirrors ArrangeReport.
    ''' </summary>
    Private Function ReportNeededHeight(cardWidth As Integer) As Integer
        Dim pad As Integer = Dpi(CardPad96)
        Dim inner As Integer = cardWidth - pad * 2
        Dim y As Integer = pad + Math.Max(ReportHeaderHeight(), Dpi(ButtonHeight96)) + Dpi(12)
        y += BannerHeight(ntcHistory, btnRegenerate, inner)
        y += BannerHeight(ntcExcluded, btnExcluded, inner)
        Dim gridH As Integer = If(dgvStatement.Rows.Count > 0, GridHeight(dgvStatement, Integer.MaxValue), Dpi(160))
        If ShowsComparison Then
            gridH = Dpi(TotalsHeight96) + Dpi(14) + CaptionHeight() + PartsHeight() + Dpi(16) + CaptionHeight() + FactsHeight()
        End If
        Dim hintH As Integer = UiTheme.FontSmall.Height + Dpi(8)
        Return Math.Max(Dpi(ReportMinHeight96), y + gridH + hintH + pad)
    End Function

    Private ReadOnly Property ShowsComparison As Boolean
        Get
            Return _statement IsNot Nothing AndAlso _statement.IsComparison
        End Get
    End Property

    ''' <summary>Header and at most maxRows rows, without scrolling.</summary>
    Private Shared Function GridHeight(g As DataGridView, maxRows As Integer) As Integer
        Return g.ColumnHeadersHeight + Dpi(4) + g.Rows.Cast(Of DataGridViewRow)().Take(maxRows).Sum(Function(r) r.Height)
    End Function

    Private Shared Function CaptionHeight() As Integer
        Return UiTheme.FontLabel.Height + Dpi(8)
    End Function

    ''' <summary>The categories (all of them) and the chart beside them.</summary>
    Private Function PartsHeight() As Integer
        Return Math.Max(GridHeight(dgvStatement, Integer.MaxValue), Dpi(300))
    End Function

    ''' <summary>The transactions: up to FactRowsShown rows, then the list scrolls.</summary>
    Private Function FactsHeight() As Integer
        Return Math.Max(GridHeight(dgvFacts, FactRowsShown), Dpi(160))
    End Function

    Private Shared Function BannerHeight(bar As NoticeBar, button As RoundedButton, width As Integer) As Integer
        If Not bar.Visible Then Return 0
        Dim barW As Integer = width - button.PreferredWidth(Nothing) - Dpi(8)
        Return Math.Max(Dpi(ButtonHeight96), bar.PreferredHeightFor(barW)) + Dpi(10)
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
        Dim hh As Integer = HeaderHeight()
        Dim bh As Integer = Dpi(FieldHeight96)
        Dim by As Integer = y + (hh - bh) \ 2
        Dim right As Integer = x + cw
        For Each b In New RoundedButton() {btnHistory}
            If Not b.Visible AndAlso b Is btnHistory Then Continue For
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
        cardFilters.Bounds = New Rectangle(x, y, cw, FiltersHeight())
        ArrangeFilters()
        y = cardFilters.Bottom + gap
        cardReport.Bounds = New Rectangle(x, y, cw, Math.Max(ReportNeededHeight(cw), h - Dpi(BottomPad96) - y))
        ArrangeReport()
        pnlPage.Invalidate()
    End Sub

    ''' <summary>Fields (label painted above each) left to right, Generate and Clear at the right.</summary>
    Private Sub ArrangeFilters()
        Dim pad As Integer = Dpi(CardPad96)
        Dim gap As Integer = Dpi(12)
        Dim fh As Integer = Dpi(FieldHeight96)
        _filtersLabelTop = pad
        Dim top As Integer = pad + UiTheme.FontLabel.Height + Dpi(6)
        Dim right As Integer = cardFilters.Width - pad
        For Each b In New RoundedButton() {btnClear, btnGenerate}
            Dim bw As Integer = TextRenderer.MeasureText(b.Text, b.Font).Width + Dpi(If(b Is btnGenerate, 40, 28))
            b.Bounds = New Rectangle(right - bw, top, bw, fh)
            right = b.Left - Dpi(8)
        Next
        Dim basisW As Integer = Math.Max(swBasis.PreferredWidth(), Dpi(190))
        Dim avail As Integer = right - Dpi(12) - pad - basisW - gap * 4
        ' Report type gets a bit more room than the period and dates.
        Dim unit As Integer = Math.Max(Dpi(120), avail \ 4)
        Dim typeW As Integer = Math.Min(Dpi(240), Math.Max(Dpi(170), avail - unit * 3))
        unit = Math.Min(Dpi(190), Math.Max(Dpi(120), (avail - typeW) \ 3))
        Dim x As Integer = pad
        cboType.Bounds = New Rectangle(x, top, typeW, fh)
        cboPeriod.Bounds = New Rectangle(cboType.Right + gap, top, unit, fh)
        dtpStart.Bounds = New Rectangle(cboPeriod.Right + gap, top, unit, fh)
        dtpEnd.Bounds = New Rectangle(dtpStart.Right + gap, top, unit, fh)
        swBasis.Bounds = New Rectangle(dtpEnd.Right + gap, top, basisW, fh)
        _noteTop = top + fh + Dpi(10)
        cardFilters.Invalidate()
    End Sub

    Private Sub ArrangeReport()
        Dim pad As Integer = Dpi(CardPad96)
        Dim gap As Integer = Dpi(8)
        Dim inner As Integer = cardReport.Width - pad * 2
        Dim bh As Integer = Dpi(ButtonHeight96)
        Dim right As Integer = cardReport.Width - pad
        For Each b In New RoundedButton() {btnExcel, btnPdf, btnPrint, btnPreview}
            Dim bw As Integer = b.PreferredWidth(Nothing)
            b.Bounds = New Rectangle(right - bw, pad, bw, bh)
            right = b.Left - gap
        Next
        _reportHeaderTextRight = right - Dpi(12)
        Dim y As Integer = pad + Math.Max(ReportHeaderHeight(), bh) + Dpi(12)
        y = PlaceBanner(ntcHistory, btnRegenerate, pad, inner, y)
        y = PlaceBanner(ntcExcluded, btnExcluded, pad, inner, y)
        Dim hintH As Integer = UiTheme.FontSmall.Height + Dpi(8)
        If ShowsComparison Then
            bandTotals.Bounds = New Rectangle(pad, y, inner, Dpi(TotalsHeight96))
            _partsCaptionTop = bandTotals.Bottom + Dpi(14)
            y = _partsCaptionTop + CaptionHeight()
            Dim leftW As Integer = CInt((inner - Dpi(16)) * 0.53)
            dgvStatement.Bounds = New Rectangle(pad, y, leftW, PartsHeight())
            chartReport.Bounds = New Rectangle(pad + leftW + Dpi(16), y, inner - leftW - Dpi(16), PartsHeight())
            _factsCaptionTop = dgvStatement.Bottom + Dpi(16)
            y = _factsCaptionTop + CaptionHeight()
            dgvFacts.Bounds = New Rectangle(pad, y, inner, Math.Max(FactsHeight(), cardReport.Height - pad - hintH - y))
            _hintTop = dgvFacts.Bottom + Dpi(8)
        Else
            dgvStatement.Bounds = New Rectangle(pad, y, inner, Math.Max(Dpi(160), cardReport.Height - pad - hintH - y))
            _hintTop = dgvStatement.Bottom + Dpi(8)
        End If
        cardReport.Invalidate()
    End Sub

    ''' <summary>A notice bar with its button on the right, on one row; returns the y below it.</summary>
    Private Shared Function PlaceBanner(bar As NoticeBar, button As RoundedButton, x As Integer, width As Integer, y As Integer) As Integer
        If Not bar.Visible Then
            button.Visible = False
            Return y
        End If
        Dim bw As Integer = button.PreferredWidth(Nothing)
        Dim barW As Integer = width - bw - Dpi(8)
        Dim barH As Integer = Math.Max(Dpi(ButtonHeight96), bar.PreferredHeightFor(barW))
        bar.Bounds = New Rectangle(x, y, barW, barH)
        button.Visible = True
        button.Bounds = New Rectangle(bar.Right + Dpi(8), y + (barH - Dpi(ButtonHeight96)) \ 2, bw, Dpi(ButtonHeight96))
        Return y + barH + Dpi(10)
    End Function

    Private Const OneLine As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis

    Private Sub PaintHeader(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        Dim x As Integer = Dpi(PadX96)
        Dim y As Integer = Dpi(TopPad96)
        Dim caption As String = AppInfo.ProductName.ToUpperInvariant() & If(_studioName.Length > 0, "  ·  " & _studioName.ToUpperInvariant(), "") &
                                "  ·  ADMINISTRATOR"
        Dim textW As Integer = Math.Max(0, _headerTextRight - x)
        UiHelper.DrawSpaced(g, caption, UiTheme.FontCaption, UiTheme.DarkGold, x, y, UiHelper.Dpi(1.8F))
        y += UiTheme.FontCaption.Height + Dpi(6)
        TextRenderer.DrawText(g, AppScreens.Title(AppScreen.Reports), UiTheme.FontGreeting,
                              New Rectangle(x - Dpi(2), y, textW, UiTheme.FontGreeting.Height), UiTheme.TextPrimary, OneLine)
        y += UiTheme.FontGreeting.Height + Dpi(4)
        Dim sub_ As String = "From approved transactions and posted journal entries only. Every generated report is saved."
        If _busy Then sub_ &= "  ·  Working…"
        TextRenderer.DrawText(g, sub_, UiTheme.FontSmall, New Rectangle(x, y, textW, UiTheme.FontSmall.Height), UiTheme.TextMuted, OneLine)
    End Sub

    Private Sub PaintFilters(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        For Each item In {Tuple.Create(CType(cboType, Control), "Report Type"), Tuple.Create(CType(cboPeriod, Control), "Report Period"),
                          Tuple.Create(CType(dtpStart, Control), "Start Date"), Tuple.Create(CType(dtpEnd, Control), "End Date"),
                          Tuple.Create(CType(swBasis, Control), "Basis")}
            TextRenderer.DrawText(g, item.Item2, UiTheme.FontLabel, New Rectangle(item.Item1.Left, _filtersLabelTop, item.Item1.Width, UiTheme.FontLabel.Height),
                                  UiTheme.TextPrimary, OneLine)
        Next
        Dim pad As Integer = Dpi(CardPad96)
        Dim requested As AccountingMethod = ReportRules.ParseMethod(_requestedMethod)
        Dim note As String = If(requested = AccountingMethod.Accrual,
                                "Settings say Accrual, but this report uses the cash basis. " & FinancialService.AccrualUnavailableNote,
                                "Cash basis: payments received and expenses paid in the period. " & FinancialService.AccrualUnavailableNote)
        Dim r As New Rectangle(pad, _noteTop, cardFilters.Width - pad * 2, UiTheme.FontSmall.Height)
        Icons.Draw(g, Icons.Warning, UiTheme.FontIconSmall, If(requested = AccountingMethod.Accrual, UiTheme.DarkGold, UiTheme.TextMuted),
                   New Rectangle(r.X, r.Y, Dpi(16), r.Height))
        TextRenderer.DrawText(g, note, UiTheme.FontSmall, New Rectangle(r.X + Dpi(20), r.Y, r.Width - Dpi(20), r.Height),
                              If(requested = AccountingMethod.Accrual, UiTheme.DarkGold, UiTheme.TextMuted), OneLine)
    End Sub

    Private Sub PaintReport(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        Dim pad As Integer = Dpi(CardPad96)
        Dim x As Integer = pad
        Dim y As Integer = pad
        Dim textW As Integer = Math.Max(0, _reportHeaderTextRight - x)
        Dim st As IncomeStatement = _statement
        Dim title As String = If(st Is Nothing, ReportType, st.ReportType)
        TextRenderer.DrawText(g, title, UiTheme.FontHeading, New Rectangle(x, y, textW, UiTheme.FontHeading.Height), UiTheme.TextPrimary, OneLine)
        If st IsNot Nothing AndAlso st.ClosedPeriods.Count > 0 Then
            ' Closed-period badge next to the title.
            Dim tw As Integer = UiHelper.TextWidth(g, title, UiTheme.FontHeading)
            Dim badge As String = If(st.ClosedPeriods.Count = 1, "Closed period: " & st.ClosedPeriods(0), "Closed periods: " & String.Join(", ", st.ClosedPeriods))
            Dim pw As Integer = Math.Min(textW - tw - Dpi(12), UiHelper.TextWidth(g, badge, UiTheme.FontSmall) + Dpi(22))
            If pw > Dpi(60) Then
                ThemedGrid.DrawPill(g, New Rectangle(x + tw + Dpi(12), y + (UiTheme.FontHeading.Height - Dpi(24)) \ 2, pw, Dpi(24)), badge,
                                    UiTheme.FontSmall, UiTheme.LightGold, UiTheme.DarkGold)
            End If
        End If
        y += UiTheme.FontHeading.Height + Dpi(4)
        Dim line1 As String
        Dim line2 As String
        If st Is Nothing Then
            line1 = If(_busy, "Generating…", "Not generated yet")
            line2 = If(ReportType = IncomeStatement.ComparisonTypeName, "Totals side by side, a chart, categories and every transaction",
                       "Revenue → Cost of Services → Gross Profit → Operating Expenses → Net Income")
        Else
            line1 = st.PeriodLabel & "  ·  " & st.BasisDescription
            line2 = If(st.ReportNo.Length > 0, st.ReportNo, "Not saved") & $"  ·  generated by {st.GeneratedBy} on {st.GeneratedAt.ToString("MMM d, yyyy h:mm tt", Formatters.Culture)}" &
                    If(st.RegeneratedFromNo.Length > 0, "  ·  regenerated from " & st.RegeneratedFromNo, "")
        End If
        TextRenderer.DrawText(g, line1, UiTheme.FontSmall, New Rectangle(x, y, textW, UiTheme.FontSmall.Height), UiTheme.TextPrimary, OneLine)
        y += UiTheme.FontSmall.Height + Dpi(2)
        TextRenderer.DrawText(g, line2, UiTheme.FontSmall, New Rectangle(x, y, textW, UiTheme.FontSmall.Height), UiTheme.TextMuted, OneLine)
        If st IsNot Nothing Then
            If st.IsComparison Then
                Dim per As String = {"day", "week", "month", "year"}(CInt(st.BucketUnit))
                TextRenderer.DrawText(g, "By category", UiTheme.FontLabel,
                                      New Rectangle(dgvStatement.Left, _partsCaptionTop, dgvStatement.Width, UiTheme.FontLabel.Height), UiTheme.TextPrimary, OneLine)
                TextRenderer.DrawText(g, "Revenue and expenses per " & per, UiTheme.FontLabel,
                                      New Rectangle(chartReport.Left, _partsCaptionTop, chartReport.Width, UiTheme.FontLabel.Height), UiTheme.TextPrimary, OneLine)
                TextRenderer.DrawText(g, $"Transactions ({st.Facts.Count.ToString("#,##0", Formatters.Culture)})", UiTheme.FontLabel,
                                      New Rectangle(pad, _factsCaptionTop, dgvFacts.Width, UiTheme.FontLabel.Height), UiTheme.TextPrimary, OneLine)
            End If
            Dim hint As String = If(st.IsComparison, "Double-click a transaction to open its record, or a category or total to see what is behind it.",
                                    "Double-click a line (or press Enter) to see the transactions and journal lines behind it.") &
                                 If(st.FromHistory, "  Saved report: drill-downs show what was counted when it was saved.", "")
            TextRenderer.DrawText(g, hint, UiTheme.FontSmall, New Rectangle(pad, _hintTop, cardReport.Width - pad * 2, UiTheme.FontSmall.Height),
                                  UiTheme.TextMuted, OneLine)
        End If
    End Sub

    ''' <summary>Indent of the Line column in steps (section lines 1, services 2).</summary>
    Public Shared Function IndentOf(kind As StatementLineKind) As Integer
        Select Case kind
            Case StatementLineKind.Detail, StatementLineKind.Empty : Return 1
            Case StatementLineKind.SubDetail : Return 2
            Case Else : Return 0
        End Select
    End Function

    Private Sub StatementFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 OrElse e.RowIndex >= dgvStatement.Rows.Count Then Return
        Dim l As StatementLine = TryCast(dgvStatement.Rows(e.RowIndex).Tag, StatementLine)
        If l Is Nothing Then Return
        Dim col As String = dgvStatement.Columns(e.ColumnIndex).Name
        Dim style As DataGridViewCellStyle = e.CellStyle
        Select Case l.Kind
            Case StatementLineKind.SectionHeader
                style.Font = UiTheme.FontLabel
                style.ForeColor = UiTheme.Navy
                style.BackColor = UiTheme.PageBackground
                style.SelectionBackColor = UiTheme.PageBackground
            Case StatementLineKind.SubDetail
                style.ForeColor = UiTheme.TextMuted
                style.SelectionForeColor = UiTheme.TextMuted
            Case StatementLineKind.Empty
                style.ForeColor = UiTheme.TextMuted
                style.SelectionForeColor = UiTheme.TextMuted
            Case StatementLineKind.Subtotal, StatementLineKind.GrossProfit
                style.Font = UiTheme.FontBodyBold
            Case StatementLineKind.NetIncome
                style.Font = UiTheme.FontBodyBold
                style.BackColor = UiTheme.LightGold
        End Select
        If col = "colLine" Then
            style.Padding = New Padding(Dpi(8 + 22 * IndentOf(l.Kind)), 0, Dpi(8), 0)
        ElseIf (col = "colAmount" AndAlso l.Amount.HasValue AndAlso l.Amount.Value < 0D) OrElse
               (col = "colPct" AndAlso l.PercentOfRevenue.HasValue AndAlso l.PercentOfRevenue.Value < 0D) Then
            ' Negative lines and a net loss: red, in parentheses (REPORT_RULES.md §5).
            style.ForeColor = UiTheme.Danger
            style.SelectionForeColor = UiTheme.Danger
        End If
    End Sub

    Private Sub FactFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 OrElse dgvFacts.Columns(e.ColumnIndex).Name <> "colAmount" OrElse Not TypeOf e.Value Is Decimal OrElse CDec(e.Value) >= 0D Then Return
        e.Value = Formatters.StatementPeso(CDec(e.Value))
        e.CellStyle.ForeColor = UiTheme.Danger
        e.CellStyle.SelectionForeColor = UiTheme.Danger
        e.FormattingApplied = True
    End Sub

    Public Shared Function AmountText(l As StatementLine) As String
        Return If(l.Amount.HasValue, Formatters.StatementPeso(l.Amount.Value), "")
    End Function

    Public Shared Function PercentText(l As StatementLine) As String
        If l.PercentOfRevenue.HasValue Then Return Formatters.StatementPercent(l.PercentOfRevenue.Value)
        Return If(l.Amount.HasValue, "—", "")
    End Function

#End Region

#Region "Filters"

    Protected Overrides Sub OnLoad(e As EventArgs)
        MyBase.OnLoad(e)
        If _allowed Then LoadSettings()
    End Sub

    ''' <summary>Fiscal year start and the accounting method setting (periods and the basis note use them).</summary>
    Private Async Sub LoadSettings()
        Dim s As StudioSettings = Nothing
        Try
            s = Await Task.Run(
                Function()
                    Dim x As StudioSettings = AuthService.GetSettingsOrDefaults()
                    x.Logo?.Dispose()
                    x.Logo = Nothing
                    Return x
                End Function)
        Catch ex As Exception
            AppLog.Error("Financial Reports: settings could not be read.", ex)
        End Try
        If IsDisposed Then Return
        If s IsNot Nothing Then
            _fiscalMonth = s.FiscalYearStartMonth
            _fiscalDay = s.FiscalYearStartDay
            _requestedMethod = If(s.AccountingMethod, "Cash")
        End If
        _settingsLoaded = True
        ' Quarters and years follow the fiscal year: work the range out again now that it is known.
        If PeriodType <> ReportPeriodType.Custom AndAlso _statement Is Nothing Then ApplyPeriod(dtpStart.Value)
        cardFilters.Invalidate()
        If _openDates IsNot Nothing Then
            Dim d As Tuple(Of Date, Date) = _openDates
            _openDates = Nothing
            If _statement Is Nothing AndAlso Not _busy Then
                ShowRevenueVsExpenses(d.Item1, d.Item2)   ' raises DataLoaded when shown
                Return
            End If
        End If
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Public ReadOnly Property SettingsLoaded As Boolean
        Get
            Return _settingsLoaded
        End Get
    End Property

    ''' <summary>Fills Start / End with the chosen period that contains anchor (Custom keeps the dates).</summary>
    Private Sub ApplyPeriod(anchor As Date)
        Dim type As ReportPeriodType = PeriodType
        If type = ReportPeriodType.Custom Then
            If dtpEnd.Value < dtpStart.Value Then dtpEnd.SetDate(dtpStart.Value)
            Return
        End If
        Dim r As Tuple(Of Date, Date) = ReportPeriods.Range(type, anchor, _fiscalMonth, _fiscalDay)
        dtpStart.SetDate(r.Item1)
        dtpEnd.SetDate(r.Item2)
    End Sub

    Private Sub StartPicked()
        If PeriodType <> ReportPeriodType.Custom Then
            ApplyPeriod(dtpStart.Value)
        ElseIf dtpEnd.Value < dtpStart.Value Then
            dtpEnd.SetDate(dtpStart.Value)
        End If
    End Sub

    ''' <summary>Choosing an End date makes the period Custom (REPORT_RULES.md §6).</summary>
    Private Sub EndPicked()
        If PeriodType <> ReportPeriodType.Custom Then
            _suppress = True
            cboPeriod.SelectedIndex = CInt(ReportPeriodType.Custom)
            _suppress = False
        End If
        If dtpEnd.Value < dtpStart.Value Then
            ShowNotice(MessageKind.Warning, "The End date is before the Start date. Choose an End date on or after " &
                                            dtpStart.Value.ToString("MMM d, yyyy", Formatters.Culture) & ".")
        ElseIf ntcNotice.Visible AndAlso ntcNotice.Kind = MessageKind.Warning Then
            HideNotice()
        End If
    End Sub

    Private Sub ClearAll()
        If _busy Then Return
        _version += 1
        _suppress = True
        cboType.SelectedIndex = 0
        cboPeriod.SelectedIndex = CInt(ReportPeriodType.Monthly)
        swBasis.SelectedIndex = 0
        _suppress = False
        ApplyPeriod(Date.Today)
        ShowStatement(Nothing)
        HideNotice()
    End Sub

#End Region

#Region "Generate, show, history"

    ''' <summary>Generate: computes the chosen report and saves it to Report History.</summary>
    Private Sub GenerateReport(Optional regeneratedFromId As Integer? = Nothing)
        RunReport(regeneratedFromId, save:=True)
    End Sub

    Private Async Sub RunReport(regeneratedFromId As Integer?, save As Boolean)
        If Not _allowed OrElse _busy Then Return
        Dim type As ReportPeriodType = PeriodType
        Dim report As String = ReportType
        Dim first As Date = dtpStart.Value.Date
        Dim last As Date = dtpEnd.Value.Date
        If last < first Then
            ShowNotice(MessageKind.Warning, "The End date is before the Start date. Choose an End date on or after " &
                                            first.ToString("MMM d, yyyy", Formatters.Culture) & ".")
            RaiseEvent DataLoaded(Me, EventArgs.Empty)
            Return
        End If
        SetBusy(True)
        _version += 1
        Dim version As Integer = _version
        Dim st As IncomeStatement = Nothing
        Dim failure As String = Nothing
        Dim refused As Boolean = False
        Try
            st = Await Task.Run(
                Function()
                    Dim o As FinancialService.StatementOptions = FinancialService.OptionsFor(type, first, last, report)
                    Return If(save, FinancialService.Generate(o, regeneratedFromId), FinancialService.BuildReport(o))
                End Function)
        Catch ex As ActionRefusedException
            failure = ex.Message
            refused = True
        Catch ex As MySqlException
            AppLog.Error("Generating the Income Statement failed.", ex)
            failure = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Generating the Income Statement failed.", ex)
            failure = "The report could not be generated: " & ex.Message
        End Try
        If IsDisposed Then Return
        SetBusy(False)
        If version <> _version Then Return
        If failure IsNot Nothing Then
            ShowNotice(If(refused, MessageKind.Warning, MessageKind.Error), failure)
        ElseIf Not save Then
            ShowStatement(st)
            ShowNotice(MessageKind.Info, "This report is shown but not saved. Press Generate to save it to Report History.")
        Else
            ShowStatement(st)
            ShowNotice(MessageKind.Success, $"Generated and saved as {st.ReportNo}" &
                                            If(st.RegeneratedFromNo.Length > 0, $" (regenerated from {st.RegeneratedFromNo}, which is kept as it was)", "") &
                                            ". It is listed in View Report History.")
        End If
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    ''' <summary>Runs the saved report's period again with today's data, saved as a new report linked to it.</summary>
    Private Sub Regenerate()
        Dim st As IncomeStatement = _statement
        If st Is Nothing OrElse Not st.FromHistory Then Return
        ReportType = st.ReportType
        SetFilters(st.PeriodType, st.StartDate, st.EndDate)
        ' Saved quarters / years keep their own dates even if the fiscal year setting changed since.
        dtpStart.SetDate(st.StartDate)
        dtpEnd.SetDate(st.EndDate)
        GenerateReport(st.HistoryId)
    End Sub

    Private Sub ShowHistory()
        If Not _allowed OrElse _busy Then Return
        Dim id As Integer? = frmReportHistory.ShowFor(FindForm())
        If id.HasValue Then OpenHistoryReport(id.Value)
    End Sub

    Private Async Sub OpenHistoryReport(id As Integer)
        If Not _allowed OrElse _busy Then Return
        SetBusy(True)
        _version += 1
        Dim version As Integer = _version
        Dim st As IncomeStatement = Nothing
        Dim failure As String = Nothing
        Try
            st = Await Task.Run(Function() FinancialService.OpenHistory(id))
        Catch ex As ActionRefusedException
            failure = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Opening a saved report failed.", ex)
            failure = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Opening a saved report failed.", ex)
            failure = "The saved report could not be opened: " & ex.Message
        End Try
        If IsDisposed Then Return
        SetBusy(False)
        If version <> _version Then Return
        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
        Else
            HideNotice()
            ' Show the saved parameters in the filters too.
            ReportType = st.ReportType
            _suppress = True
            cboPeriod.SelectedIndex = CInt(st.PeriodType)
            _suppress = False
            dtpStart.SetDate(st.StartDate)
            dtpEnd.SetDate(st.EndDate)
            ShowStatement(st)
        End If
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Private Sub ShowStatement(st As IncomeStatement)
        _statement = st
        ShowComparison()
        dgvStatement.Columns("colPct").HeaderText = PercentHeader(st)
        dgvStatement.Rows.Clear()
        If st IsNot Nothing Then
            For Each l In st.Lines
                Dim i As Integer = dgvStatement.Rows.Add(l.Label, AmountText(l), PercentText(l))
                Dim row As DataGridViewRow = dgvStatement.Rows(i)
                row.Tag = l
                If l.CanDrillDown Then
                    row.Cells(0).ToolTipText = $"{l.Label}: {Formatters.Count(l.FactCount, "item", "items")}. Double-click to see them."
                End If
            Next
            dgvStatement.ClearSelection()
        End If
        If st IsNot Nothing AndAlso st.FromHistory Then
            ntcHistory.Width = cardReport.Width
            ntcHistory.ShowMessage(MessageKind.Info,
                $"Saved report {st.ReportNo}, shown exactly as saved on {st.GeneratedAt.ToString("MMM d, yyyy h:mm tt", Formatters.Culture)} " &
                "(not recalculated). Later changes to the data are not in it.")
        Else
            ntcHistory.HideMessage()
        End If
        Dim warning As String = If(st Is Nothing, "", st.Excluded.WarningText())
        If warning.Length > 0 Then
            ntcExcluded.Width = cardReport.Width
            ntcExcluded.ShowMessage(MessageKind.Warning, warning & " " & ExcludedActionText(st.Excluded))
        Else
            ntcExcluded.HideMessage()
        End If
        UpdateButtons()
        ' The card grows with the number of lines, so lay out the whole page (it scrolls when needed).
        PerformLayout()
        cardReport.Invalidate()
    End Sub

    ''' <summary>The parts only Revenue vs Expenses has: totals, chart and transactions.</summary>
    Private Sub ShowComparison()
        Dim shown As Boolean = ShowsComparison
        bandTotals.Visible = shown
        chartReport.Visible = shown
        dgvFacts.Visible = shown
        dgvFacts.Rows.Clear()
        chartReport.ShowReport(If(shown, _statement, Nothing))
        If Not shown Then Return
        Dim st As IncomeStatement = _statement
        Dim revenueCount As Integer = st.Facts.Where(Function(f) f.Kind = ReportRules.KindRevenue).Count()
        bandTotals.SetValues(0, Formatters.StatementPeso(st.TotalRevenue), Formatters.Count(revenueCount, "item", "items"), UiTheme.Success)
        bandTotals.SetValues(1, Formatters.StatementPeso(st.TotalExpenses), Formatters.Count(st.Facts.Count - revenueCount, "item", "items"), UiTheme.Danger)
        bandTotals.SetValues(2, Formatters.StatementPeso(st.NetIncome), If(st.IsLoss, "More expenses than revenue (net loss)", "Net income"),
                             If(st.IsLoss, UiTheme.Danger, UiTheme.Success))
        Dim names As Dictionary(Of Integer, String) = st.CategoryNames()
        For Each f In st.Facts
            Dim row As DataGridViewRow = dgvFacts.Rows(dgvFacts.Rows.Add(f.FactDate, f.RefNo, f.Description, CategoryOf(f, names), FactType(f), f.Amount))
            row.Tag = f
            row.Cells("colDesc").ToolTipText = f.Description & If(f.Party.Length > 0, "  ·  " & f.Party, "")
        Next
        dgvFacts.ClearSelection()
    End Sub

    Private Shared Function CategoryOf(f As ReportFact, names As Dictionary(Of Integer, String)) As String
        Dim name As String = Nothing
        Return If(names.TryGetValue(f.AccountId, name), name, f.GroupName)
    End Function

    ''' <summary>"Revenue" or "Expense" (Cost of Services and Operating Expenses).</summary>
    Private Shared Function FactType(f As ReportFact) As String
        Return If(f.Kind = ReportRules.KindRevenue, "Revenue", "Expense")
    End Function

    Private Shared Function PercentHeader(st As IncomeStatement) As String
        Return If(st IsNot Nothing AndAlso st.IsComparison, "% of Total", "% of Revenue")
    End Function

    ''' <summary>What to do about the left-out items: approve, post the drafts, or both.</summary>
    Private Shared Function ExcludedActionText(x As ExcludedSummary) As String
        Dim them As String = If(x.Total = 1, "it", "them")
        If x.DraftJournals = x.Total Then
            Return $"Post {If(x.Total = 1, "the draft", "the drafts")} and generate again to include {them}."
        End If
        If x.DraftJournals = 0 Then Return $"Approve {them} and generate again to include {them}."
        Return "Approve them (or post the drafts) and generate again to include them."
    End Function

    Private Sub SetBusy(value As Boolean)
        _busy = value
        UseWaitCursor = value
        UpdateButtons()
        cardReport.Invalidate()
        pnlPage.Invalidate()
    End Sub

    Private Sub UpdateButtons()
        Dim idle As Boolean = _allowed AndAlso Not _busy
        Dim has As Boolean = idle AndAlso _statement IsNot Nothing
        btnGenerate.Enabled = idle
        btnGenerate.Text = If(_busy, "Working…", "Generate")
        btnClear.Enabled = idle
        btnHistory.Enabled = idle
        For Each b In New RoundedButton() {btnPreview, btnPrint, btnPdf, btnExcel}
            b.Enabled = has
        Next
        btnRegenerate.Enabled = has
        btnExcluded.Enabled = has
    End Sub

#End Region

#Region "Drill-down and excluded items"

    Private Sub OpenLine(rowIndex As Integer)
        Dim l As StatementLine = TryCast(dgvStatement.Rows(rowIndex).Tag, StatementLine)
        If l Is Nothing OrElse Not l.CanDrillDown OrElse _statement Is Nothing Then Return
        frmReportLineDetails.ShowLine(FindForm(), _statement, l)
    End Sub

    ''' <summary>Opens the income or expense record; a journal row opens its category with that entry's lines.</summary>
    Private Sub OpenFact(rowIndex As Integer)
        Dim f As ReportFact = TryCast(dgvFacts.Rows(rowIndex).Tag, ReportFact)
        If f Is Nothing OrElse _statement Is Nothing Then Return
        Select Case f.Source
            Case ReportRules.SourceIncome : frmRevenueDetails.ShowFor(FindForm(), f.SourceId, RevenueDetailsTab.Details)
            Case ReportRules.SourceExpense : frmExpenseDetails.ShowFor(FindForm(), f.SourceId, ExpenseDetailsTab.Details)
            Case Else
                Dim line As StatementLine = _statement.FindLine(FinancialService.AccountKey(f.Kind, f.AccountId))
                If line IsNot Nothing Then frmReportLineDetails.ShowLine(FindForm(), _statement, line, f)
        End Select
    End Sub

    Private Sub ShowExcluded()
        If _statement Is Nothing OrElse _statement.Excluded.Total = 0 Then Return
        frmReportLineDetails.ShowExcluded(FindForm(), _statement)
    End Sub

#End Region

#Region "Export and print"

    Private Function ReadyToExport() As Boolean
        If Not _allowed OrElse Not Session.IsAdmin Then
            frmMessage.ShowWarning(FindForm(), "Financial Reports", "Financial Reports can be exported and printed by the studio's administrator (owner) only.")
            Return False
        End If
        If _statement IsNot Nothing AndAlso Not _busy Then Return True
        frmMessage.ShowInfo(FindForm(), "Financial Reports", "Generate a report (or open one from Report History) first.")
        Return False
    End Function

    Private Sub RunExport(format As ExportFormat)
        If Not ReadyToExport() Then Return
        ExportUi.Export(Me, BuildExportTable(_statement), format, ExportFileName(_statement))
    End Sub

    Private Sub RunPrint(preview As Boolean)
        If Not ReadyToExport() Then Return
        ExportUi.Print(Me, BuildExportTable(_statement), preview)
    End Sub

    ''' <summary>"Income_Statement_2026-12-01_to_2026-12-31_RPT-000003" (no extension).</summary>
    Public Shared Function ExportFileName(st As IncomeStatement) As String
        Dim name As String = $"{st.ReportType.Replace(" ", "_")}_{st.StartDate:yyyy-MM-dd}_to_{st.EndDate:yyyy-MM-dd}"
        If st.ReportNo.Length > 0 Then name &= "_" & st.ReportNo
        Return ExportService.SafeFileName(name)
    End Function

    ''' <summary>
    ''' The statement as an export: Line / Amount / % of Revenue with section, subtotal and grand-total rows, indents,
    ''' negatives in red parentheses; the period, basis, report no. and what was left out as header lines. Audit rows
    ''' for Export / Print go on report_history with the report's id.
    ''' </summary>
    Public Shared Function BuildExportTable(st As IncomeStatement) As ExportTable
        Dim t As New ExportTable With {
            .Title = st.ReportType, .ScreenName = "Financial Reports", .SourceTable = FinancialService.HistoryTable,
            .SourceRecordId = If(st.HistoryId > 0, CType(st.HistoryId, Integer?), Nothing), .RequiresAdmin = True, .PreferPortrait = True}
        t.Columns.Add(New ExportColumn("Line", ExportColumnKind.Text, weight:=300))
        t.Columns.Add(New ExportColumn("Amount", ExportColumnKind.Amount, weight:=120) With {.NegativeInParens = True})
        t.Columns.Add(New ExportColumn(PercentHeader(st), ExportColumnKind.Percent, weight:=90) With {.NegativeInParens = True})
        For Each l In st.Lines
            Dim pct As Object = If(l.PercentOfRevenue.HasValue, CObj(l.PercentOfRevenue.Value), If(l.Amount.HasValue, "—", ""))
            Dim amount As Object = If(l.Amount.HasValue, CObj(l.Amount.Value), "")
            Dim mark As ExportRowMark = ExportRowMark.None
            Select Case l.Kind
                Case StatementLineKind.SectionHeader : mark = ExportRowMark.Section
                Case StatementLineKind.Subtotal, StatementLineKind.GrossProfit : mark = ExportRowMark.Subtotal
                Case StatementLineKind.NetIncome : mark = ExportRowMark.GrandTotal
                Case StatementLineKind.Empty : mark = ExportRowMark.Inactive
            End Select
            t.Rows.Add(New ExportRow With {.Values = {l.Label, amount, pct}, .Mark = mark, .Indent = IndentOf(l.Kind)})
        Next
        t.FilterLines.Add("Period: " & st.PeriodLabel)
        t.FilterLines.Add("Basis: " & st.BasisDescription)
        If st.ReportNo.Length > 0 Then
            ' The export's own "Generated by … on …" line says who produced this file and when; a saved report opened
            ' from history also says when and by whom it was generated, since that can be a different day and user.
            t.FilterLines.Add($"Report: {st.ReportNo}" &
                              If(st.RegeneratedFromNo.Length > 0, ", regenerated from " & st.RegeneratedFromNo, "") &
                              If(st.FromHistory, $" (saved report generated by {st.GeneratedBy} on " &
                                                 st.GeneratedAt.ToString("MMM d, yyyy h:mm tt", Formatters.Culture) & ", shown as saved)", ""))
        Else
            t.FilterLines.Add("Report: not saved to Report History")
        End If
        If st.Excluded.Total > 0 Then t.FilterLines.Add("Not included: " & st.Excluded.WarningText())
        If st.ClosedPeriods.Count > 0 Then t.FilterLines.Add("Closed accounting periods in this range: " & String.Join(", ", st.ClosedPeriods))
        t.Legend = "Only approved transactions and posted journal entries are counted. Amounts in parentheses are negative" &
                   If(st.IsLoss, " (this period is a net loss)", "") & "."
        If st.IsComparison Then
            t.ChartPng = ReportChart.ToPng(st)
            t.Detail = TransactionsTable(st, t.FilterLines)
        End If
        Return t
    End Function

    ''' <summary>
    ''' The transactions of Revenue vs Expenses, in report order (by date). It has no totals row: that would add revenue
    ''' and expenses together, and the totals are in the first table.
    ''' </summary>
    Private Shared Function TransactionsTable(st As IncomeStatement, filterLines As IEnumerable(Of String)) As ExportTable
        Dim t As New ExportTable With {.Title = st.ReportType & " — Transactions", .ScreenName = "Transactions", .RequiresAdmin = True, .PreferPortrait = True}
        t.Columns.Add(New ExportColumn("Date", ExportColumnKind.Date, weight:=90))
        t.Columns.Add(New ExportColumn("Number", ExportColumnKind.Text, weight:=90))
        t.Columns.Add(New ExportColumn("Description", ExportColumnKind.Text, weight:=260))
        t.Columns.Add(New ExportColumn("Category", ExportColumnKind.Text, weight:=150))
        t.Columns.Add(New ExportColumn("Type", ExportColumnKind.Text, weight:=70))
        t.Columns.Add(New ExportColumn("Amount", ExportColumnKind.Amount, weight:=110) With {.NegativeInParens = True})
        t.FilterLines.AddRange(filterLines)
        Dim names As Dictionary(Of Integer, String) = st.CategoryNames()
        For Each f In st.Facts
            t.Rows.Add(New ExportRow With {.Values = {f.FactDate, f.RefNo, f.Description, CategoryOf(f, names), FactType(f), f.Amount}})
        Next
        Return t
    End Function

#End Region

    Private Sub ShowNotice(kind As MessageKind, message As String)
        ntcNotice.Width = Math.Max(ntcNotice.Width, cardFilters.Width)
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

    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        Select Case keyData
            Case Keys.Control Or Keys.G
                If _allowed Then GenerateReport()
                Return True
            Case Keys.Control Or Keys.P
                If _statement IsNot Nothing Then RunPrint(preview:=True)
                Return True
        End Select
        Return MyBase.ProcessCmdKey(msg, keyData)
    End Function

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then tips.Dispose()
        MyBase.Dispose(disposing)
    End Sub

    ''' <summary>The studio name arrived after the screen opened (frmMain loads the settings after it is shown).</summary>
    Public Sub SetStudioName(studioName As String) Implements IStudioNameScreen.SetStudioName
        _studioName = If(studioName, "")
        pnlPage.Invalidate()
    End Sub

End Class
