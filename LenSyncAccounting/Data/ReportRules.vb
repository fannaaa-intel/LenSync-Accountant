Imports MySql.Data.MySqlClient

''' <summary>Cash or accrual basis (studio_settings.accounting_method).</summary>
Public Enum AccountingMethod
    Cash
    Accrual
End Enum

''' <summary>
''' THE definition of what counts as income and spending, shared by the dashboard and Financial Reports
''' (Phase 7) so their numbers always match. What counts:
'''   * revenue / expense transactions that are verified, not deleted and not flagged as duplicates;
'''   * lines of POSTED journal entries on Revenue, Cost of Services and Operating Expense accounts
'''     (Draft and Void entries never count).
''' Cash basis:    revenue = amount_paid on payment_date; expenses = amount_paid on expense_date.
''' Accrual basis: revenue = invoice_total once per invoice on invoice_date; expenses = total_amount on expense_date.
''' Each transaction lands on its category's ledger account; the account type decides the report line.
''' Unverified and duplicate-flagged rows are counted separately (dashboard "Needs attention").
''' </summary>
Public NotInheritable Class ReportRules

    Private Sub New()
    End Sub

    Public Const KindRevenue As String = "Revenue"
    Public Const KindCostOfServices As String = "Cost of Services"
    Public Const KindOperatingExpense As String = "Operating Expense"

    ''' <summary>Rows that may reach reports (use with table alias r or e).</summary>
    Public Const ReportableRevenue As String = "r.is_verified = 1 AND r.is_deleted = 0 AND r.is_duplicate = 0"
    Public Const ReportableExpense As String = "e.is_verified = 1 AND e.is_deleted = 0 AND e.is_duplicate = 0"

    Public Shared Function ParseMethod(value As String) As AccountingMethod
        Return If(String.Equals(value, "Accrual", StringComparison.OrdinalIgnoreCase), AccountingMethod.Accrual, AccountingMethod.Cash)
    End Function

#Region "SQL"

    Private Const CashRevenueSql As String =
        "SELECT r.payment_date AS fact_date, 'Revenue' AS kind, rc.account_id AS account_id, r.amount_paid AS amount " &
        "FROM revenue_transactions r JOIN revenue_categories rc ON rc.id = r.revenue_category_id " &
        "WHERE " & ReportableRevenue & " AND r.amount_paid > 0 AND r.payment_date >= @from AND r.payment_date < @to"

    ' One amount per invoice (an invoice has a row per payment, all with the same invoice_total).
    Private Const AccrualRevenueSql As String =
        "SELECT MIN(r.invoice_date) AS fact_date, 'Revenue' AS kind, MIN(rc.account_id) AS account_id, MAX(r.invoice_total) AS amount " &
        "FROM revenue_transactions r JOIN revenue_categories rc ON rc.id = r.revenue_category_id " &
        "WHERE " & ReportableRevenue & " " &
        "GROUP BY r.invoice_no " &
        "HAVING MIN(r.invoice_date) >= @from AND MIN(r.invoice_date) < @to"

    Private Const ExpenseSqlTemplate As String =
        "SELECT e.expense_date AS fact_date, la.account_type AS kind, la.id AS account_id, {0} AS amount " &
        "FROM expense_transactions e " &
        "JOIN expense_categories ec ON ec.id = e.expense_category_id " &
        "JOIN ledger_accounts la ON la.id = ec.account_id " &
        "WHERE " & ReportableExpense & " AND la.account_type IN ('Cost of Services', 'Operating Expense') " &
        "AND e.expense_date >= @from AND e.expense_date < @to"

    Private Const JournalSql As String =
        "SELECT je.entry_date AS fact_date, la.account_type AS kind, la.id AS account_id, " &
        "CASE WHEN la.account_type = 'Revenue' THEN l.credit - l.debit ELSE l.debit - l.credit END AS amount " &
        "FROM journal_entries je " &
        "JOIN journal_entry_lines l ON l.journal_entry_id = je.id " &
        "JOIN ledger_accounts la ON la.id = l.account_id " &
        "WHERE je.status = 'Posted' AND la.account_type IN ('Revenue', 'Cost of Services', 'Operating Expense') " &
        "AND je.entry_date >= @from AND je.entry_date < @to"

    ''' <summary>
    ''' Every amount that counts, one row each: fact_date, kind (Revenue / Cost of Services /
    ''' Operating Expense), account_id, amount. Parameters: @from (inclusive), @to (exclusive).
    ''' Built only from the constant fragments above; values always go in as parameters.
    ''' </summary>
    Public Shared Function FactsSql(method As AccountingMethod) As String
        Dim revenue As String = If(method = AccountingMethod.Accrual, AccrualRevenueSql, CashRevenueSql)
        Dim expense As String = String.Format(ExpenseSqlTemplate, If(method = AccountingMethod.Accrual, "e.total_amount", "e.amount_paid"))
        Return revenue & " UNION ALL " & expense & " UNION ALL " & JournalSql
    End Function

    ''' <summary>
    ''' Revenue per group (service, package, payment method or customer) for [@from, @to) under the same
    ''' rules. Transactions only: journal lines are per account, not per service or customer.
    ''' Columns: name, amount, transactions. withLimit adds LIMIT @limit (biggest first).
    ''' Payment method always uses payments received (cash style): an invoice has no single method.
    ''' </summary>
    Public Shared Function RevenueBreakdownSql(method As AccountingMethod, dimension As RevenueDimension,
                                               Optional withLimit As Boolean = False) As String
        Dim expr As String = DimensionSql(dimension)
        Dim joins As String = If(dimension = RevenueDimension.Method, " LEFT JOIN payment_methods pm ON pm.id = r.payment_method_id", "")
        Dim limit As String = If(withLimit, " LIMIT @limit", "")
        If method = AccountingMethod.Accrual AndAlso dimension <> RevenueDimension.Method Then
            Return "SELECT x.name, SUM(x.amount) AS amount, COUNT(*) AS transactions " &
                   "FROM (SELECT MAX(" & expr & ") AS name, MAX(r.invoice_total) AS amount " &
                   "      FROM revenue_transactions r" & joins & " WHERE " & ReportableRevenue & " " &
                   "      GROUP BY r.invoice_no " &
                   "      HAVING MIN(r.invoice_date) >= @from AND MIN(r.invoice_date) < @to) x " &
                   "GROUP BY x.name HAVING SUM(x.amount) > 0 ORDER BY amount DESC, x.name" & limit
        End If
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

    ''' <summary>
    ''' Count and revenue of the transactions that count in [@from, @to), journal lines left out:
    ''' cash = verified payments (amount_paid on payment_date); accrual = verified invoices (invoice_total
    ''' on invoice_date). Columns: transactions, amount.
    ''' </summary>
    Public Shared Function TransactionRevenueSql(method As AccountingMethod) As String
        If method = AccountingMethod.Accrual Then
            Return "SELECT COUNT(*) AS transactions, COALESCE(SUM(x.amount), 0) AS amount " &
                   "FROM (SELECT MAX(r.invoice_total) AS amount FROM revenue_transactions r " &
                   "      WHERE " & ReportableRevenue & " GROUP BY r.invoice_no " &
                   "      HAVING MIN(r.invoice_date) >= @from AND MIN(r.invoice_date) < @to) x"
        End If
        Return "SELECT COUNT(*) AS transactions, COALESCE(SUM(r.amount_paid), 0) AS amount " &
               "FROM revenue_transactions r " &
               "WHERE " & ReportableRevenue & " AND r.amount_paid > 0 AND r.payment_date >= @from AND r.payment_date < @to"
    End Function

    ''' <summary>
    ''' Count and amount of the expense transactions that count in [@from, @to), journal lines left out
    ''' (cash: amount_paid, accrual: total_amount; rows adding nothing are not counted). Columns: transactions, amount.
    ''' </summary>
    Public Shared Function TransactionExpenseSql(method As AccountingMethod) As String
        Dim expense As String = String.Format(ExpenseSqlTemplate, If(method = AccountingMethod.Accrual, "e.total_amount", "e.amount_paid"))
        Return "SELECT COUNT(*) AS transactions, COALESCE(SUM(x.amount), 0) AS amount FROM (" & expense & ") x WHERE x.amount > 0"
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

    ''' <summary>Totals per day and kind for [fromDate, toExclusive). Uses the caller's open connection.</summary>
    Public Shared Function GetDailyTotals(conn As MySqlConnection, method As AccountingMethod,
                                          fromDate As Date, toExclusive As Date) As List(Of DailyTotal)
        Dim sql As String = "SELECT f.fact_date, f.kind, SUM(f.amount) AS amount FROM (" & FactsSql(method) & ") f " &
                            "GROUP BY f.fact_date, f.kind"
        Dim list As New List(Of DailyTotal)
        Using cmd As New MySqlCommand(sql, conn)
            cmd.Parameters.AddWithValue("@from", fromDate.Date)
            cmd.Parameters.AddWithValue("@to", toExclusive.Date)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(New DailyTotal With {
                        .Day = Convert.ToDateTime(r("fact_date")).Date,
                        .Kind = Convert.ToString(r("kind")),
                        .Amount = Convert.ToDecimal(r("amount"))})
                End While
            End Using
        End Using
        Return list
    End Function

    ''' <summary>Adds up daily totals inside [fromDate, toExclusive).</summary>
    Public Shared Function Sum(days As IEnumerable(Of DailyTotal), fromDate As Date, toExclusive As Date) As PeriodTotals
        Dim t As New PeriodTotals()
        For Each d In days
            If d.Day < fromDate OrElse d.Day >= toExclusive Then Continue For
            Select Case d.Kind
                Case KindRevenue : t.Revenue += d.Amount
                Case KindCostOfServices : t.CostOfServices += d.Amount
                Case KindOperatingExpense : t.OperatingExpenses += d.Amount
            End Select
        Next
        Return t
    End Function

End Class

''' <summary>One day's total of one kind (Revenue / Cost of Services / Operating Expense).</summary>
Public Class DailyTotal
    Public Property Day As Date
    Public Property Kind As String = ""
    Public Property Amount As Decimal
End Class
