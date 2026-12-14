''' <summary>The dashboard's period switch.</summary>
Public Enum DashboardPeriod
    Today
    Week
    Month
    Year
End Enum

''' <summary>
''' A date range, end EXCLUSIVE ([Start, EndExclusive)), plus the previous range it is compared with.
''' Current = the calendar period up to and including today (week starts Monday; year = fiscal year
''' from Settings). Previous = the same number of days, starting where the previous week / month /
''' year started, and never overlapping the current range. Today compares with yesterday.
''' </summary>
Public Class PeriodRange
    Public Property Period As DashboardPeriod
    Public Property Start As Date
    Public Property EndExclusive As Date
    Public Property PreviousStart As Date
    Public Property PreviousEndExclusive As Date

    Public ReadOnly Property Days As Integer
        Get
            Return CInt((EndExclusive - Start).TotalDays)
        End Get
    End Property

    ''' <summary>"this month", "today"... for captions.</summary>
    Public ReadOnly Property Caption As String
        Get
            Select Case Period
                Case DashboardPeriod.Today : Return "today"
                Case DashboardPeriod.Week : Return "this week"
                Case DashboardPeriod.Month : Return "this month"
                Case Else : Return "this year"
            End Select
        End Get
    End Property

    ''' <summary>"vs yesterday", "vs Nov 1 – 3".</summary>
    Public ReadOnly Property ComparisonCaption As String
        Get
            If Period = DashboardPeriod.Today Then Return "vs yesterday"
            Return "vs " & Formatters.DateRange(PreviousStart, PreviousEndExclusive.AddDays(-1))
        End Get
    End Property

    Public Shared Function [For](period As DashboardPeriod, today As Date,
                                 fiscalStartMonth As Integer, fiscalStartDay As Integer) As PeriodRange
        today = today.Date
        Dim r As New PeriodRange With {.Period = period, .EndExclusive = today.AddDays(1)}
        Dim previousPeriodStart As Date
        Select Case period
            Case DashboardPeriod.Today
                r.Start = today
                previousPeriodStart = today.AddDays(-1)
            Case DashboardPeriod.Week
                Dim sinceMonday As Integer = (CInt(today.DayOfWeek) + 6) Mod 7
                r.Start = today.AddDays(-sinceMonday)
                previousPeriodStart = r.Start.AddDays(-7)
            Case DashboardPeriod.Month
                r.Start = New Date(today.Year, today.Month, 1)
                previousPeriodStart = r.Start.AddMonths(-1)
            Case Else
                r.Start = FiscalYearStart(today, fiscalStartMonth, fiscalStartDay)
                previousPeriodStart = r.Start.AddYears(-1)
        End Select
        r.PreviousStart = previousPeriodStart
        Dim prevEnd As Date = previousPeriodStart.AddDays(r.Days)
        r.PreviousEndExclusive = If(prevEnd > r.Start, r.Start, prevEnd)
        Return r
    End Function

    ''' <summary>Start of the fiscal year that contains the date (day clamped to the month's length).</summary>
    Public Shared Function FiscalYearStart(d As Date, startMonth As Integer, startDay As Integer) As Date
        startMonth = Math.Max(1, Math.Min(12, startMonth))
        Dim makeStart = Function(year As Integer) New Date(year, startMonth,
                                                            Math.Max(1, Math.Min(startDay, Date.DaysInMonth(year, startMonth))))
        Dim s As Date = makeStart(d.Year)
        Return If(s > d, makeStart(d.Year - 1), s)
    End Function
End Class

''' <summary>Revenue, cost of services and operating expenses for a range (report rules).</summary>
Public Class PeriodTotals
    Public Property Revenue As Decimal
    Public Property CostOfServices As Decimal
    Public Property OperatingExpenses As Decimal

    Public ReadOnly Property Expenses As Decimal
        Get
            Return CostOfServices + OperatingExpenses
        End Get
    End Property

    Public ReadOnly Property NetIncome As Decimal
        Get
            Return Revenue - Expenses
        End Get
    End Property

    ''' <summary>Net income as a % of revenue, or Nothing with no revenue.</summary>
    Public ReadOnly Property ProfitMargin As Decimal?
        Get
            If Revenue = 0D Then Return Nothing
            Return NetIncome / Revenue * 100D
        End Get
    End Property
End Class

''' <summary>One point of a chart: a label and its values.</summary>
Public Class ChartPoint
    Public Property Label As String = ""
    Public Property Revenue As Decimal
    Public Property Expenses As Decimal

    Public ReadOnly Property NetIncome As Decimal
        Get
            Return Revenue - Expenses
        End Get
    End Property
End Class

Public Class ServiceRevenue
    Public Property Name As String = ""
    Public Property Amount As Decimal
    Public Property Transactions As Integer
End Class

''' <summary>A row in the Recent transactions tile (revenue payment, expense, or a payment on a bill).</summary>
Public Class RecentTransaction
    ''' <summary>revenue_transactions.id or expense_transactions.id (for a bill payment: the bill's).</summary>
    Public Property Id As Integer
    Public Property IsRevenue As Boolean
    ''' <summary>A payment recorded on a bill (staff's own list only).</summary>
    Public Property IsBillPayment As Boolean
    Public Property TransactionNo As String = ""
    Public Property Name As String = ""
    Public Property Party As String = ""
    Public Property TransactionDate As Date
    ''' <summary>Positive for income, negative for spending.</summary>
    Public Property SignedAmount As Decimal
    ''' <summary>Approved by the administrator (is_verified).</summary>
    Public Property IsVerified As Boolean
    Public Property IsRejected As Boolean
    Public Property IsDuplicate As Boolean
    ''' <summary>Why the administrator sent it back ("" unless rejected).</summary>
    Public Property RejectionReason As String = ""

    ''' <summary>Pending / Approved / Rejected / Likely duplicate.</summary>
    Public ReadOnly Property StatusText As String
        Get
            Return ExpenseRules.ReviewText(IsVerified, IsRejected, IsDuplicate, False)
        End Get
    End Property
End Class

''' <summary>Open work shown in "Needs attention" (not limited to the selected period).</summary>
Public Class AttentionCounts
    Public Property InvoicesWithBalance As Integer
    Public Property ReceivableBalance As Decimal
    Public Property OverdueReceivables As Decimal
    Public Property UnpaidSupplierBills As Integer
    Public Property PayableBalance As Decimal
    Public Property OverduePayables As Decimal
    Public Property UnverifiedRevenue As Integer
    Public Property UnverifiedExpenses As Integer
    Public Property DuplicateRevenue As Integer
    Public Property DuplicateExpenses As Integer
    ''' <summary>Draft journal entries. Only filled for administrators.</summary>
    Public Property DraftJournalEntries As Integer

    ''' <summary>Pending income, expenses and bill payments: what "Waiting for approval" counts.</summary>
    Public ReadOnly Property WaitingForApproval As Integer
        Get
            Return UnverifiedRevenue + UnverifiedExpenses + UnverifiedPayments
        End Get
    End Property

    ''' <summary>Payments waiting for their own check (the payment that came with a Pending bill is decided with the bill).</summary>
    Public Property UnverifiedPayments As Integer
    ''' <summary>Last full month when depreciation is due but no run covers it (administrators only), else Nothing.</summary>
    Public Property DepreciationDueMonth As Date?
    Public Property DepreciationDueAmount As Decimal
End Class

''' <summary>The administrator approved or rejected something this user added.</summary>
Public Class DecisionNotice
    ''' <summary>The expense, or the bill a payment belongs to (expense_transactions.id).</summary>
    Public Property ExpenseId As Integer
    Public Property IsBillPayment As Boolean
    ''' <summary>"EXP-000055" or "PAY-000051".</summary>
    Public Property RefNo As String = ""
    Public Property Name As String = ""
    Public Property Amount As Decimal
    Public Property IsRejected As Boolean
    Public Property Reason As String = ""
    Public Property DecidedAt As DateTime
End Class

''' <summary>
''' What the staff dashboard shows: today, and this person's own records. No net income on purpose (revision 4, S1).
''' Pending amounts are separate and never part of a total.
''' </summary>
Public Class StaffDashboardData
    Public Property Today As Date
    ''' <summary>Approved today (report rules).</summary>
    Public Property Revenue As Decimal
    Public Property Expenses As Decimal
    ''' <summary>Dated today and waiting for the administrator.</summary>
    Public Property PendingRevenue As Decimal
    Public Property PendingExpenses As Decimal
    ''' <summary>Everything waiting for approval, all dates (the Unverified... counts are filled).</summary>
    Public Property Waiting As New AttentionCounts()
    ''' <summary>Operating expenses this user added that are Pending, all dates.</summary>
    Public Property MyPendingExpenses As Integer
    Public Property MyPendingAmount As Decimal
    ''' <summary>Payments this user recorded on bills that are Pending, all dates.</summary>
    Public Property MyPendingPayments As Integer
    Public Property TopServices As New List(Of ServiceRevenue)
    Public Property MyRecent As New List(Of RecentTransaction)
    Public Property Notices As New List(Of DecisionNotice)
End Class

''' <summary>Everything one dashboard load returns (administrator).</summary>
Public Class DashboardData
    Public Property Range As PeriodRange
    Public Property AccountingMethod As String = "Cash"
    Public Property Current As New PeriodTotals()
    Public Property Previous As New PeriodTotals()
    ''' <summary>Net income per bucket for the Net Income tile's sparkline (oldest first).</summary>
    Public Property Sparkline As New List(Of ChartPoint)
    Public Property SparklineCaption As String = ""
    ''' <summary>Last 6 months, oldest first.</summary>
    Public Property Trend As New List(Of ChartPoint)
    Public Property TopServices As New List(Of ServiceRevenue)
    Public Property Recent As New List(Of RecentTransaction)
    Public Property Attention As New AttentionCounts()
End Class
