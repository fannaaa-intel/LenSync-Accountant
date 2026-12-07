Imports MySql.Data.MySqlClient

''' <summary>
''' Journal Entries (administrator only), Phase 5. Lists entries (filter by status, search, dates), shows the
''' selected entry's debit / credit lines, and lets the administrator Post a balanced Draft, Reverse a posted
''' entry (a new posted entry with debits and credits swapped, linked to the original) or Void a Draft.
''' Posted entries are never edited. Only posted lines count in the totals, so posting an expense adjustment
''' changes the dashboard's Expenses and Net Income. Opened from Expenses (header button) and the dashboard's
''' "Journal entries to post"; the role is checked by frmMain, here, and by JournalRepository.
''' </summary>
Public Class ucJournalEntries
    Inherits UserControl
    Implements IStudioNameScreen

    Public Event CloseRequested As EventHandler
    ''' <summary>Back to Expenses was pressed.</summary>
    Public Event BackRequested As EventHandler
    Public Event DataLoaded As EventHandler

    Private Shared ReadOnly StatusNames As String() = {"All", "Draft", "Posted", "Void"}
    Private Shared ReadOnly PresetNames As String() =
        {"Today", "This week", "This month", "This year (fiscal)", "Last 30 days", "All dates"}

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
    Private ReadOnly btnBack As New RoundedButton()
    Private ReadOnly btnClose As New RoundedButton()
    Private ReadOnly btnExport As New RoundedButton()      ' opens mnuExport (administrator)
    Private ReadOnly mnuExport As ContextMenuStrip = ThemedMenu.Create()
    Private ReadOnly ntcNotice As New NoticeBar()
    Private ReadOnly kpiDrafts As New KpiTile()
    Private ReadOnly kpiPosted As New KpiTile()
    Private ReadOnly kpiReversed As New KpiTile()
    Private ReadOnly kpiVoid As New KpiTile()

    Private ReadOnly card As New RoundedPanel()
    Private ReadOnly swStatus As New SegmentedSwitch()
    Private ReadOnly txtSearch As New RoundedTextBox()
    Private ReadOnly cboDate As New RoundedDropDown()
    Private ReadOnly btnClear As New RoundedButton()
    Private ReadOnly btnPost As New RoundedButton()
    Private ReadOnly btnReverse As New RoundedButton()
    Private ReadOnly btnVoid As New RoundedButton()
    Private ReadOnly btnExpense As New RoundedButton()
    Private ReadOnly dgvEntries As New ThemedGrid()
    Private ReadOnly dgvLines As New ThemedGrid()
    Private ReadOnly tips As New ToolTip()
    Private ReadOnly searchTimer As New System.Windows.Forms.Timer() With {.Interval = 400}

    Private ReadOnly _allowed As Boolean
    Private ReadOnly _context As String
    Private _studioName As String
    Private _entries As New List(Of JournalEntryRow)
    Private _all As New List(Of JournalEntryRow)
    Private _filter As JournalFilter
    Private _lines As New List(Of JournalLine)
    Private _linesFor As Integer
    Private _loadVersion As Integer
    Private _linesVersion As Integer
    Private _loading As Boolean
    Private _loadedAt As DateTime?
    Private _busy As Boolean
    Private _suppress As Boolean
    Private _headerTextRight As Integer
    Private _linesCaptionTop As Integer

    Public Sub New(Optional context As String = Nothing, Optional studioName As String = "")
        _allowed = AppScreens.CanOpen(AppScreen.JournalEntries)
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

        SetupButton(btnBack, "Back to Expenses", RoundedButtonStyle.Secondary, "The Expenses screen")
        SetupButton(btnClose, "Close", RoundedButtonStyle.Secondary, "Back to the dashboard")
        AddHandler btnBack.Click, Sub(s, e) RaiseEvent BackRequested(Me, EventArgs.Empty)
        AddHandler btnClose.Click, Sub(s, e) RaiseEvent CloseRequested(Me, EventArgs.Empty)
        SetupButton(btnExport, "Export", RoundedButtonStyle.Secondary, "Export or print the entries listed (administrator)")
        btnExport.IconGlyph = Icons.Download
        btnExport.ShowChevron = True
        ThemedMenu.AddItem(mnuExport, "Export to Excel…", Icons.Download, Sub() RunExport(ExportFormat.Excel))
        ThemedMenu.AddItem(mnuExport, "Export to PDF…", Icons.Document, Sub() RunExport(ExportFormat.Pdf))
        ThemedMenu.AddSeparator(mnuExport)
        ThemedMenu.AddItem(mnuExport, "Print…", Icons.Print, Sub() RunPrint())
        AddHandler btnExport.Click, Sub(s, e) ThemedMenu.ShowBelow(mnuExport, btnExport)
        ntcNotice.Visible = False
        ntcNotice.Cursor = Cursors.Hand
        AddHandler ntcNotice.Click, Sub(s, e) HideNotice()

        kpiDrafts.SetContent("Drafts to post", Icons.Journal)
        kpiDrafts.Highlight = True
        kpiPosted.SetContent("Posted", Icons.CheckList)
        kpiReversed.SetContent("Reversed", Icons.Refresh)
        kpiVoid.SetContent("Void", Icons.Clear)
        tips.SetToolTip(kpiDrafts, "Drafts don't count in any total until they are posted. Click to list them.")
        AddHandler kpiDrafts.Click, Sub(s, e) swStatus.SelectedIndex = CInt(JournalStatusFilter.Draft)
        For Each k In New KpiTile() {kpiPosted, kpiReversed, kpiVoid}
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
        AddHandler swStatus.SelectedIndexChanged, Sub(s, e) If Not _suppress Then Reload()
        txtSearch.PlaceholderText = "Search no. or description"
        txtSearch.MaxLength = 100
        txtSearch.AccessibleName = "Search"
        AddHandler txtSearch.TextChanged,
            Sub(s, e)
                If _suppress Then Return
                searchTimer.Stop()
                searchTimer.Start()
            End Sub
        AddHandler searchTimer.Tick, Sub(s, e) Reload()
        cboDate.Items = PresetNames
        cboDate.AccessibleName = "Dates"
        AddHandler cboDate.SelectedIndexChanged, Sub(s, e) If Not _suppress Then Reload()
        SetupButton(btnClear, "Clear", RoundedButtonStyle.Ghost, "Clear search and filters")
        AddHandler btnClear.Click, Sub(s, e) ClearFilters()
        SetupButton(btnPost, "Post", RoundedButtonStyle.Primary, "Post the balanced Draft: its lines count in the totals from its date")
        SetupButton(btnReverse, "Reverse", RoundedButtonStyle.Secondary,
                    "Cancel a posted entry with a new posted entry (debits and credits swapped), dated today")
        SetupButton(btnVoid, "Void", RoundedButtonStyle.Danger, "Cancel a Draft that shouldn't be posted (kept, with the reason)")
        SetupButton(btnExpense, "Open Expense", RoundedButtonStyle.Secondary, "The expense record this entry adjusts")
        AddHandler btnPost.Click, Sub(s, e) PostSelected()
        AddHandler btnReverse.Click, Sub(s, e) ReverseSelected()
        AddHandler btnVoid.Click, Sub(s, e) VoidSelected()
        AddHandler btnExpense.Click, Sub(s, e) OpenExpense()

        dgvEntries.AccessibleName = "Journal entries"
        dgvEntries.AddColumn("colNo", "Entry No.", 100, 104)
        dgvEntries.AddColumn("colDate", "Entry Date", 100, 104, GetType(Date), "MMM d, yyyy")
        dgvEntries.AddColumn("colType", "Type", 96, 100)
        dgvEntries.AddColumn("colRef", "Reference", 100, 100)
        dgvEntries.AddColumn("colDesc", "Description", 420, 200)
        dgvEntries.AddColumn("colAmount", "Amount", 104, 110, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvEntries.AddColumn("colBy", "Created / Posted by", 150, 140)
        dgvEntries.AddColumn("colStatus", "Status", 100, 104)
        dgvEntries.Columns("colAmount").ToolTipText = "Total debits (= total credits when balanced)"
        AddHandler dgvEntries.SelectionChanged, Sub(s, e) OnEntrySelected()
        AddHandler dgvEntries.CellPainting, AddressOf PillPainting
        AddHandler dgvEntries.CellFormatting, AddressOf EntryFormatting
        AddHandler dgvEntries.CellDoubleClick, Sub(s, e) If e.RowIndex >= 0 Then OpenExpense()

        dgvLines.AccessibleName = "Lines of the selected entry"
        dgvLines.EmptyText = "Select an entry to see its lines."
        dgvLines.AddColumn("colLine", "#", 30, 40)
        dgvLines.AddColumn("colAccount", "Account", 220, 200)
        dgvLines.AddColumn("colKind", "Account Type", 140, 130)
        dgvLines.AddColumn("colDesc", "Description", 360, 200)
        dgvLines.AddColumn("colDebit", "Debit", 110, 110, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvLines.AddColumn("colCredit", "Credit", 110, 110, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        AddHandler dgvLines.CellFormatting,
            Sub(s, e)
                If e.Value IsNot Nothing AndAlso TypeOf e.Value Is Decimal AndAlso CDec(e.Value) = 0D Then
                    e.Value = ""
                    e.FormattingApplied = True
                End If
            End Sub

        card.Controls.AddRange(New Control() {swStatus, txtSearch, cboDate, btnClear, btnPost, btnReverse, btnVoid, btnExpense,
                                              dgvEntries, dgvLines})
        pnlPage.Controls.AddRange(New Control() {btnBack, btnClose, btnExport, ntcNotice, kpiDrafts, kpiPosted, kpiReversed, kpiVoid, card})
        Controls.Add(pnlPage)

        _suppress = True
        swStatus.SelectedIndex = If(NavContexts.Is(_context, NavContexts.JournalsToPost), CInt(JournalStatusFilter.Draft), 0)
        cboDate.SelectedIndex = PresetNames.Length - 1   ' All dates
        _suppress = False
        If NavContexts.Is(_context, NavContexts.JournalsToPost) Then
            ShowNotice(MessageKind.Info, "Showing Draft entries waiting to be posted. Check each one's lines, then Post it (or Void it).")
        End If
        If Not _allowed Then
            ShowNotice(MessageKind.Error, "Journal Entries is available to the studio's administrator (owner) only.")
            card.Enabled = False
            btnExport.Visible = False
        End If
        Dim order As Control() = {btnExport, btnBack, btnClose, kpiDrafts, card}
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
        Dim inCard As Control() = {swStatus, txtSearch, cboDate, btnClear, dgvEntries, btnPost, btnReverse, btnVoid, btnExpense, dgvLines}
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
        Return {kpiDrafts, kpiPosted, kpiReversed, kpiVoid}
    End Function

    Public ReadOnly Property Entries As List(Of JournalEntryRow)
        Get
            Return _entries
        End Get
    End Property

    ''' <summary>Selects an entry by number (render tool); True when found.</summary>
    Public Function SelectEntry(entryNo As String) As Boolean
        For Each row As DataGridViewRow In dgvEntries.Rows
            Dim r As JournalEntryRow = TryCast(row.Tag, JournalEntryRow)
            If r IsNot Nothing AndAlso r.EntryNo = entryNo Then
                dgvEntries.ClearSelection()
                dgvEntries.CurrentCell = row.Cells(0)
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
        For Each b In New RoundedButton() {btnClose, btnBack, btnExport}
            If b Is btnExport AndAlso Not _allowed Then Continue For   ' administrator only
            Dim bw As Integer = If(b Is btnExport, b.PreferredWidth(Nothing), TextRenderer.MeasureText(b.Text, b.Font).Width + Dpi(30))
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
        swStatus.Bounds = New Rectangle(pad, pad, Math.Max(swStatus.PreferredWidth(), Dpi(300)), fh)
        Dim x As Integer = swStatus.Right + gap
        Dim right As Integer = card.Width - pad
        For Each b In New RoundedButton() {btnExpense, btnVoid, btnReverse, btnPost}
            Dim bw As Integer = TextRenderer.MeasureText(b.Text, b.Font).Width + Dpi(28)
            b.Bounds = New Rectangle(right - bw, pad, bw, fh)
            right = b.Left - gap
        Next
        Dim clearW As Integer = TextRenderer.MeasureText(btnClear.Text, btnClear.Font).Width + Dpi(28)
        Dim dateW As Integer = Dpi(170)
        Dim searchW As Integer = Math.Max(Dpi(140), right - Dpi(12) - x - dateW - clearW - gap * 2)
        txtSearch.Bounds = New Rectangle(x, pad, searchW, fh)
        cboDate.Bounds = New Rectangle(txtSearch.Right + gap, pad, dateW, fh)
        btnClear.Bounds = New Rectangle(cboDate.Right + gap, pad, clearW, fh)

        Dim top As Integer = pad + fh + Dpi(12)
        Dim bottom As Integer = card.Height - pad
        Dim linesH As Integer = Math.Max(Dpi(150), CInt((bottom - top) * 0.38))
        Dim captionH As Integer = UiTheme.FontLabel.Height + Dpi(8)
        Dim totalsH As Integer = UiTheme.FontSmall.Height + Dpi(6)
        dgvEntries.Bounds = New Rectangle(pad, top, inner, Math.Max(Dpi(120), bottom - top - linesH - captionH - totalsH - Dpi(14)))
        _linesCaptionTop = dgvEntries.Bottom + Dpi(14)
        dgvLines.Bounds = New Rectangle(pad, _linesCaptionTop + captionH, inner, Math.Max(Dpi(80), bottom - totalsH - _linesCaptionTop - captionH))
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
        TextRenderer.DrawText(g, AppScreens.Title(AppScreen.JournalEntries), UiTheme.FontGreeting,
                              New Rectangle(x - Dpi(2), y, textW, UiTheme.FontGreeting.Height), UiTheme.TextPrimary, one)
        y += UiTheme.FontGreeting.Height + Dpi(4)
        Dim sub_ As String = "Adjustments and corrections. Drafts don't count until posted; posted entries are never changed, only reversed."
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
        Dim entry As JournalEntryRow = Selected()
        Dim caption As String = If(entry Is Nothing, "Lines",
                                   $"Lines of {entry.EntryNo}  ·  {entry.EntryType}  ·  {entry.StateText}" &
                                   If(entry.ReversesEntryNo.Length > 0, "  ·  reverses " & entry.ReversesEntryNo, "") &
                                   If(entry.ReversedByNo.Length > 0, "  ·  reversed by " & entry.ReversedByNo, "") &
                                   If(entry.VoidReason.Length > 0, "  ·  void: " & entry.VoidReason, "") &
                                   If(entry.ClosedPeriodName.Length > 0, "  ·  in " & entry.ClosedPeriodName & " (closed)", ""))
        TextRenderer.DrawText(g, caption, UiTheme.FontLabel, New Rectangle(pad, _linesCaptionTop, card.Width - pad * 2, UiTheme.FontLabel.Height),
                              UiTheme.TextPrimary, one)
        Dim y As Integer = dgvLines.Bottom + Dpi(6)
        Dim text As String = ""
        Dim color As Color = UiTheme.TextMuted
        If entry IsNot Nothing AndAlso _linesFor = entry.Id Then
            Dim dr As Decimal = _lines.Sum(Function(l) l.Debit)
            Dim cr As Decimal = _lines.Sum(Function(l) l.Credit)
            Dim balanced As Boolean = dr = cr AndAlso dr > 0D AndAlso _lines.Count >= 2
            text = $"Debits {Formatters.Peso(dr)}  ·  Credits {Formatters.Peso(cr)}  ·  " & If(balanced, "Balanced", "NOT balanced: it can't be posted")
            color = If(balanced, UiTheme.Success, UiTheme.Danger)
            If entry.Status = JournalRules.StatusPosted Then text &= $"  ·  posted by {entry.PostedBy}, {entry.PostedAt:MMM d, yyyy h:mm tt}"
        End If
        TextRenderer.DrawText(g, text, UiTheme.FontSmall, New Rectangle(pad, y, card.Width - pad * 2, UiTheme.FontSmall.Height), color, one)
    End Sub

    Private Sub PillPainting(sender As Object, e As DataGridViewCellPaintingEventArgs)
        If e.RowIndex < 0 OrElse e.ColumnIndex < 0 Then Return
        If dgvEntries.Columns(e.ColumnIndex).Name <> "colStatus" Then Return
        Dim text As String = Convert.ToString(e.Value)
        Dim colors As Tuple(Of Color, Color) = ThemedGrid.PillColors(text)
        ThemedGrid.PaintPillCell(e, text, colors.Item1, colors.Item2)
        e.Handled = True
    End Sub

    Private Sub EntryFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 OrElse e.RowIndex >= dgvEntries.Rows.Count Then Return
        Dim r As JournalEntryRow = TryCast(dgvEntries.Rows(e.RowIndex).Tag, JournalEntryRow)
        If r Is Nothing Then Return
        If r.Status = JournalRules.StatusVoid Then
            e.CellStyle.ForeColor = UiTheme.TextDisabled
        ElseIf r.Status = JournalRules.StatusDraft Then
            e.CellStyle.BackColor = UiTheme.RowUnverified
        End If
        If dgvEntries.Columns(e.ColumnIndex).Name = "colRef" AndAlso String.IsNullOrEmpty(TryCast(e.Value, String)) Then
            e.Value = "—"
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
        searchTimer.Stop()
        _loadVersion += 1
        Dim version As Integer = _loadVersion
        _loading = True
        pnlPage.Invalidate()
        Dim preset As Integer = Math.Max(0, cboDate.SelectedIndex)
        Dim filter As New JournalFilter With {
            .Status = CType(Math.Max(0, swStatus.SelectedIndex), JournalStatusFilter),
            .Search = txtSearch.Text.Trim()}
        Dim today As Date = Date.Today
        Dim result As Tuple(Of List(Of JournalEntryRow), List(Of JournalEntryRow)) = Nothing
        Dim failure As String = Nothing
        Try
            result = Await Task.Run(
                Function()
                    Dim s As StudioSettings = AuthService.GetSettingsOrDefaults()
                    s.Logo?.Dispose()
                    Dim range As Tuple(Of Date, Date) = ucRevenue.PresetRange(CType(preset, ucRevenue.DatePreset), today,
                                                                              s.FiscalYearStartMonth, s.FiscalYearStartDay, today, today)
                    filter.FromDate = range.Item1
                    filter.ToExclusive = range.Item2
                    Dim all As List(Of JournalEntryRow) = JournalRepository.LoadEntries(New JournalFilter With {
                        .FromDate = RevenueRepository.AllDatesFrom, .ToExclusive = RevenueRepository.AllDatesTo})
                    Return Tuple.Create(JournalRepository.LoadEntries(filter), all)
                End Function)
        Catch ex As ActionRefusedException
            failure = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Journal entries load failed.", ex)
            failure = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Journal entries load failed.", ex)
            failure = "The journal entries could not be loaded: " & ex.Message
        End Try
        If IsDisposed OrElse version <> _loadVersion Then Return
        _loading = False
        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure & "  Press F5 to try again.")
        Else
            _loadedAt = DateTime.Now
            If ntcNotice.Visible AndAlso ntcNotice.Kind = MessageKind.Error Then HideNotice()
            _filter = filter
            _all = result.Item2
            ShowSummary(result.Item2)
            FillEntries(result.Item1)
        End If
        pnlPage.Invalidate()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Private Sub ShowSummary(all As List(Of JournalEntryRow))
        Dim drafts = all.Where(Function(r) r.Status = JournalRules.StatusDraft).ToList()
        Dim posted = all.Where(Function(r) r.Status = JournalRules.StatusPosted).ToList()
        Dim reversed = posted.Where(Function(r) r.ReversedByNo.Length > 0).ToList()
        Dim void = all.Where(Function(r) r.Status = JournalRules.StatusVoid).ToList()
        kpiDrafts.SetValues(drafts.Count.ToString("#,##0", Formatters.Culture), If(drafts.Count > 0, Formatters.Peso(drafts.Sum(Function(r) r.TotalDebit)), "Nothing waiting"),
                            UiTheme.DarkGold, If(drafts.Count > 0, "· not in totals yet", ""))
        kpiPosted.SetValues(posted.Count.ToString("#,##0", Formatters.Culture), "In the totals", UiTheme.Success,
                            "· " & Formatters.Count(posted.Where(Function(r) r.EntryType = JournalRules.TypeReversal).Count(), "reversal", "reversals"))
        kpiReversed.SetValues(reversed.Count.ToString("#,##0", Formatters.Culture), "Cancelled by a reversal", UiTheme.TextMuted)
        kpiVoid.SetValues(void.Count.ToString("#,##0", Formatters.Culture), "Drafts never posted", UiTheme.TextMuted)
    End Sub

    Private Sub FillEntries(rows As List(Of JournalEntryRow))
        Dim keep As Integer = If(Selected()?.Id, 0)
        _entries = rows
        dgvEntries.EmptyText = If(swStatus.SelectedIndex = CInt(JournalStatusFilter.Draft), "No drafts waiting to be posted.",
                                  "No journal entries match these filters.")
        dgvEntries.Rows.Clear()
        For Each r In rows
            Dim by As String = If(r.Status = JournalRules.StatusPosted AndAlso r.PostedBy.Length > 0, r.PostedBy, r.CreatedBy)
            Dim i As Integer = dgvEntries.Rows.Add(r.EntryNo, r.EntryDate, r.EntryType, If(r.RelatedExpenseNo.Length > 0, r.RelatedExpenseNo, r.Reference),
                                                   r.Description, r.TotalDebit, by, r.StateText)
            dgvEntries.Rows(i).Tag = r
            dgvEntries.Rows(i).Cells(4).ToolTipText = r.Description
        Next
        dgvEntries.ClearSelection()
        Dim target As DataGridViewRow = dgvEntries.Rows.Cast(Of DataGridViewRow)().FirstOrDefault(Function(row) CType(row.Tag, JournalEntryRow).Id = keep)
        If target Is Nothing AndAlso dgvEntries.Rows.Count > 0 Then target = dgvEntries.Rows(0)
        If target IsNot Nothing Then
            dgvEntries.CurrentCell = target.Cells(0)
            target.Selected = True
        End If
        OnEntrySelected()
    End Sub

    Private Function Selected() As JournalEntryRow
        If dgvEntries.SelectedRows.Count = 0 Then Return Nothing
        Return TryCast(dgvEntries.SelectedRows(0).Tag, JournalEntryRow)
    End Function

    Private Async Sub OnEntrySelected()
        Dim r As JournalEntryRow = Selected()
        UpdateButtons()
        card.Invalidate()
        If r Is Nothing Then
            dgvLines.Rows.Clear()
            _lines = New List(Of JournalLine)
            _linesFor = 0
            Return
        End If
        If r.Id = _linesFor Then Return
        _linesVersion += 1
        Dim version As Integer = _linesVersion
        Dim id As Integer = r.Id
        Dim lines As List(Of JournalLine) = Nothing
        Try
            lines = Await Task.Run(Function() JournalRepository.GetLines(id))
        Catch ex As MySqlException
            AppLog.Error("Journal lines load failed.", ex)
            lines = New List(Of JournalLine)
        End Try
        If IsDisposed OrElse version <> _linesVersion Then Return
        _lines = lines
        _linesFor = id
        dgvLines.Rows.Clear()
        For Each l In lines
            dgvLines.Rows.Add(l.LineNo, l.AccountText, l.AccountType, l.Description, l.Debit, l.Credit)
        Next
        dgvLines.ClearSelection()
        card.Invalidate()
    End Sub

    Private Sub UpdateButtons()
        Dim r As JournalEntryRow = Selected()
        Dim idle As Boolean = Not _busy AndAlso _allowed
        btnPost.Enabled = idle AndAlso r IsNot Nothing AndAlso r.CanPost
        btnReverse.Enabled = idle AndAlso r IsNot Nothing AndAlso r.CanReverse
        btnVoid.Enabled = idle AndAlso r IsNot Nothing AndAlso r.CanVoid
        btnExpense.Enabled = idle AndAlso r IsNot Nothing AndAlso r.RelatedExpenseId.HasValue
        btnExpense.Text = If(r IsNot Nothing AndAlso r.RelatedExpenseNo.Length > 0, "Open " & r.RelatedExpenseNo, "Open Expense")
        ArrangeCard()
    End Sub

    Private Sub ClearFilters()
        _suppress = True
        swStatus.SelectedIndex = 0
        txtSearch.Clear()
        cboDate.SelectedIndex = PresetNames.Length - 1
        _suppress = False
        HideNotice()
        Reload()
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

    ''' <summary>Administrator only: the button is hidden for Staff, and this and ExportService check again.</summary>
    Private Function ReadyToExport() As Boolean
        If Not _allowed OrElse Not Session.IsAdmin Then
            frmMessage.ShowWarning(FindForm(), "Export", "Journal Entries can be exported and printed by the studio's administrator (owner) only.")
            Return False
        End If
        If _filter IsNot Nothing AndAlso Not _loading Then Return True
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

    Public Function ExportFileName() As String
        If _filter Is Nothing Then Return "Journal_Entries"
        Return ExportService.DefaultFileName("Journal_Entries", _filter.FromDate, _filter.ToExclusive)
    End Function

    ''' <summary>The entries listed (status tab, search, dates, sort, visible columns), drafts gold and voids grey like the grid.</summary>
    Public Function BuildExportTable() As ExportTable
        Dim t As ExportTable = ExportService.FromGrid(dgvEntries, AppScreens.Title(AppScreen.JournalEntries), "Journal Entries",
            Function(row)
                Dim r As JournalEntryRow = TryCast(row.Tag, JournalEntryRow)
                If r Is Nothing Then Return ExportRowMark.None
                If r.Status = JournalRules.StatusVoid Then Return ExportRowMark.Inactive
                Return If(r.Status = JournalRules.StatusDraft, ExportRowMark.Unverified, ExportRowMark.None)
            End Function)
        t.RequiresAdmin = True
        t.SourceTable = "journal_entries"
        Dim f As JournalFilter = If(_filter, New JournalFilter With {.FromDate = RevenueRepository.AllDatesFrom, .ToExclusive = RevenueRepository.AllDatesTo})
        t.FilterLines.Add(ExportService.PeriodLine(f.FromDate, f.ToExclusive, PresetNames(Math.Max(0, cboDate.SelectedIndex))))
        t.FilterLines.Add("Tab: " & StatusNames(CInt(f.Status)))
        If f.Search.Length > 0 Then t.FilterLines.Add("Search: """ & f.Search & """")
        Dim sort As String = ExportService.SortText(dgvEntries)
        If sort.Length > 0 Then t.FilterLines.Add(sort)
        Dim counted As List(Of JournalEntryRow) = _entries.Where(Function(r) r.Status <> JournalRules.StatusVoid).ToList()
        t.SetTotal("Amount", counted.Sum(Function(r) r.TotalDebit))
        t.TotalsLabel = $"Total: {Formatters.Count(t.Rows.Count, "entry", "entries")}" & If(counted.Count < _entries.Count, " (void entries left out)", "")
        t.Legend = "Gold rows: Draft, not in any total until posted.  Grey text: Void.  Amount = total debits (= total credits when balanced)."
        Dim drafts = _all.Where(Function(r) r.Status = JournalRules.StatusDraft).ToList()
        Dim posted = _all.Where(Function(r) r.Status = JournalRules.StatusPosted).ToList()
        t.AddSummary("Drafts to post", drafts.Count.ToString("#,##0", Formatters.Culture) & If(drafts.Count > 0, ", " & Formatters.Peso(drafts.Sum(Function(r) r.TotalDebit)), ""))
        t.AddSummary("Posted (in the totals)", posted.Count.ToString("#,##0", Formatters.Culture) & ", " &
                     Formatters.Count(posted.Where(Function(r) r.EntryType = JournalRules.TypeReversal).Count(), "reversal", "reversals"))
        t.AddSummary("Reversed", posted.Where(Function(r) r.ReversedByNo.Length > 0).Count().ToString("#,##0", Formatters.Culture))
        t.AddSummary("Void", _all.Where(Function(r) r.Status = JournalRules.StatusVoid).Count().ToString("#,##0", Formatters.Culture))
        Return t
    End Function

#End Region

#Region "Actions"

    Private Sub PostSelected()
        Dim r As JournalEntryRow = Selected()
        If r Is Nothing OrElse Not r.CanPost Then Return
        If Not frmMessage.Confirm(FindForm(), "Post journal entry",
                                  $"Post {r.EntryNo} ({Formatters.Peso(r.TotalDebit)}, dated {r.EntryDate.ToString("MMM d, yyyy", Formatters.Culture)})? " &
                                  "Its lines then count in the dashboard and Financial Reports. A posted entry can't be changed; " &
                                  "it can only be reversed.", "Post", "Cancel") Then Return
        Dim id As Integer = r.Id
        RunAction("Post journal entry",
            Function()
                JournalRepository.Post(id)
                Return $"Posted {r.EntryNo}. It now counts in the totals" &
                       If(r.RelatedExpenseNo.Length > 0, $" and {r.RelatedExpenseNo} shows the adjusted values in the books.", ".")
            End Function)
    End Sub

    Private Sub ReverseSelected()
        Dim r As JournalEntryRow = Selected()
        If r Is Nothing OrElse Not r.CanReverse Then Return
        Dim reason As String = frmTextPrompt.Ask(FindForm(), "Journal Entries · " & r.EntryNo, "Reverse posted entry",
                                                 $"A new entry dated today, with the debits and credits of {r.EntryNo} swapped, is created and " &
                                                 $"posted. Together they net to zero; {r.EntryNo} itself is kept unchanged.",
                                                 "Reason", "e.g. Wrong category chosen", "Reverse", required:=True)
        If reason Is Nothing Then Return
        Dim id As Integer = r.Id
        RunAction("Reverse journal entry",
            Function()
                Dim newNo As String = JournalRepository.Reverse(id, reason)
                Return $"Reversed {r.EntryNo} with {newNo} (posted, dated today). Together they net to zero."
            End Function)
    End Sub

    Private Sub VoidSelected()
        Dim r As JournalEntryRow = Selected()
        If r Is Nothing OrElse Not r.CanVoid Then Return
        Dim reason As String = frmTextPrompt.Ask(FindForm(), "Journal Entries · " & r.EntryNo, "Void draft",
                                                 $"{r.EntryNo} will never be posted. It is kept (Status: Void) with your name and reason.",
                                                 "Reason", "e.g. Adjustment not needed after all", "Void", required:=True, destructive:=True)
        If reason Is Nothing Then Return
        Dim id As Integer = r.Id
        RunAction("Void draft",
            Function()
                JournalRepository.Void(id, reason)
                Return $"Voided {r.EntryNo}. It will never count in the totals."
            End Function)
    End Sub

    Private Sub OpenExpense()
        Dim r As JournalEntryRow = Selected()
        If r Is Nothing OrElse Not r.RelatedExpenseId.HasValue Then Return
        frmExpenseDetails.ShowFor(FindForm(), r.RelatedExpenseId.Value, ExpenseDetailsTab.Adjustments)
    End Sub

    Private Async Sub RunAction(title As String, work As Func(Of String))
        If _busy Then Return
        _busy = True
        UpdateButtons()
        UseWaitCursor = True
        Dim message As String = Nothing
        Dim refused As String = Nothing
        Dim failure As String = Nothing
        Try
            message = Await Task.Run(work)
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
        _linesFor = 0
        UpdateButtons()
        If refused IsNot Nothing Then
            frmMessage.ShowWarning(FindForm(), title, refused)
        ElseIf failure IsNot Nothing Then
            frmMessage.ShowError(FindForm(), title, failure)
        Else
            ShowNotice(MessageKind.Success, message)
        End If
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
        If disposing Then
            searchTimer.Dispose()
            tips.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub

    ''' <summary>The studio name arrived after the screen opened (frmMain loads the settings after it is shown).</summary>
    Public Sub SetStudioName(studioName As String) Implements IStudioNameScreen.SetStudioName
        _studioName = If(studioName, "")
        pnlPage.Invalidate()
    End Sub

End Class
