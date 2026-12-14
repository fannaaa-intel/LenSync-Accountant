Imports System.Globalization
Imports MySql.Data.MySqlClient

''' <summary>
''' Reads and changes revenue_transactions for the Income screen (Phase 4). Never reads billing_payments:
''' imports go through IntegrationService.
''' Money totals follow ReportRules (approved, not deleted, not duplicate), so they match the dashboard and
''' Financial Reports. Total / Paid / Balance per row and Outstanding come from v_invoice_balances, the
''' same as the dashboard's Receivables tile.
''' Who may do what: approve, reject, resolve = administrator only; flag (Pending rows) and unflag = also Staff.
''' Actions check the closed-period rule first, change the row and write
''' the audit_log row in ONE transaction. Call everything off the UI thread.
''' </summary>
Public NotInheritable Class RevenueRepository

    Private Sub New()
    End Sub

    ''' <summary>Most rows the grid loads at once (filters narrow it down).</summary>
    Public Const RowLimit As Integer = 2000
    Private Const Table As String = "revenue_transactions"

    ''' <summary>"All dates" filter bounds.</summary>
    Public Shared ReadOnly AllDatesFrom As New Date(1900, 1, 1)
    Public Shared ReadOnly AllDatesTo As New Date(9999, 12, 31)

    ''' <summary>Settings the page needs (accounting method, fiscal year, today).</summary>
    Public Class PageOptions
        Public Property Method As AccountingMethod
        Public Property Today As Date = Date.Today
        Public Property FiscalStartMonth As Integer = 1
        Public Property FiscalStartDay As Integer = 1
    End Class

#Region "Page"

    Public Shared Function LoadPage(filter As RevenueFilter, o As PageOptions) As RevenuePageData
        Dim data As New RevenuePageData With {.AccountingMethod = o.Method}
        Using conn = Db.GetConnection()
            Dim truncated As Boolean
            data.Rows = LoadRows(conn, filter, truncated)
            data.Truncated = truncated
            data.Outstanding = LoadOutstanding(conn).Where(Function(i) i.Matches(filter.Search)).ToList()
            data.Summary = LoadSummary(conn, o.Method, filter.FromDate, filter.ToExclusive)
            data.PeriodTotals = LoadPeriodTotals(conn, o)
            For Each d As RevenueDimension In [Enum].GetValues(GetType(RevenueDimension))
                data.Breakdowns.Add(LoadBreakdown(conn, o.Method, d, filter.FromDate, filter.ToExclusive))
            Next
            Using cmd As New MySqlCommand("SELECT MAX(imported_at) FROM revenue_transactions", conn)
                Dim v As Object = cmd.ExecuteScalar()
                If v IsNot Nothing AndAlso Not IsDBNull(v) Then data.LastImportAt = Convert.ToDateTime(v)
            End Using
        End Using
        Return data
    End Function

    ''' <summary>Service and payment method names for the filter lists.</summary>
    Public Shared Function LoadFilterOptions() As Tuple(Of List(Of String), List(Of String))
        Dim services As New List(Of String)
        Dim methods As New List(Of String)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(
                "SELECT name FROM services WHERE is_active = 1 " &
                "UNION SELECT DISTINCT service_name FROM revenue_transactions WHERE is_deleted = 0 ORDER BY 1", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        services.Add(Convert.ToString(r(0)))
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
        Return Tuple.Create(services, methods)
    End Function

#End Region

#Region "Rows"

    ' Total / Paid / Balance are the invoice's figures from v_invoice_balances. An invoice whose rows are all
    ' flagged or deleted is not in the view; its row then shows its own figures.
    Private Const RowsSelect As String =
        "SELECT r.id, r.transaction_no, r.invoice_no, r.customer_name, r.service_name, COALESCE(r.package_name, '') AS package_name, " &
        "       COALESCE(r.payment_date, r.invoice_date) AS tx_date, r.payment_date, r.invoice_date, COALESCE(pm.name, '') AS method, " &
        "       COALESCE(b.invoice_total, r.invoice_total) AS inv_total, COALESCE(b.total_paid, r.amount_paid) AS inv_paid, " &
        "       COALESCE(b.balance, r.balance_after) AS inv_balance, r.amount_paid, r.is_verified, r.is_duplicate, r.is_deleted, " &
        "       r.is_rejected, COALESCE(r.rejection_reason, '') AS rejection_reason, COALESCE(r.source_ref, '') AS source_ref, " &
        "       COALESCE(b.credit_terms_days, r.credit_terms_days) AS inv_terms, COALESCE(b.due_date, r.due_date) AS inv_due " &
        "FROM revenue_transactions r " &
        "LEFT JOIN payment_methods pm ON pm.id = r.payment_method_id " &
        "LEFT JOIN v_invoice_balances b ON b.invoice_no = r.invoice_no "

    Private Const TxDateSql As String = "COALESCE(r.payment_date, r.invoice_date)"
    Private Const BalanceSql As String = "COALESCE(b.balance, r.balance_after)"
    Private Const PaidSql As String = "COALESCE(b.total_paid, r.amount_paid)"

    ''' <summary>Rows for the filter (own connection). Used by View invoice.</summary>
    Public Shared Function LoadRows(filter As RevenueFilter) As List(Of RevenueRow)
        Using conn = Db.GetConnection()
            Return LoadRows(conn, filter, Nothing)
        End Using
    End Function

    ''' <summary>Every open invoice (= v_invoice_balances with a balance), soonest due first; no due date last.</summary>
    Private Shared Function LoadOutstanding(conn As MySqlConnection) As List(Of OutstandingInvoice)
        Return LoadRows(conn, New RevenueFilter With {.Outstanding = True}, Nothing).
            GroupBy(Function(r) r.InvoiceNo, StringComparer.OrdinalIgnoreCase).Select(Function(g) New OutstandingInvoice(g)).ToList()
    End Function

    Private Shared Function LoadRows(conn As MySqlConnection, filter As RevenueFilter, ByRef truncated As Boolean) As List(Of RevenueRow)
        Dim where As New List(Of String)
        Dim byInvoice As Boolean = Not String.IsNullOrEmpty(filter.InvoiceNo)
        If filter.Outstanding Then
            where.Add("b.balance > 0 AND r.is_deleted = 0 AND r.is_duplicate = 0 AND r.is_rejected = 0")   ' the rows v_invoice_balances counts
        ElseIf byInvoice Then
            where.Add("r.invoice_no = @inv")                       ' every row of the invoice, any review state
        Else
            where.Add(TxDateSql & " >= @from AND " & TxDateSql & " < @to")
            Select Case filter.Review
                Case RevenueReview.Pending : where.Add("r.is_deleted = 0 AND r.is_duplicate = 0 AND r.is_verified = 0 AND r.is_rejected = 0")
                Case RevenueReview.Rejected : where.Add("r.is_deleted = 0 AND r.is_duplicate = 0 AND r.is_rejected = 1")
                Case RevenueReview.Approved : where.Add("r.is_deleted = 0 AND r.is_duplicate = 0 AND r.is_verified = 1")
                Case RevenueReview.Duplicates : where.Add("r.is_deleted = 0 AND r.is_duplicate = 1")
                Case RevenueReview.Deleted : where.Add("r.is_deleted = 1")
                Case Else : where.Add("r.is_deleted = 0")
            End Select
            Select Case filter.Status
                Case RevenueStatusFilter.Paid : where.Add(BalanceSql & " <= 0")
                Case RevenueStatusFilter.PartiallyPaid : where.Add(BalanceSql & " > 0 AND " & PaidSql & " > 0")
                Case RevenueStatusFilter.Unpaid : where.Add(BalanceSql & " > 0 AND " & PaidSql & " <= 0")
                Case RevenueStatusFilter.WithBalance : where.Add("b.balance > 0")   ' exactly the invoices behind Outstanding
            End Select
            If Not String.IsNullOrEmpty(filter.ServiceName) Then where.Add("r.service_name = @svc")
            If Not String.IsNullOrEmpty(filter.MethodName) Then where.Add("pm.name = @pm")
            If Not String.IsNullOrWhiteSpace(filter.Search) Then
                where.Add("(r.customer_name LIKE @q OR r.invoice_no LIKE @q OR r.transaction_no LIKE @q OR r.reference_no LIKE @q)")
            End If
        End If
        Dim sql As String = RowsSelect & "WHERE " & String.Join(" AND ", where) &
                            If(filter.Outstanding, " ORDER BY inv_due IS NULL, inv_due, r.invoice_no, r.id",
                               If(byInvoice, " ORDER BY tx_date, r.id", " ORDER BY tx_date DESC, r.id DESC")) & " LIMIT @limit"
        Dim limit As Integer = If(filter.Outstanding, Integer.MaxValue - 1, RowLimit)

        Dim list As New List(Of RevenueRow)
        Using cmd As New MySqlCommand(sql, conn)
            cmd.Parameters.AddWithValue("@inv", If(filter.InvoiceNo, ""))
            cmd.Parameters.AddWithValue("@from", filter.FromDate.Date)
            cmd.Parameters.AddWithValue("@to", filter.ToExclusive.Date)
            cmd.Parameters.AddWithValue("@svc", If(filter.ServiceName, ""))
            cmd.Parameters.AddWithValue("@pm", If(filter.MethodName, ""))
            cmd.Parameters.AddWithValue("@q", "%" & EscapeLike(If(filter.Search, "").Trim()) & "%")
            cmd.Parameters.AddWithValue("@limit", limit + 1)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    Dim balance As Decimal = Convert.ToDecimal(r("inv_balance"))
                    Dim paid As Decimal = Convert.ToDecimal(r("inv_paid"))
                    list.Add(New RevenueRow With {
                        .Id = Convert.ToInt32(r("id")),
                        .TransactionNo = Convert.ToString(r("transaction_no")),
                        .InvoiceNo = Convert.ToString(r("invoice_no")),
                        .CustomerName = Convert.ToString(r("customer_name")),
                        .ServiceName = Convert.ToString(r("service_name")),
                        .PackageName = Convert.ToString(r("package_name")),
                        .TransactionDate = Convert.ToDateTime(r("tx_date")).Date,
                        .PaymentDate = If(IsDBNull(r("payment_date")), CType(Nothing, Date?), Convert.ToDateTime(r("payment_date")).Date),
                        .InvoiceDate = Convert.ToDateTime(r("invoice_date")).Date,
                        .MethodName = Convert.ToString(r("method")),
                        .TermsDays = NullableInt(r("inv_terms")),
                        .DueDate = NullableDate(r("inv_due")),
                        .InvoiceTotal = Convert.ToDecimal(r("inv_total")),
                        .InvoicePaid = paid,
                        .InvoiceBalance = balance,
                        .Status = InvoiceStatus(balance, paid),
                        .AmountPaid = Convert.ToDecimal(r("amount_paid")),
                        .IsVerified = Convert.ToBoolean(r("is_verified")),
                        .IsRejected = Convert.ToBoolean(r("is_rejected")),
                        .RejectionReason = Convert.ToString(r("rejection_reason")),
                        .IsDuplicate = Convert.ToBoolean(r("is_duplicate")),
                        .IsDeleted = Convert.ToBoolean(r("is_deleted")),
                        .SourceRef = Convert.ToString(r("source_ref"))})
                End While
            End Using
        End Using
        truncated = list.Count > limit
        If truncated Then list.RemoveAt(list.Count - 1)
        Return list
    End Function

    ''' <summary>Paid / Partially Paid / Unpaid from the invoice's current balance.</summary>
    Public Shared Function InvoiceStatus(balance As Decimal, paid As Decimal) As String
        If balance <= 0D Then Return "Paid"
        Return If(paid > 0D, "Partially Paid", "Unpaid")
    End Function

    Private Shared Function EscapeLike(text As String) As String
        Return text.Replace("\", "\\").Replace("%", "\%").Replace("_", "\_")
    End Function

#End Region

#Region "Summary, period totals, breakdowns"

    Private Shared Function LoadSummary(conn As MySqlConnection, method As AccountingMethod, fromDate As Date, toExclusive As Date) As RevenueSummary
        Dim s As New RevenueSummary()
        ' Total Revenue: exactly what the dashboard's Total Revenue tile adds up for the same dates.
        Dim days As List(Of DailyTotal) = FinancialService.GetDailyTotals(conn, method, fromDate, toExclusive)
        s.TotalRevenue = FinancialService.Sum(days, fromDate, toExclusive).Revenue

        Dim tx As Tuple(Of Integer, Decimal) = CountAndAmount(conn, ReportRules.TransactionRevenueSql(method), fromDate, toExclusive)
        s.Transactions = tx.Item1
        s.TransactionRevenue = tx.Item2
        s.JournalAdjustments = s.TotalRevenue - s.TransactionRevenue

        Dim payments As Tuple(Of Integer, Decimal) =
            If(method = AccountingMethod.Cash, tx, CountAndAmount(conn, ReportRules.TransactionRevenueSql(AccountingMethod.Cash), fromDate, toExclusive))
        s.PaymentsCount = payments.Item1
        s.PaymentsReceived = payments.Item2

        ' Outstanding: the same query as the dashboard's Receivables tile (all open invoices, any date).
        Using cmd As New MySqlCommand(
            "SELECT COUNT(*) AS n, COALESCE(SUM(balance), 0) AS amount, COALESCE(SUM(overdue_balance), 0) AS overdue FROM v_invoice_balances WHERE balance > 0", conn)
            Using r = cmd.ExecuteReader()
                r.Read()
                s.OpenInvoices = Convert.ToInt32(r("n"))
                s.Outstanding = Convert.ToDecimal(r("amount"))
                s.OverdueReceivables = Convert.ToDecimal(r("overdue"))
            End Using
        End Using

        Using cmd As New MySqlCommand(
            "SELECT COALESCE(SUM(is_verified = 0 AND is_rejected = 0 AND is_duplicate = 0), 0) AS pending, COALESCE(SUM(is_duplicate = 1), 0) AS dups " &
            "FROM revenue_transactions r WHERE r.is_deleted = 0 AND " & TxDateSql & " >= @from AND " & TxDateSql & " < @to", conn)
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

    Private Shared Function CountAndAmount(conn As MySqlConnection, sql As String, fromDate As Date, toExclusive As Date) As Tuple(Of Integer, Decimal)
        Using cmd As New MySqlCommand(sql, conn)
            cmd.Parameters.AddWithValue("@from", fromDate.Date)
            cmd.Parameters.AddWithValue("@to", toExclusive.Date)
            Using r = cmd.ExecuteReader()
                r.Read()
                Return Tuple.Create(Convert.ToInt32(r("transactions")), Convert.ToDecimal(r("amount")))
            End Using
        End Using
    End Function

    ''' <summary>
    ''' Daily / Weekly / Monthly / Annual = today, this week, this month, this fiscal year: the same
    ''' ranges and rules as the dashboard's Today / Week / Month / Year switch, so the numbers match.
    ''' </summary>
    Private Shared Function LoadPeriodTotals(conn As MySqlConnection, o As PageOptions) As List(Of RevenuePeriodTotal)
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
                .Amount = FinancialService.Sum(days, ranges(i).Start, ranges(i).EndExclusive).Revenue})
        Next
        Return list
    End Function

    Private Shared Function LoadBreakdown(conn As MySqlConnection, method As AccountingMethod, dimension As RevenueDimension,
                                          fromDate As Date, toExclusive As Date) As RevenueBreakdown
        Dim b As New RevenueBreakdown With {.Dimension = dimension}
        Using cmd As New MySqlCommand(ReportRules.RevenueBreakdownSql(method, dimension), conn)
            cmd.Parameters.AddWithValue("@from", fromDate.Date)
            cmd.Parameters.AddWithValue("@to", toExclusive.Date)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    b.Items.Add(New ServiceRevenue With {
                        .Name = Convert.ToString(r("name")),
                        .Amount = Convert.ToDecimal(r("amount")),
                        .Transactions = Convert.ToInt32(r("transactions"))})
                End While
            End Using
        End Using
        Return b
    End Function

#End Region

#Region "Details"

    Public Shared Function GetDetail(id As Integer) As RevenueDetail
        Const sql As String =
            "SELECT r.*, rc.name AS category_name, COALESCE(pm.name, '') AS method_name, " &
            "       COALESCE(c.contact_no, '') AS customer_contact, COALESCE(c.email, '') AS customer_email, " &
            "       COALESCE(vu.full_name, '') AS verified_by_name, COALESCE(ju.full_name, '') AS rejected_by_name, COALESCE(du.full_name, '') AS deleted_by_name, " &
            "       COALESCE(iu.full_name, '') AS imported_by_name, COALESCE(o.transaction_no, '') AS duplicate_of_no, " &
            "       COALESCE(b.invoice_total, r.invoice_total) AS inv_total, COALESCE(b.total_paid, r.amount_paid) AS inv_paid, " &
            "       COALESCE(b.balance, r.balance_after) AS inv_balance, " &
            "       COALESCE(b.credit_terms_days, r.credit_terms_days) AS inv_terms, COALESCE(b.due_date, r.due_date) AS inv_due, " &
            "       (SELECT ap.period_name FROM accounting_periods ap WHERE ap.status = 'Closed' " &
            "          AND COALESCE(r.payment_date, r.invoice_date) BETWEEN ap.start_date AND ap.end_date LIMIT 1) AS closed_period " &
            "FROM revenue_transactions r " &
            "JOIN revenue_categories rc ON rc.id = r.revenue_category_id " &
            "LEFT JOIN payment_methods pm ON pm.id = r.payment_method_id " &
            "LEFT JOIN customers c ON c.id = r.customer_id " &
            "LEFT JOIN users vu ON vu.id = r.verified_by " &
            "LEFT JOIN users ju ON ju.id = r.rejected_by " &
            "LEFT JOIN users du ON du.id = r.deleted_by " &
            "LEFT JOIN users iu ON iu.id = r.imported_by " &
            "LEFT JOIN revenue_transactions o ON o.id = r.duplicate_of_id " &
            "LEFT JOIN v_invoice_balances b ON b.invoice_no = r.invoice_no " &
            "WHERE r.id = @id"
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@id", id)
                Using r = cmd.ExecuteReader()
                    If Not r.Read() Then Return Nothing
                    Dim balance As Decimal = Convert.ToDecimal(r("inv_balance"))
                    Dim paid As Decimal = Convert.ToDecimal(r("inv_paid"))
                    Return New RevenueDetail With {
                        .Id = id,
                        .TransactionNo = Str(r("transaction_no")),
                        .SourceSystem = Str(r("source_system")),
                        .SourceRef = Str(r("source_ref")),
                        .InvoiceNo = Str(r("invoice_no")),
                        .InvoiceDate = Convert.ToDateTime(r("invoice_date")).Date,
                        .TermsDays = NullableInt(r("inv_terms")),
                        .DueDate = NullableDate(r("inv_due")),
                        .CustomerName = Str(r("customer_name")),
                        .CustomerContact = Str(r("customer_contact")),
                        .CustomerEmail = Str(r("customer_email")),
                        .ServiceName = Str(r("service_name")),
                        .PackageName = Str(r("package_name")),
                        .CategoryName = Str(r("category_name")),
                        .PaymentDate = NullableDate(r("payment_date")),
                        .MethodName = Str(r("method_name")),
                        .ReferenceNo = Str(r("reference_no")),
                        .AmountPaid = Convert.ToDecimal(r("amount_paid")),
                        .BalanceAfter = Convert.ToDecimal(r("balance_after")),
                        .PaymentStatus = Str(r("payment_status")),
                        .InvoiceTotal = Convert.ToDecimal(r("inv_total")),
                        .InvoicePaid = paid,
                        .InvoiceBalance = balance,
                        .InvoiceStatus = InvoiceStatus(balance, paid),
                        .IsVerified = Convert.ToBoolean(r("is_verified")),
                        .VerifiedBy = Str(r("verified_by_name")),
                        .VerifiedAt = NullableDateTime(r("verified_at")),
                        .IsRejected = Convert.ToBoolean(r("is_rejected")),
                        .RejectedBy = Str(r("rejected_by_name")),
                        .RejectedAt = NullableDateTime(r("rejected_at")),
                        .RejectionReason = Str(r("rejection_reason")),
                        .IsDuplicate = Convert.ToBoolean(r("is_duplicate")),
                        .DuplicateOfNo = Str(r("duplicate_of_no")),
                        .DuplicateNote = Str(r("duplicate_note")),
                        .IsDeleted = Convert.ToBoolean(r("is_deleted")),
                        .DeletedBy = Str(r("deleted_by_name")),
                        .DeletedAt = NullableDateTime(r("deleted_at")),
                        .DeleteReason = Str(r("delete_reason")),
                        .ImportedBy = Str(r("imported_by_name")),
                        .ImportedAt = Convert.ToDateTime(r("imported_at")),
                        .Notes = Str(r("notes")),
                        .ClosedPeriodName = Str(r("closed_period"))}
                End Using
            End Using
        End Using
    End Function

    ''' <summary>audit_log rows for one revenue record, oldest first.</summary>
    Public Shared Function GetHistory(id As Integer) As List(Of AuditEntry)
        Return AuditService.GetHistory(Table, id)
    End Function

    Private Shared Function Str(v As Object) As String
        Return If(v Is Nothing OrElse IsDBNull(v), "", Convert.ToString(v))
    End Function

    Private Shared Function NullableInt(v As Object) As Integer?
        Return If(v Is Nothing OrElse IsDBNull(v), CType(Nothing, Integer?), Convert.ToInt32(v))
    End Function

    Private Shared Function NullableDate(v As Object) As Date?
        Return If(v Is Nothing OrElse IsDBNull(v), CType(Nothing, Date?), Convert.ToDateTime(v).Date)
    End Function

    Private Shared Function NullableDateTime(v As Object) As DateTime?
        Return If(v Is Nothing OrElse IsDBNull(v), CType(Nothing, DateTime?), Convert.ToDateTime(v))
    End Function

#End Region

#Region "Actions"

    ''' <summary>The row as it is inside the action's transaction (locked FOR UPDATE).</summary>
    Private NotInheritable Class RowState
        Public Id As Integer
        Public TransactionNo As String
        Public InvoiceNo As String
        Public AmountPaid As Decimal
        Public PaymentDate As Date?
        Public FactDate As Date
        Public IsVerified As Boolean
        Public IsRejected As Boolean
        Public RejectionReason As String
        Public IsDuplicate As Boolean
        Public IsDeleted As Boolean
        Public DuplicateOfId As Integer?
        Public DuplicateNote As String
        Public SourceRef As String
        Public IsClosed As Boolean
        Public ClosedPeriod As String

        Public ReadOnly Property ApprovalText As String
            Get
                Return RevenueRules.ApprovalText(IsVerified, IsRejected)
            End Get
        End Property
    End Class

    ''' <summary>
    ''' Approves each row: it counts in the totals from now on. ADMIN ONLY, checked here as well as by hiding the
    ''' button. Pending rows, and Rejected ones when the administrator changes their mind. Rows that can't be
    ''' approved are listed in Refused with the reason.
    ''' </summary>
    Public Shared Function Approve(ids As IEnumerable(Of Integer)) As RevenueActionResult
        RequireAdmin("approve income records")
        Dim result As New RevenueActionResult()
        For Each id In ids.Distinct()
            Try
                Dim st As RowState = RunAction(id, "approved",
                    Sub(conn, tx, s)
                        If s.IsDeleted Then Throw New RevenueActionException($"{s.TransactionNo} was resolved (deleted); it can't be approved.")
                        If s.IsDuplicate Then
                            Throw New RevenueActionException($"{s.TransactionNo} is flagged as a likely duplicate. Unflag it first if it is a real payment.")
                        End If
                        If s.IsVerified Then Throw New RevenueActionException($"{s.TransactionNo} is already approved.")
                        Execute(conn, tx, "UPDATE revenue_transactions SET is_verified = 1, verified_by = @u, verified_at = NOW(), " &
                                          "is_rejected = 0, rejected_by = NULL, rejected_at = NULL, rejection_reason = NULL WHERE id = @id",
                                "@u", Session.CurrentUser.Id, "@id", s.Id)
                        AuditService.Log(conn, tx, AuditService.Actions.Approve, Table, s.Id,
                                         AuditService.Values("status", s.ApprovalText),
                                         AuditService.Values("status", RevenueRules.TextApproved, "approved_by", Session.CurrentUser.Username,
                                                             "approved_at", DateTime.Now),
                                         $"Approved {s.TransactionNo} ({s.InvoiceNo}, {Formatters.Peso(s.AmountPaid)}): now counts in the totals.")
                    End Sub)
                result.Done.Add(st.TransactionNo)
            Catch ex As RevenueActionException
                result.Refused.Add(ex.Message)
            End Try
        Next
        Return result
    End Function

    ''' <summary>
    ''' Rejects each Pending row with a reason. ADMIN ONLY. The row stays (nothing is deleted) but counts nowhere,
    ''' not even as paid on its invoice. Rows that can't be rejected are listed in Refused.
    ''' </summary>
    Public Shared Function Reject(ids As IEnumerable(Of Integer), reason As String) As RevenueActionResult
        RequireAdmin("reject income records")
        Dim why As String = If(reason, "").Trim()
        If why.Length = 0 Then Throw New RevenueActionException("Type the reason for rejecting it.")
        If why.Length > RevenueRules.MaxRejectionLength Then why = why.Substring(0, RevenueRules.MaxRejectionLength)
        Dim result As New RevenueActionResult()
        For Each id In ids.Distinct()
            Try
                Dim st As RowState = RunAction(id, "rejected",
                    Sub(conn, tx, s)
                        If s.IsDeleted Then Throw New RevenueActionException($"{s.TransactionNo} was resolved (deleted); it can't be rejected.")
                        If s.IsDuplicate Then
                            Throw New RevenueActionException($"{s.TransactionNo} is flagged as a likely duplicate. Resolve it, or unflag it first.")
                        End If
                        If s.IsVerified Then Throw New RevenueActionException($"{s.TransactionNo} is already approved, so it can't be rejected.")
                        If s.IsRejected Then Throw New RevenueActionException($"{s.TransactionNo} is already rejected.")
                        Execute(conn, tx, "UPDATE revenue_transactions SET is_rejected = 1, rejected_by = @u, rejected_at = NOW(), rejection_reason = @why WHERE id = @id",
                                "@u", Session.CurrentUser.Id, "@why", why, "@id", s.Id)
                        AuditService.Log(conn, tx, AuditService.Actions.Reject, Table, s.Id,
                                         AuditService.Values("status", s.ApprovalText),
                                         AuditService.Values("status", RevenueRules.TextRejected, "rejected_by", Session.CurrentUser.Username,
                                                             "rejected_at", DateTime.Now, "rejection_reason", why),
                                         $"Rejected {s.TransactionNo} ({s.InvoiceNo}, {Formatters.Peso(s.AmountPaid)}): {why}")
                    End Sub)
                result.Done.Add(st.TransactionNo)
            Catch ex As RevenueActionException
                result.Refused.Add(ex.Message)
            End Try
        Next
        Return result
    End Function

    Private Shared Sub RequireAdmin(what As String)
        If Not Session.IsLoggedIn Then Throw New RevenueActionException("You are not logged in.")
        If Not Session.IsAdmin Then
            AppLog.Warn($"{Session.CurrentUser.Username} was refused: {what}; administrators only.")
            Throw New RevenueActionException($"Only the administrator (owner) can {what}.")
        End If
    End Sub

    ''' <summary>
    ''' Flags a row as a likely duplicate. Staff: Pending rows only. Administrator: any row; an Approved row leaves
    ''' the totals and becomes Pending again once unflagged. Links it to the earlier matching row when there is one.
    ''' </summary>
    Public Shared Sub FlagDuplicate(id As Integer, note As String)
        RunAction(id, "flagged",
            Sub(conn, tx, s)
                If s.IsDeleted Then Throw New RevenueActionException($"{s.TransactionNo} was resolved (deleted) already.")
                If s.IsDuplicate Then Throw New RevenueActionException($"{s.TransactionNo} is already flagged as a likely duplicate.")
                If Not Session.IsAdmin AndAlso (s.IsVerified OrElse s.IsRejected) Then
                    Throw New RevenueActionException(
                        $"{s.TransactionNo} is {s.ApprovalText.ToLowerInvariant()}. Only the administrator (owner) can flag it as a duplicate; staff can flag Pending records only.")
                End If
                Dim match As Tuple(Of Integer, String) = FindEarlierMatch(conn, tx, s)
                Dim text As String = If(note, "").Trim()
                If text.Length = 0 Then
                    text = If(match Is Nothing, "Flagged by " & Session.CurrentUser.FullName,
                              "Same invoice, amount and payment date as " & match.Item2)
                End If
                If text.Length > 255 Then text = text.Substring(0, 255)
                Execute(conn, tx,
                        "UPDATE revenue_transactions SET is_duplicate = 1, duplicate_of_id = @of, duplicate_note = @note, " &
                        "is_verified = 0, verified_by = NULL, verified_at = NULL, " &
                        "is_rejected = 0, rejected_by = NULL, rejected_at = NULL, rejection_reason = NULL WHERE id = @id",
                        "@of", If(match Is Nothing, DBNull.Value, CObj(match.Item1)), "@note", text, "@id", s.Id)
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
                If s.IsDeleted Then Throw New RevenueActionException($"{s.TransactionNo} was resolved (deleted); it can't be unflagged.")
                If Not s.IsDuplicate Then Throw New RevenueActionException($"{s.TransactionNo} is not flagged as a duplicate.")
                Execute(conn, tx,
                        "UPDATE revenue_transactions SET is_duplicate = 0, duplicate_of_id = NULL, duplicate_note = NULL WHERE id = @id",
                        "@id", s.Id)
                AuditService.Log(conn, tx, AuditService.Actions.UnflagDuplicate, Table, s.Id,
                                 AuditService.Values("is_duplicate", True, "duplicate_note", s.DuplicateNote),
                                 AuditService.Values("is_duplicate", False),
                                 $"Unflagged {s.TransactionNo}: not a duplicate. It is Pending: the administrator still has to approve it.")
            End Sub)
    End Sub

    ''' <summary>
    ''' Resolves a flagged duplicate by soft delete (is_deleted = 1, who, when, why). ADMIN ONLY: checked
    ''' here as well as by hiding the button. Only rows flagged as likely duplicates can be resolved.
    ''' </summary>
    Public Shared Sub ResolveDuplicate(id As Integer, reason As String)
        If Not Session.IsAdmin Then
            AppLog.Warn($"{If(Session.CurrentUser?.Username, "?")} was refused resolving revenue #{id} (administrators only).")
            Throw New RevenueActionException(
                "Only the administrator (owner) can resolve duplicates. Leave it flagged; it doesn't count in any total while it is flagged.")
        End If
        Dim why As String = If(reason, "").Trim()
        If why.Length = 0 Then Throw New RevenueActionException("Type the reason for resolving this duplicate.")
        If why.Length > 255 Then why = why.Substring(0, 255)
        RunAction(id, "resolved",
            Sub(conn, tx, s)
                If s.IsDeleted Then Throw New RevenueActionException($"{s.TransactionNo} was resolved already.")
                If Not s.IsDuplicate Then
                    Throw New RevenueActionException($"{s.TransactionNo} is not flagged as a likely duplicate. Only flagged duplicates can be resolved.")
                End If
                Execute(conn, tx,
                        "UPDATE revenue_transactions SET is_deleted = 1, deleted_by = @u, deleted_at = NOW(), delete_reason = @why WHERE id = @id",
                        "@u", Session.CurrentUser.Id, "@why", why, "@id", s.Id)
                AuditService.Log(conn, tx, AuditService.Actions.Delete, Table, s.Id,
                                 AuditService.Values("is_deleted", False, "is_duplicate", True),
                                 AuditService.Values("is_deleted", True, "deleted_by", Session.CurrentUser.Username,
                                                     "deleted_at", DateTime.Now, "delete_reason", why),
                                 $"Resolved duplicate {s.TransactionNo} (soft delete): {why}")
            End Sub)
    End Sub

    ''' <summary>
    ''' Runs one action in a transaction: locks the row, refuses it when the row is in a closed accounting
    ''' period (friendly message instead of the trigger error), runs the change + audit row, commits.
    ''' verb completes "so it can't be ...".
    ''' </summary>
    Private Shared Function RunAction(id As Integer, verb As String,
                                      work As Action(Of MySqlConnection, MySqlTransaction, RowState)) As RowState
        If Not Session.IsLoggedIn Then Throw New RevenueActionException("You are not logged in.")
        Dim st As RowState = Nothing
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    st = LockRow(conn, tx, id)
                    If st Is Nothing Then Throw New RevenueActionException("This record no longer exists. Press F5 to reload the list.")
                    If st.IsClosed Then Throw New RevenueActionException(ClosedMessage(st, verb))
                    work(conn, tx, st)
                    tx.Commit()
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1644
            ' The database's own closed-period rule (trigger) caught it: same message, not the raw error.
            Throw New RevenueActionException(If(st IsNot Nothing, ClosedMessage(st, verb),
                                                "This record is in a closed accounting period. Closed periods are read-only."))
        End Try
        Return st
    End Function

    Private Shared Function ClosedMessage(st As RowState, verb As String) As String
        Dim period As String = If(String.IsNullOrEmpty(st.ClosedPeriod), "a closed accounting period", st.ClosedPeriod & ", a closed accounting period")
        Return $"{st.TransactionNo} is dated {st.FactDate.ToString("MMM d, yyyy", Formatters.Culture)}, in {period}. " &
               $"Closed periods are read-only, so it can't be {verb}. The administrator can reopen the period in Settings > Accounting Periods if a correction is really needed."
    End Function

    Private Shared Function LockRow(conn As MySqlConnection, tx As MySqlTransaction, id As Integer) As RowState
        Const sql As String =
            "SELECT r.id, r.transaction_no, r.invoice_no, r.amount_paid, r.payment_date, r.source_ref, " &
            "       COALESCE(r.payment_date, r.invoice_date) AS fact_date, r.is_verified, r.is_duplicate, r.is_deleted, " &
            "       r.is_rejected, COALESCE(r.rejection_reason, '') AS rejection_reason, r.duplicate_of_id, COALESCE(r.duplicate_note, '') AS duplicate_note, " &
            "       fn_period_is_closed(COALESCE(r.payment_date, r.invoice_date)) AS is_closed, " &
            "       (SELECT ap.period_name FROM accounting_periods ap WHERE ap.status = 'Closed' " &
            "          AND COALESCE(r.payment_date, r.invoice_date) BETWEEN ap.start_date AND ap.end_date LIMIT 1) AS closed_period " &
            "FROM revenue_transactions r WHERE r.id = @id FOR UPDATE"
        Using cmd As New MySqlCommand(sql, conn, tx)
            cmd.Parameters.AddWithValue("@id", id)
            Using r = cmd.ExecuteReader()
                If Not r.Read() Then Return Nothing
                Return New RowState With {
                    .Id = Convert.ToInt32(r("id")),
                    .TransactionNo = Convert.ToString(r("transaction_no")),
                    .InvoiceNo = Convert.ToString(r("invoice_no")),
                    .AmountPaid = Convert.ToDecimal(r("amount_paid")),
                    .PaymentDate = NullableDate(r("payment_date")),
                    .SourceRef = Convert.ToString(r("source_ref")),
                    .FactDate = Convert.ToDateTime(r("fact_date")).Date,
                    .IsVerified = Convert.ToBoolean(r("is_verified")),
                    .IsRejected = Convert.ToBoolean(r("is_rejected")),
                    .RejectionReason = Convert.ToString(r("rejection_reason")),
                    .IsDuplicate = Convert.ToBoolean(r("is_duplicate")),
                    .IsDeleted = Convert.ToBoolean(r("is_deleted")),
                    .DuplicateOfId = If(IsDBNull(r("duplicate_of_id")), CType(Nothing, Integer?), Convert.ToInt32(r("duplicate_of_id"))),
                    .DuplicateNote = Convert.ToString(r("duplicate_note")),
                    .IsClosed = Convert.ToInt32(r("is_closed")) = 1,
                    .ClosedPeriod = Str(r("closed_period"))}
            End Using
        End Using
    End Function

    ''' <summary>Earlier row with the same invoice, amount and payment date (the import's duplicate rule).</summary>
    Private Shared Function FindEarlierMatch(conn As MySqlConnection, tx As MySqlTransaction, s As RowState) As Tuple(Of Integer, String)
        If s.AmountPaid <= 0D OrElse Not s.PaymentDate.HasValue Then Return Nothing
        Const sql As String =
            "SELECT id, transaction_no FROM revenue_transactions " &
            "WHERE invoice_no = @inv AND amount_paid = @amt AND payment_date = @d AND id < @id AND is_deleted = 0 AND is_rejected = 0 " &
            "ORDER BY is_duplicate, id LIMIT 1"
        Using cmd As New MySqlCommand(sql, conn, tx)
            cmd.Parameters.AddWithValue("@inv", s.InvoiceNo)
            cmd.Parameters.AddWithValue("@amt", s.AmountPaid)
            cmd.Parameters.AddWithValue("@d", s.PaymentDate.Value)
            cmd.Parameters.AddWithValue("@id", s.Id)
            Using r = cmd.ExecuteReader()
                If r.Read() Then Return Tuple.Create(Convert.ToInt32(r("id")), Convert.ToString(r("transaction_no")))
            End Using
        End Using
        Return Nothing
    End Function

    ''' <summary>Runs a statement with name/value parameter pairs.</summary>
    Private Shared Sub Execute(conn As MySqlConnection, tx As MySqlTransaction, sql As String, ParamArray pairs As Object())
        Using cmd As New MySqlCommand(sql, conn, tx)
            For i As Integer = 0 To pairs.Length - 2 Step 2
                cmd.Parameters.AddWithValue(Convert.ToString(pairs(i), CultureInfo.InvariantCulture), pairs(i + 1))
            Next
            If cmd.ExecuteNonQuery() <> 1 Then Throw New RevenueActionException("The record changed while you were working. Press F5 and try again.")
        End Using
    End Sub

#End Region

End Class
