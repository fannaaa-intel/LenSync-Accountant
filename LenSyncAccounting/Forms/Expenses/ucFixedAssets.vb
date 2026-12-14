Imports MySql.Data.MySqlClient

''' <summary>
''' Fixed Assets (administrator only), Phase 7.5. The register of equipment capitalised from expenses, with each
''' asset's straight-line depreciation schedule. Post depreciation creates the month's Draft journal entry
''' (catching up months never run); Dispose stops future depreciation. Opened from Expenses (header button) and
''' the dashboard's "Depreciation not posted"; the role is checked by frmMain, here, and by FixedAssetRepository.
''' </summary>
Public Class ucFixedAssets
    Inherits UserControl
    Implements IStudioNameScreen

    ''' <summary>Back to Expenses was pressed.</summary>
    Public Event BackRequested As EventHandler
    ''' <summary>Open Journal Entries (to post the depreciation draft).</summary>
    Public Event JournalRequested As EventHandler
    Public Event DataLoaded As EventHandler

    Private Shared ReadOnly StatusNames As String() = {"All", "Active", "Disposed"}

    Private Const MinContentWidth96 As Integer = 1140
    Private Const PadX96 As Integer = 24
    Private Const TopPad96 As Integer = 18
    Private Const BottomPad96 As Integer = 18
    Private Const Gap96 As Integer = 12
    Private Const KpiHeight96 As Integer = 124
    Private Const CardPad96 As Integer = 16
    Private Const FieldHeight96 As Integer = 40
    Private Const CardMinHeight96 As Integer = 400

    Private ReadOnly pnlPage As New Panel()
    Private _scroller As ContentScroller   ' slim themed bars instead of AutoScroll
    Private ReadOnly btnBack As New RoundedButton()
    Private ReadOnly btnExport As New RoundedButton()
    Private ReadOnly mnuExport As ContextMenuStrip = ThemedMenu.Create()
    Private ReadOnly btnDepreciate As New RoundedButton()
    Private ReadOnly btnThreshold As New RoundedButton()
    Private ReadOnly ntcNotice As New NoticeBar()
    Private ReadOnly kpiAssets As New KpiTile()
    Private ReadOnly kpiAccumulated As New KpiTile()
    Private ReadOnly kpiBook As New KpiTile()
    Private ReadOnly kpiDue As New KpiTile()

    Private ReadOnly card As New RoundedPanel()
    Private ReadOnly swStatus As New SegmentedSwitch()
    Private ReadOnly txtSearch As New RoundedTextBox()
    Private ReadOnly btnDetails As New RoundedButton()
    Private ReadOnly btnDispose As New RoundedButton()
    Private ReadOnly btnExpense As New RoundedButton()
    Private ReadOnly dgvAssets As New ThemedGrid()
    Private ReadOnly dgvSchedule As New ThemedGrid()
    Private ReadOnly tips As New ToolTip()

    Private ReadOnly _allowed As Boolean
    Private ReadOnly _context As String
    Private _studioName As String
    Private _data As FixedAssetPageData
    Private _rows As New List(Of FixedAssetRow)
    Private _schedule As New List(Of DepreciationScheduleLine)
    Private _scheduleFor As Integer
    Private _loadVersion As Integer
    Private _scheduleVersion As Integer
    Private _loading As Boolean
    Private _loadedAt As DateTime?
    Private _busy As Boolean
    Private _suppress As Boolean
    Private _headerTextRight As Integer
    Private _scheduleCaptionTop As Integer

    Public Sub New(Optional context As String = Nothing, Optional studioName As String = "")
        _allowed = AppScreens.CanOpen(AppScreen.FixedAssets)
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

        SetupButton(btnBack, "Back to Payables", RoundedButtonStyle.Secondary, "The Payables screen")
        AddHandler btnBack.Click, Sub(s, e) RaiseEvent BackRequested(Me, EventArgs.Empty)
        SetupButton(btnExport, "Export", RoundedButtonStyle.Secondary, "Export or print the register (administrator)")
        btnExport.IconGlyph = Icons.Download
        btnExport.ShowChevron = True
        ThemedMenu.AddItem(mnuExport, "Export register to Excel…", Icons.Download, Sub() RunExport(ExportFormat.Excel, schedule:=False))
        ThemedMenu.AddItem(mnuExport, "Export register to PDF…", Icons.Document, Sub() RunExport(ExportFormat.Pdf, schedule:=False))
        ThemedMenu.AddItem(mnuExport, "Print register…", Icons.Print, Sub() RunPrint(schedule:=False))
        ThemedMenu.AddSeparator(mnuExport)
        ThemedMenu.AddItem(mnuExport, "Export schedule to Excel…", Icons.Download, Sub() RunExport(ExportFormat.Excel, schedule:=True))
        ThemedMenu.AddItem(mnuExport, "Export schedule to PDF…", Icons.Document, Sub() RunExport(ExportFormat.Pdf, schedule:=True))
        ThemedMenu.AddItem(mnuExport, "Print schedule…", Icons.Print, Sub() RunPrint(schedule:=True))
        AddHandler btnExport.Click, Sub(s, e) ThemedMenu.ShowBelow(mnuExport, btnExport)
        SetupButton(btnDepreciate, "Post depreciation…", RoundedButtonStyle.Primary,
                    "Create the month's depreciation entry (Draft): Dr Depreciation Expense / Cr Accumulated Depreciation")
        btnDepreciate.IconGlyph = Icons.Journal
        AddHandler btnDepreciate.Click, Sub(s, e) PostDepreciation()
        SetupButton(btnThreshold, "Threshold…", RoundedButtonStyle.Secondary, "The smallest equipment expense that can be capitalised")
        AddHandler btnThreshold.Click, Sub(s, e) EditThreshold()
        ntcNotice.Visible = False
        ntcNotice.Cursor = Cursors.Hand
        AddHandler ntcNotice.Click, Sub(s, e) HideNotice()

        kpiAssets.SetContent("Active assets", Icons.CheckList)
        kpiAccumulated.SetContent("Accumulated depreciation", Icons.Journal)
        kpiBook.SetContent("Book value", Icons.Wallet)
        kpiDue.SetContent("Depreciation due", Icons.Warning)
        kpiDue.Highlight = True
        tips.SetToolTip(kpiDue, "Depreciation up to last month that no entry covers yet. Click to post it.")
        AddHandler kpiDue.Click, Sub(s, e) PostDepreciation()
        For Each k In New KpiTile() {kpiAssets, kpiAccumulated, kpiBook}
            k.Cursor = Cursors.Default
            k.TabStop = False
        Next
        For Each k In KpiTiles()
            k.SetValues("—", "Loading…", UiTheme.TextMuted)
        Next

        card.BackColor = UiTheme.White
        card.Radius = UiTheme.RadiusTile
        UiHelper.SetDoubleBuffered(card)
        AddHandler card.Paint, AddressOf PaintCard
        swStatus.Items = StatusNames
        swStatus.AccessibleName = "Status"
        AddHandler swStatus.SelectedIndexChanged, Sub(s, e) If Not _suppress Then FillAssets()
        txtSearch.PlaceholderText = "Search asset no., name, category or expense"
        txtSearch.MaxLength = 100
        txtSearch.AccessibleName = "Search"
        AddHandler txtSearch.TextChanged, Sub(s, e) If Not _suppress Then FillAssets()
        SetupButton(btnDetails, "Details", RoundedButtonStyle.Secondary, "The asset's details, schedule and history")
        SetupButton(btnDispose, "Dispose…", RoundedButtonStyle.Danger, "Sold, broken or lost: stop depreciating it")
        SetupButton(btnExpense, "Open Expense", RoundedButtonStyle.Secondary, "The expense this asset was capitalised from")
        AddHandler btnDetails.Click, Sub(s, e) OpenDetails()
        AddHandler btnDispose.Click, Sub(s, e) DisposeSelected()
        AddHandler btnExpense.Click, Sub(s, e) OpenExpense()

        dgvAssets.AccessibleName = "Fixed assets"
        dgvAssets.AddColumn("colNo", "Asset No.", 96, 100)
        dgvAssets.AddColumn("colName", "Asset", 260, 180)
        dgvAssets.AddColumn("colCategory", "Category", 110, 100)
        dgvAssets.AddColumn("colPurchased", "Purchased", 100, 100, GetType(Date), "MMM d, yyyy")
        dgvAssets.AddColumn("colCost", "Cost", 110, 110, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvAssets.AddColumn("colLife", "Life (mo.)", 76, 76, GetType(Integer), "0", rightAlign:=True)
        dgvAssets.AddColumn("colMonthly", "Per Month", 104, 104, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvAssets.AddColumn("colAccum", "Accumulated", 110, 110, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvAssets.AddColumn("colBook", "Book Value", 110, 110, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvAssets.AddColumn("colExpense", "From Expense", 104, 100)
        dgvAssets.AddColumn("colStatus", "Status", 96, 96)
        dgvAssets.Columns("colAccum").ToolTipText = "Depreciation in posted entries (drafts are not counted until posted)"
        AddHandler dgvAssets.SelectionChanged, Sub(s, e) OnAssetSelected()
        AddHandler dgvAssets.CellPainting, AddressOf PillPainting
        AddHandler dgvAssets.CellFormatting, AddressOf AssetFormatting
        AddHandler dgvAssets.CellDoubleClick, Sub(s, e) If e.RowIndex >= 0 Then OpenDetails()

        dgvSchedule.AccessibleName = "Depreciation schedule of the selected asset"
        dgvSchedule.EmptyText = "Select an asset to see its depreciation schedule."
        dgvSchedule.AddColumn("colMonth", "Month", 120, 110)
        dgvSchedule.AddColumn("colAmount", "Depreciation", 120, 110, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvSchedule.AddColumn("colToDate", "To Date", 120, 110, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvSchedule.AddColumn("colBook", "Book Value After", 130, 120, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvSchedule.AddColumn("colEntry", "Entry", 100, 100)
        dgvSchedule.AddColumn("colState", "Status", 160, 120)
        AddHandler dgvSchedule.CellFormatting, AddressOf ScheduleFormatting

        card.Controls.AddRange(New Control() {swStatus, txtSearch, btnDetails, btnDispose, btnExpense, dgvAssets, dgvSchedule})
        pnlPage.Controls.AddRange(New Control() {btnDepreciate, btnBack, btnExport, btnThreshold, ntcNotice, kpiAssets, kpiAccumulated, kpiBook, kpiDue, card})
        Controls.Add(pnlPage)

        _suppress = True
        swStatus.SelectedIndex = 0
        _suppress = False
        If NavContexts.Is(_context, NavContexts.DepreciationDue) Then
            ShowNotice(MessageKind.Info, "Depreciation for last month hasn't been run. Press Post depreciation, check the lines, then post the draft in Journal Entries.")
        End If
        If Not _allowed Then
            ShowNotice(MessageKind.Error, "Fixed Assets is available to the studio's administrator (owner) only.")
            card.Enabled = False
            btnExport.Visible = False
            btnDepreciate.Visible = False
            btnThreshold.Visible = False
        End If
        Dim order As Control() = {btnDepreciate, btnThreshold, btnExport, btnBack, kpiDue, card}
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
        Dim inCard As Control() = {swStatus, txtSearch, dgvAssets, btnDetails, btnDispose, btnExpense, dgvSchedule}
        For i As Integer = 0 To inCard.Length - 1
            inCard(i).TabIndex = i
        Next
        ResumeLayout(False)
    End Sub

    Private Sub SetupButton(b As RoundedButton, text As String, style As RoundedButtonStyle, tip As String)
        b.Text = text
        b.ButtonStyle = style
        b.AccessibleName = text
        tips.SetToolTip(b, tip)
    End Sub

    Private Function KpiTiles() As KpiTile()
        Return {kpiAssets, kpiAccumulated, kpiBook, kpiDue}
    End Function

    Public ReadOnly Property Assets As List(Of FixedAssetRow)
        Get
            Return _rows
        End Get
    End Property

    ''' <summary>Selects an asset by number (render tool); True when found.</summary>
    Public Function SelectAsset(assetNo As String) As Boolean
        For Each row As DataGridViewRow In dgvAssets.Rows
            Dim r As FixedAssetRow = TryCast(row.Tag, FixedAssetRow)
            If r IsNot Nothing AndAlso r.AssetNo = assetNo Then
                dgvAssets.ClearSelection()
                dgvAssets.CurrentCell = row.Cells(0)
                row.Selected = True
                Return True
            End If
        Next
        Return False
    End Function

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
        For Each b In New RoundedButton() {btnBack, btnExport, btnThreshold, btnDepreciate}
            If b IsNot btnBack AndAlso Not _allowed Then Continue For
            Dim bw As Integer = If(b Is btnExport OrElse b Is btnDepreciate, b.PreferredWidth(Nothing), TextRenderer.MeasureText(b.Text, b.Font).Width + Dpi(30))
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

    Private Sub ArrangeCard()
        Dim pad As Integer = Dpi(CardPad96)
        Dim fh As Integer = Dpi(FieldHeight96)
        Dim gap As Integer = Dpi(8)
        Dim inner As Integer = card.Width - pad * 2
        swStatus.Bounds = New Rectangle(pad, pad, Math.Max(swStatus.PreferredWidth(), Dpi(240)), fh)
        Dim x As Integer = swStatus.Right + gap
        Dim right As Integer = card.Width - pad
        For Each b In New RoundedButton() {btnExpense, btnDispose, btnDetails}
            Dim bw As Integer = TextRenderer.MeasureText(b.Text, b.Font).Width + Dpi(28)
            b.Bounds = New Rectangle(right - bw, pad, bw, fh)
            right = b.Left - gap
        Next
        txtSearch.Bounds = New Rectangle(x, pad, Math.Max(Dpi(160), right - Dpi(12) - x), fh)

        Dim top As Integer = pad + fh + Dpi(12)
        Dim bottom As Integer = card.Height - pad
        Dim schedH As Integer = Math.Max(Dpi(150), CInt((bottom - top) * 0.42))
        Dim captionH As Integer = UiTheme.FontLabel.Height + Dpi(8)
        dgvAssets.Bounds = New Rectangle(pad, top, inner, Math.Max(Dpi(120), bottom - top - schedH - captionH - Dpi(14)))
        _scheduleCaptionTop = dgvAssets.Bottom + Dpi(14)
        dgvSchedule.Bounds = New Rectangle(pad, _scheduleCaptionTop + captionH, inner, Math.Max(Dpi(80), bottom - _scheduleCaptionTop - captionH))
        card.Invalidate()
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
        TextRenderer.DrawText(g, AppScreens.Title(AppScreen.FixedAssets), UiTheme.FontGreeting,
                              New Rectangle(x - Dpi(2), y, textW, UiTheme.FontGreeting.Height), UiTheme.TextPrimary, one)
        y += UiTheme.FontGreeting.Height + Dpi(4)
        Dim sub_ As String = "Equipment from expenses, depreciated monthly."
        If _data IsNot Nothing Then sub_ &= $" Threshold {Formatters.Peso(_data.Threshold)}."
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
        Dim a As FixedAssetRow = Selected()
        Dim caption As String = If(a Is Nothing, "Depreciation schedule",
                                   $"Depreciation schedule of {a.AssetNo}  ·  {Formatters.Peso(a.MonthlyAmount)} a month, " &
                                   $"{FixedAssetRules.MonthName(a.DepreciationStart)} to {FixedAssetRules.MonthName(a.LastMonth)}  ·  " &
                                   $"salvage {Formatters.Peso(a.SalvageValue)}" &
                                   If(a.IsActive, "", $"  ·  disposed {a.DisposedDate.Value.ToString("MMM d, yyyy", Formatters.Culture)}: {a.DisposeReason}"))
        TextRenderer.DrawText(g, caption, UiTheme.FontLabel, New Rectangle(pad, _scheduleCaptionTop, card.Width - pad * 2, UiTheme.FontLabel.Height),
                              UiTheme.TextPrimary, one)
    End Sub

    Private Sub PillPainting(sender As Object, e As DataGridViewCellPaintingEventArgs)
        If e.RowIndex < 0 OrElse e.ColumnIndex < 0 Then Return
        If dgvAssets.Columns(e.ColumnIndex).Name <> "colStatus" Then Return
        Dim text As String = Convert.ToString(e.Value)
        Dim colors As Tuple(Of Color, Color) = ThemedGrid.PillColors(text)
        ThemedGrid.PaintPillCell(e, text, colors.Item1, colors.Item2)
        e.Handled = True
    End Sub

    Private Sub AssetFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 OrElse e.RowIndex >= dgvAssets.Rows.Count Then Return
        Dim r As FixedAssetRow = TryCast(dgvAssets.Rows(e.RowIndex).Tag, FixedAssetRow)
        If r Is Nothing Then Return
        If Not r.IsActive Then e.CellStyle.ForeColor = UiTheme.TextDisabled
        If dgvAssets.Columns(e.ColumnIndex).Name = "colExpense" AndAlso String.IsNullOrEmpty(TryCast(e.Value, String)) Then
            e.Value = "—"
            e.FormattingApplied = True
        End If
    End Sub

    Private Sub ScheduleFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 OrElse e.RowIndex >= _schedule.Count Then Return
        Dim l As DepreciationScheduleLine = _schedule(e.RowIndex)
        If l.State.Length = 0 Then
            e.CellStyle.ForeColor = UiTheme.TextMuted
        ElseIf l.State.StartsWith(JournalRules.StatusDraft, StringComparison.Ordinal) Then
            e.CellStyle.BackColor = UiTheme.RowUnverified
        End If
        Dim col As String = dgvSchedule.Columns(e.ColumnIndex).Name
        If (col = "colEntry" OrElse col = "colState") AndAlso String.IsNullOrEmpty(TryCast(e.Value, String)) Then
            e.Value = If(col = "colState", If(l.Month <= FixedAssetRules.MonthStart(Date.Today).AddMonths(-1), "Not run yet", "Planned"), "—")
            e.FormattingApplied = True
        End If
    End Sub

#End Region

#Region "Loading"

    Protected Overrides Sub OnLoad(e As EventArgs)
        MyBase.OnLoad(e)
        If _allowed Then Reload()
    End Sub

    Public Async Sub Reload()
        If Not _allowed OrElse (Not IsHandleCreated AndAlso Not Created) Then Return
        _loadVersion += 1
        Dim version As Integer = _loadVersion
        _loading = True
        pnlPage.Invalidate()
        Dim today As Date = Date.Today
        Dim data As FixedAssetPageData = Nothing
        Dim failure As String = Nothing
        Try
            data = Await Task.Run(Function() FixedAssetRepository.LoadPage(today))
        Catch ex As ActionRefusedException
            failure = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Fixed assets load failed.", ex)
            failure = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Fixed assets load failed.", ex)
            failure = "The fixed assets could not be loaded: " & ex.Message
        End Try
        If IsDisposed OrElse version <> _loadVersion Then Return
        _loading = False
        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure & "  Press F5 to try again.")
        Else
            _loadedAt = DateTime.Now
            If ntcNotice.Visible AndAlso ntcNotice.Kind = MessageKind.Error Then HideNotice()
            _data = data
            _scheduleFor = 0
            ShowSummary()
            FillAssets()
        End If
        pnlPage.Invalidate()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Private Sub ShowSummary()
        Dim active = _data.Assets.Where(Function(a) a.IsActive).ToList()
        kpiAssets.SetValues(active.Count.ToString("#,##0", Formatters.Culture), "Cost " & Formatters.Peso(active.Sum(Function(a) a.Cost)), UiTheme.TextPrimary,
                            If(_data.Assets.Count > active.Count, "· " & Formatters.Count(_data.Assets.Count - active.Count, "disposed", "disposed"), ""))
        Dim pending As Decimal = active.Sum(Function(a) a.Pending)
        kpiAccumulated.SetValues(Formatters.Peso(active.Sum(Function(a) a.Accumulated)), "In posted entries", UiTheme.TextMuted,
                                 If(pending > 0D, "· " & Formatters.Peso(pending) & " in drafts", ""))
        kpiBook.SetValues(Formatters.Peso(active.Sum(Function(a) a.BookValue)), "Cost − accumulated depreciation", UiTheme.TextMuted)
        Dim monthName As String = FixedAssetRules.MonthName(_data.SuggestedMonth)
        kpiDue.Highlight = _data.DueThroughSuggested > 0D
        If _data.DueThroughSuggested > 0D Then
            kpiDue.SetValues(Formatters.Peso(_data.DueThroughSuggested), "Not run for " & monthName, UiTheme.DarkGold, "· click to post")
        Else
            Dim run As DepreciationRunInfo = _data.Runs.FirstOrDefault(Function(r) r.Month = _data.SuggestedMonth)
            kpiDue.SetValues(Formatters.Peso(0D), If(run Is Nothing, "Up to date", $"{monthName}: {run.EntryNo} ({run.Status})"), UiTheme.Success)
        End If
    End Sub

    Private Sub FillAssets()
        If _data Is Nothing Then Return
        Dim keep As Integer = If(Selected()?.Id, 0)
        Dim q As String = txtSearch.Text.Trim()
        Dim status As Integer = Math.Max(0, swStatus.SelectedIndex)
        _rows = _data.Assets.Where(
            Function(a)
                If status = 1 AndAlso Not a.IsActive Then Return False
                If status = 2 AndAlso a.IsActive Then Return False
                If q.Length = 0 Then Return True
                Return {a.AssetNo, a.AssetName, a.Category, a.ExpenseNo, a.SupplierName}.Any(Function(t) t.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
            End Function).ToList()
        dgvAssets.EmptyText = If(_data.Assets.Count = 0,
                                 "No fixed assets yet. Capitalise an equipment expense from Payables > All transactions (right-click > Capitalise).",
                                 "No assets match these filters.")
        dgvAssets.Rows.Clear()
        For Each a In _rows
            Dim i As Integer = dgvAssets.Rows.Add(a.AssetNo, a.AssetName, a.Category, a.PurchaseDate, a.Cost, a.UsefulLifeMonths, a.MonthlyAmount,
                                                  a.Accumulated, a.BookValue, a.ExpenseNo, a.Status)
            dgvAssets.Rows(i).Tag = a
        Next
        dgvAssets.ClearSelection()
        Dim target As DataGridViewRow = dgvAssets.Rows.Cast(Of DataGridViewRow)().FirstOrDefault(Function(row) CType(row.Tag, FixedAssetRow).Id = keep)
        If target Is Nothing AndAlso dgvAssets.Rows.Count > 0 Then target = dgvAssets.Rows(0)
        If target IsNot Nothing Then
            dgvAssets.CurrentCell = target.Cells(0)
            target.Selected = True
        End If
        OnAssetSelected()
    End Sub

    Private Function Selected() As FixedAssetRow
        If dgvAssets.SelectedRows.Count = 0 Then Return Nothing
        Return TryCast(dgvAssets.SelectedRows(0).Tag, FixedAssetRow)
    End Function

    Private Async Sub OnAssetSelected()
        Dim a As FixedAssetRow = Selected()
        UpdateButtons()
        card.Invalidate()
        If a Is Nothing Then
            dgvSchedule.Rows.Clear()
            _schedule = New List(Of DepreciationScheduleLine)
            _scheduleFor = 0
            Return
        End If
        If a.Id = _scheduleFor Then Return
        _scheduleVersion += 1
        Dim version As Integer = _scheduleVersion
        Dim id As Integer = a.Id
        Dim lines As List(Of DepreciationScheduleLine) = Nothing
        Try
            lines = Await Task.Run(Function() FixedAssetRepository.GetSchedule(id))
        Catch ex As Exception When TypeOf ex Is MySqlException OrElse TypeOf ex Is ActionRefusedException
            AppLog.Error("Depreciation schedule load failed.", ex)
            lines = New List(Of DepreciationScheduleLine)
        End Try
        If IsDisposed OrElse version <> _scheduleVersion Then Return
        _schedule = lines
        _scheduleFor = id
        dgvSchedule.Rows.Clear()
        For Each l In lines
            dgvSchedule.Rows.Add(l.Month.ToString("MMM yyyy", Formatters.Culture), l.Scheduled, l.ScheduledToDate, l.BookValueAfter, l.EntryNo, l.State)
        Next
        dgvSchedule.ClearSelection()
        Dim firstOpen As Integer = lines.FindIndex(Function(l) l.State.Length = 0)
        If firstOpen > 3 Then dgvSchedule.FirstDisplayedScrollingRowIndex = firstOpen - 3
        card.Invalidate()
    End Sub

    Private Sub UpdateButtons()
        Dim a As FixedAssetRow = Selected()
        Dim idle As Boolean = Not _busy AndAlso _allowed
        btnDetails.Enabled = idle AndAlso a IsNot Nothing
        btnDispose.Enabled = idle AndAlso a IsNot Nothing AndAlso a.IsActive
        btnExpense.Enabled = idle AndAlso a IsNot Nothing AndAlso a.ExpenseId.HasValue
        btnExpense.Text = If(a IsNot Nothing AndAlso a.ExpenseNo.Length > 0, "Open " & a.ExpenseNo, "Open Expense")
        btnDepreciate.Enabled = idle
        btnThreshold.Enabled = idle AndAlso _data IsNot Nothing
        ArrangeCard()
    End Sub

#End Region

    ''' <summary>The capitalisation threshold (studio_settings; it was in Settings > Accounting before Phase 11.2).</summary>
    Private Sub EditThreshold()
        If Not _allowed OrElse _busy OrElse _data Is Nothing Then Return
        Using dlg As New frmEquipmentThreshold(_data.Threshold)
            If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return
            ShowNotice(MessageKind.Success, $"Equipment of {Formatters.Peso(dlg.Threshold)} or more can now be capitalised. Assets already recorded don't change.")
        End Using
        Reload()
    End Sub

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

    Private Function ReadyToExport(schedule As Boolean) As Boolean
        If Not _allowed OrElse Not Session.IsAdmin Then
            frmMessage.ShowWarning(FindForm(), "Export", "Fixed Assets can be exported and printed by the studio's administrator (owner) only.")
            Return False
        End If
        If _data Is Nothing OrElse _loading Then
            frmMessage.ShowInfo(FindForm(), "Export", "Wait until the list has finished loading, then try again.")
            Return False
        End If
        If schedule AndAlso (Selected() Is Nothing OrElse _scheduleFor <> Selected().Id) Then
            frmMessage.ShowInfo(FindForm(), "Export", "Select an asset first: its schedule is exported.")
            Return False
        End If
        Return True
    End Function

    Private Sub RunExport(format As ExportFormat, schedule As Boolean)
        If Not ReadyToExport(schedule) Then Return
        ExportUi.Export(Me, If(schedule, BuildScheduleTable(), BuildExportTable()), format, ExportFileName(schedule))
    End Sub

    Private Sub RunPrint(schedule As Boolean)
        If Not ReadyToExport(schedule) Then Return
        ExportUi.Print(Me, If(schedule, BuildScheduleTable(), BuildExportTable()))
    End Sub

    Public Function ExportFileName(schedule As Boolean) As String
        Dim stamp As String = Date.Today.ToString("yyyy-MM-dd", Globalization.CultureInfo.InvariantCulture)
        If schedule AndAlso Selected() IsNot Nothing Then Return $"Depreciation_Schedule_{Selected().AssetNo}_{stamp}"
        Return "Fixed_Assets_" & stamp
    End Function

    ''' <summary>The register as listed (status tab, search, sort, visible columns); disposed assets grey like the grid.</summary>
    Public Function BuildExportTable() As ExportTable
        Dim t As ExportTable = ExportService.FromGrid(dgvAssets, AppScreens.Title(AppScreen.FixedAssets), "Fixed Asset Register",
            Function(row)
                Dim r As FixedAssetRow = TryCast(row.Tag, FixedAssetRow)
                Return If(r IsNot Nothing AndAlso Not r.IsActive, ExportRowMark.Inactive, ExportRowMark.None)
            End Function)
        t.RequiresAdmin = True
        t.SourceTable = FixedAssetRules.Table
        t.FilterLines.Add("As of " & Date.Today.ToString("MMM d, yyyy", Formatters.Culture))
        t.FilterLines.Add("Tab: " & StatusNames(Math.Max(0, swStatus.SelectedIndex)))
        If txtSearch.Text.Trim().Length > 0 Then t.FilterLines.Add("Search: """ & txtSearch.Text.Trim() & """")
        Dim sort As String = ExportService.SortText(dgvAssets)
        If sort.Length > 0 Then t.FilterLines.Add(sort)
        t.SetTotal("Cost", _rows.Sum(Function(a) a.Cost))
        t.SetTotal("Accumulated", _rows.Sum(Function(a) a.Accumulated))
        t.SetTotal("Book Value", _rows.Sum(Function(a) a.BookValue))
        t.TotalsLabel = "Total: " & Formatters.Count(_rows.Count, "asset", "assets")
        t.Legend = "Straight-line depreciation. Accumulated = posted depreciation entries only.  Grey text: disposed."
        If _data IsNot Nothing Then
            t.AddSummary("Capitalisation threshold", Formatters.Peso(_data.Threshold))
            t.AddSummary("Depreciation due (" & FixedAssetRules.MonthName(_data.SuggestedMonth) & ")", Formatters.Peso(_data.DueThroughSuggested))
        End If
        Return t
    End Function

    ''' <summary>The selected asset's schedule, month by month.</summary>
    Public Function BuildScheduleTable() As ExportTable
        Dim a As FixedAssetRow = Selected()
        Dim t As ExportTable = ExportService.FromGrid(dgvSchedule, AppScreens.Title(AppScreen.FixedAssets), "Depreciation Schedule",
            Function(row) ExportRowMark.None)
        t.RequiresAdmin = True
        t.SourceTable = FixedAssetRules.Table
        If a IsNot Nothing Then
            t.FilterLines.Add($"{a.AssetNo} {a.AssetName} ({a.Category})")
            t.FilterLines.Add($"Cost {Formatters.Peso(a.Cost)}, salvage {Formatters.Peso(a.SalvageValue)}, {a.UsefulLifeMonths} months from {FixedAssetRules.MonthName(a.DepreciationStart)}")
            t.SetTotal("Depreciation", _schedule.Sum(Function(l) l.Scheduled))
            t.TotalsLabel = "Total: " & Formatters.Count(_schedule.Count, "month", "months")
            t.AddSummary("Accumulated (posted)", Formatters.Peso(a.Accumulated))
            t.AddSummary("Book value", Formatters.Peso(a.BookValue))
        End If
        t.Legend = "Straight-line: (cost − salvage) × months ÷ useful life, rounded to the centavo; the last month evens out the rounding."
        Return t
    End Function

#End Region

#Region "Actions"

    Private Sub PostDepreciation()
        If Not _allowed OrElse _busy Then Return
        Dim month As Date? = If(_data Is Nothing, CType(Nothing, Date?), _data.SuggestedMonth)
        Dim entryNo As String = frmPostDepreciation.ShowFor(FindForm(), month)
        If entryNo Is Nothing Then Return
        ShowNotice(MessageKind.Success, $"Created Draft {entryNo}. Open Journal Entries to check and post it; the depreciation counts once posted.")
        Reload()
        If frmMessage.Confirm(FindForm(), "Post depreciation", $"Draft {entryNo} was created. Open Journal Entries now to check and post it?",
                              "Open Journal Entries", "Later") Then
            RaiseEvent JournalRequested(Me, EventArgs.Empty)
        End If
    End Sub

    Private Sub OpenDetails()
        Dim a As FixedAssetRow = Selected()
        If a Is Nothing Then Return
        If frmFixedAssetDetails.ShowFor(FindForm(), a.Id) Then Reload()
    End Sub

    Private Sub DisposeSelected()
        Dim a As FixedAssetRow = Selected()
        If a Is Nothing OrElse Not a.IsActive Then Return
        If frmFixedAssetDetails.AskDispose(FindForm(), a) Then
            ShowNotice(MessageKind.Success, $"{a.AssetNo} was disposed of. It won't be depreciated after the disposal month.")
            Reload()
        End If
    End Sub

    Private Sub OpenExpense()
        Dim a As FixedAssetRow = Selected()
        If a Is Nothing OrElse Not a.ExpenseId.HasValue Then Return
        frmExpenseDetails.ShowFor(FindForm(), a.ExpenseId.Value)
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

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then tips.Dispose()
        MyBase.Dispose(disposing)
    End Sub

    Public Sub SetStudioName(studioName As String) Implements IStudioNameScreen.SetStudioName
        _studioName = If(studioName, "")
        pnlPage.Invalidate()
    End Sub

End Class
