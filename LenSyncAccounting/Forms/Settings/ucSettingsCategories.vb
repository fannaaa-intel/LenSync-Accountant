''' <summary>
''' Settings > Categories: the revenue and expense categories (data, each with its own ledger account). Add, edit,
''' activate and deactivate; a category is never deleted, so past records keep theirs. CategoryRepository checks the
''' administrator and writes the audit trail.
''' </summary>
Public Class ucSettingsCategories
    Inherits SettingsPanelBase

    Private ReadOnly dgvRevenue As New ThemedGrid()
    Private ReadOnly dgvExpense As New ThemedGrid()
    Private ReadOnly btnAddRevenue As RoundedButton = NewButton("Add", RoundedButtonStyle.Secondary, Icons.Add)
    Private ReadOnly btnEditRevenue As RoundedButton = NewButton("Edit", RoundedButtonStyle.Secondary, Icons.Edit)
    Private ReadOnly btnToggleRevenue As RoundedButton = NewButton("Deactivate", RoundedButtonStyle.Secondary)
    Private ReadOnly btnAddExpense As RoundedButton = NewButton("Add", RoundedButtonStyle.Secondary, Icons.Add)
    Private ReadOnly btnEditExpense As RoundedButton = NewButton("Edit", RoundedButtonStyle.Secondary, Icons.Edit)
    Private ReadOnly btnToggleExpense As RoundedButton = NewButton("Deactivate", RoundedButtonStyle.Secondary)
    Private ReadOnly ntcCategories As New NoticeBar()

    Private _revenue As New List(Of CategoryRow)
    Private _expense As New List(Of CategoryRow)

    Public Sub New()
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
        AddHandler dgvRevenue.CellPainting, AddressOf PaintStatusPill
        AddHandler dgvExpense.CellPainting, AddressOf PaintStatusPill
        UpdateButtons()
    End Sub

    Private Shared Function Selected(g As ThemedGrid) As CategoryRow
        Return If(g.CurrentRow Is Nothing, Nothing, TryCast(g.CurrentRow.Tag, CategoryRow))
    End Function

    Public ReadOnly Property RevenueCategories As List(Of CategoryRow)
        Get
            Return _revenue
        End Get
    End Property

#Region "Loading"

    Public Overrides Async Sub LoadData()
        Dim rev As List(Of CategoryRow) = Nothing, exp As List(Of CategoryRow) = Nothing
        Dim failure As String = Await Run(Sub()
                                              rev = CategoryRepository.List(CategoryKind.Revenue)
                                              exp = CategoryRepository.List(CategoryKind.Expense)
                                          End Sub)
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcCategories, MessageKind.Error, failure)
        Else
            FillCategories(rev, exp)
        End If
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

#End Region

#Region "Actions"

    Private Sub UpdateButtons()
        Dim r As CategoryRow = Selected(dgvRevenue), x As CategoryRow = Selected(dgvExpense)
        btnEditRevenue.Enabled = r IsNot Nothing
        btnToggleRevenue.Enabled = r IsNot Nothing
        btnToggleRevenue.Text = If(r IsNot Nothing AndAlso Not r.IsActive, "Activate", "Deactivate")
        btnEditExpense.Enabled = x IsNot Nothing
        btnToggleExpense.Enabled = x IsNot Nothing
        btnToggleExpense.Text = If(x IsNot Nothing AndAlso Not x.IsActive, "Activate", "Deactivate")
    End Sub

    Private Sub EditCategory(kind As CategoryKind, row As CategoryRow)
        If IsBusy Then Return
        If row Is Nothing Then row = New CategoryRow With {.Kind = kind, .AppliesTo = "Operating", .AccountType = If(kind = CategoryKind.Revenue, LedgerTypes.Revenue, LedgerTypes.OperatingExpense)}
        Using dlg As New frmCategoryEditor(row)
            If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return
        End Using
        Notify(ntcCategories, MessageKind.Success, If(row.Id = 0, "Category added with its own ledger account.", "Category saved."))
        LoadData()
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
        LoadData()
    End Sub

#End Region

End Class
