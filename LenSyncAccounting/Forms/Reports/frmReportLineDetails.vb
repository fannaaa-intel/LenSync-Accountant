Imports MySql.Data.MySqlClient

''' <summary>
''' What is behind one report line (drill-down), or what was left out of the report (excluded items).
''' Line mode: every transaction and journal line that makes up the amount; the rows add up to the line (expense
''' rows are negative under Gross Profit and Net Income). A live report reads them again from the database; a saved
''' report shows its own snapshot. Selecting a journal row lists that entry's debit / credit lines; Open record (or
''' double-click) opens an income or expense record. Fixed-size modal centred on the main window.
''' </summary>
Public Class frmReportLineDetails
    Inherits frmBaseDialog

    Private Const Width96 As Integer = 1000
    Private Const Height96 As Integer = 660
    Private Const Pad96 As Integer = 28

    ''' <summary>One row of either list.</summary>
    Public NotInheritable Class DetailRow
        Public Property Reason As String = ""
        Public Property ItemDate As Date
        Public Property RefNo As String = ""
        Public Property Source As String = ""
        Public Property SourceId As Integer
        Public Property GroupName As String = ""
        Public Property Description As String = ""
        Public Property Party As String = ""
        Public Property Amount As Decimal
    End Class

    Private ReadOnly _statement As IncomeStatement
    Private ReadOnly _line As StatementLine        ' Nothing = excluded items
    Private _select As ReportFact                  ' row to select once loaded, or Nothing
    Private _rows As New List(Of DetailRow)
    Private _error As String
    Private _loading As Boolean = True
    Private _linesFor As Integer
    Private _linesVersion As Integer

    Private ReadOnly dgvRows As New ThemedGrid()
    Private ReadOnly dgvJournal As New ThemedGrid()
    Private ReadOnly btnOpen As New RoundedButton()
    Private ReadOnly btnClose As New RoundedButton()
    Private _journalCaptionTop As Integer
    Private _footerTop As Integer

    ''' <summary>Raised when the rows have loaded (or failed to).</summary>
    Public Event DataLoaded As EventHandler

    Private Sub New(st As IncomeStatement, line As StatementLine)
        _statement = st
        _line = line
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        ClientSize = New Size(UiHelper.Dpi(Width96), UiHelper.Dpi(Height96))
        Text = If(line Is Nothing, "Items not included", line.Label)
        KeyPreview = True

        dgvRows.AccessibleName = If(line Is Nothing, "Items not included", "Items behind " & line.Label)
        dgvRows.EmptyText = "Loading…"
        If line Is Nothing Then dgvRows.AddColumn("colReason", "Why not included", 13, 120)
        dgvRows.AddColumn("colDate", "Date", 10, 96, GetType(Date), "MMM d, yyyy")
        dgvRows.AddColumn("colRef", "Ref No.", 10, 96)
        dgvRows.AddColumn("colSource", "Source", 8, 76)
        If line IsNot Nothing Then dgvRows.AddColumn("colGroup", "Group", 18, 150)
        dgvRows.AddColumn("colDesc", "Description", 24, 160)
        dgvRows.AddColumn("colParty", "Customer / Payee", 14, 110)
        dgvRows.AddColumn("colAmount", "Amount", 12, 110, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        AddHandler dgvRows.SelectionChanged, Sub(s, e) OnRowSelected()
        AddHandler dgvRows.CellDoubleClick, Sub(s, e) If e.RowIndex >= 0 Then OpenRecord()
        AddHandler dgvRows.CellFormatting, AddressOf RowFormatting

        dgvJournal.AccessibleName = "Lines of the selected journal entry"
        dgvJournal.EmptyText = "Select a journal row to see all the lines of its entry."
        dgvJournal.AddColumn("colLine", "#", 5, 36)
        dgvJournal.AddColumn("colAccount", "Account", 28, 180)
        dgvJournal.AddColumn("colType", "Account Type", 16, 120)
        dgvJournal.AddColumn("colDesc", "Description", 31, 160)
        dgvJournal.AddColumn("colDebit", "Debit", 12, 100, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvJournal.AddColumn("colCredit", "Credit", 12, 100, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        AddHandler dgvJournal.CellFormatting,
            Sub(s, e)
                If e.Value IsNot Nothing AndAlso TypeOf e.Value Is Decimal AndAlso CDec(e.Value) = 0D Then
                    e.Value = ""
                    e.FormattingApplied = True
                End If
            End Sub

        btnOpen.Text = "Open record"
        btnOpen.ButtonStyle = RoundedButtonStyle.Secondary
        btnOpen.Enabled = False
        AddHandler btnOpen.Click, Sub(s, e) OpenRecord()
        btnClose.Text = "Close"
        btnClose.ButtonStyle = RoundedButtonStyle.Secondary
        btnClose.DialogResult = DialogResult.Cancel
        CancelButton = btnClose

        Controls.AddRange(New Control() {dgvRows, dgvJournal, btnOpen, btnClose})
        ArrangeControls()
        ResumeLayout(False)
    End Sub

    ''' <summary>The transactions and journal lines behind a statement line; selected = the one to start on.</summary>
    Public Shared Sub ShowLine(owner As IWin32Window, st As IncomeStatement, line As StatementLine, Optional selected As ReportFact = Nothing)
        Using dlg As New frmReportLineDetails(st, line) With {._select = selected}
            dlg.ShowDialog(owner)
        End Using
    End Sub

    ''' <summary>Pending transactions, likely duplicates and draft journal entries dated in the report's period.</summary>
    Public Shared Sub ShowExcluded(owner As IWin32Window, st As IncomeStatement)
        Using dlg As New frmReportLineDetails(st, Nothing)
            dlg.ShowDialog(owner)
        End Using
    End Sub

    ''' <summary>For tests and the render tool: the dialog without showing it (call Show / ShowDialog yourself).</summary>
    Public Shared Function Create(st As IncomeStatement, line As StatementLine) As frmReportLineDetails
        Return New frmReportLineDetails(st, line)
    End Function

    Public ReadOnly Property Rows As List(Of DetailRow)
        Get
            Return _rows
        End Get
    End Property

    Public ReadOnly Property RowsTotal As Decimal
        Get
            Return _rows.Sum(Function(r) r.Amount)
        End Get
    End Property

    ''' <summary>
    ''' Line mode: the journal-lines pane shows whenever the list has journal rows. Excluded mode (mostly
    ''' pending transactions): only while a draft journal row is selected, so it is never an empty box.
    ''' </summary>
    Private ReadOnly Property ShowJournalPane As Boolean
        Get
            If _line Is Nothing Then
                Dim r As DetailRow = Selected()
                Return r IsNot Nothing AndAlso r.Source = ReportRules.SourceJournal
            End If
            Return _rows.Any(Function(r) r.Source = ReportRules.SourceJournal)
        End Get
    End Property

#Region "Layout and painting"

    Private Shared Function Dpi(v As Integer) As Integer
        Return UiHelper.Dpi(v)
    End Function

    Private ReadOnly Property HeaderBottom As Integer
        Get
            Return Dpi(4) + Dpi(22) + UiTheme.FontCaption.Height + Dpi(4) + UiTheme.FontTitle.Height + Dpi(2) + UiTheme.FontBody.Height
        End Get
    End Property

    Private Sub ArrangeControls()
        Dim pad As Integer = Dpi(Pad96)
        Dim w As Integer = ClientSize.Width - pad * 2
        Dim y As Integer = HeaderBottom + Dpi(16)
        Dim btnH As Integer = Dpi(40)
        Dim btnW As Integer = Dpi(110)
        btnClose.Bounds = New Rectangle(ClientSize.Width - pad - btnW, ClientSize.Height - Dpi(20) - btnH, btnW, btnH)
        Dim openW As Integer = TextRenderer.MeasureText(btnOpen.Text, btnOpen.Font).Width + Dpi(32)
        btnOpen.Bounds = New Rectangle(btnClose.Left - Dpi(10) - openW, btnClose.Top, openW, btnH)
        Dim footerH As Integer = UiTheme.FontBodyBold.Height + Dpi(10)
        Dim bottom As Integer = btnClose.Top - Dpi(14)
        If ShowJournalPane Then
            Dim journalH As Integer = Dpi(150)
            Dim captionH As Integer = UiTheme.FontLabel.Height + Dpi(8)
            dgvJournal.Visible = True
            dgvJournal.Bounds = New Rectangle(pad, bottom - journalH, w, journalH)
            _journalCaptionTop = dgvJournal.Top - captionH
            bottom = _journalCaptionTop - Dpi(10)
        Else
            dgvJournal.Visible = False
        End If
        _footerTop = bottom - footerH + Dpi(6)
        dgvRows.Bounds = New Rectangle(pad, y, w, Math.Max(Dpi(120), _footerTop - Dpi(6) - y))
        Invalidate()
    End Sub

    Private Const OneLine As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g As Graphics = e.Graphics
        Using b As New SolidBrush(UiTheme.Gold)
            g.FillRectangle(b, 0, 0, ClientSize.Width, Dpi(4))
        End Using
        Dim pad As Integer = Dpi(Pad96)
        Dim w As Integer = ClientSize.Width - pad * 2
        Dim y As Integer = Dpi(4) + Dpi(22)
        Dim st As IncomeStatement = _statement
        Dim caption As String = (st.ReportType & "  ·  " & If(st.ReportNo.Length > 0, st.ReportNo & "  ·  ", "") & st.PeriodLabel).ToUpperInvariant()
        UiHelper.DrawSpaced(g, caption, UiTheme.FontCaption, UiTheme.DarkGold, pad, y, UiHelper.Dpi(1.6F))
        y += UiTheme.FontCaption.Height + Dpi(4)
        Dim title As String = If(_line Is Nothing, "Not included in this report", _line.Label)
        TextRenderer.DrawText(g, title, UiTheme.FontTitle, New Rectangle(pad - Dpi(2), y, w, UiTheme.FontTitle.Height), UiTheme.TextPrimary, OneLine)
        y += UiTheme.FontTitle.Height + Dpi(2)
        Dim subtitle As String
        Dim subColor As Color = UiTheme.TextMuted
        If _error IsNot Nothing Then
            subtitle = _error
            subColor = UiTheme.Danger
        ElseIf _line Is Nothing Then
            subtitle = "Dated in the report's period but left out: not approved yet, flagged as a likely duplicate, or a draft journal entry. " &
                       "Listed as they are now."
        ElseIf st.FromHistory Then
            subtitle = "As counted when the report was saved (" & st.GeneratedAt.ToString("MMM d, yyyy h:mm tt", Formatters.Culture) & ")."
        ElseIf _line.Key = FinancialService.KeyGrossProfit OrElse _line.Key = FinancialService.KeyNetIncome Then
            subtitle = "Income rows add, expense rows subtract (shown negative), so the rows add up to the line."
        Else
            subtitle = "Approved transactions and posted journal lines in " & ReportPeriods.DatesText(st.StartDate, st.EndDate) & "."
        End If
        TextRenderer.DrawText(g, subtitle, UiTheme.FontBody, New Rectangle(pad, y, w, UiTheme.FontBody.Height), subColor, OneLine)

        If Not _loading AndAlso _error Is Nothing Then
            ' Footer: count and total, and whether it matches the line.
            Dim total As Decimal = RowsTotal
            Dim left As String = Formatters.Count(_rows.Count, "item", "items") & "  ·  Total " & Formatters.StatementPeso(total)
            TextRenderer.DrawText(g, left, UiTheme.FontBodyBold, New Rectangle(pad, _footerTop, w \ 2, UiTheme.FontBodyBold.Height),
                                  UiTheme.TextPrimary, OneLine)
            If _line IsNot Nothing AndAlso _line.Amount.HasValue Then
                Dim matches As Boolean = total = _line.Amount.Value
                Dim right As String = If(matches, "✓ Adds up to the line: " & Formatters.StatementPeso(_line.Amount.Value),
                                         "The data changed since the report was generated; the line shows " & Formatters.StatementPeso(_line.Amount.Value) &
                                         ". Generate it again for current figures.")
                TextRenderer.DrawText(g, right, UiTheme.FontSmall, New Rectangle(pad + w \ 2, _footerTop + Dpi(2), w \ 2, UiTheme.FontSmall.Height),
                                      If(matches, UiTheme.Success, UiTheme.Danger), OneLine Or TextFormatFlags.Right)
            End If
        End If
        If dgvJournal.Visible Then
            Dim r As DetailRow = Selected()
            Dim cap As String = If(r IsNot Nothing AndAlso r.Source = ReportRules.SourceJournal, "All lines of " & r.RefNo, "Journal entry lines")
            TextRenderer.DrawText(g, cap, UiTheme.FontLabel, New Rectangle(pad, _journalCaptionTop, w, UiTheme.FontLabel.Height), UiTheme.TextPrimary, OneLine)
        End If
    End Sub

    Private Sub RowFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 OrElse e.RowIndex >= dgvRows.Rows.Count Then Return
        Dim name As String = dgvRows.Columns(e.ColumnIndex).Name
        If name = "colAmount" AndAlso TypeOf e.Value Is Decimal AndAlso CDec(e.Value) < 0D Then
            e.Value = Formatters.StatementPeso(CDec(e.Value))
            e.CellStyle.ForeColor = UiTheme.Danger
            e.CellStyle.SelectionForeColor = UiTheme.Danger
            e.FormattingApplied = True
        ElseIf (name = "colParty" OrElse name = "colRef") AndAlso String.IsNullOrEmpty(TryCast(e.Value, String)) Then
            e.Value = "—"
            e.FormattingApplied = True
        End If
    End Sub

#End Region

#Region "Loading"

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        Dim st As IncomeStatement = _statement
        Dim line As StatementLine = _line
        Try
            _rows = Await Task.Run(Function() LoadRows(st, line))
        Catch ex As ActionRefusedException
            _error = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Report drill-down failed.", ex)
            _error = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Report drill-down failed.", ex)
            _error = "The items could not be loaded: " & ex.Message
        End Try
        If IsDisposed Then Return
        _loading = False
        Fill()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    ''' <summary>Rows for a line (snapshot for saved reports, live SQL otherwise) or the excluded items. Any thread.</summary>
    Public Shared Function LoadRows(st As IncomeStatement, line As StatementLine) As List(Of DetailRow)
        If line Is Nothing Then
            Return FinancialService.GetExcludedItems(st).Select(
                Function(i) New DetailRow With {
                    .Reason = i.Reason, .ItemDate = i.ItemDate, .RefNo = i.RefNo, .Source = i.Source, .SourceId = i.SourceId,
                    .Description = i.Description, .Party = i.Party, .Amount = i.Amount}).ToList()
        End If
        Dim facts As List(Of ReportFact) = If(st.FromHistory, FinancialService.DrillDownFromSnapshot(st, line.Key),
                                              FinancialService.GetDrillDown(st, line.Key))
        Return facts.Select(
            Function(f) New DetailRow With {
                .ItemDate = f.FactDate, .RefNo = f.RefNo, .Source = f.Source, .SourceId = f.SourceId, .GroupName = f.GroupName,
                .Description = f.Description, .Party = f.Party, .Amount = f.Amount}).ToList()
    End Function

    Private Sub Fill()
        dgvRows.Rows.Clear()
        dgvRows.EmptyText = If(_error, If(_line Is Nothing, "Nothing was left out of this report.", "No items."))
        For Each r In _rows
            Dim values As New List(Of Object)
            If _line Is Nothing Then values.Add(r.Reason)
            values.AddRange({r.ItemDate, r.RefNo, r.Source})
            If _line IsNot Nothing Then values.Add(r.GroupName)
            values.AddRange({r.Description, r.Party, r.Amount})
            Dim i As Integer = dgvRows.Rows.Add(values.ToArray())
            dgvRows.Rows(i).Tag = r
            dgvRows.Rows(i).Cells("colDesc").ToolTipText = r.Description
        Next
        dgvRows.ClearSelection()
        ArrangeControls()
        If _select IsNot Nothing Then
            Dim hit As DataGridViewRow = dgvRows.Rows.Cast(Of DataGridViewRow)().FirstOrDefault(
                Function(x) DirectCast(x.Tag, DetailRow).Source = _select.Source AndAlso DirectCast(x.Tag, DetailRow).SourceId = _select.SourceId)
            If hit IsNot Nothing Then
                dgvRows.CurrentCell = hit.Cells(0)
                hit.Selected = True
            End If
        End If
        OnRowSelected()
    End Sub

    Private Function Selected() As DetailRow
        If dgvRows.SelectedRows.Count = 0 Then Return Nothing
        Return TryCast(dgvRows.SelectedRows(0).Tag, DetailRow)
    End Function

    Private Async Sub OnRowSelected()
        Dim r As DetailRow = Selected()
        btnOpen.Enabled = r IsNot Nothing AndAlso (r.Source = ReportRules.SourceIncome OrElse r.Source = ReportRules.SourceExpense)
        If dgvJournal.Visible <> ShowJournalPane Then
            ArrangeControls()
            ' The list got shorter: keep the selected row in view.
            If dgvRows.SelectedRows.Count > 0 AndAlso Not dgvRows.SelectedRows(0).Displayed Then
                dgvRows.FirstDisplayedScrollingRowIndex = Math.Max(0, dgvRows.SelectedRows(0).Index - 2)
            End If
        End If
        Invalidate()
        If r Is Nothing OrElse r.Source <> ReportRules.SourceJournal OrElse Not dgvJournal.Visible Then
            If r IsNot Nothing AndAlso r.Source <> ReportRules.SourceJournal Then
                dgvJournal.Rows.Clear()
                _linesFor = 0
            End If
            Return
        End If
        If r.SourceId = _linesFor Then Return
        _linesVersion += 1
        Dim version As Integer = _linesVersion
        Dim id As Integer = r.SourceId
        Dim lines As List(Of JournalLine)
        Try
            lines = Await Task.Run(Function() JournalRepository.GetLines(id))
        Catch ex As Exception
            AppLog.Error("Journal lines load failed.", ex)
            lines = New List(Of JournalLine)
        End Try
        If IsDisposed OrElse version <> _linesVersion Then Return
        _linesFor = id
        dgvJournal.Rows.Clear()
        For Each l In lines
            dgvJournal.Rows.Add(l.LineNo, l.AccountText, l.AccountType, l.Description, l.Debit, l.Credit)
        Next
        dgvJournal.ClearSelection()
    End Sub

    ''' <summary>Opens the income or expense record (journal rows show their entry's lines below instead).</summary>
    Private Sub OpenRecord()
        Dim r As DetailRow = Selected()
        If r Is Nothing Then Return
        Select Case r.Source
            Case ReportRules.SourceIncome : frmRevenueDetails.ShowFor(Me, r.SourceId, RevenueDetailsTab.Details)
            Case ReportRules.SourceExpense : frmExpenseDetails.ShowFor(Me, r.SourceId, ExpenseDetailsTab.Details)
            Case ReportRules.SourceJournal : If dgvJournal.Visible Then dgvJournal.Focus()
        End Select
    End Sub

#End Region

End Class
