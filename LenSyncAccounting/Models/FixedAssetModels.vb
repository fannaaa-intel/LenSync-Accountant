''' <summary>
''' Fixed assets and straight-line depreciation (Phase 7.5): fixed values, wording and the arithmetic, kept
''' free of database code so the tests can check it directly.
''' </summary>
Public NotInheritable Class FixedAssetRules
    Private Sub New()
    End Sub

    Public Const StatusActive As String = "Active"
    Public Const StatusDisposed As String = "Disposed"
    Public Const Table As String = "fixed_assets"
    Public Const RunTable As String = "depreciation_runs"
    Public Const JournalType As String = "Depreciation"

    ''' <summary>Ledger account codes (seed.sql / migration 002) the register and the depreciation entries use.</summary>
    Public Const AssetAccountCode As String = "1500"
    Public Const AccumulatedAccountCode As String = "1510"
    Public Const DepreciationAccountCode As String = "6095"

    Public Const DefaultLifeMonths As Integer = 60
    Public Const MaxLifeMonths As Integer = 600
    Public Const MaxNameLength As Integer = 150
    Public Const MaxCategoryLength As Integer = 60
    Public Const MaxNotesLength As Integer = 500
    Public Const DefaultThreshold As Decimal = 10000D

    ''' <summary>First day of the month of d.</summary>
    Public Shared Function MonthStart(d As Date) As Date
        Return New Date(d.Year, d.Month, 1)
    End Function

    ''' <summary>Last day of the month of d.</summary>
    Public Shared Function MonthEnd(d As Date) As Date
        Return MonthStart(d).AddMonths(1).AddDays(-1)
    End Function

    ''' <summary>"November 2026".</summary>
    Public Shared Function MonthName(month As Date) As String
        Return month.ToString("MMMM yyyy", Formatters.Culture)
    End Function

    ''' <summary>Months from the depreciation start up to and including month (0 before the start).</summary>
    Public Shared Function MonthsElapsed(depreciationStart As Date, month As Date) As Integer
        Dim s As Date = MonthStart(depreciationStart)
        Dim m As Date = MonthStart(month)
        If m < s Then Return 0
        Return (m.Year - s.Year) * 12 + (m.Month - s.Month) + 1
    End Function

    ''' <summary>
    ''' Straight-line depreciation due from the start up to the end of month: (cost − salvage) × months ÷ life,
    ''' rounded to the centavo, never past cost − salvage. Month by month the rounding evens out, and the last
    ''' month of the useful life brings the total exactly to cost − salvage.
    ''' </summary>
    Public Shared Function ScheduledToDate(cost As Decimal, salvage As Decimal, lifeMonths As Integer,
                                           depreciationStart As Date, month As Date) As Decimal
        Dim depreciable As Decimal = cost - salvage
        If depreciable <= 0D OrElse lifeMonths <= 0 Then Return 0D
        Dim n As Integer = MonthsElapsed(depreciationStart, month)
        If n <= 0 Then Return 0D
        If n >= lifeMonths Then Return depreciable
        Return Math.Min(depreciable, Math.Round(depreciable * n / lifeMonths, 2, MidpointRounding.AwayFromZero))
    End Function

    ''' <summary>The usual monthly amount ((cost − salvage) ÷ life, rounded).</summary>
    Public Shared Function MonthlyAmount(cost As Decimal, salvage As Decimal, lifeMonths As Integer) As Decimal
        If lifeMonths <= 0 Then Return 0D
        Return Math.Round((cost - salvage) / lifeMonths, 2, MidpointRounding.AwayFromZero)
    End Function

    ''' <summary>Default depreciation start: the first day of the month after the purchase.</summary>
    Public Shared Function DefaultStart(purchaseDate As Date) As Date
        Return MonthStart(purchaseDate).AddMonths(1)
    End Function
End Class

''' <summary>One asset of the register (Fixed Assets screen, details dialog).</summary>
Public Class FixedAssetRow
    Public Property Id As Integer
    Public Property AssetNo As String = ""
    Public Property AssetName As String = ""
    Public Property Category As String = ""
    Public Property ExpenseId As Integer?
    Public Property ExpenseNo As String = ""
    Public Property SupplierName As String = ""
    Public Property PurchaseDate As Date
    Public Property Cost As Decimal
    Public Property SalvageValue As Decimal
    Public Property UsefulLifeMonths As Integer
    Public Property DepreciationStart As Date
    Public Property Status As String = ""
    Public Property DisposedDate As Date?
    Public Property DisposeReason As String = ""
    Public Property DisposedBy As String = ""
    Public Property Notes As String = ""
    ''' <summary>Depreciation in posted runs.</summary>
    Public Property Accumulated As Decimal
    ''' <summary>Depreciation in Draft runs (not in the books until posted).</summary>
    Public Property Pending As Decimal
    Public Property LastPostedMonth As Date?
    Public Property CreatedBy As String = ""
    Public Property CreatedAt As DateTime

    Public ReadOnly Property BookValue As Decimal
        Get
            Return Cost - Accumulated
        End Get
    End Property

    Public ReadOnly Property Depreciable As Decimal
        Get
            Return Cost - SalvageValue
        End Get
    End Property

    Public ReadOnly Property MonthlyAmount As Decimal
        Get
            Return FixedAssetRules.MonthlyAmount(Cost, SalvageValue, UsefulLifeMonths)
        End Get
    End Property

    Public ReadOnly Property LastMonth As Date
        Get
            Return FixedAssetRules.MonthStart(DepreciationStart).AddMonths(UsefulLifeMonths - 1)
        End Get
    End Property

    Public ReadOnly Property IsActive As Boolean
        Get
            Return Status = FixedAssetRules.StatusActive
        End Get
    End Property

    Public ReadOnly Property FullyDepreciated As Boolean
        Get
            Return Accumulated + Pending >= Depreciable
        End Get
    End Property
End Class

''' <summary>One month of an asset's depreciation schedule (planned, and what was actually run).</summary>
Public Class DepreciationScheduleLine
    Public Property Month As Date
    Public Property Scheduled As Decimal
    ''' <summary>Running total of the plan after this month.</summary>
    Public Property ScheduledToDate As Decimal
    Public Property BookValueAfter As Decimal
    ''' <summary>JE- number of the run that covered this month ("" when none yet).</summary>
    Public Property EntryNo As String = ""
    ''' <summary>Posted / Draft / "" (not run yet) / "Catch-up" when a later run covered it.</summary>
    Public Property State As String = ""
End Class

''' <summary>Capitalise: turn an equipment expense into a fixed asset.</summary>
Public Class CapitaliseInput
    Public Property ExpenseId As Integer
    Public Property AssetName As String = ""
    Public Property Category As String = ""
    Public Property SalvageValue As Decimal
    Public Property UsefulLifeMonths As Integer = FixedAssetRules.DefaultLifeMonths
    Public Property DepreciationStart As Date
    Public Property Notes As String = ""
End Class

''' <summary>What the Capitalise dialog needs about the expense (and why it can't be capitalised, if so).</summary>
Public Class CapitaliseCandidate
    Public Property ExpenseId As Integer
    Public Property TransactionNo As String = ""
    Public Property ExpenseName As String = ""
    Public Property SupplierName As String = ""
    Public Property CategoryName As String = ""
    Public Property ExpenseDate As Date
    Public Property Cost As Decimal
    Public Property Threshold As Decimal
    Public Property AmountPaid As Decimal
    ''' <summary>Why it can't be capitalised (written for the user), or "" when it can.</summary>
    Public Property Problem As String = ""
    Public Property Categories As New List(Of String)
End Class

''' <summary>One asset's line in a depreciation run.</summary>
Public Class DepreciationPlanLine
    Public Property AssetId As Integer
    Public Property AssetNo As String = ""
    Public Property AssetName As String = ""
    Public Property Amount As Decimal
    ''' <summary>Months this line covers (more than 1 when it catches up months that were never run).</summary>
    Public Property MonthsCovered As Integer
End Class

''' <summary>The run Post depreciation would create for a month (the preview and the real thing use the same plan).</summary>
Public Class DepreciationPlan
    Public Property Month As Date
    Public Property Lines As New List(Of DepreciationPlanLine)
    ''' <summary>Why the month can't be run (written for the user), or "" when it can.</summary>
    Public Property Problem As String = ""

    Public ReadOnly Property Total As Decimal
        Get
            Return Lines.Sum(Function(l) l.Amount)
        End Get
    End Property

    Public ReadOnly Property EntryDate As Date
        Get
            Return FixedAssetRules.MonthEnd(Month)
        End Get
    End Property
End Class

''' <summary>Everything the Fixed Assets screen shows.</summary>
Public Class FixedAssetPageData
    Public Property Assets As New List(Of FixedAssetRow)
    ''' <summary>Last full month (the month Post depreciation offers first).</summary>
    Public Property SuggestedMonth As Date
    ''' <summary>Depreciation due up to SuggestedMonth that no run covers yet (0 when up to date).</summary>
    Public Property DueThroughSuggested As Decimal
    Public Property Threshold As Decimal
    ''' <summary>Months with an active run (Draft or Posted), newest first: month, entry no., status, total.</summary>
    Public Property Runs As New List(Of DepreciationRunInfo)
End Class

Public Class DepreciationRunInfo
    Public Property Month As Date
    Public Property EntryNo As String = ""
    Public Property Status As String = ""
    Public Property Total As Decimal
End Class

''' <summary>A fixed-asset action the rules don't allow. Message is written for users.</summary>
Public Class FixedAssetActionException
    Inherits ActionRefusedException

    Public Sub New(message As String)
        MyBase.New(message)
    End Sub
End Class
