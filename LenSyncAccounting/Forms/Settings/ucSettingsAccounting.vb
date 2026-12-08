Imports System.Globalization

''' <summary>
''' Settings > Accounting: cash / accrual, fiscal year start, tax, capitalisation threshold; revenue and expense
''' categories (data with their own ledger accounts); accounting periods (add, close, reopen with a reason).
''' </summary>
Public Class ucSettingsAccounting
    Inherits SettingsPanelBase

    Private ReadOnly swMethod As New SegmentedSwitch With {.Items = {"Cash", "Accrual"}}
    Private ReadOnly cboFyMonth As RoundedDropDown = NewDropDown(CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Take(12).ToArray())
    Private ReadOnly cboFyDay As RoundedDropDown = NewDropDown(Enumerable.Range(1, 31).Select(Function(d) d.ToString(CultureInfo.InvariantCulture)).ToArray())
    Private ReadOnly lblMethodHint As Label
    Private ReadOnly tglTax As New ToggleSwitch With {.Text = "Charge tax on sales"}
    Private ReadOnly txtTaxType As RoundedTextBox = NewBox("e.g. Percentage Tax", 30)
    Private ReadOnly txtTaxRate As RoundedTextBox = NewBox("e.g. 3.00", 6)
    Private ReadOnly txtThreshold As RoundedTextBox = NewBox("10,000.00", 16)
    Private ReadOnly btnSave As RoundedButton = NewButton("Save changes", RoundedButtonStyle.Primary)
    Private ReadOnly ntcSave As New NoticeBar()

    Private ReadOnly dgvRevenue As New ThemedGrid()
    Private ReadOnly dgvExpense As New ThemedGrid()
    Private ReadOnly dgvPeriods As New ThemedGrid()
    Private ReadOnly btnAddRevenue As RoundedButton = NewButton("Add", RoundedButtonStyle.Secondary, Icons.Add)
    Private ReadOnly btnEditRevenue As RoundedButton = NewButton("Edit", RoundedButtonStyle.Secondary, Icons.Edit)
    Private ReadOnly btnToggleRevenue As RoundedButton = NewButton("Deactivate", RoundedButtonStyle.Secondary)
    Private ReadOnly btnAddExpense As RoundedButton = NewButton("Add", RoundedButtonStyle.Secondary, Icons.Add)
    Private ReadOnly btnEditExpense As RoundedButton = NewButton("Edit", RoundedButtonStyle.Secondary, Icons.Edit)
    Private ReadOnly btnToggleExpense As RoundedButton = NewButton("Deactivate", RoundedButtonStyle.Secondary)
    Private ReadOnly btnAddPeriod As RoundedButton = NewButton("Add period", RoundedButtonStyle.Secondary, Icons.Add)
    Private ReadOnly btnClosePeriod As RoundedButton = NewButton("Close period", RoundedButtonStyle.Primary, Icons.Lock)
    Private ReadOnly btnReopenPeriod As RoundedButton = NewButton("Reopen…", RoundedButtonStyle.Danger)
    Private ReadOnly ntcCategories As New NoticeBar()
    Private ReadOnly ntcPeriods As New NoticeBar()

    Private _settings As StudioSettings
    Private _revenue As New List(Of CategoryRow)
    Private _expense As New List(Of CategoryRow)
    Private _periods As New List(Of PeriodRow)

    Public Sub New()
        Dim method As SettingsCard = AddCard("Accounting method and fiscal year", "How income and expenses are counted, and when the studio's year starts.")
        method.AddField("Accounting Method", swMethod, half:=True)
        lblMethodHint = method.AddHint("")
        method.AddField("Fiscal Year Starts (Month)", cboFyMonth)
        method.AddField("Day", cboFyDay)
        method.AddHint("Financial Reports' ""This fiscal year"" range and the dashboard's year use this start date.")
        AddHandler swMethod.SelectedIndexChanged, Sub(s, e) UpdateMethodHint()
        AddHandler cboFyMonth.SelectedIndexChanged, Sub(s, e) LimitFiscalDay()

        Dim tax As SettingsCard = AddCard("Tax and equipment", "Tax settings are recorded for the reports' notes; equipment above the threshold can become fixed assets.")
        tax.AddToggle(tglTax, "When on, the tax type and rate are printed on reports. LenSync does not compute tax on Billing payments.")
        tax.AddField("Tax Type", txtTaxType)
        tax.AddField("Tax Rate (%)", txtTaxRate)
        tax.AddField("Capitalisation Threshold (₱)", txtThreshold)
        tax.AddHint("Expenses in a category that allows it, at or above this amount, can be capitalised as equipment and depreciated (Expenses > Capitalise).")
        tax.AddNotice(ntcSave)
        tax.AddButtons(False, btnSave)
        AddHandler tglTax.CheckedChanged, Sub(s, e) UpdateTaxFields()
        AddHandler btnSave.Click, Sub(s, e) SaveSettings()

        Dim cats As SettingsCard = AddCard("Revenue and expense categories", "Categories are the lines of the Income Statement. Each has its own ledger account.")
        SetupGrid(dgvRevenue, "No revenue categories.")
        dgvRevenue.AddColumn("name", "Revenue category", 30, 160)
        dgvRevenue.AddColumn("account", "Ledger account", 30, 160)
        dgvRevenue.AddColumn("used", "Records", 12, 80, rightAlign:=True)
        dgvRevenue.AddColumn("status", "Status", 12, 90)
        cats.AddFull(dgvRevenue, Function(w) GridHeight(dgvRevenue, 6), 10)
        cats.AddButtons(False, btnToggleRevenue, btnEditRevenue, btnAddRevenue)
        SetupGrid(dgvExpense, "No expense categories.")
        dgvExpense.AddColumn("name", "Expense category", 26, 150)
        dgvExpense.AddColumn("applies", "Used for", 14, 100)
        dgvExpense.AddColumn("group", "Report group", 18, 130)
        dgvExpense.AddColumn("cap", "Capitalise", 10, 80)
        dgvExpense.AddColumn("used", "Records", 10, 70, rightAlign:=True)
        dgvExpense.AddColumn("status", "Status", 10, 80)
        cats.AddFull(dgvExpense, Function(w) GridHeight(dgvExpense, 9), 10)
        cats.AddButtons(False, btnToggleExpense, btnEditExpense, btnAddExpense)
        cats.AddNotice(ntcCategories)
        AddHandler btnAddRevenue.Click, Sub(s, e) EditCategory(CategoryKind.Revenue, Nothing)
        AddHandler btnEditRevenue.Click, Sub(s, e) EditCategory(CategoryKind.Revenue, Selected(dgvRevenue))
        AddHandler btnToggleRevenue.Click, Sub(s, e) ToggleCategory(Selected(dgvRevenue))
        AddHandler btnAddExpense.Click, Sub(s, e) EditCategory(CategoryKind.Expense, Nothing)
        AddHandler btnEditExpense.Click, Sub(s, e) EditCategory(CategoryKind.Expense, Selected(dgvExpense))
        AddHandler btnToggleExpense.Click, Sub(s, e) ToggleCategory(Selected(dgvExpense))
        AddHandler dgvRevenue.SelectionChanged, Sub(s, e) UpdateButtons()
        AddHandler dgvExpense.SelectionChanged, Sub(s, e) UpdateButtons()
        AddHandler dgvRevenue.CellDoubleClick, Sub(s, e) If e.RowIndex >= 0 Then EditCategory(CategoryKind.Revenue, Selected(dgvRevenue))
        AddHandler dgvExpense.CellDoubleClick, Sub(s, e) If e.RowIndex >= 0 Then EditCategory(CategoryKind.Expense, Selected(dgvExpense))

        Dim periods As SettingsCard = AddCard("Accounting periods", "A closed period is read-only: nothing dated in it can be added, changed, verified or posted.")
        SetupGrid(dgvPeriods, "No accounting periods yet: add the first month.")
        dgvPeriods.AddColumn("name", "Period", 18, 130)
        dgvPeriods.AddColumn("dates", "Dates", 18, 130)
        dgvPeriods.AddColumn("status", "Status", 10, 80)
        dgvPeriods.AddColumn("closed", "Closed", 24, 160)
        dgvPeriods.AddColumn("note", "Note / reopen reason", 30, 160)
        periods.AddFull(dgvPeriods, Function(w) GridHeight(dgvPeriods, 6), 10)
        periods.AddHint("Close periods in order once their month has ended. Reopening needs a reason, goes latest first, and is recorded in the audit trail.")
        periods.AddNotice(ntcPeriods)
        periods.AddButtons(False, btnReopenPeriod, btnClosePeriod, btnAddPeriod)
        AddHandler dgvPeriods.SelectionChanged, Sub(s, e) UpdateButtons()
        AddHandler btnAddPeriod.Click, Sub(s, e) AddPeriod()
        AddHandler btnClosePeriod.Click, Sub(s, e) ClosePeriod()
        AddHandler btnReopenPeriod.Click, Sub(s, e) ReopenPeriod()
        AddHandler dgvPeriods.CellPainting, AddressOf PaintStatusCell
        AddHandler dgvRevenue.CellPainting, AddressOf PaintStatusCell
        AddHandler dgvExpense.CellPainting, AddressOf PaintStatusCell
        UpdateTaxFields()
        UpdateButtons()
    End Sub

    Private Shared Sub SetupGrid(g As ThemedGrid, empty As String)
        g.EmptyText = empty
        g.BackgroundColor = UiTheme.White
    End Sub

    ''' <summary>Header + up to maxRows rows (at least 2), so the card doesn't need its own scrolling for short lists.</summary>
    Private Shared Function GridHeight(g As ThemedGrid, maxRows As Integer) As Integer
        Dim rows As Integer = Math.Max(2, Math.Min(maxRows, g.Rows.Count))
        Return g.ColumnHeadersHeight + g.RowTemplate.Height * rows + UiHelper.Dpi(2)
    End Function

    Private Shared Function Selected(g As ThemedGrid) As CategoryRow
        Return If(g.CurrentRow Is Nothing, Nothing, TryCast(g.CurrentRow.Tag, CategoryRow))
    End Function

    Private Function SelectedPeriod() As PeriodRow
        Return If(dgvPeriods.CurrentRow Is Nothing, Nothing, TryCast(dgvPeriods.CurrentRow.Tag, PeriodRow))
    End Function

    Public ReadOnly Property RevenueCategories As List(Of CategoryRow)
        Get
            Return _revenue
        End Get
    End Property

    Public ReadOnly Property Periods As List(Of PeriodRow)
        Get
            Return _periods
        End Get
    End Property

#Region "Loading"

    Public Overrides Async Sub LoadData()
        Dim s As StudioSettings = Nothing
        Dim rev As List(Of CategoryRow) = Nothing, exp As List(Of CategoryRow) = Nothing, per As List(Of PeriodRow) = Nothing
        Dim failure As String = Await Run(Sub()
                                              s = SettingsRepository.GetAll()
                                              rev = CategoryRepository.List(CategoryKind.Revenue)
                                              exp = CategoryRepository.List(CategoryKind.Expense)
                                              per = PeriodRepository.List()
                                          End Sub)
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcSave, MessageKind.Error, failure)
            MarkLoaded()
            Return
        End If
        s.Logo?.Dispose()
        s.Logo = Nothing
        _settings = s
        swMethod.SelectedIndex = If(s.AccountingMethod = "Accrual", 1, 0)
        cboFyMonth.SelectedIndex = s.FiscalYearStartMonth - 1
        LimitFiscalDay()
        cboFyDay.SelectedIndex = Math.Min(s.FiscalYearStartDay, cboFyDay.Items.Length) - 1
        tglTax.Checked = s.TaxEnabled
        txtTaxType.Text = s.TaxType
        txtTaxRate.Text = s.TaxRate.ToString("0.00", CultureInfo.InvariantCulture)
        txtThreshold.Text = Formatters.AmountInput(s.CapitalisationThreshold)
        UpdateMethodHint()
        UpdateTaxFields()
        FillCategories(rev, exp)
        FillPeriods(per)
        MarkLoaded()
    End Sub

    Private Sub FillCategories(rev As List(Of CategoryRow), exp As List(Of CategoryRow))
        _revenue = rev
        _expense = exp
        dgvRevenue.Rows.Clear()
        For Each c In rev
            Dim i As Integer = dgvRevenue.Rows.Add(c.Name, c.AccountCode & "  " & c.AccountName, c.UsageCount.ToString("#,##0", Formatters.Culture),
                                                   If(c.IsActive, "Active", "Inactive"))
            dgvRevenue.Rows(i).Tag = c
        Next
        dgvExpense.Rows.Clear()
        For Each c In exp
            Dim group As String = If(c.AccountType = LedgerTypes.CostOfServices, "Cost of Services", "Operating Expenses")
            Dim i As Integer = dgvExpense.Rows.Add(c.Name, c.AppliesTo, c.AccountCode & "  " & group, If(c.CanCapitalise, "Yes", "—"),
                                                   c.UsageCount.ToString("#,##0", Formatters.Culture), If(c.IsActive, "Active", "Inactive"))
            dgvExpense.Rows(i).Tag = c
        Next
        UpdateButtons()
        RelayoutCards()
    End Sub

    Private Sub FillPeriods(per As List(Of PeriodRow))
        _periods = per
        dgvPeriods.Rows.Clear()
        For Each p In per
            Dim closed As String = If(p.IsClosed AndAlso p.ClosedAt.HasValue, $"{Formatters.StudioDate(p.ClosedAt.Value)} · {p.ClosedByName}",
                                      If(p.ReopenedAt.HasValue, $"Reopened {Formatters.StudioDate(p.ReopenedAt.Value)} · {p.ReopenedByName}", "—"))
            Dim note As String = If(Not p.IsClosed AndAlso p.ReopenReason.Length > 0, "Reopened: " & p.ReopenReason, p.Notes)
            Dim i As Integer = dgvPeriods.Rows.Add(p.Name, Formatters.DateRange(p.StartDate, p.EndDate), p.Status, closed, note)
            dgvPeriods.Rows(i).Tag = p
        Next
        UpdateButtons()
        RelayoutCards()
    End Sub

    Private Async Sub ReloadLists()
        Dim rev As List(Of CategoryRow) = Nothing, exp As List(Of CategoryRow) = Nothing, per As List(Of PeriodRow) = Nothing
        Dim failure As String = Await Run(Sub()
                                              rev = CategoryRepository.List(CategoryKind.Revenue)
                                              exp = CategoryRepository.List(CategoryKind.Expense)
                                              per = PeriodRepository.List()
                                          End Sub)
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcCategories, MessageKind.Error, failure)
            Return
        End If
        FillCategories(rev, exp)
        FillPeriods(per)
    End Sub

    Private Sub PaintStatusCell(sender As Object, e As DataGridViewCellPaintingEventArgs)
        Dim g As ThemedGrid = DirectCast(sender, ThemedGrid)
        If e.RowIndex < 0 OrElse g.Columns(e.ColumnIndex).Name <> "status" Then Return
        Dim text As String = Convert.ToString(e.Value)
        Dim colors As Tuple(Of Color, Color)
        Select Case text
            Case "Active", "Open" : colors = Tuple.Create(UiTheme.SuccessSoft, UiTheme.Success)
            Case "Closed" : colors = Tuple.Create(UiTheme.LightGold, UiTheme.DarkGold)
            Case Else : colors = Tuple.Create(UiTheme.PageBackground, UiTheme.TextMuted)
        End Select
        ThemedGrid.PaintPillCell(e, text, colors.Item1, colors.Item2)
        e.Handled = True
    End Sub

#End Region

#Region "Method, fiscal year, tax"

    Private Sub UpdateMethodHint()
        lblMethodHint.Text = If(swMethod.SelectedIndex = 1,
            "Accrual is recorded as the studio's choice, but Financial Reports still use Cash: LenSync doesn't track " &
            "invoices earned but unpaid in the ledger yet (REPORT_RULES §3). Reports say ""Accrual requested · shown on cash basis"".",
            "Cash: income counts when it is paid, expenses when they are paid (payment dates). This is what the reports use.")
        RelayoutCards()
    End Sub

    Private Sub LimitFiscalDay()
        Dim m As Integer = cboFyMonth.SelectedIndex + 1
        Dim maxDay As Integer = SettingsRules.MaxFiscalDay(m)
        Dim keep As Integer = cboFyDay.SelectedIndex
        cboFyDay.Items = Enumerable.Range(1, maxDay).Select(Function(d) d.ToString(CultureInfo.InvariantCulture)).ToArray()
        cboFyDay.SelectedIndex = Math.Max(0, Math.Min(keep, maxDay - 1))
    End Sub

    Private Sub UpdateTaxFields()
        txtTaxType.Enabled = tglTax.Checked
        txtTaxRate.Enabled = tglTax.Checked
    End Sub

    Private Async Sub SaveSettings()
        If _settings Is Nothing OrElse IsBusy Then Return
        HideNotice(ntcSave)
        For Each t In {txtTaxRate, txtThreshold, txtTaxType}
            t.HasError = False
        Next
        Dim s As StudioSettings = _settings.CloneWithoutImage()
        s.AccountingMethod = SettingsRules.Methods(Math.Max(0, swMethod.SelectedIndex))
        s.FiscalYearStartMonth = cboFyMonth.SelectedIndex + 1
        s.FiscalYearStartDay = cboFyDay.SelectedIndex + 1
        s.TaxEnabled = tglTax.Checked
        s.TaxType = txtTaxType.Text.Trim()
        Dim rate As Decimal
        If txtTaxRate.Text.Trim().Length = 0 Then
            rate = 0D
        ElseIf Not Formatters.TryParseAmount(txtTaxRate.Text.Replace("%", ""), rate) OrElse rate > 100D Then
            txtTaxRate.HasError = True
            Notify(ntcSave, MessageKind.Error, "Enter the tax rate as a number from 0 to 100, e.g. 3 or 12.")
            Return
        End If
        s.TaxRate = rate
        Dim threshold As Decimal
        If Not Formatters.TryParseAmount(txtThreshold.Text, threshold) Then
            txtThreshold.HasError = True
            Notify(ntcSave, MessageKind.Error, "Enter the capitalisation threshold as an amount, e.g. 10,000.00.")
            Return
        End If
        s.CapitalisationThreshold = threshold
        Dim problem As String = SettingsRules.AccountingProblem(s)
        If problem IsNot Nothing Then
            If problem.Contains("tax type") Then txtTaxType.HasError = True
            Notify(ntcSave, MessageKind.Error, problem)
            Return
        End If
        Dim changed As Integer
        Dim failure As String = Await Run(Sub() changed = SettingsRepository.SaveAccounting(s))
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcSave, MessageKind.Error, failure)
            Return
        End If
        _settings = s
        Notify(ntcSave, MessageKind.Success, If(changed = 0, "Nothing to save: no changes.", $"Saved: {Formatters.Count(changed, "field", "fields")} changed. Reports opened from now on use them."))
        RaiseSaved()
    End Sub

#End Region

#Region "Categories and periods"

    Private Sub UpdateButtons()
        Dim r As CategoryRow = Selected(dgvRevenue), x As CategoryRow = Selected(dgvExpense)
        btnEditRevenue.Enabled = r IsNot Nothing
        btnToggleRevenue.Enabled = r IsNot Nothing
        btnToggleRevenue.Text = If(r IsNot Nothing AndAlso Not r.IsActive, "Activate", "Deactivate")
        btnEditExpense.Enabled = x IsNot Nothing
        btnToggleExpense.Enabled = x IsNot Nothing
        btnToggleExpense.Text = If(x IsNot Nothing AndAlso Not x.IsActive, "Activate", "Deactivate")
        Dim p As PeriodRow = SelectedPeriod()
        btnClosePeriod.Enabled = p IsNot Nothing AndAlso Not p.IsClosed
        btnReopenPeriod.Enabled = p IsNot Nothing AndAlso p.IsClosed
    End Sub

    Private Sub EditCategory(kind As CategoryKind, row As CategoryRow)
        If IsBusy Then Return
        If row Is Nothing Then row = New CategoryRow With {.Kind = kind, .AppliesTo = "Operating", .AccountType = If(kind = CategoryKind.Revenue, LedgerTypes.Revenue, LedgerTypes.OperatingExpense)}
        Using dlg As New frmCategoryEditor(row)
            If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return
        End Using
        Notify(ntcCategories, MessageKind.Success, If(row.Id = 0, "Category added with its own ledger account.", "Category saved."))
        ReloadLists()
    End Sub

    Private Async Sub ToggleCategory(row As CategoryRow)
        If row Is Nothing OrElse IsBusy Then Return
        Dim activate As Boolean = Not row.IsActive
        If Not activate AndAlso Not frmMessage.Confirm(FindForm(), "Deactivate category",
                $"Deactivate {row.Name}? It disappears from the lists for new records. Its {Formatters.Count(row.UsageCount, "record stays", "records stay")} in the reports.",
                "Deactivate", "Cancel") Then Return
        Dim failure As String = Await Run(Sub() CategoryRepository.SetActive(row.Kind, row.Id, activate))
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcCategories, MessageKind.Error, failure)
            Return
        End If
        Notify(ntcCategories, MessageKind.Success, $"{row.Name} {If(activate, "activated", "deactivated")}.")
        ReloadLists()
    End Sub

    Private Async Sub AddPeriod()
        If IsBusy Then Return
        Dim suggested As Date = Date.Today
        Dim failure As String = Await Run(Sub() suggested = PeriodRepository.NextMonthStart())
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcPeriods, MessageKind.Error, failure)
            Return
        End If
        Using dlg As New frmAddPeriod(suggested)
            If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return
        End Using
        Notify(ntcPeriods, MessageKind.Success, "Period added.")
        ReloadLists()
    End Sub

    Private Async Sub ClosePeriod()
        Dim p As PeriodRow = SelectedPeriod()
        If p Is Nothing OrElse p.IsClosed OrElse IsBusy Then Return
        Dim check As PeriodCloseCheck = Nothing
        Dim failure As String = Await Run(Sub() check = PeriodRepository.GetCloseCheck(p.Id))
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcPeriods, MessageKind.Error, failure)
            Return
        End If
        Dim message As String = $"After closing, nothing dated {Formatters.DateRange(p.StartDate, p.EndDate)} can be added, changed, verified or posted."
        If check.HasOpenItems Then message &= $" Still open in this period: {check.Describe()}. They stay out of the reports once it is closed."
        Dim note As String = frmTextPrompt.Ask(FindForm(), "Settings · Accounting", $"Close {p.Name}?", message, "Note", "e.g. Reviewed with the owner", "Close period")
        If note Is Nothing Then Return
        failure = Await Run(Sub() PeriodRepository.Close(p.Id, note))
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcPeriods, MessageKind.Error, failure)
            Return
        End If
        Notify(ntcPeriods, MessageKind.Success, $"{p.Name} is closed.")
        ReloadLists()
    End Sub

    Private Async Sub ReopenPeriod()
        Dim p As PeriodRow = SelectedPeriod()
        If p Is Nothing OrElse Not p.IsClosed OrElse IsBusy Then Return
        Dim reason As String = frmTextPrompt.Ask(FindForm(), "Settings · Accounting", $"Reopen {p.Name}?",
            "Reopening lets records dated in this period be changed again. Only do it to correct a real mistake; the reason is recorded in the audit trail.",
            "Reason", "Why is the period being reopened?", "Reopen period", required:=True, destructive:=True)
        If reason Is Nothing Then Return
        Dim problem As String = SettingsRules.ReopenReasonProblem(reason)
        If problem IsNot Nothing Then
            Notify(ntcPeriods, MessageKind.Error, problem)
            Return
        End If
        Dim failure As String = Await Run(Sub() PeriodRepository.Reopen(p.Id, reason))
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcPeriods, MessageKind.Error, failure)
            Return
        End If
        Notify(ntcPeriods, MessageKind.Warning, $"{p.Name} is open again. Close it once the correction is done.")
        ReloadLists()
    End Sub

#End Region

End Class
