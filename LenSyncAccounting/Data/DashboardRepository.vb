Imports System.Globalization
Imports MySql.Data.MySqlClient

''' <summary>
''' Reads everything the dashboard shows, in one connection. Money totals go through ReportRules
''' (the same rules as Financial Reports); receivables and payables come from the views
''' v_invoice_balances and v_supplier_payables. Load is the administrator's dashboard, LoadStaff the staff one (today and
''' their own records, no net income). Call off the UI thread.
''' </summary>
Public NotInheritable Class DashboardRepository

    Private Sub New()
    End Sub

    Private Const RecentLimit As Integer = 8
    Private Const TopServicesLimit As Integer = 3
    Private Const MyRecentLimit As Integer = 15
    Private Const NoticeLimit As Integer = 10
    Private Const TrendMonths As Integer = 6
    Private Const SearchLimit As Integer = 25

    ''' <summary>What the selected period needs from Settings.</summary>
    Public Class Options
        Public Property Period As DashboardPeriod
        Public Property Today As Date = Date.Today
        Public Property Method As AccountingMethod
        Public Property FiscalStartMonth As Integer = 1
        Public Property FiscalStartDay As Integer = 1
        Public Property IncludeAdminItems As Boolean
    End Class

    Public Shared Function Load(o As Options) As DashboardData
        Dim range As PeriodRange = PeriodRange.For(o.Period, o.Today, o.FiscalStartMonth, o.FiscalStartDay)
        Dim data As New DashboardData With {.Range = range, .AccountingMethod = o.Method.ToString()}

        Dim sparkBuckets As List(Of Bucket) = SparklineBuckets(range, o)
        Dim trendBuckets As List(Of Bucket) = MonthBuckets(New Date(o.Today.Year, o.Today.Month, 1), TrendMonths)
        Dim fromDate As Date = {range.PreviousStart, sparkBuckets(0).Start, trendBuckets(0).Start}.Min()

        Using conn = Db.GetConnection()
            Dim days As List(Of DailyTotal) = FinancialService.GetDailyTotals(conn, o.Method, fromDate, range.EndExclusive)
            data.Current = FinancialService.Sum(days, range.Start, range.EndExclusive)
            data.Previous = FinancialService.Sum(days, range.PreviousStart, range.PreviousEndExclusive)
            data.Sparkline = ToPoints(days, sparkBuckets)
            data.SparklineCaption = SparklineCaption(o.Period)
            data.Trend = ToPoints(days, trendBuckets)
            data.TopServices = LoadTopServices(conn, o.Method, range)
            data.Recent = LoadRecent(conn, range)
            data.Attention = LoadAttention(conn, o.IncludeAdminItems)
        End Using
        Return data
    End Function

#Region "Staff dashboard"

    ''' <summary>
    ''' Today's approved totals with the pending amounts beside them, what is waiting for approval, and this user's own
    ''' records. "My" = operating expenses they typed and payments they recorded, not automatic imports (revision 4, S1).
    ''' </summary>
    Public Shared Function LoadStaff(method As AccountingMethod, today As Date, userId As Integer) As StaffDashboardData
        today = today.Date
        Dim range As New PeriodRange With {.Period = DashboardPeriod.Today, .Start = today, .EndExclusive = today.AddDays(1)}
        Dim data As New StaffDashboardData With {.Today = today}
        Using conn = Db.GetConnection()
            Dim totals As PeriodTotals = FinancialService.Sum(FinancialService.GetDailyTotals(conn, method, range.Start, range.EndExclusive), range.Start, range.EndExclusive)
            data.Revenue = totals.Revenue
            data.Expenses = totals.Expenses
            LoadPendingAmounts(conn, method, range, data)
            data.Waiting = LoadWaiting(conn)
            LoadMyPending(conn, userId, data)
            data.TopServices = LoadTopServices(conn, method, range)
            data.MyRecent = LoadMyRecent(conn, userId)
            data.Notices = LoadNotices(conn, userId)
        End Using
        Return data
    End Function

    ''' <summary>The report's own list of what is left out (ReportRules), so approved + pending never overlap.</summary>
    Private Shared Sub LoadPendingAmounts(conn As MySqlConnection, method As AccountingMethod, range As PeriodRange, data As StaffDashboardData)
        Dim sql As String = "SELECT x.source, SUM(x.amount) AS amount FROM (" & ReportRules.ExcludedItemsSql(method) & ") x " &
                            "WHERE x.reason = 'Pending' GROUP BY x.source"
        Using cmd As New MySqlCommand(sql, conn)
            cmd.Parameters.AddWithValue("@from", range.Start)
            cmd.Parameters.AddWithValue("@to", range.EndExclusive)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    Dim amount As Decimal = Convert.ToDecimal(r("amount"))
                    If Convert.ToString(r("source")) = ReportRules.SourceIncome Then data.PendingRevenue = amount Else data.PendingExpenses = amount
                End While
            End Using
        End Using
    End Sub

    Private Shared Function LoadWaiting(conn As MySqlConnection) As AttentionCounts
        Using cmd As New MySqlCommand("SELECT " & WaitingColumns, conn)
            Using r = cmd.ExecuteReader()
                r.Read()
                Dim a As New AttentionCounts()
                ReadWaiting(r, a)
                Return a
            End Using
        End Using
    End Function

    ' This user's records: operating expenses they added (e) and later payments they recorded on bills (p).
    Private Const MyExpenses As String =
        "FROM expense_transactions e WHERE e.source = 'Operating' AND e.created_by = @u AND e.is_deleted = 0"
    Private Const MyPayments As String =
        "FROM expense_payments p JOIN expense_transactions e ON e.id = p.expense_transaction_id " &
        "WHERE p.recorded_by = @u AND p.source = 'LenSync' AND p.is_initial = 0 AND p.is_voided = 0 AND e.is_deleted = 0"

    Private Shared Sub LoadMyPending(conn As MySqlConnection, userId As Integer, data As StaffDashboardData)
        Const sql As String =
            "SELECT (SELECT COUNT(*) " & MyExpenses & " AND e.is_verified = 0 AND e.is_rejected = 0 AND e.is_duplicate = 0) AS n, " &
            "       (SELECT COALESCE(SUM(e.total_amount), 0) " & MyExpenses & " AND e.is_verified = 0 AND e.is_rejected = 0 AND e.is_duplicate = 0) AS amount, " &
            "       (SELECT COUNT(*) " & MyPayments & " AND p.is_verified = 0 AND p.is_rejected = 0) AS payments"
        Using cmd As New MySqlCommand(sql, conn)
            cmd.Parameters.AddWithValue("@u", userId)
            Using r = cmd.ExecuteReader()
                r.Read()
                data.MyPendingExpenses = Convert.ToInt32(r("n"))
                data.MyPendingAmount = Convert.ToDecimal(r("amount"))
                data.MyPendingPayments = Convert.ToInt32(r("payments"))
            End Using
        End Using
    End Sub

    Private Shared Function LoadMyRecent(conn As MySqlConnection, userId As Integer) As List(Of RecentTransaction)
        Const sql As String =
            "SELECT 0 AS is_revenue, 0 AS is_payment, e.id, e.transaction_no, e.expense_name AS name, COALESCE(e.supplier_name, '') AS party, " &
            "       e.expense_date AS tx_date, e.total_amount AS amount, e.is_verified, e.is_rejected, e.is_duplicate, e.rejection_reason, e.created_at AS stamp " &
            MyExpenses & " " &
            "UNION ALL " &
            "SELECT 0, 1, e.id, p.payment_no, CONCAT('Payment: ', e.expense_name), e.transaction_no, p.payment_date, p.amount, " &
            "       p.is_verified, p.is_rejected, 0, p.rejection_reason, p.recorded_at " & MyPayments & " " &
            "ORDER BY stamp DESC, id DESC LIMIT @limit"
        Using cmd As New MySqlCommand(sql, conn)
            cmd.Parameters.AddWithValue("@u", userId)
            cmd.Parameters.AddWithValue("@limit", MyRecentLimit)
            Return ReadMovements(cmd)
        End Using
    End Function

    ''' <summary>The administrator's latest decisions on this user's records, newest first.</summary>
    Private Shared Function LoadNotices(conn As MySqlConnection, userId As Integer) As List(Of DecisionNotice)
        Const sql As String =
            "SELECT 0 AS is_payment, e.id, e.transaction_no AS ref_no, e.expense_name AS name, e.total_amount AS amount, e.is_rejected, e.rejection_reason, " &
            "       IF(e.is_rejected = 1, e.rejected_at, e.verified_at) AS decided_at " &
            MyExpenses & " AND (e.is_verified = 1 OR e.is_rejected = 1) " &
            "UNION ALL " &
            "SELECT 1, e.id, p.payment_no, CONCAT('Payment: ', e.expense_name), p.amount, p.is_rejected, p.rejection_reason, " &
            "       IF(p.is_rejected = 1, p.rejected_at, p.verified_at) " &
            MyPayments & " AND (p.is_verified = 1 OR p.is_rejected = 1) " &
            "ORDER BY decided_at DESC, ref_no DESC LIMIT @limit"
        Dim list As New List(Of DecisionNotice)
        Using cmd As New MySqlCommand(sql, conn)
            cmd.Parameters.AddWithValue("@u", userId)
            cmd.Parameters.AddWithValue("@limit", NoticeLimit)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(New DecisionNotice With {
                        .ExpenseId = Convert.ToInt32(r("id")), .IsBillPayment = Convert.ToInt32(r("is_payment")) = 1,
                        .RefNo = Convert.ToString(r("ref_no")), .Name = Convert.ToString(r("name")), .Amount = Convert.ToDecimal(r("amount")),
                        .IsRejected = Convert.ToBoolean(r("is_rejected")), .Reason = If(IsDBNull(r("rejection_reason")), "", Convert.ToString(r("rejection_reason"))),
                        .DecidedAt = If(IsDBNull(r("decided_at")), DateTime.MinValue, Convert.ToDateTime(r("decided_at")))})
                End While
            End Using
        End Using
        Return list
    End Function

#End Region

#Region "Buckets (sparkline and trend)"

    Private Class Bucket
        Public Start As Date
        Public EndExclusive As Date
        Public Label As String
    End Class

    ''' <summary>Today: last 14 days. Week: last 12 weeks. Month: last 12 months. Year: last 5 years.</summary>
    Private Shared Function SparklineBuckets(range As PeriodRange, o As Options) As List(Of Bucket)
        Dim list As New List(Of Bucket)
        Dim ci As CultureInfo = Formatters.Culture
        Select Case o.Period
            Case DashboardPeriod.Today
                For i As Integer = 13 To 0 Step -1
                    Dim d As Date = range.Start.AddDays(-i)
                    list.Add(New Bucket With {.Start = d, .EndExclusive = d.AddDays(1), .Label = d.ToString("MMM d", ci)})
                Next
            Case DashboardPeriod.Week
                For i As Integer = 11 To 0 Step -1
                    Dim d As Date = range.Start.AddDays(-7 * i)
                    list.Add(New Bucket With {.Start = d, .EndExclusive = d.AddDays(7), .Label = "Wk of " & d.ToString("MMM d", ci)})
                Next
            Case DashboardPeriod.Month
                Return MonthBuckets(range.Start, 12)
            Case Else
                For i As Integer = 4 To 0 Step -1
                    Dim d As Date = range.Start.AddYears(-i)
                    list.Add(New Bucket With {.Start = d, .EndExclusive = d.AddYears(1), .Label = "FY " & d.ToString("yyyy", ci)})
                Next
        End Select
        Return list
    End Function

    Private Shared Function MonthBuckets(lastMonthStart As Date, count As Integer) As List(Of Bucket)
        Dim list As New List(Of Bucket)
        For i As Integer = count - 1 To 0 Step -1
            Dim d As Date = lastMonthStart.AddMonths(-i)
            list.Add(New Bucket With {.Start = d, .EndExclusive = d.AddMonths(1), .Label = d.ToString("MMM", Formatters.Culture)})
        Next
        Return list
    End Function

    Private Shared Function SparklineCaption(period As DashboardPeriod) As String
        Select Case period
            Case DashboardPeriod.Today : Return "Net income per day, last 14 days"
            Case DashboardPeriod.Week : Return "Net income per week, last 12 weeks"
            Case DashboardPeriod.Month : Return "Net income per month, last 12 months"
            Case Else : Return "Net income per fiscal year, last 5 years"
        End Select
    End Function

    Private Shared Function ToPoints(days As List(Of DailyTotal), buckets As List(Of Bucket)) As List(Of ChartPoint)
        Return buckets.Select(
            Function(b)
                Dim t As PeriodTotals = FinancialService.Sum(days, b.Start, b.EndExclusive)
                Return New ChartPoint With {.Label = b.Label, .Revenue = t.Revenue, .Expenses = t.Expenses}
            End Function).ToList()
    End Function

#End Region

#Region "Tiles"

    Private Shared Function LoadTopServices(conn As MySqlConnection, method As AccountingMethod, range As PeriodRange) As List(Of ServiceRevenue)
        Dim list As New List(Of ServiceRevenue)
        Using cmd As New MySqlCommand(ReportRules.RevenueByServiceSql(method), conn)
            cmd.Parameters.AddWithValue("@from", range.Start)
            cmd.Parameters.AddWithValue("@to", range.EndExclusive)
            cmd.Parameters.AddWithValue("@limit", TopServicesLimit)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(New ServiceRevenue With {
                        .Name = Convert.ToString(r("name")),
                        .Amount = Convert.ToDecimal(r("amount")),
                        .Transactions = Convert.ToInt32(r("transactions"))})
                End While
            End Using
        End Using
        Return list
    End Function

    ' Money movements: revenue rows with a payment, and expenses. Deleted and duplicate-flagged rows are left out;
    ' Pending and Rejected ones are shown (marked) because they are real activity, but they are not in any total.
    Private Const MovementsSql As String =
        "SELECT 1 AS is_revenue, 0 AS is_payment, r.id, r.transaction_no, COALESCE(NULLIF(r.package_name, ''), r.service_name) AS name, " &
        "       r.customer_name AS party, r.payment_date AS tx_date, r.amount_paid AS amount, r.is_verified, r.is_rejected, r.is_duplicate, r.rejection_reason, r.imported_at AS stamp " &
        "FROM revenue_transactions r " &
        "WHERE r.is_deleted = 0 AND r.is_duplicate = 0 AND r.amount_paid > 0 {0} " &
        "UNION ALL " &
        "SELECT 0, 0, e.id, e.transaction_no, e.expense_name, COALESCE(e.supplier_name, ''), e.expense_date, e.total_amount, " &
        "       e.is_verified, e.is_rejected, e.is_duplicate, e.rejection_reason, e.created_at " &
        "FROM expense_transactions e " &
        "WHERE e.is_deleted = 0 AND e.is_duplicate = 0 {1} " &
        "ORDER BY tx_date DESC, stamp DESC LIMIT @limit"

    Private Shared Function LoadRecent(conn As MySqlConnection, range As PeriodRange) As List(Of RecentTransaction)
        Dim sql As String = String.Format(MovementsSql,
                                          "AND r.payment_date >= @from AND r.payment_date < @to",
                                          "AND e.expense_date >= @from AND e.expense_date < @to")
        Using cmd As New MySqlCommand(sql, conn)
            cmd.Parameters.AddWithValue("@from", range.Start)
            cmd.Parameters.AddWithValue("@to", range.EndExclusive)
            cmd.Parameters.AddWithValue("@limit", RecentLimit)
            Return ReadMovements(cmd)
        End Using
    End Function

    ''' <summary>
    ''' Header search: transactions of any date whose number, invoice / reference, customer, service,
    ''' expense name or supplier contains the text.
    ''' </summary>
    Public Shared Function Search(text As String) As List(Of RecentTransaction)
        Dim sql As String = String.Format(MovementsSql,
            "AND (r.transaction_no LIKE @q OR r.invoice_no LIKE @q OR r.customer_name LIKE @q OR r.service_name LIKE @q " &
            "     OR r.package_name LIKE @q OR r.reference_no LIKE @q)",
            "AND (e.transaction_no LIKE @q OR e.reference_no LIKE @q OR e.expense_name LIKE @q OR e.supplier_name LIKE @q)")
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@q", "%" & EscapeLike(text.Trim()) & "%")
                cmd.Parameters.AddWithValue("@limit", SearchLimit)
                Return ReadMovements(cmd)
            End Using
        End Using
    End Function

    Private Shared Function EscapeLike(text As String) As String
        Return text.Replace("\", "\\").Replace("%", "\%").Replace("_", "\_")
    End Function

    Private Shared Function ReadMovements(cmd As MySqlCommand) As List(Of RecentTransaction)
        Dim list As New List(Of RecentTransaction)
        Using r = cmd.ExecuteReader()
            While r.Read()
                Dim isRevenue As Boolean = Convert.ToInt32(r("is_revenue")) = 1
                Dim amount As Decimal = Convert.ToDecimal(r("amount"))
                list.Add(New RecentTransaction With {
                    .Id = Convert.ToInt32(r("id")),
                    .IsRevenue = isRevenue,
                    .IsBillPayment = Convert.ToInt32(r("is_payment")) = 1,
                    .TransactionNo = Convert.ToString(r("transaction_no")),
                    .Name = Convert.ToString(r("name")),
                    .Party = If(IsDBNull(r("party")), "", Convert.ToString(r("party"))),
                    .TransactionDate = Convert.ToDateTime(r("tx_date")),
                    .SignedAmount = If(isRevenue, amount, -amount),
                    .IsVerified = Convert.ToBoolean(r("is_verified")),
                    .IsRejected = Convert.ToBoolean(r("is_rejected")),
                    .IsDuplicate = Convert.ToInt32(r("is_duplicate")) = 1,
                    .RejectionReason = If(IsDBNull(r("rejection_reason")), "", Convert.ToString(r("rejection_reason")))})
            End While
        End Using
        Return list
    End Function

    ' What is waiting for the administrator, all dates. A Pending bill's own first payment is decided with the bill.
    Private Const WaitingColumns As String =
        "(SELECT COUNT(*) FROM revenue_transactions WHERE is_deleted = 0 AND is_duplicate = 0 AND is_verified = 0 AND is_rejected = 0) AS unverified_rev, " &
        "(SELECT COUNT(*) FROM expense_transactions WHERE is_deleted = 0 AND is_duplicate = 0 AND is_verified = 0 AND is_rejected = 0) AS unverified_exp, " &
        "(SELECT COUNT(*) FROM expense_payments p JOIN expense_transactions e ON e.id = p.expense_transaction_id " &
        "  WHERE p.is_voided = 0 AND p.is_verified = 0 AND p.is_rejected = 0 AND e.is_deleted = 0 AND e.is_duplicate = 0 AND e.is_rejected = 0 " &
        "    AND (e.is_verified = 1 OR p.is_initial = 0)) AS unverified_pay"

    Private Shared Sub ReadWaiting(r As MySqlDataReader, a As AttentionCounts)
        a.UnverifiedRevenue = Convert.ToInt32(r("unverified_rev"))
        a.UnverifiedExpenses = Convert.ToInt32(r("unverified_exp"))
        a.UnverifiedPayments = Convert.ToInt32(r("unverified_pay"))
    End Sub

    Private Shared Function LoadAttention(conn As MySqlConnection, includeAdmin As Boolean) As AttentionCounts
        Dim a As New AttentionCounts()
        Const sql As String =
            "SELECT (SELECT COUNT(*) FROM v_invoice_balances WHERE balance > 0) AS open_invoices, " &
            "       (SELECT COALESCE(SUM(balance), 0) FROM v_invoice_balances WHERE balance > 0) AS receivables, " &
            "       (SELECT COALESCE(SUM(overdue_balance), 0) FROM v_invoice_balances WHERE balance > 0) AS overdue_receivables, " &
            "       (SELECT COALESCE(SUM(open_bills), 0) FROM v_supplier_payables) AS open_bills, " &
            "       (SELECT COALESCE(SUM(balance), 0) FROM v_supplier_payables) AS payables, " &
            "       (SELECT COALESCE(SUM(overdue_balance), 0) FROM v_supplier_payables) AS overdue, " &
            "       (SELECT COUNT(*) FROM revenue_transactions WHERE is_deleted = 0 AND is_duplicate = 1) AS duplicate_rev, " &
            "       (SELECT COUNT(*) FROM expense_transactions WHERE is_deleted = 0 AND is_duplicate = 1) AS duplicate_exp, " &
            "       (SELECT COUNT(*) FROM journal_entries WHERE status = 'Draft') AS draft_journals, " &
            WaitingColumns
        Using cmd As New MySqlCommand(sql, conn)
            Using r = cmd.ExecuteReader()
                If r.Read() Then
                    a.InvoicesWithBalance = Convert.ToInt32(r("open_invoices"))
                    a.ReceivableBalance = Convert.ToDecimal(r("receivables"))
                    a.OverdueReceivables = Convert.ToDecimal(r("overdue_receivables"))
                    a.UnpaidSupplierBills = Convert.ToInt32(r("open_bills"))
                    a.PayableBalance = Convert.ToDecimal(r("payables"))
                    a.OverduePayables = Convert.ToDecimal(r("overdue"))
                    ReadWaiting(r, a)
                    a.DuplicateRevenue = Convert.ToInt32(r("duplicate_rev"))
                    a.DuplicateExpenses = Convert.ToInt32(r("duplicate_exp"))
                    If includeAdmin Then a.DraftJournalEntries = Convert.ToInt32(r("draft_journals"))
                End If
            End Using
        End Using
        If includeAdmin Then
            ' Depreciation: the last full month should have its run (Draft or Posted) once any asset owes some.
            Dim lastMonth As Date = FixedAssetRules.MonthStart(Date.Today).AddMonths(-1)
            Dim due As Decimal = FixedAssetRepository.DueThrough(conn, Nothing, lastMonth)
            If due > 0D Then
                a.DepreciationDueMonth = lastMonth
                a.DepreciationDueAmount = due
            End If
        End If
        Return a
    End Function

#End Region

End Class
