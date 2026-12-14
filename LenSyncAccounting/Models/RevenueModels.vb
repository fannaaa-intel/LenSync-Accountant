''' <summary>Which revenue rows the grid shows, by review state.</summary>
Public Enum RevenueReview
    ''' <summary>Everything except resolved (soft-deleted) rows.</summary>
    All
    ''' <summary>Waiting for the administrator.</summary>
    Pending
    ''' <summary>Counts in the totals (is_verified = 1).</summary>
    Approved
    ''' <summary>Sent back by the administrator with a reason.</summary>
    Rejected
    Duplicates
    ''' <summary>Resolved duplicates and other soft-deleted rows.</summary>
    Deleted
End Enum

''' <summary>Invoice payment status filter (derived from v_invoice_balances, like the grid's Status column).</summary>
Public Enum RevenueStatusFilter
    All
    Paid
    PartiallyPaid
    Unpaid
    ''' <summary>Partially paid or unpaid: the invoices behind Outstanding / Receivables.</summary>
    WithBalance
End Enum

''' <summary>What a revenue breakdown groups by.</summary>
Public Enum RevenueDimension
    Service
    Package
    Method
    Customer
End Enum

''' <summary>Filters of the Receivables screen. Dates: [FromDate, ToExclusive) on the transaction date
''' (payment date, or invoice date for an invoice with nothing paid yet).</summary>
Public Class RevenueFilter
    Public Property FromDate As Date
    Public Property ToExclusive As Date
    Public Property Search As String = ""
    Public Property ServiceName As String = ""
    Public Property MethodName As String = ""
    Public Property Status As RevenueStatusFilter = RevenueStatusFilter.All
    Public Property Review As RevenueReview = RevenueReview.All
    ''' <summary>Only the rows of this invoice (View invoice); every review state included.</summary>
    Public Property InvoiceNo As String = ""
    ''' <summary>Only the records behind open invoices (every date, the other filters are ignored), soonest due first.</summary>
    Public Property Outstanding As Boolean
End Class

''' <summary>
''' One unpaid or partly paid invoice (Receivables > Outstanding): the figures of v_invoice_balances, so the list adds
''' up to the dashboard's Receivables. Records are the payments / billing rows that make up the balance (Pending and
''' Approved; rejected, flagged and resolved ones don't count), oldest first.
''' </summary>
Public Class OutstandingInvoice
    Public ReadOnly Property Records As List(Of RevenueRow)

    Public Sub New(records As IEnumerable(Of RevenueRow))
        Me.Records = records.OrderBy(Function(r) r.Id).ToList()
    End Sub

    ''' <summary>The newest record: what Details opens, and the invoice's figures (the same on every record).</summary>
    Public ReadOnly Property Newest As RevenueRow
        Get
            Return Records(Records.Count - 1)
        End Get
    End Property

    Public ReadOnly Property InvoiceNo As String
        Get
            Return Newest.InvoiceNo
        End Get
    End Property

    Public ReadOnly Property DaysOverdue As Integer?
        Get
            Return CreditTerms.DaysOverdue(Newest.DueDate, Newest.InvoiceBalance)
        End Get
    End Property

    Public ReadOnly Property PendingRecords As Integer
        Get
            Return Records.Where(Function(r) r.IsPending).Count()
        End Get
    End Property

    ''' <summary>Pending while any of its records waits for the administrator.</summary>
    Public ReadOnly Property ReviewText As String
        Get
            Return If(PendingRecords > 0, RevenueRules.TextPending, RevenueRules.TextApproved)
        End Get
    End Property

    Public Function Matches(search As String) As Boolean
        Dim q As String = If(search, "").Trim()
        If q.Length = 0 Then Return True
        Return Records.Any(Function(r) {r.InvoiceNo, r.CustomerName, r.ServiceName, r.PackageName, r.TransactionNo, r.SourceRef}.
                               Any(Function(t) If(t, "").IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0))
    End Function
End Class

''' <summary>One row of the revenue grid. Total / Paid / Balance are the invoice's figures from v_invoice_balances.</summary>
Public Class RevenueRow
    Public Property Id As Integer
    Public Property TransactionNo As String = ""
    Public Property InvoiceNo As String = ""
    Public Property CustomerName As String = ""
    Public Property ServiceName As String = ""
    Public Property PackageName As String = ""
    ''' <summary>Payment date, or the invoice date when nothing was paid in this transaction.</summary>
    Public Property TransactionDate As Date
    Public Property PaymentDate As Date?
    Public Property InvoiceDate As Date
    Public Property MethodName As String = ""
    ''' <summary>The invoice's credit terms and due date (Nothing = none recorded).</summary>
    Public Property TermsDays As Integer?
    Public Property DueDate As Date?
    Public Property InvoiceTotal As Decimal
    Public Property InvoicePaid As Decimal
    Public Property InvoiceBalance As Decimal
    ''' <summary>Paid / Partially Paid / Unpaid, from the invoice's current balance.</summary>
    Public Property Status As String = ""
    ''' <summary>Amount of this one billing transaction.</summary>
    Public Property AmountPaid As Decimal
    ''' <summary>Approved by the administrator (is_verified).</summary>
    Public Property IsVerified As Boolean
    Public Property IsRejected As Boolean
    Public Property RejectionReason As String = ""
    Public Property IsDuplicate As Boolean
    Public Property IsDeleted As Boolean
    ''' <summary>Billing reference (e.g. BP-10117): tells apart two rows of the same invoice.</summary>
    Public Property SourceRef As String = ""

    Public ReadOnly Property IsOverdue As Boolean
        Get
            Return Not IsDeleted AndAlso CreditTerms.IsOverdue(DueDate, InvoiceBalance)
        End Get
    End Property

    ''' <summary>"Wedding Photography · Wedding Basic Package" or just the service.</summary>
    Public ReadOnly Property ServicePackage As String
        Get
            Return If(String.IsNullOrEmpty(PackageName), ServiceName, ServiceName & " · " & PackageName)
        End Get
    End Property

    ''' <summary>Pending / Approved / Rejected / Likely duplicate / Resolved.</summary>
    Public ReadOnly Property ReviewText As String
        Get
            Return RevenueRules.ReviewText(IsVerified, IsRejected, IsDuplicate, IsDeleted)
        End Get
    End Property

    ''' <summary>Waiting for the administrator: not approved, rejected, flagged or deleted. Only these can be rejected.</summary>
    Public ReadOnly Property IsPending As Boolean
        Get
            Return CanApprove AndAlso Not IsRejected
        End Get
    End Property

    ''' <summary>Can be approved now (Pending, or Rejected when the administrator changes their mind).</summary>
    Public ReadOnly Property CanApprove As Boolean
        Get
            Return Not IsVerified AndAlso Not IsDuplicate AndAlso Not IsDeleted
        End Get
    End Property

    ''' <summary>Staff may flag only Pending records as duplicates; the administrator may flag any.</summary>
    Public Function CanFlag(isAdmin As Boolean) As Boolean
        Return Not IsDeleted AndAlso Not IsDuplicate AndAlso (isAdmin OrElse IsPending)
    End Function
End Class

''' <summary>Review-state wording shared by the grid, the details dialog and the audit text.</summary>
Public NotInheritable Class RevenueRules
    Private Sub New()
    End Sub

    Public Const TextApproved As String = "Approved"
    Public Const TextPending As String = "Pending"
    Public Const TextRejected As String = "Rejected"
    Public Const TextDuplicate As String = "Likely duplicate"
    Public Const TextResolved As String = "Resolved"

    ''' <summary>Longest rejection_reason.</summary>
    Public Const MaxRejectionLength As Integer = 255

    Public Shared Function ReviewText(isVerified As Boolean, isRejected As Boolean, isDuplicate As Boolean, isDeleted As Boolean) As String
        If isDeleted Then Return TextResolved
        If isDuplicate Then Return TextDuplicate
        Return ApprovalText(isVerified, isRejected)
    End Function

    ''' <summary>Pending / Approved / Rejected.</summary>
    Public Shared Function ApprovalText(isVerified As Boolean, isRejected As Boolean) As String
        Return If(isVerified, TextApproved, If(isRejected, TextRejected, TextPending))
    End Function
End Class

''' <summary>The five summary cards. Each says which records it counts.</summary>
Public Class RevenueSummary
    ''' <summary>ReportRules revenue for the range: approved transactions + posted journal lines (same as the dashboard).</summary>
    Public Property TotalRevenue As Decimal
    ''' <summary>Part of TotalRevenue that comes from posted journal entries.</summary>
    Public Property JournalAdjustments As Decimal
    ''' <summary>Approved payments received in the range (amount_paid on payment_date).</summary>
    Public Property PaymentsReceived As Decimal
    Public Property PaymentsCount As Integer
    ''' <summary>All open invoices from v_invoice_balances (any date, approved or not): the dashboard's Receivables.</summary>
    Public Property Outstanding As Decimal
    ''' <summary>The part of it whose due date has passed.</summary>
    Public Property OverdueReceivables As Decimal
    Public Property OpenInvoices As Integer
    ''' <summary>Approved payments (cash basis) or approved invoices (accrual basis) in the range.</summary>
    Public Property Transactions As Integer
    ''' <summary>Revenue of those transactions (journal lines left out), for the average.</summary>
    Public Property TransactionRevenue As Decimal
    ''' <summary>Rows in the range not counted yet: pending, and flagged as likely duplicates.</summary>
    Public Property UnverifiedInRange As Integer
    Public Property DuplicatesInRange As Integer

    Public ReadOnly Property AveragePerTransaction As Decimal
        Get
            Return If(Transactions = 0, 0D, Math.Round(TransactionRevenue / Transactions, 2))
        End Get
    End Property
End Class

''' <summary>Daily / weekly / monthly / annual revenue (today, this week, this month, this fiscal year).</summary>
Public Class RevenuePeriodTotal
    Public Property Label As String = ""
    Public Property Range As PeriodRange
    Public Property Amount As Decimal
End Class

''' <summary>One group of a breakdown: the full list, biggest first.</summary>
Public Class RevenueBreakdown
    Public Property Dimension As RevenueDimension
    Public Property Items As New List(Of ServiceRevenue)
End Class

''' <summary>Everything the Receivables screen shows, loaded in one go.</summary>
Public Class RevenuePageData
    Public Property Rows As New List(Of RevenueRow)
    ''' <summary>Open invoices matching the search, soonest due first (Summary.OpenInvoices counts all of them).</summary>
    Public Property Outstanding As New List(Of OutstandingInvoice)
    ''' <summary>True when more rows matched than the grid loads (RowLimit).</summary>
    Public Property Truncated As Boolean
    Public Property Summary As New RevenueSummary()
    Public Property PeriodTotals As New List(Of RevenuePeriodTotal)
    Public Property Breakdowns As New List(Of RevenueBreakdown)
    Public Property AccountingMethod As AccountingMethod
    Public Property LastImportAt As DateTime?
End Class

''' <summary>Full record for the details dialog.</summary>
Public Class RevenueDetail
    Public Property Id As Integer
    Public Property TransactionNo As String = ""
    Public Property SourceSystem As String = ""
    Public Property SourceRef As String = ""
    Public Property InvoiceNo As String = ""
    Public Property InvoiceDate As Date
    ''' <summary>The invoice's credit terms and due date (Nothing = none recorded).</summary>
    Public Property TermsDays As Integer?
    Public Property DueDate As Date?
    Public Property CustomerName As String = ""
    Public Property CustomerContact As String = ""
    Public Property CustomerEmail As String = ""
    Public Property ServiceName As String = ""
    Public Property PackageName As String = ""
    Public Property CategoryName As String = ""
    Public Property PaymentDate As Date?
    Public Property MethodName As String = ""
    Public Property ReferenceNo As String = ""
    Public Property AmountPaid As Decimal
    Public Property BalanceAfter As Decimal
    ''' <summary>Status the Billing System gave this transaction.</summary>
    Public Property PaymentStatus As String = ""
    Public Property InvoiceTotal As Decimal
    Public Property InvoicePaid As Decimal
    Public Property InvoiceBalance As Decimal
    Public Property InvoiceStatus As String = ""
    Public Property IsVerified As Boolean
    Public Property VerifiedBy As String = ""
    Public Property VerifiedAt As DateTime?
    Public Property IsRejected As Boolean
    Public Property RejectedBy As String = ""
    Public Property RejectedAt As DateTime?
    Public Property RejectionReason As String = ""
    Public Property IsDuplicate As Boolean
    Public Property DuplicateOfNo As String = ""
    Public Property DuplicateNote As String = ""
    Public Property IsDeleted As Boolean
    Public Property DeletedBy As String = ""
    Public Property DeletedAt As DateTime?
    Public Property DeleteReason As String = ""
    Public Property ImportedBy As String = ""
    Public Property ImportedAt As DateTime
    Public Property Notes As String = ""
    ''' <summary>Name of the closed accounting period the record falls in ("" when open).</summary>
    Public Property ClosedPeriodName As String = ""

    Public ReadOnly Property ReviewText As String
        Get
            Return RevenueRules.ReviewText(IsVerified, IsRejected, IsDuplicate, IsDeleted)
        End Get
    End Property
End Class

''' <summary>One audit_log row, for History.</summary>
Public Class AuditEntry
    Public Property Id As Long
    Public Property CreatedAt As DateTime
    Public Property Username As String = ""
    Public Property Action As String = ""
    Public Property Description As String = ""
    Public Property OldValues As String = ""
    Public Property NewValues As String = ""
End Class

''' <summary>One transaction as the Billing System sends it (IntegrationService reads these).</summary>
Public Class BillingPayment
    Public Property StagingId As Integer?
    Public Property SourceRef As String = ""
    Public Property InvoiceNo As String = ""
    Public Property InvoiceDate As Date
    Public Property CustomerName As String = ""
    Public Property CustomerContact As String = ""
    Public Property CustomerEmail As String = ""
    Public Property ServiceName As String = ""
    Public Property PackageName As String = ""
    Public Property InvoiceTotal As Decimal
    Public Property AmountPaid As Decimal
    Public Property BalanceAfter As Decimal
    Public Property PaymentDate As Date?
    Public Property PaymentMethod As String = ""
    Public Property ReferenceNo As String = ""
    Public Property PaymentStatus As String = ""
    ''' <summary>Days to pay, counted from InvoiceDate (0 = due on receipt). Nothing when Billing sent no usable terms.</summary>
    Public Property CreditTermsDays As Integer?
    Public Property RecordedAt As DateTime
End Class

''' <summary>Outcome of Refresh from Billing.</summary>
Public Class BillingImportResult
    Public Property Imported As Integer
    ''' <summary>Already in LenSync (same source system and source reference).</summary>
    Public Property Skipped As Integer
    ''' <summary>Imported, but flagged as a likely duplicate of an earlier row.</summary>
    Public Property Flagged As Integer
    ''' <summary>Not imported: dated inside a closed accounting period.</summary>
    Public Property ClosedPeriod As Integer
    ''' <summary>Not imported: the row broke a database rule (bad amounts...). See Errors.</summary>
    Public Property Failed As Integer
    Public Property NewCustomers As Integer
    Public Property Errors As New List(Of String)
    Public Property ImportedNumbers As New List(Of String)

    ''' <summary>"10 imported, 134 skipped, 1 flagged" (+ closed-period / failed counts when there are any).</summary>
    Public ReadOnly Property Summary As String
        Get
            Dim s As String = $"{Imported:#,##0} imported, {Skipped:#,##0} skipped, {Flagged:#,##0} flagged"
            If ClosedPeriod > 0 Then s &= $", {ClosedPeriod:#,##0} not imported (closed period)"
            If Failed > 0 Then s &= $", {Failed:#,##0} failed"
            Return s
        End Get
    End Property
End Class

''' <summary>Outcome of Approve on several rows: what was done and why the rest weren't.</summary>
Public Class RevenueActionResult
    Public Property Done As New List(Of String)
    Public Property Refused As New List(Of String)
End Class

''' <summary>An action the rules don't allow (closed period, wrong state, admin only). Message is written for users.</summary>
Public Class RevenueActionException
    Inherits ActionRefusedException

    Public Sub New(message As String)
        MyBase.New(message)
    End Sub
End Class
