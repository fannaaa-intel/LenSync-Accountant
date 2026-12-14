''' <summary>Which expenses the screen's tabs show (expense_transactions.source).</summary>
Public Enum ExpenseSource
    All
    Inventory
    Operating
End Enum

''' <summary>Which expense rows the grid shows, by review state (same order as RevenueReview).</summary>
Public Enum ExpenseReview
    ''' <summary>Everything except deleted rows.</summary>
    All
    ''' <summary>Waiting for the administrator.</summary>
    Pending
    ''' <summary>Counts in the totals (is_verified = 1).</summary>
    Approved
    ''' <summary>Sent back by the administrator with a reason.</summary>
    Rejected
    Duplicates
    ''' <summary>Soft-deleted rows.</summary>
    Deleted
End Enum

''' <summary>Payment status filter.</summary>
Public Enum ExpenseStatusFilter
    All
    Paid
    PartiallyPaid
    Unpaid
    ''' <summary>Something still owed on an approved bill (not deleted, not flagged): exactly the bills behind Payables.</summary>
    WithBalance
    ''' <summary>Bills with a payment that needs its own check (not the one that came with a bill still to approve).</summary>
    PaymentToVerify
    ''' <summary>Bills with a rejected payment (not voided).</summary>
    PaymentRejected
End Enum

''' <summary>Filters of the Payables screen. Dates: [FromDate, ToExclusive) on the expense (purchase) date.</summary>
Public Class ExpenseFilter
    Public Property FromDate As Date
    Public Property ToExclusive As Date
    Public Property Search As String = ""
    Public Property CategoryName As String = ""
    Public Property MethodName As String = ""
    Public Property Source As ExpenseSource = ExpenseSource.All
    Public Property Status As ExpenseStatusFilter = ExpenseStatusFilter.All
    Public Property Review As ExpenseReview = ExpenseReview.All
    ''' <summary>Only unpaid and partly paid bills, soonest due first. Every date; only Search applies. See ExpenseRow.OutstandingBalance.</summary>
    Public Property Outstanding As Boolean
End Class

''' <summary>One row of the expense grid.</summary>
Public Class ExpenseRow
    Public Property Id As Integer
    Public Property TransactionNo As String = ""
    ''' <summary>Inventory or Operating.</summary>
    Public Property Source As String = ""
    Public Property SourceRef As String = ""
    ''' <summary>Purchase reference (Inventory) or receipt / OR no. (Operating).</summary>
    Public Property ReferenceNo As String = ""
    ''' <summary>Item description (Inventory) or expense name (Operating).</summary>
    Public Property ExpenseName As String = ""
    Public Property SupplierName As String = ""
    Public Property CategoryName As String = ""
    Public Property ExpenseDate As Date
    ''' <summary>Credit terms in days (0 = due on receipt, Nothing = none recorded).</summary>
    Public Property TermsDays As Integer?
    Public Property DueDate As Date?
    Public Property Quantity As Decimal
    Public Property UnitPrice As Decimal
    Public Property TotalAmount As Decimal
    ''' <summary>Approved, non-voided payments (v_expense_balances).</summary>
    Public Property AmountPaid As Decimal
    ''' <summary>Payments recorded but not approved yet.</summary>
    Public Property PendingAmount As Decimal
    ''' <summary>Total − approved payments.</summary>
    Public Property Balance As Decimal
    ''' <summary>Method of the latest payment ("" when nothing was paid).</summary>
    Public Property MethodName As String = ""
    ''' <summary>From approved payments: Paid / Partially Paid / Unpaid.</summary>
    Public Property PaymentStatus As String = ""
    ''' <summary>As if every recorded payment were approved (what was entered).</summary>
    Public Property RecordedStatus As String = ""
    Public Property UnverifiedPayments As Integer
    ''' <summary>Approved by the administrator (is_verified).</summary>
    Public Property IsVerified As Boolean
    Public Property IsRejected As Boolean
    Public Property RejectionReason As String = ""
    ''' <summary>users.id of who typed it (imports: who opened the screen).</summary>
    Public Property CreatedById As Integer?
    Public Property IsDuplicate As Boolean
    Public Property IsDeleted As Boolean
    Public Property HasAttachment As Boolean
    ''' <summary>FA- number when the expense was capitalised as a fixed asset ("" otherwise).</summary>
    Public Property AssetNo As String = ""
    ''' <summary>The category allows capitalising (expense_categories.can_capitalise).</summary>
    Public Property CategoryCanCapitalise As Boolean
    ''' <summary>Posted adjustments that have not been reversed.</summary>
    Public Property PostedAdjustments As Integer
    ''' <summary>Adjustments whose journal entry is still a Draft.</summary>
    Public Property DraftAdjustments As Integer

    Public ReadOnly Property IsOperating As Boolean
        Get
            Return Source = ExpenseRules.SourceOperating
        End Get
    End Property

    ''' <summary>Pending / Approved / Rejected / Likely duplicate / Deleted.</summary>
    Public ReadOnly Property ReviewText As String
        Get
            Return ExpenseRules.ReviewText(IsVerified, IsRejected, IsDuplicate, IsDeleted)
        End Get
    End Property

    ''' <summary>
    ''' Payables > Outstanding: what is still owed. Approved bill: total − approved payments (the dashboard's Payables).
    ''' Pending bill: total − recorded payments (they are approved with it); it isn't in the Payables amount yet.
    ''' </summary>
    Public ReadOnly Property OutstandingBalance As Decimal
        Get
            Return If(IsVerified, Balance, Balance - PendingAmount)
        End Get
    End Property

    Public ReadOnly Property DaysOverdue As Integer?
        Get
            Return CreditTerms.DaysOverdue(DueDate, OutstandingBalance)
        End Get
    End Property

    ''' <summary>The grid's status: what was recorded until the bill is approved, then what approved payments say.</summary>
    Public ReadOnly Property StatusText As String
        Get
            Return If(IsVerified, PaymentStatus, RecordedStatus)
        End Get
    End Property

    Public ReadOnly Property IsCapitalised As Boolean
        Get
            Return AssetNo.Length > 0
        End Get
    End Property

    ''' <summary>Record payment: a bill that isn't deleted or flagged, with something left to pay.</summary>
    Public ReadOnly Property CanRecordPayment As Boolean
        Get
            Return Not IsDeleted AndAlso Not IsDuplicate AndAlso Not IsRejected AndAlso TotalAmount - AmountPaid - PendingAmount > 0D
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

    ''' <summary>The administrator edits any operating expense not in the books; staff only their own Pending or Rejected one.</summary>
    Public Function CanEditBy(isAdmin As Boolean, userId As Integer) As Boolean
        If Not CanEdit Then Return False
        Return isAdmin OrElse (Not IsDuplicate AndAlso CreatedById.HasValue AndAlso CreatedById.Value = userId)
    End Function

    ''' <summary>Edit: operating expenses that aren't approved (or deleted) yet. Imported and approved rows go through Adjust.</summary>
    Public ReadOnly Property CanEdit As Boolean
        Get
            Return IsOperating AndAlso Not IsVerified AndAlso Not IsDeleted
        End Get
    End Property

    ''' <summary>Adjust: approved records in the books, with no adjustment waiting to be posted.</summary>
    Public ReadOnly Property CanAdjust As Boolean
        Get
            Return IsVerified AndAlso Not IsDuplicate AndAlso Not IsDeleted AndAlso DraftAdjustments = 0 AndAlso Not IsCapitalised
        End Get
    End Property

    ''' <summary>Capitalise (admin): approved, in a category that can be capitalised, not adjusted, not already an asset (threshold checked on open).</summary>
    Public ReadOnly Property CanCapitalise As Boolean
        Get
            Return IsVerified AndAlso Not IsDuplicate AndAlso Not IsDeleted AndAlso CategoryCanCapitalise AndAlso Not IsCapitalised AndAlso
                   PostedAdjustments = 0 AndAlso DraftAdjustments = 0
        End Get
    End Property

    ''' <summary>Delete (soft): records not in the books (pending or flagged) and never adjusted.</summary>
    Public ReadOnly Property CanDelete As Boolean
        Get
            Return Not IsDeleted AndAlso Not IsVerified AndAlso PostedAdjustments = 0 AndAlso DraftAdjustments = 0
        End Get
    End Property
End Class

''' <summary>Wording and fixed values shared by the expense screens, repository and audit text.</summary>
Public NotInheritable Class ExpenseRules
    Private Sub New()
    End Sub

    Public Const SourceInventory As String = "Inventory"
    Public Const SourceOperating As String = "Operating"

    Public Const StatusPaid As String = "Paid"
    Public Const StatusPartial As String = "Partially Paid"
    Public Const StatusUnpaid As String = "Unpaid"
    Public Shared ReadOnly Statuses As String() = {StatusPaid, StatusPartial, StatusUnpaid}

    ''' <summary>expense_payments.source: the first payment of an Inventory purchase comes from its feed; everything else is entered here.</summary>
    Public Const PaymentSourceInventory As String = "Inventory"
    Public Const PaymentSourceLenSync As String = "LenSync"
    Public Const MaxPaymentNotesLength As Integer = 255
    Public Const PaymentTable As String = "expense_payments"

    ''' <summary>Payment status from what was paid (Paid when nothing is left, Unpaid when nothing was paid).</summary>
    Public Shared Function StatusFor(total As Decimal, paid As Decimal) As String
        If paid >= total Then Return StatusPaid
        Return If(paid > 0D, StatusPartial, StatusUnpaid)
    End Function

    ''' <summary>
    ''' Default date of an Expense Adjustment: the expense's own date when its period is still open (the correction
    ''' lands where the expense is), otherwise today (a closed period can't take new entries). Never in the future.
    ''' The administrator can change it in the dialog.
    ''' </summary>
    Public Shared Function DefaultAdjustmentDate(expenseDate As Date, expensePeriodClosed As Boolean, today As Date) As Date
        If expensePeriodClosed OrElse expenseDate.Date > today.Date Then Return today.Date
        Return expenseDate.Date
    End Function

    Public Const TextDeleted As String = "Deleted"

    ''' <summary>Staff edit rules (Phase 11.1): only their own expense, only while it is Pending or Rejected.</summary>
    Public Const NotYourExpense As String = "You can edit only the operating expenses you added yourself. Ask the administrator to correct this one."
    Public Const DuplicateNotEditable As String = "This expense is flagged as a likely duplicate, so only the administrator can edit it."

    Public Const AdjustReclassification As String = "Reclassification"
    Public Const AdjustAmount As String = "Amount Correction"
    Public Const AdjustBoth As String = "Both"

    ''' <summary>Longest text columns (expense_transactions).</summary>
    Public Const MaxNameLength As Integer = 150
    Public Const MaxReferenceLength As Integer = 50
    Public Const MaxPayeeLength As Integer = 150
    Public Const MaxDescriptionLength As Integer = 2000
    Public Const MaxReasonLength As Integer = 500
    Public Const MaxAmount As Decimal = 9999999999.99D

    Public Shared Function ReviewText(isVerified As Boolean, isRejected As Boolean, isDuplicate As Boolean, isDeleted As Boolean) As String
        If isDeleted Then Return TextDeleted
        If isDuplicate Then Return RevenueRules.TextDuplicate
        Return RevenueRules.ApprovalText(isVerified, isRejected)
    End Function
End Class

''' <summary>The seven summary cards. Each says which records it counts.</summary>
Public Class ExpenseSummary
    ''' <summary>ReportRules expenses for the range (cost of services + operating expenses): approved transactions + posted journal lines. Same as the dashboard.</summary>
    Public Property TotalExpenses As Decimal
    ''' <summary>Part of TotalExpenses that comes from posted journal entries.</summary>
    Public Property JournalAdjustments As Decimal
    ''' <summary>Approved, fully paid expenses in the range (total amount).</summary>
    Public Property PaidAmount As Decimal
    Public Property PaidCount As Integer
    ''' <summary>Approved, partially paid expenses in the range (total amount) and what is still owed on them.</summary>
    Public Property PartialAmount As Decimal
    Public Property PartialCount As Integer
    Public Property PartialOwed As Decimal
    ''' <summary>All open bills from v_supplier_payables (any date, approved or not): the dashboard's Payables.</summary>
    Public Property Payables As Decimal
    Public Property OpenBills As Integer
    Public Property OverduePayables As Decimal
    ''' <summary>Approved expense transactions in the range (journal lines left out).</summary>
    Public Property Transactions As Integer
    ''' <summary>What those transactions add to the totals (cash: amount paid; accrual: total amount).</summary>
    Public Property TransactionExpense As Decimal
    ''' <summary>Category with the biggest total in the range ("" when nothing counts), journal lines included.</summary>
    Public Property HighestCategory As String = ""
    Public Property HighestCategoryAmount As Decimal
    Public Property CategoryCount As Integer
    ''' <summary>Rows in the range not counted yet.</summary>
    Public Property UnverifiedInRange As Integer
    Public Property DuplicatesInRange As Integer

    Public ReadOnly Property AveragePerTransaction As Decimal
        Get
            Return If(Transactions = 0, 0D, Math.Round(TransactionExpense / Transactions, 2))
        End Get
    End Property
End Class

''' <summary>Everything the Payables screen shows, loaded in one go.</summary>
Public Class ExpensePageData
    Public Property Rows As New List(Of ExpenseRow)
    ''' <summary>Unpaid and partly paid bills matching the search, soonest due first. Pending ones are listed but not in Summary.Payables.</summary>
    Public Property Outstanding As New List(Of ExpenseRow)
    Public Property Truncated As Boolean
    Public Property Summary As New ExpenseSummary()
    ''' <summary>Daily / Weekly / Monthly / Annual expenses (same ranges as the dashboard switch).</summary>
    Public Property PeriodTotals As New List(Of RevenuePeriodTotal)
    Public Property AccountingMethod As AccountingMethod
    Public Property LastImportAt As DateTime?
End Class

''' <summary>Full record for the details dialog.</summary>
Public Class ExpenseDetail
    Public Property Id As Integer
    Public Property TransactionNo As String = ""
    Public Property Source As String = ""
    Public Property SourceRef As String = ""
    Public Property InventoryPurchaseId As Integer?
    Public Property ReferenceNo As String = ""
    Public Property ExpenseName As String = ""
    Public Property Description As String = ""
    Public Property SupplierName As String = ""
    Public Property CategoryId As Integer
    Public Property CategoryName As String = ""
    Public Property AccountName As String = ""
    Public Property AccountType As String = ""
    Public Property ExpenseDate As Date
    ''' <summary>Credit terms in days (0 = due on receipt, Nothing = none recorded).</summary>
    Public Property TermsDays As Integer?
    Public Property DueDate As Date?
    Public Property Quantity As Decimal
    Public Property UnitPrice As Decimal
    Public Property TotalAmount As Decimal
    ''' <summary>Approved, non-voided payments.</summary>
    Public Property AmountPaid As Decimal
    ''' <summary>Recorded, not approved yet.</summary>
    Public Property PendingAmount As Decimal
    ''' <summary>Total − approved payments.</summary>
    Public Property Balance As Decimal
    ''' <summary>What can still be recorded as paid: total − every non-voided payment.</summary>
    Public Property OpenAmount As Decimal
    ''' <summary>Method of the latest payment.</summary>
    Public Property MethodId As Integer?
    Public Property MethodName As String = ""
    Public Property PaymentStatus As String = ""
    Public Property RecordedStatus As String = ""
    ''' <summary>Payments other than the first one (recorded later with Record payment), not voided.</summary>
    Public Property LaterPayments As Integer
    ''' <summary>The first payment (recorded with the bill), not voided: amount and method; 0 / Nothing when none.</summary>
    Public Property InitialPaid As Decimal
    Public Property InitialMethodId As Integer?
    Public Property AssetNo As String = ""
    Public Property CategoryCanCapitalise As Boolean
    Public Property AttachmentPath As String = ""
    Public Property IsVerified As Boolean
    Public Property VerifiedBy As String = ""
    Public Property VerifiedAt As DateTime?
    Public Property IsRejected As Boolean
    Public Property RejectedBy As String = ""
    Public Property RejectedAt As DateTime?
    Public Property RejectionReason As String = ""
    Public Property CreatedById As Integer?
    Public Property IsDuplicate As Boolean
    Public Property DuplicateOfNo As String = ""
    Public Property DuplicateNote As String = ""
    Public Property IsDeleted As Boolean
    Public Property DeletedBy As String = ""
    Public Property DeletedAt As DateTime?
    Public Property DeleteReason As String = ""
    Public Property CreatedBy As String = ""
    Public Property CreatedAt As DateTime
    Public Property UpdatedBy As String = ""
    Public Property UpdatedAt As DateTime?
    Public Property Notes As String = ""
    ''' <summary>Name of the closed accounting period the record falls in ("" when open).</summary>
    Public Property ClosedPeriodName As String = ""
    ''' <summary>After posted, unreversed adjustments: the category and amount the books now use.</summary>
    Public Property EffectiveCategoryName As String = ""
    Public Property EffectiveAmount As Decimal
    Public Property PostedAdjustments As Integer
    Public Property DraftAdjustments As Integer

    Public ReadOnly Property IsOperating As Boolean
        Get
            Return Source = ExpenseRules.SourceOperating
        End Get
    End Property

    Public ReadOnly Property ReviewText As String
        Get
            Return ExpenseRules.ReviewText(IsVerified, IsRejected, IsDuplicate, IsDeleted)
        End Get
    End Property

    Public ReadOnly Property StatusText As String
        Get
            Return If(IsVerified, PaymentStatus, RecordedStatus)
        End Get
    End Property

    Public ReadOnly Property CanRecordPayment As Boolean
        Get
            Return Not IsDeleted AndAlso Not IsDuplicate AndAlso Not IsRejected AndAlso OpenAmount > 0D
        End Get
    End Property

    ''' <summary>Why Edit isn't possible for this user (written for them), or Nothing when it is.</summary>
    Public Function EditBlockedReason(isAdmin As Boolean, userId As Integer) As String
        If Not isAdmin AndAlso IsOperating AndAlso Not (CreatedById.HasValue AndAlso CreatedById.Value = userId) Then Return ExpenseRules.NotYourExpense
        If Not isAdmin AndAlso IsDuplicate Then Return ExpenseRules.DuplicateNotEditable
        If Not IsOperating Then
            Return $"{TransactionNo} was imported from the Inventory System, so it can't be edited here. Correct it with Adjust once it is approved."
        End If
        If IsDeleted Then Return $"{TransactionNo} was deleted; it can't be edited."
        If IsVerified Then Return $"{TransactionNo} is approved and already counts in the books, so it can't be edited. Correct it with Adjust instead."
        If ClosedPeriodName.Length > 0 Then Return $"{TransactionNo} is in {ClosedPeriodName}, a closed accounting period, so it can't be edited."
        Return Nothing
    End Function
End Class

''' <summary>An expense category for the drop-downs, with the ledger account it posts to.</summary>
Public Class ExpenseCategoryItem
    Public Property Id As Integer
    Public Property Name As String = ""
    ''' <summary>Inventory / Operating / Both.</summary>
    Public Property AppliesTo As String = ""
    Public Property AccountId As Integer
    Public Property AccountType As String = ""
    Public Property IsActive As Boolean
    Public Property CanCapitalise As Boolean

    Public Overrides Function ToString() As String
        Return Name
    End Function
End Class

''' <summary>Id + name, for payment methods.</summary>
Public Class LookupOption
    Public Property Id As Integer
    Public Property Name As String = ""
    ''' <summary>Ledger account (payment methods: the cash / bank / e-wallet account).</summary>
    Public Property AccountId As Integer
    ''' <summary>Payment methods: a reference no. is required (e-wallet, bank, check).</summary>
    Public Property RequiresReference As Boolean

    Public Overrides Function ToString() As String
        Return Name
    End Function
End Class

''' <summary>Lists the Add / Edit Operating Expense and Adjustment dialogs need.</summary>
Public Class ExpenseFormOptions
    Public Property Categories As New List(Of ExpenseCategoryItem)
    Public Property Methods As New List(Of LookupOption)
    Public Property Accounts As New List(Of LedgerAccount)
    ''' <summary>The EXP- number the next new expense would get (shown as a preview; assigned when saved).</summary>
    Public Property NextNumber As String = ""
    Public Property AccountingMethod As AccountingMethod
End Class

''' <summary>What Add / Edit Operating Expense saves.</summary>
Public Class OperatingExpenseInput
    Public Property ExpenseDate As Date
    Public Property ExpenseName As String = ""
    Public Property CategoryId As Integer
    Public Property Amount As Decimal
    ''' <summary>Only used for Partially Paid (Paid = Amount, Unpaid = 0).</summary>
    Public Property AmountPaid As Decimal
    Public Property PaymentStatus As String = ""
    Public Property MethodId As Integer?
    ''' <summary>Credit terms in days, 0 to 365 (0 = due on receipt). When given, the due date is ExpenseDate + terms and DueDate is ignored.</summary>
    Public Property TermsDays As Integer?
    ''' <summary>Typed due date: only used when there are no terms.</summary>
    Public Property DueDate As Date?
    Public Property ReferenceNo As String = ""
    Public Property Payee As String = ""
    Public Property Description As String = ""
    ''' <summary>A receipt the user picked (full path on this PC); copied into the attachments folder when saved.</summary>
    Public Property NewAttachmentPath As String = ""
    ''' <summary>Edit only: remove the current attachment.</summary>
    Public Property RemoveAttachment As Boolean
End Class

''' <summary>An Expense Adjustment request: reclassify and/or correct the amount, through a Draft journal entry.</summary>
Public Class ExpenseAdjustmentInput
    Public Property ExpenseId As Integer
    ''' <summary>Reclassification / Amount Correction / Both (ExpenseRules.Adjust*).</summary>
    Public Property AdjustmentType As String = ExpenseRules.AdjustReclassification
    Public Property NewCategoryId As Integer?
    Public Property NewAmount As Decimal?
    ''' <summary>Other side of an amount correction (cash, bank, e-wallet, accounts payable...).</summary>
    Public Property BalancingAccountId As Integer?
    Public Property EntryDate As Date
    Public Property Reason As String = ""
End Class

''' <summary>An expense as the books see it now: original values plus posted, unreversed adjustments.</summary>
Public Class ExpenseBookState
    Public Property Id As Integer
    Public Property TransactionNo As String = ""
    Public Property ExpenseName As String = ""
    Public Property ExpenseDate As Date
    Public Property PaymentStatus As String = ""
    Public Property TotalAmount As Decimal
    Public Property AmountPaid As Decimal
    Public Property MethodAccountId As Integer?
    Public Property IsVerified As Boolean
    Public Property IsRejected As Boolean
    Public Property IsDuplicate As Boolean
    Public Property IsDeleted As Boolean
    Public Property CategoryId As Integer
    Public Property CategoryName As String = ""
    Public Property AccountId As Integer
    ''' <summary>What the expense adds to the totals now, under the studio's accounting method.</summary>
    Public Property BookedAmount As Decimal
    Public Property DraftAdjustments As Integer
    Public Property PostedAdjustments As Integer
    Public Property ClosedPeriodName As String = ""
    Public Property Method As AccountingMethod
End Class

''' <summary>The journal entry an adjustment would create (preview and the real thing use the same plan).</summary>
Public Class AdjustmentPlan
    Public Property AdjustmentType As String = ""
    Public Property OldCategoryId As Integer?
    Public Property NewCategoryId As Integer?
    Public Property OldCategoryName As String = ""
    Public Property NewCategoryName As String = ""
    Public Property OldAmount As Decimal?
    Public Property NewAmount As Decimal?
    Public Property Description As String = ""
    Public Property Lines As New List(Of JournalLineInput)

    Public ReadOnly Property TotalDebit As Decimal
        Get
            Return Lines.Sum(Function(l) l.Debit)
        End Get
    End Property

    Public ReadOnly Property TotalCredit As Decimal
        Get
            Return Lines.Sum(Function(l) l.Credit)
        End Get
    End Property
End Class

''' <summary>One adjustment of an expense (details dialog, Adjustments tab).</summary>
Public Class ExpenseAdjustmentInfo
    Public Property Id As Integer
    Public Property JournalEntryId As Integer
    Public Property EntryNo As String = ""
    Public Property EntryDate As Date
    ''' <summary>Draft / Posted / Void.</summary>
    Public Property Status As String = ""
    ''' <summary>The reversal's number when the entry was reversed ("" otherwise).</summary>
    Public Property ReversedBy As String = ""
    Public Property AdjustmentType As String = ""
    Public Property OldCategory As String = ""
    Public Property NewCategory As String = ""
    Public Property OldAmount As Decimal?
    Public Property NewAmount As Decimal?
    Public Property Reason As String = ""
    Public Property RequestedBy As String = ""
    Public Property CreatedAt As DateTime

    ''' <summary>Draft / Posted / Reversed / Void.</summary>
    Public ReadOnly Property StateText As String
        Get
            Return If(ReversedBy.Length > 0, "Reversed", Status)
        End Get
    End Property

    Public ReadOnly Property ChangeText As String
        Get
            Dim parts As New List(Of String)
            If OldCategory.Length > 0 OrElse NewCategory.Length > 0 Then parts.Add($"{OldCategory} → {NewCategory}")
            If OldAmount.HasValue AndAlso NewAmount.HasValue Then parts.Add($"{Formatters.Peso(OldAmount.Value)} → {Formatters.Peso(NewAmount.Value)}")
            Return String.Join("; ", parts)
        End Get
    End Property
End Class

''' <summary>One purchase as the Inventory System sends it (IntegrationService reads these).</summary>
Public Class InventoryPurchase
    Public Property StagingId As Integer?
    Public Property SourceRef As String = ""
    Public Property PurchaseRefNo As String = ""
    Public Property SupplierName As String = ""
    Public Property ItemDescription As String = ""
    Public Property CategoryName As String = ""
    Public Property PurchaseDate As Date
    Public Property Quantity As Decimal
    Public Property UnitPrice As Decimal
    Public Property TotalAmount As Decimal
    Public Property AmountPaid As Decimal
    Public Property PaymentMethod As String = ""
    Public Property PaymentStatus As String = ""
    Public Property DueDate As Date?
    Public Property RecordedAt As DateTime
End Class

''' <summary>Outcome of Refresh from Inventory.</summary>
Public Class InventoryImportResult
    Public Property Imported As Integer
    ''' <summary>Already in LenSync (same source and source reference).</summary>
    Public Property Skipped As Integer
    ''' <summary>Imported, but flagged as a likely duplicate of an earlier purchase.</summary>
    Public Property Flagged As Integer
    ''' <summary>Not imported: dated inside a closed accounting period.</summary>
    Public Property ClosedPeriod As Integer
    ''' <summary>Not imported: the row broke a database rule. See Errors.</summary>
    Public Property Failed As Integer
    Public Property NewSuppliers As Integer
    ''' <summary>Imported under the fallback category because Inventory's category name is unknown here.</summary>
    Public Property UnknownCategories As Integer
    Public Property Errors As New List(Of String)
    Public Property ImportedNumbers As New List(Of String)

    ''' <summary>"1 imported, 47 skipped, 0 flagged" (+ closed-period / failed counts when there are any).</summary>
    Public ReadOnly Property Summary As String
        Get
            Dim s As String = $"{Imported:#,##0} imported, {Skipped:#,##0} skipped, {Flagged:#,##0} flagged"
            If ClosedPeriod > 0 Then s &= $", {ClosedPeriod:#,##0} not imported (closed period)"
            If Failed > 0 Then s &= $", {Failed:#,##0} failed"
            Return s
        End Get
    End Property
End Class

''' <summary>One payment against a bill (details dialog, Payments tab).</summary>
Public Class ExpensePayment
    Public Property Id As Integer
    Public Property PaymentNo As String = ""
    Public Property ExpenseId As Integer
    Public Property PaymentDate As Date
    Public Property Amount As Decimal
    Public Property MethodId As Integer?
    Public Property MethodName As String = ""
    Public Property ReferenceNo As String = ""
    Public Property Notes As String = ""
    ''' <summary>Inventory (first payment from the feed) or LenSync.</summary>
    Public Property Source As String = ""
    Public Property IsInitial As Boolean
    Public Property RecordedBy As String = ""
    Public Property RecordedAt As DateTime
    Public Property IsVerified As Boolean
    Public Property VerifiedBy As String = ""
    Public Property VerifiedAt As DateTime?
    Public Property IsRejected As Boolean
    Public Property RejectedBy As String = ""
    Public Property RejectedAt As DateTime?
    Public Property RejectionReason As String = ""
    Public Property IsVoided As Boolean
    Public Property VoidedBy As String = ""
    Public Property VoidedAt As DateTime?
    Public Property VoidReason As String = ""
    ''' <summary>Name of the closed accounting period the payment date is in ("" when open).</summary>
    Public Property ClosedPeriodName As String = ""

    ''' <summary>Pending / Approved / Rejected / Void.</summary>
    Public ReadOnly Property StateText As String
        Get
            If IsVoided Then Return JournalRules.StatusVoid
            Return RevenueRules.ApprovalText(IsVerified, IsRejected)
        End Get
    End Property

    ''' <summary>Where it came from: "With the bill (Inventory)", "With the bill", "Recorded later".</summary>
    Public ReadOnly Property OriginText As String
        Get
            If Not IsInitial Then Return "Recorded later"
            Return If(Source = ExpenseRules.PaymentSourceInventory, "With the bill (Inventory)", "With the bill")
        End Get
    End Property

    ''' <summary>Waiting for the administrator: can be approved or rejected. A rejected payment is final.</summary>
    Public ReadOnly Property IsPending As Boolean
        Get
            Return Not IsVoided AndAlso Not IsVerified AndAlso Not IsRejected AndAlso ClosedPeriodName.Length = 0
        End Get
    End Property

    Public ReadOnly Property CanVoid As Boolean
        Get
            Return Not IsVoided AndAlso ClosedPeriodName.Length = 0
        End Get
    End Property
End Class

''' <summary>What Record payment saves.</summary>
Public Class ExpensePaymentInput
    Public Property ExpenseId As Integer
    Public Property PaymentDate As Date
    Public Property Amount As Decimal
    Public Property MethodId As Integer?
    Public Property ReferenceNo As String = ""
    Public Property Notes As String = ""
End Class

''' <summary>Outcome of Approve on several rows.</summary>
Public Class ExpenseActionResult
    Public Property Done As New List(Of String)
    Public Property Refused As New List(Of String)
End Class

''' <summary>An expense action the rules don't allow. Message is written for users.</summary>
Public Class ExpenseActionException
    Inherits ActionRefusedException

    Public Sub New(message As String)
        MyBase.New(message)
    End Sub
End Class
