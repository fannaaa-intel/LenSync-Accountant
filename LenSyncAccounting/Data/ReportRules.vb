''' <summary>Cash or accrual basis (studio_settings.accounting_method). Only Cash is supported: see FinancialService.Basis.</summary>
Public Enum AccountingMethod
    Cash
    Accrual
End Enum

''' <summary>
''' The SQL that defines what counts as income and spending (docs/REPORT_RULES.md §2). Only
''' Services/FinancialService and the Income / Expense repositories use it; the totals themselves are
''' computed by FinancialService so the dashboard, the summary cards and Financial Reports always agree.
''' What counts:
'''   * revenue / expense transactions that are Approved (is_verified = 1), not deleted and not flagged as duplicates;
'''   * lines of POSTED journal entries on Revenue, Cost of Services and Operating Expense accounts
'''     (Draft and Void entries never count).
''' Cash basis: revenue = amount_paid on payment_date; expenses = each approved, non-voided payment of a
''' approved bill (expense_payments), on its payment_date (Phase 7.5).
''' Accrual (expenses = total_amount on expense_date) exists for expenses only (ExpenseFactsSql); the full
''' statement stays cash only (REPORT_RULES.md §3): asking FactsSql for accrual throws NotSupportedException.
''' Capitalised expenses (turned into fixed assets) are never expenses on either basis: their cost reaches the
''' P&amp;L as Depreciation Expense through posted depreciation journal entries.
''' Each transaction lands on its category's ledger account; the account type decides the report line.
''' </summary>
Public NotInheritable Class ReportRules

    Private Sub New()
    End Sub

    Public Const KindRevenue As String = "Revenue"
    Public Const KindCostOfServices As String = "Cost of Services"
    Public Const KindOperatingExpense As String = "Operating Expense"

    ''' <summary>Where a fact comes from (column "source").</summary>
    Public Const SourceIncome As String = "Income"
    Public Const SourceExpense As String = "Expense"
    Public Const SourceJournal As String = "Journal"

    ''' <summary>Rows that may reach reports (use with table alias r or e).</summary>
    Public Const ReportableRevenue As String = "r.is_verified = 1 AND r.is_deleted = 0 AND r.is_duplicate = 0"
    Public Const ReportableExpense As String = "e.is_verified = 1 AND e.is_deleted = 0 AND e.is_duplicate = 0"
    ''' <summary>Not turned into a fixed asset (use with alias e).</summary>
    Public Const NotCapitalised As String = "NOT EXISTS (SELECT 1 FROM fixed_assets fa WHERE fa.expense_transaction_id = e.id)"
    ''' <summary>A payment that counts (alias p): approved and not voided.</summary>
    Public Const CountedPayment As String = "p.is_verified = 1 AND p.is_voided = 0"

    Public Const AccrualNotSupported As String =
        "Accrual basis isn't available yet: Billing sends payments, not a complete list of invoices. See docs/REPORT_RULES.md."

    ''' <summary>The studio_settings text as an enum (what the admin chose; FinancialService.Basis decides what is used).</summary>
    Public Shared Function ParseMethod(value As String) As AccountingMethod
        Return If(String.Equals(value, "Accrual", StringComparison.OrdinalIgnoreCase), AccountingMethod.Accrual, AccountingMethod.Cash)
    End Function

    Private Shared Sub RequireCash(method As AccountingMethod)
        If method <> AccountingMethod.Cash Then Throw New NotSupportedException(AccrualNotSupported)
    End Sub

#Region "Facts"

    ' Every fact has the same columns: fact_date, kind (Revenue / Cost of Services / Operating Expense),
    ' account_id, amount, source (Income / Expense / Journal), source_id (transaction id or journal entry id),
    ' line_id (transaction id or journal line id), ref_no, group_name (service, category or account),
    ' description, party.

    Private Const RevenueFactsSql As String =
        "SELECT r.payment_date AS fact_date, 'Revenue' AS kind, rc.account_id AS account_id, r.amount_paid AS amount, " &
        "       'Income' AS source, r.id AS source_id, r.id AS line_id, r.transaction_no AS ref_no, r.service_name AS group_name, " &
        "       CONCAT(r.invoice_no, ' · ', COALESCE(NULLIF(r.package_name, ''), r.service_name)) AS description, r.customer_name AS party " &
        "FROM revenue_transactions r JOIN revenue_categories rc ON rc.id = r.revenue_category_id " &
        "WHERE " & ReportableRevenue & " AND r.amount_paid > 0 AND r.payment_date >= @from AND r.payment_date < @to"

    ' Cash: one row per payment that counts, on its payment date (line_id = payment id).
    Private Const CashExpenseFactsSql As String =
        "SELECT p.payment_date AS fact_date, la.account_type AS kind, la.id AS account_id, p.amount AS amount, " &
        "       'Expense' AS source, e.id AS source_id, p.id AS line_id, e.transaction_no AS ref_no, ec.name AS group_name, " &
        "       CONCAT(e.expense_name, ' · ', p.payment_no) AS description, COALESCE(e.supplier_name, '') AS party " &
        "FROM expense_payments p " &
        "JOIN expense_transactions e ON e.id = p.expense_transaction_id " &
        "JOIN expense_categories ec ON ec.id = e.expense_category_id " &
        "JOIN ledger_accounts la ON la.id = ec.account_id " &
        "WHERE " & CountedPayment & " AND " & ReportableExpense & " AND " & NotCapitalised & " " &
        "AND la.account_type IN ('Cost of Services', 'Operating Expense') " &
        "AND p.payment_date >= @from AND p.payment_date < @to"

    ' Accrual: the whole bill on its expense date, paid or not (line_id = expense id).
    Private Const AccrualExpenseFactsSql As String =
        "SELECT e.expense_date AS fact_date, la.account_type AS kind, la.id AS account_id, e.total_amount AS amount, " &
        "       'Expense' AS source, e.id AS source_id, e.id AS line_id, e.transaction_no AS ref_no, ec.name AS group_name, " &
        "       e.expense_name AS description, COALESCE(e.supplier_name, '') AS party " &
        "FROM expense_transactions e " &
        "JOIN expense_categories ec ON ec.id = e.expense_category_id " &
        "JOIN ledger_accounts la ON la.id = ec.account_id " &
        "WHERE " & ReportableExpense & " AND " & NotCapitalised & " " &
        "AND la.account_type IN ('Cost of Services', 'Operating Expense') " &
        "AND e.total_amount > 0 AND e.expense_date >= @from AND e.expense_date < @to"

    ''' <summary>
    ''' The expense transactions that count in [@from, @to) on either basis, with the fact columns. Cash: each
    ''' approved, non-voided payment of an approved bill, on its payment date. Accrual: the bill's total on its
    ''' expense date. Capitalised expenses are left out on both. Parameters @from, @to.
    ''' </summary>
    Public Shared Function ExpenseFactsSql(method As AccountingMethod) As String
        Return If(method = AccountingMethod.Accrual, AccrualExpenseFactsSql, CashExpenseFactsSql)
    End Function

    Private Const JournalFactsSql As String =
        "SELECT je.entry_date AS fact_date, la.account_type AS kind, la.id AS account_id, " &
        "       CASE WHEN la.account_type = 'Revenue' THEN l.credit - l.debit ELSE l.debit - l.credit END AS amount, " &
        "       'Journal' AS source, je.id AS source_id, l.id AS line_id, je.entry_no AS ref_no, la.name AS group_name, " &
        "       COALESCE(NULLIF(l.description, ''), je.description) AS description, je.entry_type AS party " &
        "FROM journal_entries je " &
        "JOIN journal_entry_lines l ON l.journal_entry_id = je.id " &
        "JOIN ledger_accounts la ON la.id = l.account_id " &
        "WHERE je.status = 'Posted' AND la.account_type IN ('Revenue', 'Cost of Services', 'Operating Expense') " &
        "AND je.entry_date >= @from AND je.entry_date < @to"

    ''' <summary>
    ''' Every amount that counts in [@from, @to), one row each, with the columns listed above. Built only from
    ''' the constant fragments here; values always go in as parameters. Cash basis only.
    ''' </summary>
    Public Shared Function FactsSql(method As AccountingMethod) As String
        RequireCash(method)
        Return RevenueFactsSql & " UNION ALL " & CashExpenseFactsSql & " UNION ALL " & JournalFactsSql
    End Function

    ''' <summary>
    ''' Items dated in [@from, @to) that are NOT counted but should be looked at: Pending transactions and
    ''' payments (Rejected ones are already decided, so they aren't listed), likely duplicates, and Draft journal entries on income / expense accounts. Same dates and amounts as the facts
    ''' they would become. Columns: reason, source, source_id, ref_no, item_date, description, party, amount.
    ''' </summary>
    Public Shared Function ExcludedItemsSql(method As AccountingMethod) As String
        RequireCash(method)
        Return "SELECT IF(r.is_duplicate = 1, 'Likely duplicate', 'Pending') AS reason, 'Income' AS source, r.id AS source_id, " &
               "       r.transaction_no AS ref_no, r.payment_date AS item_date, " &
               "       CONCAT(r.invoice_no, ' · ', COALESCE(NULLIF(r.package_name, ''), r.service_name)) AS description, " &
               "       r.customer_name AS party, r.amount_paid AS amount " &
               "FROM revenue_transactions r " &
               "WHERE r.is_deleted = 0 AND r.is_rejected = 0 AND (r.is_verified = 0 OR r.is_duplicate = 1) AND r.amount_paid > 0 " &
               "  AND r.payment_date >= @from AND r.payment_date < @to " &
               "UNION ALL " &
               "SELECT IF(e.is_duplicate = 1, 'Likely duplicate', 'Pending'), 'Expense', e.id, e.transaction_no, p.payment_date, " &
               "       CONCAT(e.expense_name, ' · ', p.payment_no), COALESCE(e.supplier_name, ''), p.amount " &
               "FROM expense_payments p " &
               "JOIN expense_transactions e ON e.id = p.expense_transaction_id " &
               "JOIN expense_categories ec ON ec.id = e.expense_category_id " &
               "JOIN ledger_accounts la ON la.id = ec.account_id " &
               "WHERE p.is_voided = 0 AND p.is_rejected = 0 AND e.is_deleted = 0 AND e.is_rejected = 0 AND " & NotCapitalised & " " &
               "  AND (p.is_verified = 0 OR e.is_verified = 0 OR e.is_duplicate = 1) " &
               "  AND la.account_type IN ('Cost of Services', 'Operating Expense') " &
               "  AND p.payment_date >= @from AND p.payment_date < @to " &
               "UNION ALL " &
               "SELECT 'Draft journal entry', 'Journal', je.id, je.entry_no, je.entry_date, je.description, je.entry_type, " &
               "       (SELECT COALESCE(SUM(l.debit), 0) FROM journal_entry_lines l WHERE l.journal_entry_id = je.id) " &
               "FROM journal_entries je " &
               "WHERE je.status = 'Draft' AND je.entry_date >= @from AND je.entry_date < @to " &
               "  AND EXISTS (SELECT 1 FROM journal_entry_lines l JOIN ledger_accounts la ON la.id = l.account_id " &
               "              WHERE l.journal_entry_id = je.id AND la.account_type IN ('Revenue', 'Cost of Services', 'Operating Expense')) " &
               "ORDER BY item_date, ref_no"
    End Function

#End Region

#Region "Breakdowns used by the Income and Expense screens"

    ''' <summary>
    ''' Revenue per group (service, package, payment method or customer) for [@from, @to) under the same
    ''' rules. Transactions only: journal lines are per account, not per service or customer.
    ''' Columns: name, amount, transactions. withLimit adds LIMIT @limit (biggest first).
    ''' </summary>
    Public Shared Function RevenueBreakdownSql(method As AccountingMethod, dimension As RevenueDimension,
                                               Optional withLimit As Boolean = False) As String
        RequireCash(method)
        Dim expr As String = DimensionSql(dimension)
        Dim joins As String = If(dimension = RevenueDimension.Method, " LEFT JOIN payment_methods pm ON pm.id = r.payment_method_id", "")
        Dim limit As String = If(withLimit, " LIMIT @limit", "")
        Return "SELECT " & expr & " AS name, SUM(r.amount_paid) AS amount, COUNT(*) AS transactions " &
               "FROM revenue_transactions r" & joins & " " &
               "WHERE " & ReportableRevenue & " AND r.amount_paid > 0 AND r.payment_date >= @from AND r.payment_date < @to " &
               "GROUP BY " & expr & " ORDER BY amount DESC, name" & limit
    End Function

    ''' <summary>Group expression per dimension (fixed text, never user input).</summary>
    Private Shared Function DimensionSql(dimension As RevenueDimension) As String
        Select Case dimension
            Case RevenueDimension.Package : Return "COALESCE(NULLIF(r.package_name, ''), '(No package)')"
            Case RevenueDimension.Method : Return "COALESCE(pm.name, '(Not recorded)')"
            Case RevenueDimension.Customer : Return "r.customer_name"
            Case Else : Return "r.service_name"
        End Select
    End Function

    ''' <summary>Revenue per service, biggest first (dashboard Top services). Parameters @from, @to, @limit.</summary>
    Public Shared Function RevenueByServiceSql(method As AccountingMethod) As String
        Return RevenueBreakdownSql(method, RevenueDimension.Service, withLimit:=True)
    End Function

    ''' <summary>Count and revenue of the approved payments in [@from, @to), journal lines left out. Columns: transactions, amount.</summary>
    Public Shared Function TransactionRevenueSql(method As AccountingMethod) As String
        Return "SELECT COUNT(*) AS transactions, COALESCE(SUM(f.amount), 0) AS amount " &
               "FROM (" & FactsSql(method) & ") f WHERE f.source = 'Income'"
    End Function

    ''' <summary>Count and amount of the expense transactions that count in [@from, @to), journal lines left out. Columns: transactions, amount.</summary>
    Public Shared Function TransactionExpenseSql(method As AccountingMethod) As String
        Return "SELECT COUNT(*) AS transactions, COALESCE(SUM(f.amount), 0) AS amount " &
               "FROM (" & FactsSql(method) & ") f WHERE f.source = 'Expense'"
    End Function

    ''' <summary>
    ''' Expenses per ledger account in [@from, @to), journal lines included, biggest first. Columns: name
    ''' (the expense category on that account, else the account name), amount.
    ''' </summary>
    Public Shared Function ExpenseByCategorySql(method As AccountingMethod) As String
        Return "SELECT COALESCE(ec.name, la.name) AS name, t.amount " &
               "FROM (SELECT f.account_id, SUM(f.amount) AS amount FROM (" & FactsSql(method) & ") f " &
               "      WHERE f.kind IN ('Cost of Services', 'Operating Expense') GROUP BY f.account_id) t " &
               "JOIN ledger_accounts la ON la.id = t.account_id " &
               "LEFT JOIN expense_categories ec ON ec.account_id = la.id " &
               "WHERE t.amount <> 0 ORDER BY t.amount DESC, name"
    End Function

#End Region

End Class

''' <summary>One day's total of one kind (Revenue / Cost of Services / Operating Expense).</summary>
Public Class DailyTotal
    Public Property Day As Date
    Public Property Kind As String = ""
    Public Property Amount As Decimal
End Class
