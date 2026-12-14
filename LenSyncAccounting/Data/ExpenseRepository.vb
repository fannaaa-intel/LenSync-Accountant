Imports System.Globalization
Imports MySql.Data.MySqlClient

''' <summary>
''' Reads and changes expense_transactions for the Expenses screen (Phase 5). Never reads inventory_purchases:
''' imports go through IntegrationService.
''' Money totals follow ReportRules (approved, not deleted, not duplicate + posted journal lines), so they
''' match the dashboard and Financial Reports. Payables come from v_supplier_payables, like the dashboard tile.
'''
''' Who may do what (checked here, not only by hiding buttons):
'''   Admin and Staff: add operating expenses, record payments, flag Pending records as duplicates, unflag.
'''   Staff:           edit their OWN operating expense while it is Pending or Rejected (a Rejected one goes back
'''                    to Pending).
'''   Admin only:      approve and reject (expenses and payments), edit any operating expense not in the books,
'''                    flag Approved records, soft delete (records not in the books yet), void payments,
'''                    adjust (approved records, through a Draft journal entry an admin then posts).
''' Imported and approved rows are never edited: their corrections go through an Expense Adjustment.
''' Every action checks the closed-period rule first, changes the row and writes the audit_log row in ONE
''' transaction. Call everything off the UI thread.
''' </summary>
Public NotInheritable Class ExpenseRepository

    Private Sub New()
    End Sub

    Public Const RowLimit As Integer = 2000
    Private Const Table As String = "expense_transactions"
    Private Const JournalTable As String = "journal_entries"
    Public Const AccountsPayableCode As String = "2000"

#Region "Page"

    Public Shared Function LoadPage(filter As ExpenseFilter, o As RevenueRepository.PageOptions) As ExpensePageData
        Dim data As New ExpensePageData With {.AccountingMethod = o.Method}
        Using conn = Db.GetConnection()
            Dim truncated As Boolean
            data.Rows = LoadRows(conn, filter, truncated)
            data.Truncated = truncated
            data.Outstanding = LoadRows(conn, New ExpenseFilter With {.Outstanding = True, .Search = filter.Search}, Nothing)
            data.Summary = LoadSummary(conn, o.Method, filter.FromDate, filter.ToExclusive)
            data.PeriodTotals = LoadPeriodTotals(conn, o)
            Using cmd As New MySqlCommand("SELECT MAX(created_at) FROM expense_transactions WHERE source = @s", conn)
                cmd.Parameters.AddWithValue("@s", ExpenseRules.SourceInventory)
                Dim v As Object = cmd.ExecuteScalar()
                If v IsNot Nothing AndAlso Not IsDBNull(v) Then data.LastImportAt = Convert.ToDateTime(v)
            End Using
        End Using
        Return data
    End Function

    ''' <summary>Category and payment method names for the filter lists.</summary>
    Public Shared Function LoadFilterOptions() As Tuple(Of List(Of String), List(Of String))
        Dim categories As New List(Of String)
        Dim methods As New List(Of String)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(
                "SELECT name FROM expense_categories WHERE is_active = 1 " &
                "UNION SELECT DISTINCT ec.name FROM expense_transactions e JOIN expense_categories ec ON ec.id = e.expense_category_id " &
                "WHERE e.is_deleted = 0 ORDER BY 1", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        categories.Add(Convert.ToString(r(0)))
                    End While
                End Using
            End Using
            Using cmd As New MySqlCommand("SELECT name FROM payment_methods WHERE is_active = 1 ORDER BY sort_order, name", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        methods.Add(Convert.ToString(r(0)))
                    End While
                End Using
            End Using
        End Using
        Return Tuple.Create(categories, methods)
    End Function

    ''' <summary>Lists for the Add / Edit and Adjustment dialogs, plus the next EXP- number (preview only).</summary>
    Public Shared Function LoadFormOptions() As ExpenseFormOptions
        Dim o As New ExpenseFormOptions()
        Using conn = Db.GetConnection()
            o.Categories = LoadCategories(conn, Nothing)
            Using cmd As New MySqlCommand("SELECT id, name, account_id, requires_reference FROM payment_methods WHERE is_active = 1 ORDER BY sort_order, name", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        o.Methods.Add(New LookupOption With {
                            .Id = Convert.ToInt32(r("id")), .Name = Convert.ToString(r("name")), .AccountId = Convert.ToInt32(r("account_id")),
                            .RequiresReference = Convert.ToBoolean(r("requires_reference"))})
                    End While
                End Using
            End Using
            o.Accounts = JournalRepository.LoadAccounts(conn)
            Using cmd As New MySqlCommand("SELECT prefix, pad_length, next_no FROM document_sequences WHERE doc_type = 'EXP'", conn)
                Using r = cmd.ExecuteReader()
                    If r.Read() Then
                        o.NextNumber = Convert.ToString(r("prefix")) &
                            Convert.ToInt64(r("next_no")).ToString(CultureInfo.InvariantCulture).PadLeft(Convert.ToInt32(r("pad_length")), "0"c)
                    End If
                End Using
            End Using
            Using cmd As New MySqlCommand("SELECT accounting_method FROM studio_settings WHERE id = 1", conn)
                o.AccountingMethod = FinancialService.Basis(Convert.ToString(cmd.ExecuteScalar()))
            End Using
        End Using
        Return o
    End Function

    Private Shared Function LoadCategories(conn As MySqlConnection, tx As MySqlTransaction) As List(Of ExpenseCategoryItem)
        Dim list As New List(Of ExpenseCategoryItem)
        Using cmd As New MySqlCommand(
            "SELECT ec.id, ec.name, ec.applies_to, ec.account_id, la.account_type, ec.is_active, ec.can_capitalise " &
            "FROM expense_categories ec JOIN ledger_accounts la ON la.id = ec.account_id ORDER BY ec.sort_order, ec.name", conn, tx)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(New ExpenseCategoryItem With {
                        .Id = Convert.ToInt32(r("id")),
                        .Name = Convert.ToString(r("name")),
                        .AppliesTo = Convert.ToString(r("applies_to")),
                        .AccountId = Convert.ToInt32(r("account_id")),
                        .AccountType = Convert.ToString(r("account_type")),
                        .IsActive = Convert.ToBoolean(r("is_active")),
                        .CanCapitalise = Convert.ToBoolean(r("can_capitalise"))})
                End While
            End Using
        End Using
        Return list
    End Function

#End Region

#Region "Rows"

    ' Adjustment counts: Posted entries not reversed by a posted reversal, and Draft entries.
    Private Const RowsSelect As String =
        "SELECT e.id, e.transaction_no, e.source, COALESCE(e.source_ref, '') AS source_ref, COALESCE(e.reference_no, '') AS reference_no, " &
        "       e.expense_name, COALESCE(e.supplier_name, '') AS supplier_name, ec.name AS category_name, e.expense_date, e.credit_terms_days, e.due_date, " &
        "       e.quantity, e.unit_price, e.total_amount, b.amount_paid, b.pending_amount, b.balance, COALESCE(pm.name, '') AS method, " &
        "       b.payment_status, b.recorded_status, b.unverified_payments, COALESCE(fa.asset_no, '') AS asset_no, ec.can_capitalise, " &
        "       e.is_verified, e.is_rejected, COALESCE(e.rejection_reason, '') AS rejection_reason, e.created_by, " &
        "       e.is_duplicate, e.is_deleted, (e.attachment_path IS NOT NULL AND e.attachment_path <> '') AS has_attachment, " &
        "       (SELECT COUNT(*) FROM expense_adjustments a JOIN journal_entries j ON j.id = a.journal_entry_id " &
        "         WHERE a.expense_transaction_id = e.id AND j.status = 'Posted' " &
        "           AND NOT EXISTS (SELECT 1 FROM journal_entries rv WHERE rv.reverses_entry_id = j.id AND rv.status = 'Posted')) AS posted_adj, " &
        "       (SELECT COUNT(*) FROM expense_adjustments a JOIN journal_entries j ON j.id = a.journal_entry_id " &
        "         WHERE a.expense_transaction_id = e.id AND j.status = 'Draft') AS draft_adj " &
        "FROM expense_transactions e " &
        "JOIN expense_categories ec ON ec.id = e.expense_category_id " &
        "JOIN v_expense_balances b ON b.expense_id = e.id " &
        "LEFT JOIN payment_methods pm ON pm.id = b.last_method_id " &
        "LEFT JOIN fixed_assets fa ON fa.expense_transaction_id = e.id "

    Public Shared Function LoadRows(filter As ExpenseFilter) As List(Of ExpenseRow)
        Using conn = Db.GetConnection()
            Return LoadRows(conn, filter, Nothing)
        End Using
    End Function

    Private Shared Function LoadRows(conn As MySqlConnection, filter As ExpenseFilter, ByRef truncated As Boolean) As List(Of ExpenseRow)
        Dim where As New List(Of String)
        If filter.Outstanding Then
            ' Approved bills with a balance (= v_supplier_payables), and Pending ones that aren't fully paid by what was recorded.
            where.Add("e.is_duplicate = 0 AND e.is_rejected = 0 AND IF(e.is_verified = 1, b.balance, b.open_amount) > 0")
        Else
            where.Add("e.expense_date >= @from AND e.expense_date < @to")
        End If
        Select Case filter.Review
            Case ExpenseReview.Pending : where.Add("e.is_deleted = 0 AND e.is_duplicate = 0 AND e.is_verified = 0 AND e.is_rejected = 0")
            Case ExpenseReview.Rejected : where.Add("e.is_deleted = 0 AND e.is_duplicate = 0 AND e.is_rejected = 1")
            Case ExpenseReview.Approved : where.Add("e.is_deleted = 0 AND e.is_duplicate = 0 AND e.is_verified = 1")
            Case ExpenseReview.Duplicates : where.Add("e.is_deleted = 0 AND e.is_duplicate = 1")
            Case ExpenseReview.Deleted : where.Add("e.is_deleted = 1")
            Case Else : where.Add("e.is_deleted = 0")
        End Select
        Select Case filter.Status
            ' The status the grid shows: approved payments once the bill is approved, recorded ones before.
            Case ExpenseStatusFilter.Paid : where.Add("IF(e.is_verified = 1, b.payment_status, b.recorded_status) = 'Paid'")
            Case ExpenseStatusFilter.PartiallyPaid : where.Add("IF(e.is_verified = 1, b.payment_status, b.recorded_status) = 'Partially Paid'")
            Case ExpenseStatusFilter.Unpaid : where.Add("IF(e.is_verified = 1, b.payment_status, b.recorded_status) = 'Unpaid'")
            Case ExpenseStatusFilter.WithBalance : where.Add("e.is_deleted = 0 AND e.is_duplicate = 0 AND e.is_verified = 1 AND b.balance > 0")   ' = v_supplier_payables
            ' A payment that needs its own check: the payment that came with a pending bill is approved with the bill.
            Case ExpenseStatusFilter.PaymentToVerify
                where.Add("e.is_deleted = 0 AND e.is_duplicate = 0 AND e.is_rejected = 0 AND EXISTS (SELECT 1 FROM expense_payments up WHERE up.expense_transaction_id = e.id " &
                          "AND up.is_voided = 0 AND up.is_verified = 0 AND up.is_rejected = 0 AND (e.is_verified = 1 OR up.is_initial = 0))")
            Case ExpenseStatusFilter.PaymentRejected
                where.Add("e.is_deleted = 0 AND EXISTS (SELECT 1 FROM expense_payments up WHERE up.expense_transaction_id = e.id " &
                          "AND up.is_voided = 0 AND up.is_rejected = 1)")
        End Select
        Select Case filter.Source
            Case ExpenseSource.Inventory : where.Add("e.source = 'Inventory'")
            Case ExpenseSource.Operating : where.Add("e.source = 'Operating'")
        End Select
        If Not String.IsNullOrEmpty(filter.CategoryName) Then where.Add("ec.name = @cat")
        If Not String.IsNullOrEmpty(filter.MethodName) Then where.Add("pm.name = @pm")
        If Not String.IsNullOrWhiteSpace(filter.Search) Then
            where.Add("(e.transaction_no LIKE @q OR e.reference_no LIKE @q OR e.supplier_name LIKE @q OR e.expense_name LIKE @q OR e.source_ref LIKE @q)")
        End If
        Dim sql As String = RowsSelect & "WHERE " & String.Join(" AND ", where) &
                            If(filter.Outstanding, " ORDER BY e.due_date IS NULL, e.due_date, e.id", " ORDER BY e.expense_date DESC, e.id DESC") & " LIMIT @limit"
        Dim limit As Integer = If(filter.Outstanding, Integer.MaxValue - 1, RowLimit)

        Dim list As New List(Of ExpenseRow)
        Using cmd As New MySqlCommand(sql, conn)
            cmd.Parameters.AddWithValue("@from", filter.FromDate.Date)
            cmd.Parameters.AddWithValue("@to", filter.ToExclusive.Date)
            cmd.Parameters.AddWithValue("@cat", If(filter.CategoryName, ""))
            cmd.Parameters.AddWithValue("@pm", If(filter.MethodName, ""))
            cmd.Parameters.AddWithValue("@q", "%" & EscapeLike(If(filter.Search, "").Trim()) & "%")
            cmd.Parameters.AddWithValue("@limit", limit + 1)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(New ExpenseRow With {
                        .Id = Convert.ToInt32(r("id")),
                        .TransactionNo = Convert.ToString(r("transaction_no")),
                        .Source = Convert.ToString(r("source")),
                        .SourceRef = Convert.ToString(r("source_ref")),
                        .ReferenceNo = Convert.ToString(r("reference_no")),
                        .ExpenseName = Convert.ToString(r("expense_name")),
                        .SupplierName = Convert.ToString(r("supplier_name")),
                        .CategoryName = Convert.ToString(r("category_name")),
                        .ExpenseDate = Convert.ToDateTime(r("expense_date")).Date,
                        .TermsDays = NullableInt(r("credit_terms_days")),
                        .DueDate = NullableDate(r("due_date")),
                        .Quantity = Convert.ToDecimal(r("quantity")),
                        .UnitPrice = Convert.ToDecimal(r("unit_price")),
                        .TotalAmount = Convert.ToDecimal(r("total_amount")),
                        .AmountPaid = Convert.ToDecimal(r("amount_paid")),
                        .PendingAmount = Convert.ToDecimal(r("pending_amount")),
                        .Balance = Convert.ToDecimal(r("balance")),
                        .MethodName = Convert.ToString(r("method")),
                        .PaymentStatus = Convert.ToString(r("payment_status")),
                        .RecordedStatus = Convert.ToString(r("recorded_status")),
                        .UnverifiedPayments = Convert.ToInt32(r("unverified_payments")),
                        .AssetNo = Convert.ToString(r("asset_no")),
                        .CategoryCanCapitalise = Convert.ToBoolean(r("can_capitalise")),
                        .IsVerified = Convert.ToBoolean(r("is_verified")),
                        .IsRejected = Convert.ToBoolean(r("is_rejected")),
                        .RejectionReason = Convert.ToString(r("rejection_reason")),
                        .CreatedById = NullableInt(r("created_by")),
                        .IsDuplicate = Convert.ToBoolean(r("is_duplicate")),
                        .IsDeleted = Convert.ToBoolean(r("is_deleted")),
                        .HasAttachment = Convert.ToInt32(r("has_attachment")) = 1,
                        .PostedAdjustments = Convert.ToInt32(r("posted_adj")),
                        .DraftAdjustments = Convert.ToInt32(r("draft_adj"))})
                End While
            End Using
        End Using
        truncated = list.Count > limit
        If truncated Then list.RemoveAt(list.Count - 1)
        Return list
    End Function

    Private Shared Function EscapeLike(text As String) As String
        Return text.Replace("\", "\\").Replace("%", "\%").Replace("_", "\_")
    End Function

#End Region

#Region "Summary and period totals"

    Private Shared Function LoadSummary(conn As MySqlConnection, method As AccountingMethod, fromDate As Date, toExclusive As Date) As ExpenseSummary
        Dim s As New ExpenseSummary()
        ' Total Expenses: exactly what the dashboard's Expenses tile adds up for the same dates.
        Dim days As List(Of DailyTotal) = FinancialService.GetDailyTotals(conn, method, fromDate, toExclusive)
        s.TotalExpenses = FinancialService.Sum(days, fromDate, toExclusive).Expenses

        Using cmd As New MySqlCommand(ReportRules.TransactionExpenseSql(method), conn)
            cmd.Parameters.AddWithValue("@from", fromDate.Date)
            cmd.Parameters.AddWithValue("@to", toExclusive.Date)
            Using r = cmd.ExecuteReader()
                r.Read()
                s.Transactions = Convert.ToInt32(r("transactions"))
                s.TransactionExpense = Convert.ToDecimal(r("amount"))
            End Using
        End Using
        s.JournalAdjustments = s.TotalExpenses - s.TransactionExpense

        ' Paid / Partially paid: approved bills of the range by status (their full amount).
        Using cmd As New MySqlCommand(
            "SELECT b.payment_status, COUNT(*) AS n, COALESCE(SUM(e.total_amount), 0) AS total, COALESCE(SUM(b.balance), 0) AS owed " &
            "FROM expense_transactions e JOIN v_expense_balances b ON b.expense_id = e.id " &
            "WHERE " & ReportRules.ReportableExpense & " AND e.expense_date >= @from AND e.expense_date < @to " &
            "GROUP BY b.payment_status", conn)
            cmd.Parameters.AddWithValue("@from", fromDate.Date)
            cmd.Parameters.AddWithValue("@to", toExclusive.Date)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    Select Case Convert.ToString(r("payment_status"))
                        Case ExpenseRules.StatusPaid
                            s.PaidCount = Convert.ToInt32(r("n"))
                            s.PaidAmount = Convert.ToDecimal(r("total"))
                        Case ExpenseRules.StatusPartial
                            s.PartialCount = Convert.ToInt32(r("n"))
                            s.PartialAmount = Convert.ToDecimal(r("total"))
                            s.PartialOwed = Convert.ToDecimal(r("owed"))
                    End Select
                End While
            End Using
        End Using

        ' Unpaid = Payables: the same query as the dashboard's Payables tile (all open bills, any date).
        Using cmd As New MySqlCommand(
            "SELECT COALESCE(SUM(open_bills), 0) AS n, COALESCE(SUM(balance), 0) AS amount, COALESCE(SUM(overdue_balance), 0) AS overdue " &
            "FROM v_supplier_payables", conn)
            Using r = cmd.ExecuteReader()
                r.Read()
                s.OpenBills = Convert.ToInt32(r("n"))
                s.Payables = Convert.ToDecimal(r("amount"))
                s.OverduePayables = Convert.ToDecimal(r("overdue"))
            End Using
        End Using

        Using cmd As New MySqlCommand(ReportRules.ExpenseByCategorySql(method), conn)
            cmd.Parameters.AddWithValue("@from", fromDate.Date)
            cmd.Parameters.AddWithValue("@to", toExclusive.Date)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    Dim amount As Decimal = Convert.ToDecimal(r("amount"))
                    If amount <= 0D Then Continue While
                    s.CategoryCount += 1
                    If s.HighestCategory.Length = 0 Then
                        s.HighestCategory = Convert.ToString(r("name"))
                        s.HighestCategoryAmount = amount
                    End If
                End While
            End Using
        End Using

        Using cmd As New MySqlCommand(
            "SELECT COALESCE(SUM(is_verified = 0 AND is_rejected = 0 AND is_duplicate = 0), 0) AS pending, COALESCE(SUM(is_duplicate = 1), 0) AS dups " &
            "FROM expense_transactions WHERE is_deleted = 0 AND expense_date >= @from AND expense_date < @to", conn)
            cmd.Parameters.AddWithValue("@from", fromDate.Date)
            cmd.Parameters.AddWithValue("@to", toExclusive.Date)
            Using r = cmd.ExecuteReader()
                r.Read()
                s.UnverifiedInRange = Convert.ToInt32(r("pending"))
                s.DuplicatesInRange = Convert.ToInt32(r("dups"))
            End Using
        End Using
        Return s
    End Function

    ''' <summary>Daily / Weekly / Monthly / Annual expenses: the dashboard switch's ranges and rules.</summary>
    Private Shared Function LoadPeriodTotals(conn As MySqlConnection, o As RevenueRepository.PageOptions) As List(Of RevenuePeriodTotal)
        Dim periods As DashboardPeriod() = {DashboardPeriod.Today, DashboardPeriod.Week, DashboardPeriod.Month, DashboardPeriod.Year}
        Dim labels As String() = {"Daily", "Weekly", "Monthly", "Annual"}
        Dim ranges As List(Of PeriodRange) = periods.Select(
            Function(p) PeriodRange.For(p, o.Today, o.FiscalStartMonth, o.FiscalStartDay)).ToList()
        Dim fromDate As Date = ranges.Min(Function(r) r.Start)
        Dim days As List(Of DailyTotal) = FinancialService.GetDailyTotals(conn, o.Method, fromDate, o.Today.Date.AddDays(1))
        Dim list As New List(Of RevenuePeriodTotal)
        For i As Integer = 0 To periods.Length - 1
            list.Add(New RevenuePeriodTotal With {
                .Label = labels(i), .Range = ranges(i),
                .Amount = FinancialService.Sum(days, ranges(i).Start, ranges(i).EndExclusive).Expenses})
        Next
        Return list
    End Function

#End Region


#Region "Details"

    Public Shared Function GetDetail(id As Integer) As ExpenseDetail
        Const sql As String =
            "SELECT e.*, ec.name AS category_name, ec.can_capitalise, la.name AS account_name, la.account_type, COALESCE(pm.name, '') AS method_name, " &
        "       b.amount_paid, b.pending_amount, b.balance, b.open_amount, b.payment_status, b.recorded_status, b.last_method_id, " &
        "       COALESCE(fa.asset_no, '') AS asset_no, " &
        "       (SELECT COUNT(*) FROM expense_payments p WHERE p.expense_transaction_id = e.id AND p.is_voided = 0 AND p.is_rejected = 0 AND p.is_initial = 0) AS later_payments, " &
        "       (SELECT COALESCE(SUM(p.amount), 0) FROM expense_payments p WHERE p.expense_transaction_id = e.id AND p.is_voided = 0 AND p.is_rejected = 0 AND p.is_initial = 1) AS initial_paid, " &
        "       (SELECT MIN(p.payment_method_id) FROM expense_payments p WHERE p.expense_transaction_id = e.id AND p.is_voided = 0 AND p.is_rejected = 0 AND p.is_initial = 1) AS initial_method, " &
            "       COALESCE(vu.full_name, '') AS verified_by_name, COALESCE(du.full_name, '') AS deleted_by_name, COALESCE(ju.full_name, '') AS rejected_by_name, " &
            "       COALESCE(cu.full_name, '') AS created_by_name, COALESCE(uu.full_name, '') AS updated_by_name, " &
            "       COALESCE(o.transaction_no, '') AS duplicate_of_no, " &
            "       (SELECT ap.period_name FROM accounting_periods ap WHERE ap.status = 'Closed' " &
            "          AND e.expense_date BETWEEN ap.start_date AND ap.end_date LIMIT 1) AS closed_period " &
            "FROM expense_transactions e " &
            "JOIN expense_categories ec ON ec.id = e.expense_category_id " &
            "JOIN ledger_accounts la ON la.id = ec.account_id " &
            "JOIN v_expense_balances b ON b.expense_id = e.id " &
            "LEFT JOIN payment_methods pm ON pm.id = b.last_method_id " &
            "LEFT JOIN fixed_assets fa ON fa.expense_transaction_id = e.id " &
            "LEFT JOIN users vu ON vu.id = e.verified_by " &
            "LEFT JOIN users ju ON ju.id = e.rejected_by " &
            "LEFT JOIN users du ON du.id = e.deleted_by " &
            "LEFT JOIN users cu ON cu.id = e.created_by " &
            "LEFT JOIN users uu ON uu.id = e.updated_by " &
            "LEFT JOIN expense_transactions o ON o.id = e.duplicate_of_id " &
            "WHERE e.id = @id"
        Using conn = Db.GetConnection()
            Dim d As ExpenseDetail
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@id", id)
                Using r = cmd.ExecuteReader()
                    If Not r.Read() Then Return Nothing
                    d = New ExpenseDetail With {
                        .Id = id,
                        .TransactionNo = Str(r("transaction_no")),
                        .Source = Str(r("source")),
                        .SourceRef = Str(r("source_ref")),
                        .InventoryPurchaseId = If(IsDBNull(r("inventory_purchase_id")), CType(Nothing, Integer?), Convert.ToInt32(r("inventory_purchase_id"))),
                        .ReferenceNo = Str(r("reference_no")),
                        .ExpenseName = Str(r("expense_name")),
                        .Description = Str(r("description")),
                        .SupplierName = Str(r("supplier_name")),
                        .CategoryId = Convert.ToInt32(r("expense_category_id")),
                        .CategoryName = Str(r("category_name")),
                        .AccountName = Str(r("account_name")),
                        .AccountType = Str(r("account_type")),
                        .ExpenseDate = Convert.ToDateTime(r("expense_date")).Date,
                        .TermsDays = NullableInt(r("credit_terms_days")),
                        .DueDate = NullableDate(r("due_date")),
                        .Quantity = Convert.ToDecimal(r("quantity")),
                        .UnitPrice = Convert.ToDecimal(r("unit_price")),
                        .TotalAmount = Convert.ToDecimal(r("total_amount")),
                        .AmountPaid = Convert.ToDecimal(r("amount_paid")),
                        .PendingAmount = Convert.ToDecimal(r("pending_amount")),
                        .Balance = Convert.ToDecimal(r("balance")),
                        .OpenAmount = Convert.ToDecimal(r("open_amount")),
                        .MethodId = NullableInt(r("last_method_id")),
                        .MethodName = Str(r("method_name")),
                        .PaymentStatus = Str(r("payment_status")),
                        .RecordedStatus = Str(r("recorded_status")),
                        .LaterPayments = Convert.ToInt32(r("later_payments")),
                        .InitialPaid = Convert.ToDecimal(r("initial_paid")),
                        .InitialMethodId = NullableInt(r("initial_method")),
                        .AssetNo = Str(r("asset_no")),
                        .CategoryCanCapitalise = Convert.ToBoolean(r("can_capitalise")),
                        .AttachmentPath = Str(r("attachment_path")),
                        .IsVerified = Convert.ToBoolean(r("is_verified")),
                        .VerifiedBy = Str(r("verified_by_name")),
                        .VerifiedAt = NullableDateTime(r("verified_at")),
                        .IsRejected = Convert.ToBoolean(r("is_rejected")),
                        .RejectedBy = Str(r("rejected_by_name")),
                        .RejectedAt = NullableDateTime(r("rejected_at")),
                        .RejectionReason = Str(r("rejection_reason")),
                        .CreatedById = NullableInt(r("created_by")),
                        .IsDuplicate = Convert.ToBoolean(r("is_duplicate")),
                        .DuplicateOfNo = Str(r("duplicate_of_no")),
                        .DuplicateNote = Str(r("duplicate_note")),
                        .IsDeleted = Convert.ToBoolean(r("is_deleted")),
                        .DeletedBy = Str(r("deleted_by_name")),
                        .DeletedAt = NullableDateTime(r("deleted_at")),
                        .DeleteReason = Str(r("delete_reason")),
                        .CreatedBy = Str(r("created_by_name")),
                        .CreatedAt = Convert.ToDateTime(r("created_at")),
                        .UpdatedBy = Str(r("updated_by_name")),
                        .UpdatedAt = NullableDateTime(r("updated_at")),
                        .Notes = Str(r("notes")),
                        .ClosedPeriodName = Str(r("closed_period"))}
                End Using
            End Using
            Dim st As ExpenseBookState = LoadBookState(conn, Nothing, id, lockRow:=False)
            d.EffectiveCategoryName = st.CategoryName
            d.EffectiveAmount = st.BookedAmount
            d.PostedAdjustments = st.PostedAdjustments
            d.DraftAdjustments = st.DraftAdjustments
            Return d
        End Using
    End Function

    ''' <summary>The bill's audit rows plus those of its payments (and of the fixed asset made from it), oldest first.</summary>
    Public Shared Function GetHistory(id As Integer) As List(Of AuditEntry)
        Const sql As String =
            "SELECT id, created_at, COALESCE(username, '') AS username, action, COALESCE(description, '') AS description, " &
            "       COALESCE(old_values, '') AS old_values, COALESCE(new_values, '') AS new_values " &
            "FROM audit_log WHERE (table_name = 'expense_transactions' AND record_id = @id) " &
            "   OR (table_name = 'expense_payments' AND record_id IN (SELECT p.id FROM expense_payments p WHERE p.expense_transaction_id = @id)) " &
            "   OR (table_name = 'fixed_assets' AND record_id IN (SELECT fa.id FROM fixed_assets fa WHERE fa.expense_transaction_id = @id)) " &
            "ORDER BY created_at, id"
        Dim list As New List(Of AuditEntry)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@id", id)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        list.Add(New AuditEntry With {
                            .Id = Convert.ToInt64(r("id")),
                            .CreatedAt = Convert.ToDateTime(r("created_at")),
                            .Username = Convert.ToString(r("username")),
                            .Action = Convert.ToString(r("action")),
                            .Description = Convert.ToString(r("description")),
                            .OldValues = Convert.ToString(r("old_values")),
                            .NewValues = Convert.ToString(r("new_values"))})
                    End While
                End Using
            End Using
        End Using
        Return list
    End Function

    ''' <summary>Every adjustment of one expense, oldest first.</summary>
    Public Shared Function GetAdjustments(id As Integer) As List(Of ExpenseAdjustmentInfo)
        Using conn = Db.GetConnection()
            Return LoadAdjustments(conn, Nothing, id).Select(Function(a) a.Info).ToList()
        End Using
    End Function

    Private Shared Function Str(v As Object) As String
        Return If(v Is Nothing OrElse IsDBNull(v), "", Convert.ToString(v))
    End Function

    Private Shared Function NullableDate(v As Object) As Date?
        Return If(v Is Nothing OrElse IsDBNull(v), CType(Nothing, Date?), Convert.ToDateTime(v).Date)
    End Function

    Private Shared Function NullableDateTime(v As Object) As DateTime?
        Return If(v Is Nothing OrElse IsDBNull(v), CType(Nothing, DateTime?), Convert.ToDateTime(v))
    End Function

    Private Shared Function NullableDecimal(v As Object) As Decimal?
        Return If(v Is Nothing OrElse IsDBNull(v), CType(Nothing, Decimal?), Convert.ToDecimal(v))
    End Function

    Private Shared Function NullableInt(v As Object) As Integer?
        Return If(v Is Nothing OrElse IsDBNull(v), CType(Nothing, Integer?), Convert.ToInt32(v))
    End Function

#End Region

#Region "Book state (original values + posted, unreversed adjustments)"

    Private NotInheritable Class AdjustmentRow
        Public Info As ExpenseAdjustmentInfo
        Public OldCategoryId As Integer?
        Public NewCategoryId As Integer?
        Public ReadOnly Property IsActive As Boolean
            Get
                Return Info.Status = JournalRules.StatusPosted AndAlso Info.ReversedBy.Length = 0
            End Get
        End Property
    End Class

    Private Shared Function LoadAdjustments(conn As MySqlConnection, tx As MySqlTransaction, expenseId As Integer) As List(Of AdjustmentRow)
        Const sql As String =
            "SELECT a.id, a.journal_entry_id, a.adjustment_type, a.old_category_id, a.new_category_id, a.old_amount, a.new_amount, " &
            "       a.reason, a.created_at, j.entry_no, j.entry_date, j.status, COALESCE(rv.entry_no, '') AS reversed_by, " &
            "       COALESCE(oc.name, '') AS old_cat, COALESCE(nc.name, '') AS new_cat, COALESCE(u.full_name, '') AS requested_by " &
            "FROM expense_adjustments a " &
            "JOIN journal_entries j ON j.id = a.journal_entry_id " &
            "LEFT JOIN journal_entries rv ON rv.reverses_entry_id = j.id AND rv.status = 'Posted' " &
            "LEFT JOIN expense_categories oc ON oc.id = a.old_category_id " &
            "LEFT JOIN expense_categories nc ON nc.id = a.new_category_id " &
            "LEFT JOIN users u ON u.id = a.requested_by " &
            "WHERE a.expense_transaction_id = @id " &
            "ORDER BY (j.posted_at IS NULL), j.posted_at, a.id"
        Dim list As New List(Of AdjustmentRow)
        Using cmd As New MySqlCommand(sql, conn, tx)
            cmd.Parameters.AddWithValue("@id", expenseId)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(New AdjustmentRow With {
                        .OldCategoryId = NullableInt(r("old_category_id")),
                        .NewCategoryId = NullableInt(r("new_category_id")),
                        .Info = New ExpenseAdjustmentInfo With {
                            .Id = Convert.ToInt32(r("id")),
                            .JournalEntryId = Convert.ToInt32(r("journal_entry_id")),
                            .EntryNo = Convert.ToString(r("entry_no")),
                            .EntryDate = Convert.ToDateTime(r("entry_date")).Date,
                            .Status = Convert.ToString(r("status")),
                            .ReversedBy = Convert.ToString(r("reversed_by")),
                            .AdjustmentType = Convert.ToString(r("adjustment_type")),
                            .OldCategory = Convert.ToString(r("old_cat")),
                            .NewCategory = Convert.ToString(r("new_cat")),
                            .OldAmount = NullableDecimal(r("old_amount")),
                            .NewAmount = NullableDecimal(r("new_amount")),
                            .Reason = Convert.ToString(r("reason")),
                            .RequestedBy = Convert.ToString(r("requested_by")),
                            .CreatedAt = Convert.ToDateTime(r("created_at"))}})
                End While
            End Using
        End Using
        Return list
    End Function

    ''' <summary>The expense as the books see it now (for the Adjust dialog). Nothing when it doesn't exist.</summary>
    Public Shared Function GetBookState(id As Integer) As ExpenseBookState
        Using conn = Db.GetConnection()
            Return LoadBookState(conn, Nothing, id, lockRow:=False)
        End Using
    End Function

    Private Shared Function LoadBookState(conn As MySqlConnection, tx As MySqlTransaction, id As Integer, lockRow As Boolean) As ExpenseBookState
        Dim sql As String =
            "SELECT e.id, e.transaction_no, e.expense_name, e.expense_date, b.payment_status, e.total_amount, b.amount_paid, " &
            "       e.is_verified, e.is_rejected, e.is_duplicate, e.is_deleted, e.expense_category_id, pm.account_id AS method_account, " &
            "       (SELECT accounting_method FROM studio_settings WHERE id = 1) AS accounting_method, " &
            "       (SELECT ap.period_name FROM accounting_periods ap WHERE ap.status = 'Closed' " &
            "          AND e.expense_date BETWEEN ap.start_date AND ap.end_date LIMIT 1) AS closed_period " &
            "FROM expense_transactions e JOIN v_expense_balances b ON b.expense_id = e.id " &
            "LEFT JOIN payment_methods pm ON pm.id = b.last_method_id " &
            "WHERE e.id = @id"
        If lockRow Then
            ' Lock the bill row itself (the view is an aggregate, so it can't be locked through the join).
            Using cmd As New MySqlCommand("SELECT id FROM expense_transactions WHERE id = @id FOR UPDATE", conn, tx)
                cmd.Parameters.AddWithValue("@id", id)
                If cmd.ExecuteScalar() Is Nothing Then Return Nothing
            End Using
        End If
        Dim st As ExpenseBookState
        Using cmd As New MySqlCommand(sql, conn, tx)
            cmd.Parameters.AddWithValue("@id", id)
            Using r = cmd.ExecuteReader()
                If Not r.Read() Then Return Nothing
                st = New ExpenseBookState With {
                    .Id = id,
                    .TransactionNo = Convert.ToString(r("transaction_no")),
                    .ExpenseName = Convert.ToString(r("expense_name")),
                    .ExpenseDate = Convert.ToDateTime(r("expense_date")).Date,
                    .PaymentStatus = Convert.ToString(r("payment_status")),
                    .TotalAmount = Convert.ToDecimal(r("total_amount")),
                    .AmountPaid = Convert.ToDecimal(r("amount_paid")),
                    .IsVerified = Convert.ToBoolean(r("is_verified")),
                    .IsRejected = Convert.ToBoolean(r("is_rejected")),
                    .IsDuplicate = Convert.ToBoolean(r("is_duplicate")),
                    .IsDeleted = Convert.ToBoolean(r("is_deleted")),
                    .CategoryId = Convert.ToInt32(r("expense_category_id")),
                    .MethodAccountId = NullableInt(r("method_account")),
                    .Method = FinancialService.Basis(Str(r("accounting_method"))),
                    .ClosedPeriodName = Str(r("closed_period"))}
            End Using
        End Using
        st.BookedAmount = If(st.Method = AccountingMethod.Accrual, st.TotalAmount, st.AmountPaid)
        For Each a In LoadAdjustments(conn, tx, id)
            If a.Info.Status = JournalRules.StatusDraft Then st.DraftAdjustments += 1
            If Not a.IsActive Then Continue For
            st.PostedAdjustments += 1
            If a.NewCategoryId.HasValue Then st.CategoryId = a.NewCategoryId.Value
            If a.Info.OldAmount.HasValue AndAlso a.Info.NewAmount.HasValue Then st.BookedAmount += a.Info.NewAmount.Value - a.Info.OldAmount.Value
        Next
        Dim cat As ExpenseCategoryItem = LoadCategories(conn, tx).FirstOrDefault(Function(c) c.Id = st.CategoryId)
        If cat IsNot Nothing Then
            st.CategoryName = cat.Name
            st.AccountId = cat.AccountId
        End If
        Return st
    End Function

    ''' <summary>
    ''' The journal entry an adjustment makes (the dialog's preview and CreateAdjustment use this same plan).
    ''' Reclassification moves the booked amount from the current category's account to the new one; an amount
    ''' correction books the difference against the balancing account (cash / bank / e-wallet / payable).
    ''' Throws ExpenseActionException with a user message when the request doesn't make sense.
    ''' </summary>
    Public Shared Function PlanAdjustment(st As ExpenseBookState, input As ExpenseAdjustmentInput,
                                          categories As IList(Of ExpenseCategoryItem), accounts As IList(Of LedgerAccount)) As AdjustmentPlan
        Dim reclass As Boolean = input.AdjustmentType = ExpenseRules.AdjustReclassification OrElse input.AdjustmentType = ExpenseRules.AdjustBoth
        Dim amountFix As Boolean = input.AdjustmentType = ExpenseRules.AdjustAmount OrElse input.AdjustmentType = ExpenseRules.AdjustBoth
        If Not reclass AndAlso Not amountFix Then Throw New ExpenseActionException("Choose what to adjust: the category, the amount, or both.")

        Dim oldCat As ExpenseCategoryItem = categories.FirstOrDefault(Function(c) c.Id = st.CategoryId)
        If oldCat Is Nothing Then Throw New ExpenseActionException("The expense's current category no longer exists.")
        Dim newCat As ExpenseCategoryItem = oldCat
        If reclass Then
            If Not input.NewCategoryId.HasValue Then Throw New ExpenseActionException("Choose the correct category.")
            newCat = categories.FirstOrDefault(Function(c) c.Id = input.NewCategoryId.Value)
            If newCat Is Nothing Then Throw New ExpenseActionException("Choose the correct category.")
            If newCat.Id = oldCat.Id Then Throw New ExpenseActionException($"{st.TransactionNo} is already under {oldCat.Name}. Choose a different category.")
            If st.BookedAmount <= 0D Then
                Throw New ExpenseActionException(
                    $"{st.TransactionNo} adds {Formatters.Peso(st.BookedAmount)} to the books now (nothing has been paid on it yet under cash basis), so there is nothing to move to another category.")
            End If
        End If

        Dim oldAmount As Decimal = st.BookedAmount
        Dim newAmount As Decimal = oldAmount
        Dim balancing As LedgerAccount = Nothing
        If amountFix Then
            If Not input.NewAmount.HasValue Then Throw New ExpenseActionException("Type the correct amount.")
            newAmount = Math.Round(input.NewAmount.Value, 2)
            If newAmount < 0D Then Throw New ExpenseActionException("The correct amount can't be negative.")
            If newAmount > ExpenseRules.MaxAmount Then Throw New ExpenseActionException("The amount is too large.")
            If newAmount = oldAmount Then
                Throw New ExpenseActionException($"The books already have {Formatters.Peso(oldAmount)} for {st.TransactionNo}. Type the correct amount.")
            End If
            If Not input.BalancingAccountId.HasValue Then Throw New ExpenseActionException("Choose the account on the other side (where the money came from or is owed).")
            balancing = accounts.FirstOrDefault(Function(a) a.Id = input.BalancingAccountId.Value)
            If balancing Is Nothing Then Throw New ExpenseActionException("Choose the account on the other side (where the money came from or is owed).")
            If balancing.AccountType = ReportRules.KindRevenue OrElse balancing.AccountType = ReportRules.KindCostOfServices OrElse
               balancing.AccountType = ReportRules.KindOperatingExpense Then
                Throw New ExpenseActionException("The other side must be a cash, bank, e-wallet, payable or capital account, not an income or expense account.")
            End If
        End If

        Dim plan As New AdjustmentPlan With {
            .AdjustmentType = If(reclass AndAlso amountFix, ExpenseRules.AdjustBoth, If(reclass, ExpenseRules.AdjustReclassification, ExpenseRules.AdjustAmount)),
            .OldCategoryId = If(reclass, oldCat.Id, CType(Nothing, Integer?)),
            .NewCategoryId = If(reclass, newCat.Id, CType(Nothing, Integer?)),
            .OldCategoryName = oldCat.Name, .NewCategoryName = newCat.Name,
            .OldAmount = If(amountFix, oldAmount, CType(Nothing, Decimal?)),
            .NewAmount = If(amountFix, newAmount, CType(Nothing, Decimal?))}

        Dim accountText = Function(id As Integer) As String
                              Dim a As LedgerAccount = accounts.FirstOrDefault(Function(x) x.Id = id)
                              Return If(a Is Nothing, "#" & id, a.DisplayName)
                          End Function
        Dim addLine = Sub(accountId As Integer, amount As Decimal, text As String)
                          If amount = 0D Then Return
                          plan.Lines.Add(New JournalLineInput With {
                              .AccountId = accountId, .AccountText = accountText(accountId), .Description = text,
                              .Debit = If(amount > 0D, amount, 0D), .Credit = If(amount < 0D, -amount, 0D)})
                      End Sub

        ' Net change per account (+ = debit, - = credit).
        Dim delta As Decimal = newAmount - oldAmount
        If reclass Then
            addLine(newCat.AccountId, newAmount, $"{st.TransactionNo} now under {newCat.Name}")
            addLine(oldCat.AccountId, -oldAmount, $"{st.TransactionNo} moved out of {oldCat.Name}")
        Else
            addLine(oldCat.AccountId, delta, $"{st.TransactionNo} amount {Formatters.Peso(oldAmount)} → {Formatters.Peso(newAmount)}")
        End If
        If amountFix Then addLine(balancing.Id, -delta, If(delta > 0D, "Additional amount", "Amount reduced"))

        Dim parts As New List(Of String)
        If reclass Then parts.Add($"category {oldCat.Name} → {newCat.Name}")
        If amountFix Then parts.Add($"amount {Formatters.Peso(oldAmount)} → {Formatters.Peso(newAmount)}")
        plan.Description = $"Adjustment of {st.TransactionNo} ({st.ExpenseName}): {String.Join(", ", parts)}"
        If plan.Description.Length > 400 Then plan.Description = plan.Description.Substring(0, 400)
        Return plan
    End Function

#End Region

#Region "Actions: approve, reject (admin); flag, unflag"

    Private NotInheritable Class RowState
        Public Id As Integer
        Public TransactionNo As String
        Public Source As String
        Public ExpenseName As String
        Public SupplierName As String
        Public TotalAmount As Decimal
        Public ExpenseDate As Date
        Public IsVerified As Boolean
        Public IsRejected As Boolean
        Public RejectionReason As String
        Public CreatedById As Integer?
        Public IsDuplicate As Boolean
        Public IsDeleted As Boolean
        Public DuplicateNote As String
        Public ClosedPeriod As String
        Public PostedAdjustments As Integer
        Public DraftAdjustments As Integer

        Public ReadOnly Property ApprovalText As String
            Get
                Return RevenueRules.ApprovalText(IsVerified, IsRejected)
            End Get
        End Property

        Public ReadOnly Property IsClosed As Boolean
            Get
                Return ClosedPeriod.Length > 0
            End Get
        End Property

        Public ReadOnly Property HasAdjustments As Boolean
            Get
                Return PostedAdjustments + DraftAdjustments > 0
            End Get
        End Property
    End Class

    ''' <summary>
    ''' Approves each expense: it counts in the totals from now on. ADMIN ONLY, checked here as well as by hiding
    ''' the button. Pending rows, and Rejected ones when the administrator changes their mind. Rows that can't be
    ''' approved are listed in Refused with the reason.
    ''' </summary>
    Public Shared Function Approve(ids As IEnumerable(Of Integer)) As ExpenseActionResult
        RequireAdmin("approve expenses", ids.FirstOrDefault(), "Only the administrator (owner) can approve expenses.")
        Dim result As New ExpenseActionResult()
        For Each id In ids.Distinct()
            Try
                Dim st As RowState = RunAction(id, "approved",
                    Sub(conn, tx, s)
                        If s.IsDeleted Then Throw New ExpenseActionException($"{s.TransactionNo} was deleted; it can't be approved.")
                        If s.IsDuplicate Then
                            Throw New ExpenseActionException($"{s.TransactionNo} is flagged as a likely duplicate. Unflag it first if it is a real expense.")
                        End If
                        If s.IsVerified Then Throw New ExpenseActionException($"{s.TransactionNo} is already approved.")
                        Execute(conn, tx, "UPDATE expense_transactions SET is_verified = 1, verified_by = @u, verified_at = NOW(), " &
                                          "is_rejected = 0, rejected_by = NULL, rejected_at = NULL, rejection_reason = NULL WHERE id = @id",
                                "@u", Session.CurrentUser.Id, "@id", s.Id)
                        ' The payment that came with the bill is checked with it (same receipt); later payments are approved on their own.
                        Dim initial As List(Of ExpensePayment) = LoadPayments(conn, tx, s.Id).
                            Where(Function(p) p.IsInitial AndAlso p.IsPending).ToList()
                        For Each p In initial
                            MarkPaymentApproved(conn, tx, p, $"Approved {p.PaymentNo} ({Formatters.Peso(p.Amount)} on {s.TransactionNo}) with the bill.")
                        Next
                        Dim paidText As String = If(initial.Count = 0, "", $" and its payment of {Formatters.Peso(initial.Sum(Function(p) p.Amount))}")
                        AuditService.Log(conn, tx, AuditService.Actions.Approve, Table, s.Id,
                                         AuditService.Values("status", s.ApprovalText),
                                         AuditService.Values("status", RevenueRules.TextApproved, "approved_by", Session.CurrentUser.Username, "approved_at", DateTime.Now),
                                         $"Approved {s.TransactionNo} ({s.ExpenseName}, {Formatters.Peso(s.TotalAmount)}){paidText}: now counts in the totals.")
                    End Sub)
                result.Done.Add(st.TransactionNo)
            Catch ex As ExpenseActionException
                result.Refused.Add(ex.Message)
            End Try
        Next
        Return result
    End Function

    ''' <summary>
    ''' Rejects each Pending expense with a reason. ADMIN ONLY. The row stays but counts nowhere; whoever typed an
    ''' operating expense sees the reason, corrects it and it goes back to Pending. The payment that came with the
    ''' bill stays with it. Rows that can't be rejected are listed in Refused.
    ''' </summary>
    Public Shared Function Reject(ids As IEnumerable(Of Integer), reason As String) As ExpenseActionResult
        RequireAdmin("reject expenses", ids.FirstOrDefault(), "Only the administrator (owner) can reject expenses.")
        Dim why As String = RejectionReason(reason)
        Dim result As New ExpenseActionResult()
        For Each id In ids.Distinct()
            Try
                Dim st As RowState = RunAction(id, "rejected",
                    Sub(conn, tx, s)
                        If s.IsDeleted Then Throw New ExpenseActionException($"{s.TransactionNo} was deleted; it can't be rejected.")
                        If s.IsDuplicate Then
                            Throw New ExpenseActionException($"{s.TransactionNo} is flagged as a likely duplicate. Delete it, or unflag it first.")
                        End If
                        If s.IsVerified Then
                            Throw New ExpenseActionException($"{s.TransactionNo} is already approved, so it can't be rejected. Correct it with Adjust instead.")
                        End If
                        If s.IsRejected Then Throw New ExpenseActionException($"{s.TransactionNo} is already rejected.")
                        Execute(conn, tx, "UPDATE expense_transactions SET is_rejected = 1, rejected_by = @u, rejected_at = NOW(), rejection_reason = @why WHERE id = @id",
                                "@u", Session.CurrentUser.Id, "@why", why, "@id", s.Id)
                        AuditService.Log(conn, tx, AuditService.Actions.Reject, Table, s.Id,
                                         AuditService.Values("status", s.ApprovalText),
                                         AuditService.Values("status", RevenueRules.TextRejected, "rejected_by", Session.CurrentUser.Username,
                                                             "rejected_at", DateTime.Now, "rejection_reason", why),
                                         $"Rejected {s.TransactionNo} ({s.ExpenseName}, {Formatters.Peso(s.TotalAmount)}): {why}")
                    End Sub)
                result.Done.Add(st.TransactionNo)
            Catch ex As ExpenseActionException
                result.Refused.Add(ex.Message)
            End Try
        Next
        Return result
    End Function

    Private Shared Function RejectionReason(reason As String) As String
        Dim why As String = If(reason, "").Trim()
        If why.Length = 0 Then Throw New ExpenseActionException("Type the reason for rejecting it.")
        Return If(why.Length > RevenueRules.MaxRejectionLength, why.Substring(0, RevenueRules.MaxRejectionLength), why)
    End Function

    ''' <summary>
    ''' Flags a row as a likely duplicate. Staff: Pending rows only. Administrator: any row; an Approved row leaves
    ''' the totals and becomes Pending again once unflagged. Rows with adjustments can't be flagged (the adjustment would be left hanging).
    ''' </summary>
    Public Shared Sub FlagDuplicate(id As Integer, note As String)
        RunAction(id, "flagged",
            Sub(conn, tx, s)
                If s.IsDeleted Then Throw New ExpenseActionException($"{s.TransactionNo} was deleted already.")
                If s.IsDuplicate Then Throw New ExpenseActionException($"{s.TransactionNo} is already flagged as a likely duplicate.")
                If Not Session.IsAdmin AndAlso (s.IsVerified OrElse s.IsRejected) Then
                    Throw New ExpenseActionException(
                        $"{s.TransactionNo} is {s.ApprovalText.ToLowerInvariant()}. Only the administrator (owner) can flag it as a duplicate; staff can flag Pending records only.")
                End If
                Dim asset As String = AssetNoOf(conn, tx, s.Id)
                If asset IsNot Nothing Then
                    Throw New ExpenseActionException($"{s.TransactionNo} was capitalised as fixed asset {asset}, so it can't be flagged as a duplicate.")
                End If
                If s.HasAdjustments Then
                    Throw New ExpenseActionException(
                        $"{s.TransactionNo} has journal adjustments. Reverse (or void) them in Journal Entries before flagging it as a duplicate.")
                End If
                Dim match As Tuple(Of Integer, String) = FindEarlierMatch(conn, tx, s)
                Dim text As String = If(note, "").Trim()
                If text.Length = 0 Then
                    text = If(match Is Nothing, "Flagged by " & Session.CurrentUser.FullName,
                              "Same supplier, amount and date as " & match.Item2)
                End If
                If text.Length > 255 Then text = text.Substring(0, 255)
                Execute(conn, tx,
                        "UPDATE expense_transactions SET is_duplicate = 1, duplicate_of_id = @of, duplicate_note = @note, " &
                        "is_verified = 0, verified_by = NULL, verified_at = NULL, " &
                        "is_rejected = 0, rejected_by = NULL, rejected_at = NULL, rejection_reason = NULL, updated_by = @u WHERE id = @id",
                        "@of", If(match Is Nothing, DBNull.Value, CObj(match.Item1)), "@note", text, "@u", Session.CurrentUser.Id, "@id", s.Id)
                AuditService.Log(conn, tx, AuditService.Actions.FlagDuplicate, Table, s.Id,
                                 AuditService.Values("is_duplicate", False, "status", s.ApprovalText, "rejection_reason", If(s.IsRejected, s.RejectionReason, Nothing)),
                                 AuditService.Values("is_duplicate", True, "status", RevenueRules.TextPending,
                                                     "duplicate_of", If(match Is Nothing, Nothing, match.Item2), "duplicate_note", text),
                                 $"Flagged {s.TransactionNo} as a likely duplicate: {text}")
            End Sub)
    End Sub

    ''' <summary>Removes the duplicate flag (Admin and Staff). The row is Pending until the administrator approves it.</summary>
    Public Shared Sub UnflagDuplicate(id As Integer)
        RunAction(id, "unflagged",
            Sub(conn, tx, s)
                If s.IsDeleted Then Throw New ExpenseActionException($"{s.TransactionNo} was deleted; it can't be unflagged.")
                If Not s.IsDuplicate Then Throw New ExpenseActionException($"{s.TransactionNo} is not flagged as a duplicate.")
                Execute(conn, tx,
                        "UPDATE expense_transactions SET is_duplicate = 0, duplicate_of_id = NULL, duplicate_note = NULL, updated_by = @u WHERE id = @id",
                        "@u", Session.CurrentUser.Id, "@id", s.Id)
                AuditService.Log(conn, tx, AuditService.Actions.UnflagDuplicate, Table, s.Id,
                                 AuditService.Values("is_duplicate", True, "duplicate_note", s.DuplicateNote),
                                 AuditService.Values("is_duplicate", False),
                                 $"Unflagged {s.TransactionNo}: not a duplicate. It is Pending: the administrator still has to approve it.")
            End Sub)
    End Sub

#End Region

#Region "Actions: delete (admin)"

    ''' <summary>
    ''' Soft delete (is_deleted = 1, who, when, why). ADMIN ONLY. Only records that are not in the books
    ''' (pending or flagged) and were never adjusted; an approved record is corrected with Adjust instead.
    ''' </summary>
    Public Shared Sub SoftDelete(id As Integer, reason As String)
        RequireAdmin("delete expenses", id,
                     "Only the administrator (owner) can delete expense records. Flag it as a duplicate instead if it was entered twice.")
        Dim why As String = If(reason, "").Trim()
        If why.Length = 0 Then Throw New ExpenseActionException("Type the reason for deleting this expense.")
        If why.Length > 255 Then why = why.Substring(0, 255)
        RunAction(id, "deleted",
            Sub(conn, tx, s)
                If s.IsDeleted Then Throw New ExpenseActionException($"{s.TransactionNo} was deleted already.")
                If s.IsVerified Then
                    Throw New ExpenseActionException(
                        $"{s.TransactionNo} is approved and already counts in the books, so it can't be deleted. Correct it with Adjust instead.")
                End If
                If s.HasAdjustments Then
                    Throw New ExpenseActionException($"{s.TransactionNo} has journal adjustments, so it can't be deleted. Reverse or void them first.")
                End If
                Execute(conn, tx,
                        "UPDATE expense_transactions SET is_deleted = 1, deleted_by = @u, deleted_at = NOW(), delete_reason = @why, updated_by = @u WHERE id = @id",
                        "@u", Session.CurrentUser.Id, "@why", why, "@id", s.Id)
                AuditService.Log(conn, tx, AuditService.Actions.Delete, Table, s.Id,
                                 AuditService.Values("is_deleted", False, "is_duplicate", s.IsDuplicate),
                                 AuditService.Values("is_deleted", True, "deleted_by", Session.CurrentUser.Username,
                                                     "deleted_at", DateTime.Now, "delete_reason", why),
                                 $"Deleted {s.TransactionNo} ({s.ExpenseName}, {Formatters.Peso(s.TotalAmount)}) (soft delete): {why}")
            End Sub)
    End Sub

#End Region

#Region "Add / edit operating expenses"

    ''' <summary>Checks the input; returns the problem (written for the user) or Nothing.</summary>
    Public Shared Function Validate(input As OperatingExpenseInput) As String
        If input Is Nothing Then Return "Nothing to save."
        Dim name As String = If(input.ExpenseName, "").Trim()
        If name.Length = 0 Then Return "Type the expense name (for example ""Electric bill - November"")."
        If name.Length > ExpenseRules.MaxNameLength Then Return $"The expense name can be up to {ExpenseRules.MaxNameLength} characters."
        If input.CategoryId <= 0 Then Return "Choose the expense category."
        If input.Amount <= 0D Then Return "Type the amount (more than ₱0.00)."
        If input.Amount > ExpenseRules.MaxAmount Then Return "The amount is too large."
        If Decimal.Round(input.Amount, 2) <> input.Amount Then Return "Amounts can have at most 2 decimal places."
        If Not ExpenseRules.Statuses.Contains(input.PaymentStatus) Then Return "Choose the payment status."
        If input.PaymentStatus = ExpenseRules.StatusPartial Then
            If input.AmountPaid <= 0D OrElse input.AmountPaid >= input.Amount Then
                Return $"For Partially Paid, the amount paid must be more than ₱0.00 and less than {Formatters.Peso(input.Amount)}."
            End If
            If Decimal.Round(input.AmountPaid, 2) <> input.AmountPaid Then Return "Amounts can have at most 2 decimal places."
        End If
        If input.PaymentStatus <> ExpenseRules.StatusUnpaid AndAlso Not input.MethodId.HasValue Then
            Return "Choose how it was paid (payment method)."
        End If
        If input.TermsDays.HasValue AndAlso Not CreditTerms.IsValid(input.TermsDays.Value) Then
            Return TermsProblem
        End If
        If Not input.TermsDays.HasValue AndAlso input.DueDate.HasValue AndAlso input.DueDate.Value.Date < input.ExpenseDate.Date Then
            Return "The due date can't be before the expense date."
        End If
        If input.ExpenseDate.Date > Date.Today.AddDays(1) Then Return "The expense date can't be in the future."
        If If(input.ReferenceNo, "").Trim().Length > ExpenseRules.MaxReferenceLength Then
            Return $"The receipt / reference no. can be up to {ExpenseRules.MaxReferenceLength} characters."
        End If
        If If(input.Payee, "").Trim().Length > ExpenseRules.MaxPayeeLength Then Return $"Paid to can be up to {ExpenseRules.MaxPayeeLength} characters."
        If If(input.Description, "").Length > ExpenseRules.MaxDescriptionLength Then
            Return $"The description can be up to {ExpenseRules.MaxDescriptionLength:#,##0} characters."
        End If
        If Not String.IsNullOrEmpty(input.NewAttachmentPath) Then
            Dim why As String = AttachmentService.Problem(input.NewAttachmentPath)
            If why IsNot Nothing Then Return why
        End If
        Return Nothing
    End Function

    Public Shared ReadOnly TermsProblem As String =
        $"Type the credit terms as whole days from 0 to {CreditTerms.MaxDays} (0 = due on receipt), or leave them empty."

    ''' <summary>Date + terms; the typed due date (or none) when there are no terms.</summary>
    Private Shared Function DueDateFor(input As OperatingExpenseInput) As Date?
        If input.TermsDays.HasValue Then Return CreditTerms.DueDate(input.ExpenseDate, input.TermsDays.Value)
        Return If(input.DueDate.HasValue, input.DueDate.Value.Date, CType(Nothing, Date?))
    End Function

    Private Shared Function PaidAmount(input As OperatingExpenseInput) As Decimal
        Select Case input.PaymentStatus
            Case ExpenseRules.StatusPaid : Return input.Amount
            Case ExpenseRules.StatusPartial : Return input.AmountPaid
            Case Else : Return 0D
        End Select
    End Function

    ''' <summary>Category must exist, be active and apply to operating expenses.</summary>
    Private Shared Function CheckCategory(conn As MySqlConnection, tx As MySqlTransaction, categoryId As Integer, currentId As Integer?) As ExpenseCategoryItem
        Dim c As ExpenseCategoryItem = LoadCategories(conn, tx).FirstOrDefault(Function(x) x.Id = categoryId)
        If c Is Nothing Then Throw New ExpenseActionException("The chosen category no longer exists. Choose another one.")
        If currentId.HasValue AndAlso currentId.Value = categoryId Then Return c   ' keeping the current one is always fine
        If Not c.IsActive Then Throw New ExpenseActionException($"The category {c.Name} is turned off in Settings > Categories. Choose another one.")
        If c.AppliesTo = ExpenseRules.SourceInventory Then
            Throw New ExpenseActionException($"{c.Name} is for Inventory purchases only. Choose an operating expense category.")
        End If
        Return c
    End Function

    ''' <summary>Method must exist and be active (when given).</summary>
    Private Shared Function MethodName(conn As MySqlConnection, tx As MySqlTransaction, methodId As Integer?) As String
        If Not methodId.HasValue Then Return Nothing
        Using cmd As New MySqlCommand("SELECT name FROM payment_methods WHERE id = @id", conn, tx)
            cmd.Parameters.AddWithValue("@id", methodId.Value)
            Dim v As Object = cmd.ExecuteScalar()
            If v Is Nothing OrElse IsDBNull(v) Then Throw New ExpenseActionException("The chosen payment method no longer exists. Choose another one.")
            Return Convert.ToString(v)
        End Using
    End Function

    ''' <summary>
    ''' Saves a new operating expense (Admin and Staff) with the next EXP- number. It starts Pending, like
    ''' an import: it counts once the administrator approves it. Returns the new id and number.
    ''' </summary>
    Public Shared Function AddOperating(input As OperatingExpenseInput) As Tuple(Of Integer, String)
        If Not Session.IsLoggedIn Then Throw New ExpenseActionException("You are not logged in.")
        Dim problem As String = Validate(input)
        If problem IsNot Nothing Then Throw New ExpenseActionException(problem)
        Dim d As Date = input.ExpenseDate.Date
        Dim stored As String = Nothing
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    Dim closed As String = AccountingPeriods.ClosedPeriodName(conn, tx, d)
                    If closed IsNot Nothing Then
                        Throw New ExpenseActionException(AccountingPeriods.ClosedMessage("This expense", d, closed, "added there") &
                                                         " Use a date in an open period.")
                    End If
                    Dim cat As ExpenseCategoryItem = CheckCategory(conn, tx, input.CategoryId, Nothing)
                    Dim method As String = MethodName(conn, tx, input.MethodId)
                    Dim no As String = IntegrationService.NextNumber(conn, tx, "EXP")
                    If Not String.IsNullOrEmpty(input.NewAttachmentPath) Then stored = AttachmentService.Store(input.NewAttachmentPath, no)
                    Dim paid As Decimal = PaidAmount(input)
                    Dim due As Date? = DueDateFor(input)
                    Dim newId As Integer
                    Using cmd As New MySqlCommand(
                        "INSERT INTO expense_transactions (transaction_no, source, reference_no, expense_name, description, supplier_name, " &
                        " expense_category_id, expense_date, credit_terms_days, due_date, quantity, unit_price, total_amount, " &
                        " attachment_path, is_verified, created_by, created_at) " &
                        "VALUES (@no, 'Operating', @ref, @name, @desc, @payee, @cat, @date, @terms, @due, 1, @amt, @amt, @att, 0, @u, NOW())",
                        conn, tx)
                        cmd.Parameters.AddWithValue("@no", no)
                        cmd.Parameters.AddWithValue("@ref", NullIfEmpty(input.ReferenceNo))
                        cmd.Parameters.AddWithValue("@name", input.ExpenseName.Trim())
                        cmd.Parameters.AddWithValue("@desc", NullIfEmpty(input.Description))
                        cmd.Parameters.AddWithValue("@payee", NullIfEmpty(input.Payee))
                        cmd.Parameters.AddWithValue("@cat", cat.Id)
                        cmd.Parameters.AddWithValue("@date", d)
                        cmd.Parameters.AddWithValue("@terms", If(input.TermsDays.HasValue, CObj(input.TermsDays.Value), DBNull.Value))
                        cmd.Parameters.AddWithValue("@due", If(due.HasValue, CObj(due.Value), DBNull.Value))
                        cmd.Parameters.AddWithValue("@amt", input.Amount)
                        cmd.Parameters.AddWithValue("@att", If(stored Is Nothing, DBNull.Value, CObj(stored)))
                        cmd.Parameters.AddWithValue("@u", Session.CurrentUser.Id)
                        cmd.ExecuteNonQuery()
                        newId = CInt(cmd.LastInsertedId)
                    End Using
                    AuditService.Log(conn, tx, AuditService.Actions.Add, Table, newId, Nothing,
                                     Snapshot(no, input, due, cat.Name, method, paid, stored),
                                     $"Added operating expense {no}: {input.ExpenseName.Trim()}, {cat.Name}, {Formatters.Peso(input.Amount)} ({input.PaymentStatus}).")
                    ' What was paid when the bill was entered is its first payment (pending, like the bill).
                    If paid > 0D Then
                        InsertPayment(conn, tx, newId, d, paid, input.MethodId, input.ReferenceNo, Nothing,
                                      ExpenseRules.PaymentSourceLenSync, Nothing, isInitial:=True)
                    End If
                    tx.Commit()
                    Return Tuple.Create(newId, no)
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1644
            If stored IsNot Nothing Then AttachmentService.TryDelete(stored)
            Throw New ExpenseActionException(AccountingPeriods.ClosedMessage("This expense", d, Nothing, "added there"))
        Catch
            If stored IsNot Nothing Then AttachmentService.TryDelete(stored)
            Throw
        End Try
    End Function

    ''' <summary>
    ''' Changes an operating expense that isn't approved yet. The administrator: any. Staff: only one they added
    ''' themselves, while it is Pending or Rejected. A Rejected expense goes back to Pending when it is saved.
    ''' Imported (Inventory) and approved records are never edited: use Adjust. Old and new values go to audit_log.
    ''' </summary>
    Public Shared Sub UpdateOperating(id As Integer, input As OperatingExpenseInput)
        If Not Session.IsLoggedIn Then Throw New ExpenseActionException("You are not logged in.")
        CheckMayEdit(id)
        Dim problem As String = Validate(input)
        If problem IsNot Nothing Then Throw New ExpenseActionException(problem)
        Dim stored As String = Nothing
        Dim newDate As Date = input.ExpenseDate.Date
        Try
            RunAction(id, "edited",
                Sub(conn, tx, s)
                    RequireOwnEdit(s.Id, s.Source, s.CreatedById, s.IsDuplicate)   ' again, on the locked row
                    If s.Source <> ExpenseRules.SourceOperating Then
                        Throw New ExpenseActionException(
                            $"{s.TransactionNo} was imported from the Inventory System, so it can't be edited here. Correct it with Adjust (after it is approved) or in the Inventory System.")
                    End If
                    If s.IsDeleted Then Throw New ExpenseActionException($"{s.TransactionNo} was deleted; it can't be edited.")
                    If s.IsVerified Then
                        Throw New ExpenseActionException($"{s.TransactionNo} is approved and already counts in the books, so it can't be edited. Correct it with Adjust instead.")
                    End If
                    Dim closed As String = AccountingPeriods.ClosedPeriodName(conn, tx, newDate)
                    If closed IsNot Nothing Then
                        Throw New ExpenseActionException(AccountingPeriods.ClosedMessage("The new date", newDate, closed, "used") & " Use a date in an open period.")
                    End If

                    Dim old As Dictionary(Of String, Object) = LoadSnapshot(conn, tx, s.Id)
                    ' Same date and terms as before: the due date stays as it is (records from before Phase 11.3 got the
                    ' default terms but kept the due date they already had). Otherwise it is date + terms again.
                    Dim due As Date? = DueDateFor(input)
                    If input.TermsDays.HasValue AndAlso SameValue(old("credit_terms_days"), input.TermsDays.Value) AndAlso
                       SameValue(old("expense_date"), newDate) AndAlso old("due_date") IsNot Nothing Then due = CDate(old("due_date"))
                    Dim cat As ExpenseCategoryItem = CheckCategory(conn, tx, input.CategoryId, CInt(old("category_id")))
                    Dim method As String = MethodName(conn, tx, input.MethodId)
                    Dim attachment As String = CStr(old("attachment"))
                    If Not String.IsNullOrEmpty(input.NewAttachmentPath) Then
                        stored = AttachmentService.Store(input.NewAttachmentPath, s.TransactionNo)
                        attachment = stored
                    ElseIf input.RemoveAttachment Then
                        attachment = Nothing
                    End If
                    Dim paid As Decimal = PaidAmount(input)

                    ' Payments: what was paid with the bill is its initial payment. Payments are never edited, so a
                    ' change replaces it (old one voided, new one recorded). Once later payments exist the payment
                    ' fields stay as they are (void or record payments from the Payments tab instead).
                    Dim payments As List(Of ExpensePayment) = LoadPayments(conn, tx, s.Id).Where(Function(p) Not p.IsVoided AndAlso Not p.IsRejected).ToList()
                    Dim initial As List(Of ExpensePayment) = payments.Where(Function(p) p.IsInitial).ToList()
                    Dim later As List(Of ExpensePayment) = payments.Where(Function(p) Not p.IsInitial).ToList()
                    Dim oldPaid As Decimal = initial.Sum(Function(p) p.Amount)
                    Dim oldMethod As Integer? = initial.Select(Function(p) p.MethodId).FirstOrDefault()
                    Dim oldRef As String = If(initial.Select(Function(p) p.ReferenceNo).FirstOrDefault(), "")
                    Dim newMethod As Integer? = If(paid > 0D, input.MethodId, CType(Nothing, Integer?))
                    Dim newRef As String = If(paid > 0D, If(input.ReferenceNo, "").Trim(), "")
                    Dim paymentChanged As Boolean = paid <> oldPaid OrElse
                        (paid > 0D AndAlso (Not Nullable.Equals(newMethod, oldMethod) OrElse newRef <> oldRef OrElse
                                             initial.Any(Function(p) p.PaymentDate <> newDate)))
                    If later.Count > 0 Then
                        If paid <> oldPaid OrElse (paid > 0D AndAlso Not Nullable.Equals(newMethod, oldMethod)) Then
                            Throw New ExpenseActionException(
                                $"{s.TransactionNo} has payments recorded after it was entered, so the payment fields can't be changed here. Use the Payments tab (void a payment or record a new one).")
                        End If
                        paymentChanged = False
                        Dim earliest As Date = payments.Min(Function(p) p.PaymentDate)
                        If newDate > earliest Then
                            Throw New ExpenseActionException(
                                $"{s.TransactionNo} has a payment dated {earliest.ToString("MMM d, yyyy", Formatters.Culture)}; the expense date can't be after it.")
                        End If
                        If input.Amount < payments.Sum(Function(p) p.Amount) Then
                            Throw New ExpenseActionException(
                                $"Payments of {Formatters.Peso(payments.Sum(Function(p) p.Amount))} are recorded against {s.TransactionNo}; the amount can't be less than that.")
                        End If
                    End If
                    If paymentChanged AndAlso Not Session.IsAdmin AndAlso initial.Any(Function(p) p.IsVerified) Then
                        Throw New ExpenseActionException(
                            $"The payment entered with {s.TransactionNo} is already approved, so only the administrator can change the payment fields.")
                    End If
                    If paymentChanged Then
                        For Each p In initial
                            VoidPaymentRow(conn, tx, p, $"Replaced by edit of {s.TransactionNo}")
                        Next
                    End If

                    Execute(conn, tx,
                            "UPDATE expense_transactions SET reference_no = @ref, expense_name = @name, description = @desc, supplier_name = @payee, " &
                            "expense_category_id = @cat, expense_date = @date, credit_terms_days = @terms, due_date = @due, quantity = 1, unit_price = @amt, total_amount = @amt, " &
                            "attachment_path = @att, updated_by = @u, " &
                            "is_rejected = 0, rejected_by = NULL, rejected_at = NULL, rejection_reason = NULL " &
                            "WHERE id = @id",
                            "@ref", NullIfEmpty(input.ReferenceNo), "@name", input.ExpenseName.Trim(), "@desc", NullIfEmpty(input.Description),
                            "@payee", NullIfEmpty(input.Payee), "@cat", cat.Id, "@date", newDate,
                            "@terms", If(input.TermsDays.HasValue, CObj(input.TermsDays.Value), DBNull.Value),
                            "@due", If(due.HasValue, CObj(due.Value), DBNull.Value),
                            "@amt", input.Amount, "@att", If(String.IsNullOrEmpty(attachment), DBNull.Value, CObj(attachment)),
                            "@u", Session.CurrentUser.Id, "@id", s.Id)

                    Dim now As Dictionary(Of String, Object) = Snapshot(s.TransactionNo, input, due, cat.Name, method, paid, attachment)
                    Dim oldChanged As New Dictionary(Of String, Object)
                    Dim newChanged As New Dictionary(Of String, Object)
                    For Each key In now.Keys
                        If key = "transaction_no" Then Continue For
                        Dim before As Object = If(old.ContainsKey(key), old(key), Nothing)
                        If Not SameValue(before, now(key)) Then
                            oldChanged(key) = before
                            newChanged(key) = now(key)
                        End If
                    Next
                    If newChanged.Count = 0 Then Throw New ExpenseActionException("Nothing was changed.")
                    Dim what As String = String.Join(", ", newChanged.Keys)
                    If s.IsRejected Then   ' corrected: the administrator decides again
                        oldChanged("status") = RevenueRules.TextRejected
                        oldChanged("rejection_reason") = s.RejectionReason
                        newChanged("status") = RevenueRules.TextPending
                        newChanged("rejection_reason") = Nothing
                    End If
                    AuditService.Log(conn, tx, AuditService.Actions.Edit, Table, s.Id, oldChanged, newChanged,
                                     $"Edited {s.TransactionNo}: changed {what}." & If(s.IsRejected, " Rejected → Pending.", ""))
                    ' The replacement initial payment (after the bill's new date and amount are saved).
                    If paymentChanged AndAlso paid > 0D Then
                        InsertPayment(conn, tx, s.Id, newDate, paid, input.MethodId, input.ReferenceNo, Nothing,
                                      ExpenseRules.PaymentSourceLenSync, Nothing, isInitial:=True)
                    End If
                End Sub)
        Catch
            If stored IsNot Nothing Then AttachmentService.TryDelete(stored)
            Throw
        End Try
    End Sub

    ''' <summary>Refuses staff editing someone else's expense before anything else is checked.</summary>
    Private Shared Sub CheckMayEdit(id As Integer)
        If Session.IsAdmin Then Return
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand("SELECT source, created_by, is_duplicate FROM expense_transactions WHERE id = @id", conn)
                cmd.Parameters.AddWithValue("@id", id)
                Using r = cmd.ExecuteReader()
                    If Not r.Read() Then Throw New ExpenseActionException("This record no longer exists. Press F5 to reload the list.")
                    RequireOwnEdit(id, Convert.ToString(r("source")), NullableInt(r("created_by")), Convert.ToBoolean(r("is_duplicate")))
                End Using
            End Using
        End Using
    End Sub

    ''' <summary>Staff rule: only an operating expense they added, not one flagged as a duplicate. Admin: always fine.</summary>
    Private Shared Sub RequireOwnEdit(id As Integer, source As String, createdBy As Integer?, isDuplicate As Boolean)
        If Session.IsAdmin Then Return
        Dim own As Boolean = source = ExpenseRules.SourceOperating AndAlso createdBy.HasValue AndAlso createdBy.Value = Session.CurrentUser.Id
        If own AndAlso Not isDuplicate Then Return
        AppLog.Warn($"{Session.CurrentUser.Username} was refused: edit expense #{id} ({If(own, "flagged as a duplicate", "not their own")}).")
        Throw New ExpenseActionException(If(own, ExpenseRules.DuplicateNotEditable, ExpenseRules.NotYourExpense))
    End Sub

    ''' <summary>The values audit_log records for an operating expense (same keys as LoadSnapshot).</summary>
    Private Shared Function Snapshot(no As String, input As OperatingExpenseInput, due As Date?, categoryName As String, methodName As String,
                                     paid As Decimal, attachment As String) As Dictionary(Of String, Object)
        Return AuditService.Values(
            "transaction_no", no,
            "expense_name", input.ExpenseName.Trim(),
            "category", categoryName,
            "expense_date", input.ExpenseDate.Date,
            "credit_terms_days", If(input.TermsDays.HasValue, CObj(input.TermsDays.Value), Nothing),
            "due_date", If(due.HasValue, CObj(due.Value), Nothing),
            "total_amount", input.Amount,
            "amount_paid", paid,
            "payment_status", input.PaymentStatus,
            "payment_method", methodName,
            "reference_no", Blank(input.ReferenceNo),
            "paid_to", Blank(input.Payee),
            "description", Blank(input.Description),
            "attachment", If(String.IsNullOrEmpty(attachment), Nothing, attachment))
    End Function

    Private Shared Function LoadSnapshot(conn As MySqlConnection, tx As MySqlTransaction, id As Integer) As Dictionary(Of String, Object)
        Using cmd As New MySqlCommand(
            "SELECT e.*, ec.name AS category_name, b.amount_paid + b.pending_amount AS paid_total, b.recorded_status, " &
            "       (SELECT pm.name FROM expense_payments p JOIN payment_methods pm ON pm.id = p.payment_method_id " &
            "         WHERE p.expense_transaction_id = e.id AND p.is_voided = 0 AND p.is_rejected = 0 ORDER BY p.is_initial DESC, p.id LIMIT 1) AS method_name " &
            "FROM expense_transactions e " &
            "JOIN expense_categories ec ON ec.id = e.expense_category_id JOIN v_expense_balances b ON b.expense_id = e.id " &
            "WHERE e.id = @id", conn, tx)
            cmd.Parameters.AddWithValue("@id", id)
            Using r = cmd.ExecuteReader()
                r.Read()
                Dim d As Dictionary(Of String, Object) = AuditService.Values(
                    "expense_name", Str(r("expense_name")),
                    "category", Str(r("category_name")),
                    "expense_date", Convert.ToDateTime(r("expense_date")).Date,
                    "credit_terms_days", If(IsDBNull(r("credit_terms_days")), Nothing, CObj(Convert.ToInt32(r("credit_terms_days")))),
                    "due_date", If(IsDBNull(r("due_date")), Nothing, CObj(Convert.ToDateTime(r("due_date")).Date)),
                    "total_amount", Convert.ToDecimal(r("total_amount")),
                    "amount_paid", Convert.ToDecimal(r("paid_total")),
                    "payment_status", Str(r("recorded_status")),
                    "payment_method", If(IsDBNull(r("method_name")), Nothing, Str(r("method_name"))),
                    "reference_no", Blank(Str(r("reference_no"))),
                    "paid_to", Blank(Str(r("supplier_name"))),
                    "description", Blank(Str(r("description"))),
                    "attachment", If(IsDBNull(r("attachment_path")), Nothing, Str(r("attachment_path"))))
                d("category_id") = Convert.ToInt32(r("expense_category_id"))
                Return d
            End Using
        End Using
    End Function

    Private Shared Function Blank(s As String) As String
        Dim t As String = If(s, "").Trim()
        Return If(t.Length = 0, Nothing, t)
    End Function

    Private Shared Function SameValue(a As Object, b As Object) As Boolean
        If a Is Nothing OrElse b Is Nothing Then Return a Is Nothing AndAlso b Is Nothing
        If TypeOf a Is Decimal AndAlso TypeOf b Is Decimal Then Return CDec(a) = CDec(b)
        If TypeOf a Is Date AndAlso TypeOf b Is Date Then Return CDate(a) = CDate(b)
        Return String.Equals(Convert.ToString(a, CultureInfo.InvariantCulture), Convert.ToString(b, CultureInfo.InvariantCulture), StringComparison.Ordinal)
    End Function

    Private Shared Function NullIfEmpty(value As String) As Object
        Return If(String.IsNullOrWhiteSpace(value), DBNull.Value, CObj(value.Trim()))
    End Function

#End Region

#Region "Payments against bills (Phase 7.5)"

    Private Const PaymentSelect As String =
        "SELECT p.id, p.payment_no, p.expense_transaction_id, p.payment_date, p.amount, p.payment_method_id, " &
        "       COALESCE(pm.name, '') AS method_name, COALESCE(p.reference_no, '') AS reference_no, COALESCE(p.notes, '') AS notes, " &
        "       p.source, p.is_initial, COALESCE(ru.full_name, '') AS recorded_by_name, p.recorded_at, " &
        "       p.is_verified, COALESCE(vu.full_name, '') AS verified_by_name, p.verified_at, " &
        "       p.is_rejected, COALESCE(ju.full_name, '') AS rejected_by_name, p.rejected_at, COALESCE(p.rejection_reason, '') AS rejection_reason, " &
        "       p.is_voided, COALESCE(xu.full_name, '') AS voided_by_name, p.voided_at, COALESCE(p.void_reason, '') AS void_reason, " &
        "       (SELECT ap.period_name FROM accounting_periods ap WHERE ap.status = 'Closed' " &
        "          AND p.payment_date BETWEEN ap.start_date AND ap.end_date LIMIT 1) AS closed_period " &
        "FROM expense_payments p " &
        "LEFT JOIN payment_methods pm ON pm.id = p.payment_method_id " &
        "LEFT JOIN users ru ON ru.id = p.recorded_by " &
        "LEFT JOIN users vu ON vu.id = p.verified_by " &
        "LEFT JOIN users ju ON ju.id = p.rejected_by " &
        "LEFT JOIN users xu ON xu.id = p.voided_by "

    Private Shared Function ReadPayment(r As MySqlDataReader) As ExpensePayment
        Return New ExpensePayment With {
            .Id = Convert.ToInt32(r("id")),
            .PaymentNo = Convert.ToString(r("payment_no")),
            .ExpenseId = Convert.ToInt32(r("expense_transaction_id")),
            .PaymentDate = Convert.ToDateTime(r("payment_date")).Date,
            .Amount = Convert.ToDecimal(r("amount")),
            .MethodId = NullableInt(r("payment_method_id")),
            .MethodName = Convert.ToString(r("method_name")),
            .ReferenceNo = Convert.ToString(r("reference_no")),
            .Notes = Convert.ToString(r("notes")),
            .Source = Convert.ToString(r("source")),
            .IsInitial = Convert.ToBoolean(r("is_initial")),
            .RecordedBy = Convert.ToString(r("recorded_by_name")),
            .RecordedAt = Convert.ToDateTime(r("recorded_at")),
            .IsVerified = Convert.ToBoolean(r("is_verified")),
            .VerifiedBy = Convert.ToString(r("verified_by_name")),
            .VerifiedAt = NullableDateTime(r("verified_at")),
            .IsRejected = Convert.ToBoolean(r("is_rejected")),
            .RejectedBy = Convert.ToString(r("rejected_by_name")),
            .RejectedAt = NullableDateTime(r("rejected_at")),
            .RejectionReason = Convert.ToString(r("rejection_reason")),
            .IsVoided = Convert.ToBoolean(r("is_voided")),
            .VoidedBy = Convert.ToString(r("voided_by_name")),
            .VoidedAt = NullableDateTime(r("voided_at")),
            .VoidReason = Convert.ToString(r("void_reason")),
            .ClosedPeriodName = Str(r("closed_period"))}
    End Function

    Private Shared Function LoadPayments(conn As MySqlConnection, tx As MySqlTransaction, expenseId As Integer) As List(Of ExpensePayment)
        Dim list As New List(Of ExpensePayment)
        Using cmd As New MySqlCommand(PaymentSelect & "WHERE p.expense_transaction_id = @id ORDER BY p.payment_date, p.id", conn, tx)
            cmd.Parameters.AddWithValue("@id", expenseId)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(ReadPayment(r))
                End While
            End Using
        End Using
        Return list
    End Function

    ''' <summary>Every payment of one bill (voided ones too), oldest first.</summary>
    Public Shared Function GetPayments(expenseId As Integer) As List(Of ExpensePayment)
        Using conn = Db.GetConnection()
            Return LoadPayments(conn, Nothing, expenseId)
        End Using
    End Function

    ''' <summary>Inserts one payment row with the next PAY- number (Pending). Returns its id and number.</summary>
    Friend Shared Function InsertPayment(conn As MySqlConnection, tx As MySqlTransaction, expenseId As Integer, paymentDate As Date,
                                         amount As Decimal, methodId As Integer?, referenceNo As String, notes As String,
                                         source As String, sourceRef As String, isInitial As Boolean) As Tuple(Of Integer, String)
        Dim no As String = IntegrationService.NextNumber(conn, tx, "PAY")
        Using cmd As New MySqlCommand(
            "INSERT INTO expense_payments (payment_no, expense_transaction_id, payment_date, amount, payment_method_id, reference_no, notes, " &
            " source, source_ref, is_initial, recorded_by, recorded_at) " &
            "VALUES (@no, @exp, @d, @amt, @pm, @ref, @notes, @src, @sref, @init, @u, NOW())", conn, tx)
            cmd.Parameters.AddWithValue("@no", no)
            cmd.Parameters.AddWithValue("@exp", expenseId)
            cmd.Parameters.AddWithValue("@d", paymentDate.Date)
            cmd.Parameters.AddWithValue("@amt", amount)
            cmd.Parameters.AddWithValue("@pm", If(methodId.HasValue, CObj(methodId.Value), DBNull.Value))
            cmd.Parameters.AddWithValue("@ref", NullIfEmpty(referenceNo))
            cmd.Parameters.AddWithValue("@notes", NullIfEmpty(notes))
            cmd.Parameters.AddWithValue("@src", source)
            cmd.Parameters.AddWithValue("@sref", NullIfEmpty(sourceRef))
            cmd.Parameters.AddWithValue("@init", If(isInitial, 1, 0))
            cmd.Parameters.AddWithValue("@u", If(Session.IsLoggedIn, CObj(Session.CurrentUser.Id), DBNull.Value))
            cmd.ExecuteNonQuery()
            Dim id As Integer = CInt(cmd.LastInsertedId)
            AuditService.Log(conn, tx, AuditService.Actions.RecordPayment, ExpenseRules.PaymentTable, id, Nothing,
                             AuditService.Values("payment_no", no, "expense_id", expenseId, "payment_date", paymentDate.Date, "amount", amount,
                                                 "payment_method_id", methodId, "reference_no", Blank(referenceNo), "source", source,
                                                 "is_initial", isInitial, "status", RevenueRules.TextPending),
                             $"Recorded payment {no} of {Formatters.Peso(amount)} dated {paymentDate.ToString("MMM d, yyyy", Formatters.Culture)}" &
                             If(isInitial, " (paid with the bill).", "."))
            Return Tuple.Create(id, no)
        End Using
    End Function

    Private Shared Sub VoidPaymentRow(conn As MySqlConnection, tx As MySqlTransaction, p As ExpensePayment, reason As String)
        If p.ClosedPeriodName.Length > 0 Then
            Throw New ExpenseActionException(AccountingPeriods.ClosedMessage("Payment " & p.PaymentNo, p.PaymentDate, p.ClosedPeriodName, "voided"))
        End If
        Execute(conn, tx,
                "UPDATE expense_payments SET is_voided = 1, voided_by = @u, voided_at = NOW(), void_reason = @why WHERE id = @id AND is_voided = 0",
                "@u", Session.CurrentUser.Id, "@why", reason, "@id", p.Id)
        AuditService.Log(conn, tx, AuditService.Actions.Void, ExpenseRules.PaymentTable, p.Id,
                         AuditService.Values("is_voided", False, "status", p.StateText),
                         AuditService.Values("is_voided", True, "voided_by", Session.CurrentUser.Username, "void_reason", reason),
                         $"Voided payment {p.PaymentNo} ({Formatters.Peso(p.Amount)}): {reason}")
    End Sub

    ''' <summary>Checks a new payment's own fields; returns the problem (written for the user) or Nothing.</summary>
    Public Shared Function ValidatePayment(input As ExpensePaymentInput, requiresReference As Boolean, today As Date) As String
        If input Is Nothing Then Return "Nothing to save."
        If input.Amount <= 0D Then Return "Type the amount paid (more than ₱0.00)."
        If input.Amount > ExpenseRules.MaxAmount Then Return "The amount is too large."
        If Decimal.Round(input.Amount, 2) <> input.Amount Then Return "Amounts can have at most 2 decimal places."
        If input.PaymentDate.Date > today.Date Then Return "The payment date can't be in the future."
        If Not input.MethodId.HasValue Then Return "Choose how it was paid (payment method)."
        Dim ref As String = If(input.ReferenceNo, "").Trim()
        If requiresReference AndAlso ref.Length = 0 Then Return "Type the reference no. (this payment method needs one)."
        If ref.Length > ExpenseRules.MaxReferenceLength Then Return $"The reference no. can be up to {ExpenseRules.MaxReferenceLength} characters."
        If If(input.Notes, "").Trim().Length > ExpenseRules.MaxPaymentNotesLength Then
            Return $"The notes can be up to {ExpenseRules.MaxPaymentNotesLength} characters."
        End If
        Return Nothing
    End Function

    ''' <summary>
    ''' Records a payment against a bill (Admin and Staff). It starts Pending and counts (paid, balance,
    ''' payables, cash-basis expenses) once the administrator approves it. Returns the new PAY- number.
    ''' </summary>
    Public Shared Function RecordPayment(input As ExpensePaymentInput) As String
        If Not Session.IsLoggedIn Then Throw New ExpenseActionException("You are not logged in.")
        If input Is Nothing Then Throw New ExpenseActionException("Nothing to save.")
        Dim d As Date = input.PaymentDate.Date
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    Dim s As RowState = LockRow(conn, tx, input.ExpenseId)
                    If s Is Nothing Then Throw New ExpenseActionException("This record no longer exists. Press F5 to reload the list.")
                    Dim requiresRef As Boolean = False
                    If input.MethodId.HasValue Then
                        Using cmd As New MySqlCommand("SELECT requires_reference FROM payment_methods WHERE id = @id", conn, tx)
                            cmd.Parameters.AddWithValue("@id", input.MethodId.Value)
                            Dim v As Object = cmd.ExecuteScalar()
                            If v Is Nothing OrElse IsDBNull(v) Then Throw New ExpenseActionException("The chosen payment method no longer exists. Choose another one.")
                            requiresRef = Convert.ToBoolean(v)
                        End Using
                    End If
                    Dim problem As String = ValidatePayment(input, requiresRef, Date.Today)
                    If problem IsNot Nothing Then Throw New ExpenseActionException(problem)
                    If s.IsDeleted Then Throw New ExpenseActionException($"{s.TransactionNo} was deleted; payments can't be recorded against it.")
                    If s.IsDuplicate Then
                        Throw New ExpenseActionException($"{s.TransactionNo} is flagged as a likely duplicate. Record the payment against the real bill (or unflag this one first).")
                    End If
                    If s.IsRejected Then
                        Throw New ExpenseActionException($"{s.TransactionNo} was rejected ({s.RejectionReason}). Correct it first; payments can be recorded once it is Pending again.")
                    End If
                    If d < s.ExpenseDate Then
                        Throw New ExpenseActionException($"The payment can't be dated before the bill ({s.ExpenseDate.ToString("MMM d, yyyy", Formatters.Culture)}).")
                    End If
                    Dim closed As String = AccountingPeriods.ClosedPeriodName(conn, tx, d)
                    If closed IsNot Nothing Then
                        Throw New ExpenseActionException(AccountingPeriods.ClosedMessage("This payment", d, closed, "recorded there") & " Use a date in an open period.")
                    End If
                    Dim recorded As Decimal = LoadPayments(conn, tx, s.Id).Where(Function(p) Not p.IsVoided AndAlso Not p.IsRejected).Sum(Function(p) p.Amount)
                    Dim open As Decimal = s.TotalAmount - recorded
                    If open <= 0D Then Throw New ExpenseActionException($"{s.TransactionNo} is fully paid already (payments of {Formatters.Peso(recorded)} are recorded).")
                    If input.Amount > open Then
                        Throw New ExpenseActionException($"Only {Formatters.Peso(open)} is left to pay on {s.TransactionNo}. Type that amount or less.")
                    End If
                    Dim result As Tuple(Of Integer, String) = InsertPayment(conn, tx, s.Id, d, input.Amount, input.MethodId, input.ReferenceNo,
                                                                            input.Notes, ExpenseRules.PaymentSourceLenSync, Nothing, isInitial:=False)
                    tx.Commit()
                    Return result.Item2
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1644
            Throw New ExpenseActionException(ex.Message)
        End Try
    End Function

    ''' <summary>Runs one change on a payment: locks it (and its bill), checks it exists, commits.</summary>
    Private Shared Function RunPaymentAction(paymentId As Integer, work As Action(Of MySqlConnection, MySqlTransaction, ExpensePayment, RowState)) As ExpensePayment
        If Not Session.IsLoggedIn Then Throw New ExpenseActionException("You are not logged in.")
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    Dim expenseId As Object
                    Using cmd As New MySqlCommand("SELECT expense_transaction_id FROM expense_payments WHERE id = @id", conn, tx)
                        cmd.Parameters.AddWithValue("@id", paymentId)
                        expenseId = cmd.ExecuteScalar()
                    End Using
                    If expenseId Is Nothing OrElse IsDBNull(expenseId) Then Throw New ExpenseActionException("This payment no longer exists. Reload the details.")
                    Dim s As RowState = LockRow(conn, tx, Convert.ToInt32(expenseId))
                    Dim p As ExpensePayment
                    Using cmd As New MySqlCommand(PaymentSelect & "WHERE p.id = @id FOR UPDATE", conn, tx)
                        cmd.Parameters.AddWithValue("@id", paymentId)
                        Using r = cmd.ExecuteReader()
                            r.Read()
                            p = ReadPayment(r)
                        End Using
                    End Using
                    work(conn, tx, p, s)
                    tx.Commit()
                    Return p
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1644
            Throw New ExpenseActionException(ex.Message)
        End Try
    End Function

    ''' <summary>Marks one payment Approved and writes its audit row (the caller has checked it is Pending).</summary>
    Private Shared Sub MarkPaymentApproved(conn As MySqlConnection, tx As MySqlTransaction, p As ExpensePayment, description As String)
        Execute(conn, tx, "UPDATE expense_payments SET is_verified = 1, verified_by = @u, verified_at = NOW() WHERE id = @id",
                "@u", Session.CurrentUser.Id, "@id", p.Id)
        AuditService.Log(conn, tx, AuditService.Actions.Approve, ExpenseRules.PaymentTable, p.Id,
                         AuditService.Values("status", RevenueRules.TextPending),
                         AuditService.Values("status", RevenueRules.TextApproved, "approved_by", Session.CurrentUser.Username, "approved_at", DateTime.Now),
                         description)
    End Sub

    ''' <summary>What both decisions on a payment need: it is Pending, in an open period, and its bill is neither deleted, flagged nor rejected.</summary>
    Private Shared Sub RequirePendingPayment(p As ExpensePayment, s As RowState, verb As String)
        If p.IsVoided Then Throw New ExpenseActionException($"{p.PaymentNo} was voided; it can't be {verb}.")
        If p.IsVerified Then
            Throw New ExpenseActionException($"{p.PaymentNo} is already approved" & If(verb = "rejected", ", so it can't be rejected. Void it instead.", "."))
        End If
        If p.IsRejected Then
            Throw New ExpenseActionException($"{p.PaymentNo} was rejected ({p.RejectionReason}). That is final: record the right payment instead.")
        End If
        If p.ClosedPeriodName.Length > 0 Then
            Throw New ExpenseActionException(AccountingPeriods.ClosedMessage(p.PaymentNo, p.PaymentDate, p.ClosedPeriodName, verb))
        End If
        If s.IsDeleted Then Throw New ExpenseActionException($"{s.TransactionNo} was deleted; its payments can't be {verb}.")
        If s.IsDuplicate Then Throw New ExpenseActionException($"{s.TransactionNo} is flagged as a likely duplicate; its payments can't be {verb}.")
        If s.IsRejected Then Throw New ExpenseActionException($"{s.TransactionNo} was rejected; its payments wait until the bill is corrected.")
    End Sub

    ''' <summary>Approves payments. ADMIN ONLY. Ones that can't be approved are listed in Refused with the reason.</summary>
    Public Shared Function ApprovePayments(paymentIds As IEnumerable(Of Integer)) As ExpenseActionResult
        RequireAdmin("approve payments", paymentIds.FirstOrDefault(), "Only the administrator (owner) can approve payments.")
        Dim result As New ExpenseActionResult()
        For Each id In paymentIds.Distinct()
            Try
                Dim done As ExpensePayment = RunPaymentAction(id,
                    Sub(conn, tx, p, s)
                        RequirePendingPayment(p, s, "approved")
                        MarkPaymentApproved(conn, tx, p, $"Approved payment {p.PaymentNo} ({Formatters.Peso(p.Amount)} on {s.TransactionNo}): now counts as paid.")
                    End Sub)
                result.Done.Add(done.PaymentNo)
            Catch ex As ExpenseActionException
                result.Refused.Add(ex.Message)
            End Try
        Next
        Return result
    End Function

    ''' <summary>
    ''' Rejects Pending payments with a reason. ADMIN ONLY, and final: payments are never edited, so the right one is
    ''' recorded instead (a rejected payment no longer takes up the bill's balance). The payment that came with a
    ''' Pending bill is decided with the bill.
    ''' </summary>
    Public Shared Function RejectPayments(paymentIds As IEnumerable(Of Integer), reason As String) As ExpenseActionResult
        RequireAdmin("reject payments", paymentIds.FirstOrDefault(), "Only the administrator (owner) can reject payments.")
        Dim why As String = RejectionReason(reason)
        Dim result As New ExpenseActionResult()
        For Each id In paymentIds.Distinct()
            Try
                Dim done As ExpensePayment = RunPaymentAction(id,
                    Sub(conn, tx, p, s)
                        RequirePendingPayment(p, s, "rejected")
                        If p.IsInitial AndAlso Not s.IsVerified Then
                            Throw New ExpenseActionException($"{p.PaymentNo} came with {s.TransactionNo}, which is still Pending. Approve or reject the bill; its payment goes with it.")
                        End If
                        Execute(conn, tx, "UPDATE expense_payments SET is_rejected = 1, rejected_by = @u, rejected_at = NOW(), rejection_reason = @why WHERE id = @id",
                                "@u", Session.CurrentUser.Id, "@why", why, "@id", p.Id)
                        AuditService.Log(conn, tx, AuditService.Actions.Reject, ExpenseRules.PaymentTable, p.Id,
                                         AuditService.Values("status", RevenueRules.TextPending),
                                         AuditService.Values("status", RevenueRules.TextRejected, "rejected_by", Session.CurrentUser.Username,
                                                             "rejected_at", DateTime.Now, "rejection_reason", why),
                                         $"Rejected payment {p.PaymentNo} ({Formatters.Peso(p.Amount)} on {s.TransactionNo}): {why}")
                    End Sub)
                result.Done.Add(done.PaymentNo)
            Catch ex As ExpenseActionException
                result.Refused.Add(ex.Message)
            End Try
        Next
        Return result
    End Function

    ''' <summary>
    ''' Voids a payment (ADMIN ONLY, with a reason). The row stays (payments are never deleted); it stops
    ''' counting everywhere.
    ''' </summary>
    Public Shared Sub VoidPayment(paymentId As Integer, reason As String)
        RequireAdmin("void payments", paymentId, "Only the administrator (owner) can void payments.")
        Dim why As String = If(reason, "").Trim()
        If why.Length = 0 Then Throw New ExpenseActionException("Type the reason for voiding this payment.")
        If why.Length > 255 Then why = why.Substring(0, 255)
        RunPaymentAction(paymentId,
            Sub(conn, tx, p, s)
                If p.IsVoided Then Throw New ExpenseActionException($"{p.PaymentNo} was voided already.")
                VoidPaymentRow(conn, tx, p, why)
            End Sub)
    End Sub

#End Region

#Region "Adjust (admin): Draft journal entry + expense_adjustments row"

    ''' <summary>
    ''' Creates an Expense Adjustment: a Draft journal entry with balanced lines and an expense_adjustments
    ''' row. ADMIN ONLY. The expense row itself never changes; the totals change only when an admin posts the
    ''' entry (Journal Entries). Returns the new JE- number.
    ''' </summary>
    Public Shared Function CreateAdjustment(input As ExpenseAdjustmentInput) As String
        RequireAdmin("adjust expenses", input.ExpenseId,
                     "Only the administrator (owner) can adjust expense records. Ask the administrator to correct it.")
        Dim why As String = If(input.Reason, "").Trim()
        If why.Length = 0 Then Throw New ExpenseActionException("Type the reason for the adjustment (it goes to the audit trail).")
        If why.Length > ExpenseRules.MaxReasonLength Then why = why.Substring(0, ExpenseRules.MaxReasonLength)
        Dim entryDate As Date = input.EntryDate.Date
        If entryDate > Date.Today Then Throw New ExpenseActionException("The entry date can't be in the future.")
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    Dim st As ExpenseBookState = LoadBookState(conn, tx, input.ExpenseId, lockRow:=True)
                    If st Is Nothing Then Throw New ExpenseActionException("This record no longer exists. Press F5 to reload the list.")
                    If st.IsDeleted Then Throw New ExpenseActionException($"{st.TransactionNo} was deleted; it can't be adjusted.")
                    If st.IsDuplicate Then Throw New ExpenseActionException($"{st.TransactionNo} is flagged as a likely duplicate; it isn't in the books, so there is nothing to adjust.")
                    If Not st.IsVerified Then
                        Throw New ExpenseActionException(
                            $"{st.TransactionNo} isn't approved yet, so it isn't in the books. Check it and approve it first (a pending operating expense can simply be edited).")
                    End If
                    Using cmd As New MySqlCommand("SELECT asset_no FROM fixed_assets WHERE expense_transaction_id = @id", conn, tx)
                        cmd.Parameters.AddWithValue("@id", st.Id)
                        Dim asset As Object = cmd.ExecuteScalar()
                        If asset IsNot Nothing AndAlso Not IsDBNull(asset) Then
                            Throw New ExpenseActionException($"{st.TransactionNo} was capitalised as fixed asset {asset}; it is no longer an expense, so it can't be adjusted here.")
                        End If
                    End Using
                    If st.DraftAdjustments > 0 Then
                        Throw New ExpenseActionException($"{st.TransactionNo} already has an adjustment waiting to be posted. Post or void it in Journal Entries first.")
                    End If
                    Dim closed As String = AccountingPeriods.ClosedPeriodName(conn, tx, entryDate)
                    If closed IsNot Nothing Then
                        Throw New ExpenseActionException(AccountingPeriods.ClosedMessage("The adjustment", entryDate, closed, "dated there") &
                                                         " Use a date in an open period (today, for example).")
                    End If

                    Dim plan As AdjustmentPlan = PlanAdjustment(st, input, LoadCategories(conn, tx), JournalRepository.LoadAccounts(conn, tx))
                    Dim entryNo As String = IntegrationService.NextNumber(conn, tx, "JE")
                    Dim entryId As Integer
                    Using cmd As New MySqlCommand(
                        "INSERT INTO journal_entries (entry_no, entry_date, reference, description, entry_type, related_expense_id, status, created_by) " &
                        "VALUES (@no, @d, @ref, @desc, @type, @exp, 'Draft', @u)", conn, tx)
                        cmd.Parameters.AddWithValue("@no", entryNo)
                        cmd.Parameters.AddWithValue("@d", entryDate)
                        cmd.Parameters.AddWithValue("@ref", st.TransactionNo)
                        cmd.Parameters.AddWithValue("@desc", plan.Description & ". Reason: " & If(why.Length > 80, why.Substring(0, 80) & "…", why))
                        cmd.Parameters.AddWithValue("@type", JournalRules.TypeAdjustment)
                        cmd.Parameters.AddWithValue("@exp", st.Id)
                        cmd.Parameters.AddWithValue("@u", Session.CurrentUser.Id)
                        cmd.ExecuteNonQuery()
                        entryId = CInt(cmd.LastInsertedId)
                    End Using
                    JournalRepository.InsertLines(conn, tx, entryId, plan.Lines)
                    Using cmd As New MySqlCommand(
                        "INSERT INTO expense_adjustments (expense_transaction_id, journal_entry_id, adjustment_type, old_category_id, new_category_id, " &
                        " old_amount, new_amount, reason, requested_by) VALUES (@exp, @je, @type, @oc, @nc, @oa, @na, @why, @u)", conn, tx)
                        cmd.Parameters.AddWithValue("@exp", st.Id)
                        cmd.Parameters.AddWithValue("@je", entryId)
                        cmd.Parameters.AddWithValue("@type", plan.AdjustmentType)
                        cmd.Parameters.AddWithValue("@oc", If(plan.OldCategoryId.HasValue, CObj(plan.OldCategoryId.Value), DBNull.Value))
                        cmd.Parameters.AddWithValue("@nc", If(plan.NewCategoryId.HasValue, CObj(plan.NewCategoryId.Value), DBNull.Value))
                        cmd.Parameters.AddWithValue("@oa", If(plan.OldAmount.HasValue, CObj(plan.OldAmount.Value), DBNull.Value))
                        cmd.Parameters.AddWithValue("@na", If(plan.NewAmount.HasValue, CObj(plan.NewAmount.Value), DBNull.Value))
                        cmd.Parameters.AddWithValue("@why", why)
                        cmd.Parameters.AddWithValue("@u", Session.CurrentUser.Id)
                        cmd.ExecuteNonQuery()
                    End Using

                    Dim values As Dictionary(Of String, Object) = AuditService.Values(
                        "journal_entry", entryNo, "status", JournalRules.StatusDraft, "adjustment_type", plan.AdjustmentType,
                        "old_category", If(plan.OldCategoryId.HasValue, plan.OldCategoryName, Nothing),
                        "new_category", If(plan.NewCategoryId.HasValue, plan.NewCategoryName, Nothing),
                        "old_amount", plan.OldAmount, "new_amount", plan.NewAmount, "entry_date", entryDate, "reason", why)
                    AuditService.Log(conn, tx, AuditService.Actions.Adjust, Table, st.Id, Nothing, values,
                                     $"{plan.Description}. " &
                                     $"Draft {entryNo} waits for posting. Reason: {why}")
                    AuditService.Log(conn, tx, AuditService.Actions.Add, JournalTable, entryId, Nothing,
                                     AuditService.Values("entry_no", entryNo, "entry_date", entryDate, "entry_type", JournalRules.TypeAdjustment,
                                                         "status", JournalRules.StatusDraft, "reference", st.TransactionNo,
                                                         "total_debit", plan.TotalDebit, "total_credit", plan.TotalCredit),
                                     $"Draft {entryNo} created by Adjust on {st.TransactionNo} ({plan.Lines.Count} lines, {Formatters.Peso(plan.TotalDebit)}).")
                    tx.Commit()
                    Return entryNo
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1644
            Throw New ExpenseActionException(ex.Message)
        End Try
    End Function

#End Region

#Region "Helpers"

    Private Shared Sub RequireAdmin(what As String, id As Integer, message As String)
        If Not Session.IsLoggedIn Then Throw New ExpenseActionException("You are not logged in.")
        If Not Session.IsAdmin Then
            AppLog.Warn($"{Session.CurrentUser.Username} was refused: {what} (expense #{id}); administrators only.")
            Throw New ExpenseActionException(message)
        End If
    End Sub

    ''' <summary>
    ''' Runs one action in a transaction: locks the row, refuses it when the row is in a closed accounting
    ''' period (friendly message instead of the trigger error), runs the change + audit row, commits.
    ''' </summary>
    Private Shared Function RunAction(id As Integer, verb As String,
                                      work As Action(Of MySqlConnection, MySqlTransaction, RowState)) As RowState
        If Not Session.IsLoggedIn Then Throw New ExpenseActionException("You are not logged in.")
        Dim st As RowState = Nothing
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    st = LockRow(conn, tx, id)
                    If st Is Nothing Then Throw New ExpenseActionException("This record no longer exists. Press F5 to reload the list.")
                    If st.IsClosed Then Throw New ExpenseActionException(AccountingPeriods.ClosedMessage(st.TransactionNo, st.ExpenseDate, st.ClosedPeriod, verb))
                    work(conn, tx, st)
                    tx.Commit()
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1644
            Throw New ExpenseActionException(If(st IsNot Nothing,
                                                AccountingPeriods.ClosedMessage(st.TransactionNo, st.ExpenseDate, st.ClosedPeriod, verb),
                                                "This record is in a closed accounting period. Closed periods are read-only."))
        End Try
        Return st
    End Function

    Private Shared Function LockRow(conn As MySqlConnection, tx As MySqlTransaction, id As Integer) As RowState
        Const sql As String =
            "SELECT e.id, e.transaction_no, e.source, e.expense_name, COALESCE(e.supplier_name, '') AS supplier_name, e.total_amount, " &
            "       e.is_rejected, COALESCE(e.rejection_reason, '') AS rejection_reason, e.created_by, " &
            "       e.expense_date, e.is_verified, e.is_duplicate, e.is_deleted, COALESCE(e.duplicate_note, '') AS duplicate_note, " &
            "       (SELECT ap.period_name FROM accounting_periods ap WHERE ap.status = 'Closed' " &
            "          AND e.expense_date BETWEEN ap.start_date AND ap.end_date LIMIT 1) AS closed_period, " &
            "       (SELECT COUNT(*) FROM expense_adjustments a JOIN journal_entries j ON j.id = a.journal_entry_id " &
            "         WHERE a.expense_transaction_id = e.id AND j.status = 'Posted' " &
            "           AND NOT EXISTS (SELECT 1 FROM journal_entries rv WHERE rv.reverses_entry_id = j.id AND rv.status = 'Posted')) AS posted_adj, " &
            "       (SELECT COUNT(*) FROM expense_adjustments a JOIN journal_entries j ON j.id = a.journal_entry_id " &
            "         WHERE a.expense_transaction_id = e.id AND j.status = 'Draft') AS draft_adj " &
            "FROM expense_transactions e WHERE e.id = @id FOR UPDATE"
        Using cmd As New MySqlCommand(sql, conn, tx)
            cmd.Parameters.AddWithValue("@id", id)
            Using r = cmd.ExecuteReader()
                If Not r.Read() Then Return Nothing
                Return New RowState With {
                    .Id = Convert.ToInt32(r("id")),
                    .TransactionNo = Convert.ToString(r("transaction_no")),
                    .Source = Convert.ToString(r("source")),
                    .ExpenseName = Convert.ToString(r("expense_name")),
                    .SupplierName = Convert.ToString(r("supplier_name")),
                    .TotalAmount = Convert.ToDecimal(r("total_amount")),
                    .ExpenseDate = Convert.ToDateTime(r("expense_date")).Date,
                    .IsVerified = Convert.ToBoolean(r("is_verified")),
                    .IsRejected = Convert.ToBoolean(r("is_rejected")),
                    .RejectionReason = Convert.ToString(r("rejection_reason")),
                    .CreatedById = NullableInt(r("created_by")),
                    .IsDuplicate = Convert.ToBoolean(r("is_duplicate")),
                    .IsDeleted = Convert.ToBoolean(r("is_deleted")),
                    .DuplicateNote = Convert.ToString(r("duplicate_note")),
                    .ClosedPeriod = Str(r("closed_period")),
                    .PostedAdjustments = Convert.ToInt32(r("posted_adj")),
                    .DraftAdjustments = Convert.ToInt32(r("draft_adj"))}
            End Using
        End Using
    End Function

    ''' <summary>Earlier row with the same supplier / payee, amount and date (the import's duplicate rule).</summary>
    Private Shared Function FindEarlierMatch(conn As MySqlConnection, tx As MySqlTransaction, s As RowState) As Tuple(Of Integer, String)
        Const sql As String =
            "SELECT id, transaction_no FROM expense_transactions " &
            "WHERE COALESCE(supplier_name, '') = @sup AND total_amount = @amt AND expense_date = @d AND id < @id AND is_deleted = 0 AND is_rejected = 0 " &
            "ORDER BY is_duplicate, id LIMIT 1"
        Using cmd As New MySqlCommand(sql, conn, tx)
            cmd.Parameters.AddWithValue("@sup", s.SupplierName)
            cmd.Parameters.AddWithValue("@amt", s.TotalAmount)
            cmd.Parameters.AddWithValue("@d", s.ExpenseDate)
            cmd.Parameters.AddWithValue("@id", s.Id)
            Using r = cmd.ExecuteReader()
                If r.Read() Then Return Tuple.Create(Convert.ToInt32(r("id")), Convert.ToString(r("transaction_no")))
            End Using
        End Using
        Return Nothing
    End Function

    ''' <summary>The FA- number of the fixed asset made from this expense, or Nothing.</summary>
    Private Shared Function AssetNoOf(conn As MySqlConnection, tx As MySqlTransaction, expenseId As Integer) As String
        Using cmd As New MySqlCommand("SELECT asset_no FROM fixed_assets WHERE expense_transaction_id = @id", conn, tx)
            cmd.Parameters.AddWithValue("@id", expenseId)
            Dim v As Object = cmd.ExecuteScalar()
            Return If(v Is Nothing OrElse IsDBNull(v), Nothing, Convert.ToString(v))
        End Using
    End Function

    Private Shared Function ExecuteAny(conn As MySqlConnection, tx As MySqlTransaction, sql As String, ParamArray pairs As Object()) As Integer
        Using cmd As New MySqlCommand(sql, conn, tx)
            For i As Integer = 0 To pairs.Length - 2 Step 2
                cmd.Parameters.AddWithValue(Convert.ToString(pairs(i), CultureInfo.InvariantCulture), pairs(i + 1))
            Next
            Return cmd.ExecuteNonQuery()
        End Using
    End Function

    Private Shared Sub Execute(conn As MySqlConnection, tx As MySqlTransaction, sql As String, ParamArray pairs As Object())
        Using cmd As New MySqlCommand(sql, conn, tx)
            For i As Integer = 0 To pairs.Length - 2 Step 2
                cmd.Parameters.AddWithValue(Convert.ToString(pairs(i), CultureInfo.InvariantCulture), pairs(i + 1))
            Next
            If cmd.ExecuteNonQuery() <> 1 Then Throw New ExpenseActionException("The record changed while you were working. Press F5 and try again.")
        End Using
    End Sub

#End Region

End Class
