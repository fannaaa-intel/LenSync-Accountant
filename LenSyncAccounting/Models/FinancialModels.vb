Imports System.Runtime.Serialization

''' <summary>Report Period choices on Financial Reports (report_history.period_type).</summary>
Public Enum ReportPeriodType
    Daily
    Monthly
    Quarterly
    Annual
    Custom
End Enum

''' <summary>What a statement line is (drives its style on screen and in exports).</summary>
Public Enum StatementLineKind
    ''' <summary>"Revenue", "Cost of Services", "Operating Expenses".</summary>
    SectionHeader
    ''' <summary>A category / account line inside a section.</summary>
    Detail
    ''' <summary>A service (or journal adjustments) under a revenue category; adds up to its Detail line.</summary>
    SubDetail
    ''' <summary>"None in this period".</summary>
    Empty
    ''' <summary>Total Revenue, Total Cost of Services, Total Operating Expenses.</summary>
    Subtotal
    GrossProfit
    NetIncome
End Enum

''' <summary>
''' One amount that counts (docs/REPORT_RULES.md §2): an approved payment, an approved expense or a posted journal
''' line. Statement lines, drill-downs and the history snapshot are all built from these.
''' </summary>
<DataContract>
Public Class ReportFact
    <DataMember(Order:=1)> Public Property FactDate As Date
    ''' <summary>Revenue / Cost of Services / Operating Expense (ReportRules.Kind*).</summary>
    <DataMember(Order:=2)> Public Property Kind As String = ""
    <DataMember(Order:=3)> Public Property AccountId As Integer
    ''' <summary>Positive = adds to its kind (income for Revenue, cost for the expense kinds).</summary>
    <DataMember(Order:=4)> Public Property Amount As Decimal
    ''' <summary>Income / Expense / Journal (ReportRules.Source*).</summary>
    <DataMember(Order:=5)> Public Property Source As String = ""
    ''' <summary>revenue_transactions.id, expense_transactions.id or journal_entries.id.</summary>
    <DataMember(Order:=6)> Public Property SourceId As Integer
    ''' <summary>Transaction id or journal_entry_lines.id (unique within its source).</summary>
    <DataMember(Order:=7)> Public Property LineId As Integer
    ''' <summary>REV- / EXP- / JE- number.</summary>
    <DataMember(Order:=8)> Public Property RefNo As String = ""
    ''' <summary>Service (income), expense category (expenses) or ledger account (journal lines).</summary>
    <DataMember(Order:=9)> Public Property GroupName As String = ""
    <DataMember(Order:=10)> Public Property Description As String = ""
    ''' <summary>Customer, supplier / payee, or the journal entry type.</summary>
    <DataMember(Order:=11)> Public Property Party As String = ""
End Class

''' <summary>One line of the Income Statement.</summary>
<DataContract>
Public Class StatementLine
    ''' <summary>Stable id for drill-down, e.g. "REV:12", "REV:12:SVC:Wedding Photography", "TOTAL:NET".</summary>
    <DataMember(Order:=1)> Public Property Key As String = ""
    <DataMember(Order:=2)> Public Property Kind As StatementLineKind
    ''' <summary>Revenue / Cost of Services / Operating Expense, or "" for Gross Profit and Net Income.</summary>
    <DataMember(Order:=3)> Public Property Section As String = ""
    <DataMember(Order:=4)> Public Property Label As String = ""
    ''' <summary>Nothing for section headers and "None in this period".</summary>
    <DataMember(Order:=5)> Public Property Amount As Decimal?
    ''' <summary>
    ''' Share of Total Revenue as a fraction (0.253 = 25.3%); Nothing when there is no revenue. On Revenue vs Expenses:
    ''' the share of its own side's total.
    ''' </summary>
    <DataMember(Order:=6)> Public Property PercentOfRevenue As Decimal?
    ''' <summary>Facts behind the line (0 for headers).</summary>
    <DataMember(Order:=7)> Public Property FactCount As Integer
    <DataMember(Order:=8)> Public Property AccountId As Integer?

    Public ReadOnly Property HasAmount As Boolean
        Get
            Return Amount.HasValue
        End Get
    End Property

    ''' <summary>True for lines that can be opened to see their transactions and journal lines.</summary>
    Public ReadOnly Property CanDrillDown As Boolean
        Get
            Return Amount.HasValue
        End Get
    End Property

    Public ReadOnly Property IsTotal As Boolean
        Get
            Return Kind = StatementLineKind.Subtotal OrElse Kind = StatementLineKind.GrossProfit OrElse Kind = StatementLineKind.NetIncome
        End Get
    End Property
End Class

''' <summary>Something dated in the period that is NOT in the totals (pending, likely duplicate, draft journal entry).</summary>
Public Class ExcludedItem
    ''' <summary>Pending / Likely duplicate / Draft journal entry.</summary>
    Public Property Reason As String = ""
    Public Property Source As String = ""
    Public Property SourceId As Integer
    Public Property RefNo As String = ""
    Public Property ItemDate As Date
    Public Property Description As String = ""
    Public Property Party As String = ""
    Public Property Amount As Decimal
End Class

''' <summary>Counts of what was left out, by reason.</summary>
<DataContract>
Public Class ExcludedSummary
    <DataMember(Order:=1)> Public Property Unverified As Integer
    <DataMember(Order:=2)> Public Property LikelyDuplicates As Integer
    <DataMember(Order:=3)> Public Property DraftJournals As Integer

    Public ReadOnly Property Total As Integer
        Get
            Return Unverified + LikelyDuplicates + DraftJournals
        End Get
    End Property

    ''' <summary>
    ''' "14 pending items in this period are not included." when everything left out is pending;
    ''' otherwise "3 items in this period are not included (1 pending transaction, 2 draft journal entries)."
    ''' "" when nothing was left out.
    ''' </summary>
    Public Function WarningText() As String
        If Total = 0 Then Return ""
        Dim verb As String = If(Total = 1, "is", "are")
        If Unverified = Total Then
            Return $"{Formatters.Count(Total, "pending item", "pending items")} in this period {verb} not included."
        End If
        Dim parts As New List(Of String)
        If Unverified > 0 Then parts.Add(Formatters.Count(Unverified, "pending transaction", "pending transactions"))
        If LikelyDuplicates > 0 Then parts.Add(Formatters.Count(LikelyDuplicates, "likely duplicate", "likely duplicates"))
        If DraftJournals > 0 Then parts.Add(Formatters.Count(DraftJournals, "draft journal entry", "draft journal entries"))
        Return $"{Formatters.Count(Total, "item", "items")} in this period {verb} not included ({String.Join(", ", parts)})."
    End Function
End Class

''' <summary>
''' A generated report (Income Statement or Revenue vs Expenses, see ReportType): parameters, basis, every line, the facts behind them, and what was left out.
''' Saved whole (as JSON) in report_history.report_data, so a saved report reopens exactly as it was.
''' </summary>
<DataContract>
Public Class IncomeStatement
    Public Const ReportTypeName As String = "Income Statement"
    ''' <summary>The other report (REPORT_RULES.md §5a): same facts and totals, other lines.</summary>
    Public Const ComparisonTypeName As String = "Revenue vs Expenses"

    <DataMember(Order:=1)> Public Property ReportType As String = ReportTypeName
    <DataMember(Order:=2)> Public Property PeriodType As ReportPeriodType
    <DataMember(Order:=3)> Public Property StartDate As Date
    ''' <summary>Last day included.</summary>
    <DataMember(Order:=4)> Public Property EndDate As Date
    ''' <summary>Basis the numbers use (always Cash for now).</summary>
    <DataMember(Order:=5)> Public Property Basis As AccountingMethod
    ''' <summary>studio_settings.accounting_method when it was generated.</summary>
    <DataMember(Order:=6)> Public Property RequestedBasis As AccountingMethod
    <DataMember(Order:=7)> Public Property Lines As New List(Of StatementLine)
    <DataMember(Order:=8)> Public Property Facts As New List(Of ReportFact)
    <DataMember(Order:=9)> Public Property TotalRevenue As Decimal
    <DataMember(Order:=10)> Public Property CostOfServices As Decimal
    <DataMember(Order:=11)> Public Property GrossProfit As Decimal
    <DataMember(Order:=12)> Public Property OperatingExpenses As Decimal
    <DataMember(Order:=13)> Public Property NetIncome As Decimal
    <DataMember(Order:=14)> Public Property Excluded As New ExcludedSummary()
    <DataMember(Order:=15)> Public Property ClosedPeriods As New List(Of String)
    <DataMember(Order:=16)> Public Property GeneratedAt As DateTime
    <DataMember(Order:=17)> Public Property GeneratedBy As String = ""
    ''' <summary>"December 2026", "Q4 FY 2026 (Oct 1, 2026 – Dec 31, 2026)"… as worded when generated.</summary>
    <DataMember(Order:=18)> Public Property PeriodLabel As String = ""

    ' Set when saved / loaded from report_history (not part of the JSON).
    Public Property HistoryId As Integer
    Public Property ReportNo As String = ""
    Public Property RegeneratedFromNo As String = ""
    ''' <summary>True when opened from View Report History (shown as saved, not recomputed).</summary>
    Public Property FromHistory As Boolean

    Public ReadOnly Property ToExclusive As Date
        Get
            Return EndDate.AddDays(1)
        End Get
    End Property

    ''' <summary>True for Revenue vs Expenses.</summary>
    Public ReadOnly Property IsComparison As Boolean
        Get
            Return ReportType = ComparisonTypeName
        End Get
    End Property

    ''' <summary>Cost of Services + Operating Expenses.</summary>
    Public ReadOnly Property TotalExpenses As Decimal
        Get
            Return CostOfServices + OperatingExpenses
        End Get
    End Property

    ''' <summary>The report's category name per ledger account, as worded when it was generated.</summary>
    Public Function CategoryNames() As Dictionary(Of Integer, String)
        Return Lines.Where(Function(l) l.Kind = StatementLineKind.Detail AndAlso l.AccountId.HasValue).
            ToDictionary(Function(l) l.AccountId.Value, Function(l) l.Label)
    End Function

    ''' <summary>
    ''' Revenue and expenses per day (up to 31 days), week (up to 92), month (up to 3 years) or year, from the facts.
    ''' Every day of the range is in exactly one bucket, so they add up to the totals.
    ''' </summary>
    Public Function ChartBuckets() As List(Of ReportBucket)
        Dim list As New List(Of ReportBucket)
        Dim unit As ReportBucketUnit = BucketUnit
        Dim first As Date = StartDate
        While first < ToExclusive
            Dim nextFirst As Date
            Dim label As String
            Select Case unit
                Case ReportBucketUnit.Day, ReportBucketUnit.Week
                    nextFirst = first.AddDays(If(unit = ReportBucketUnit.Day, 1, 7))
                    label = first.ToString("MMM d", Formatters.Culture)
                Case ReportBucketUnit.Month
                    nextFirst = New Date(first.Year, first.Month, 1).AddMonths(1)
                    label = first.ToString("MMM yyyy", Formatters.Culture)
                Case Else
                    nextFirst = New Date(first.Year + 1, 1, 1)
                    label = first.ToString("yyyy", Formatters.Culture)
            End Select
            If nextFirst > ToExclusive Then nextFirst = ToExclusive
            list.Add(New ReportBucket With {.Label = label, .First = first, .ToExclusive = nextFirst})
            first = nextFirst
        End While
        Dim i As Integer = 0
        For Each f In Facts.OrderBy(Function(x) x.FactDate)
            While f.FactDate >= list(i).ToExclusive
                i += 1
            End While
            If f.Kind = ReportRules.KindRevenue Then list(i).Revenue += f.Amount Else list(i).Expenses += f.Amount
        Next
        Return list
    End Function

    Public ReadOnly Property BucketUnit As ReportBucketUnit
        Get
            Dim days As Integer = CInt((ToExclusive - StartDate).TotalDays)
            If days <= 31 Then Return ReportBucketUnit.Day
            If days <= 92 Then Return ReportBucketUnit.Week
            Return If(ToExclusive <= StartDate.AddYears(3), ReportBucketUnit.Month, ReportBucketUnit.Year)
        End Get
    End Property

    Public ReadOnly Property IsLoss As Boolean
        Get
            Return NetIncome < 0D
        End Get
    End Property

    Public ReadOnly Property BasisText As String
        Get
            Return If(Basis = AccountingMethod.Accrual, "Accrual basis", "Cash basis")
        End Get
    End Property

    ''' <summary>"Cash basis" or "Cash basis (Settings say Accrual: not available yet)".</summary>
    Public ReadOnly Property BasisDescription As String
        Get
            If RequestedBasis = Basis Then Return BasisText & " (payments received, expenses paid)"
            Return BasisText & " — Settings say Accrual, which isn't available yet"
        End Get
    End Property

    Public Function FindLine(key As String) As StatementLine
        Return Lines.FirstOrDefault(Function(l) l.Key = key)
    End Function
End Class

Public Enum ReportBucketUnit
    Day
    Week
    Month
    Year
End Enum

''' <summary>One pair of columns of the Revenue vs Expenses chart.</summary>
Public Class ReportBucket
    Public Property Label As String = ""
    Public Property First As Date
    Public Property ToExclusive As Date
    Public Property Revenue As Decimal
    Public Property Expenses As Decimal
End Class

''' <summary>One row of View Report History.</summary>
Public Class ReportHistoryItem
    Public Property Id As Integer
    Public Property ReportNo As String = ""
    Public Property ReportType As String = ""
    Public Property PeriodType As String = ""
    Public Property StartDate As Date
    Public Property EndDate As Date
    Public Property Basis As String = ""
    Public Property TotalRevenue As Decimal
    Public Property NetIncome As Decimal
    Public Property ExcludedItems As Integer
    Public Property ClosedPeriods As String = ""
    Public Property GeneratedBy As String = ""
    Public Property GeneratedAt As DateTime
    Public Property RegeneratedFromNo As String = ""

    Public ReadOnly Property PeriodText As String
        Get
            Return ReportPeriods.Describe(PeriodType, StartDate, EndDate)
        End Get
    End Property

    ''' <summary>Compact form for the history list ("Quarter: Oct 1 – Dec 31, 2026").</summary>
    Public ReadOnly Property PeriodShortText As String
        Get
            Return ReportPeriods.ShortDescribe(PeriodType, StartDate, EndDate)
        End Get
    End Property
End Class
