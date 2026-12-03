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
    ''' Revenue per service for [@from, @to) under the same rules (transactions only: journal lines are
    ''' per account, not per service). Columns: service_name, amount, transactions. Parameter @limit.
    ''' </summary>
    Public Shared Function RevenueByServiceSql(method As AccountingMethod) As String
        If method = AccountingMethod.Accrual Then
            Return "SELECT x.service_name, SUM(x.amount) AS amount, COUNT(*) AS transactions " &
                   "FROM (SELECT MAX(r.service_name) AS service_name, MAX(r.invoice_total) AS amount " &
                   "      FROM revenue_transactions r WHERE " & ReportableRevenue & " " &
                   "      GROUP BY r.invoice_no " &
                   "      HAVING MIN(r.invoice_date) >= @from AND MIN(r.invoice_date) < @to) x " &
                   "GROUP BY x.service_name HAVING SUM(x.amount) > 0 ORDER BY amount DESC, x.service_name LIMIT @limit"
        End If
        Return "SELECT r.service_name, SUM(r.amount_paid) AS amount, COUNT(*) AS transactions " &
               "FROM revenue_transactions r " &
               "WHERE " & ReportableRevenue & " AND r.amount_paid > 0 AND r.payment_date >= @from AND r.payment_date < @to " &
               "GROUP BY r.service_name ORDER BY amount DESC, r.service_name LIMIT @limit"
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
