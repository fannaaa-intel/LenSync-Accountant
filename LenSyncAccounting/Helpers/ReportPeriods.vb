''' <summary>
''' Report Period → Start / End dates (docs/REPORT_RULES.md §6). Quarters and years follow the studio's fiscal
''' year (studio_settings.fiscal_year_start_month / _day); Q1 starts on the fiscal year start.
''' </summary>
Public NotInheritable Class ReportPeriods

    Private Sub New()
    End Sub

    Public Shared ReadOnly Names As String() = {"Daily", "Monthly", "Quarterly", "Annual", "Custom"}

    Public Shared Function Parse(value As String) As ReportPeriodType
        Dim t As ReportPeriodType
        If [Enum].TryParse(If(value, ""), True, t) Then Return t
        Return ReportPeriodType.Custom
    End Function

    ''' <summary>
    ''' The period of the given type that contains anchor: Item1 = first day, Item2 = last day (inclusive).
    ''' Custom returns anchor..anchor (the caller keeps its own end date).
    ''' </summary>
    Public Shared Function Range(type As ReportPeriodType, anchor As Date, fiscalMonth As Integer, fiscalDay As Integer) As Tuple(Of Date, Date)
        anchor = anchor.Date
        Select Case type
            Case ReportPeriodType.Monthly
                Dim s As New Date(anchor.Year, anchor.Month, 1)
                Return Tuple.Create(s, s.AddMonths(1).AddDays(-1))
            Case ReportPeriodType.Quarterly
                Dim fy As Date = PeriodRange.FiscalYearStart(anchor, fiscalMonth, fiscalDay)
                For k As Integer = 0 To 3
                    Dim qs As Date = QuarterStart(fy, k, fiscalDay)
                    Dim qe As Date = QuarterStart(fy, k + 1, fiscalDay)
                    If anchor < qe Then Return Tuple.Create(qs, qe.AddDays(-1))
                Next
                Return Tuple.Create(QuarterStart(fy, 3, fiscalDay), QuarterStart(fy, 4, fiscalDay).AddDays(-1))
            Case ReportPeriodType.Annual
                Dim fy As Date = PeriodRange.FiscalYearStart(anchor, fiscalMonth, fiscalDay)
                Return Tuple.Create(fy, QuarterStart(fy, 4, fiscalDay).AddDays(-1))
            Case Else
                Return Tuple.Create(anchor, anchor)
        End Select
    End Function

    ''' <summary>Start of quarter k (0 = Q1, 4 = next fiscal year) of the fiscal year starting fyStart.</summary>
    Private Shared Function QuarterStart(fyStart As Date, k As Integer, fiscalDay As Integer) As Date
        Dim m As Integer = fyStart.Month - 1 + 3 * k
        Dim year As Integer = fyStart.Year + m \ 12
        Dim month As Integer = m Mod 12 + 1
        Return New Date(year, month, Math.Max(1, Math.Min(fiscalDay, Date.DaysInMonth(year, month))))
    End Function

    ''' <summary>Quarter number (1–4) of the fiscal year for a quarter that starts on qStart.</summary>
    Public Shared Function QuarterNumber(qStart As Date, fiscalMonth As Integer, fiscalDay As Integer) As Integer
        Dim fy As Date = PeriodRange.FiscalYearStart(qStart, fiscalMonth, fiscalDay)
        For k As Integer = 0 To 3
            If qStart < QuarterStart(fy, k + 1, fiscalDay) Then Return k + 1
        Next
        Return 4
    End Function

    ''' <summary>"FY 2026" when the fiscal year is the calendar year, else "FY 2026–27".</summary>
    Public Shared Function FiscalYearLabel(fyStart As Date) As String
        If fyStart.Month = 1 AndAlso fyStart.Day = 1 Then Return "FY " & fyStart.Year.ToString(Formatters.Culture)
        Return "FY " & fyStart.Year.ToString(Formatters.Culture) & "–" & ((fyStart.Year + 1) Mod 100).ToString("00", Formatters.Culture)
    End Function

    ''' <summary>"Dec 1, 2026 – Dec 31, 2026" (or one date).</summary>
    Public Shared Function DatesText(first As Date, last As Date) As String
        If first = last Then Return first.ToString("MMM d, yyyy", Formatters.Culture)
        Return first.ToString("MMM d, yyyy", Formatters.Culture) & " – " & last.ToString("MMM d, yyyy", Formatters.Culture)
    End Function

    ''' <summary>
    ''' Heading for a report: "December 2026", "Q3 FY 2026 (Jul 1, 2026 – Sep 30, 2026)", "FY 2026 (…)",
    ''' "Monday, Dec 7, 2026", "Custom: Dec 1, 2026 – Dec 7, 2026". Quarter and year labels need the fiscal year
    ''' start, which they take from the dates themselves (a quarter / year starts on its first day).
    ''' </summary>
    Public Shared Function Describe(periodType As String, first As Date, last As Date) As String
        Dim ci = Formatters.Culture
        Select Case Parse(periodType)
            Case ReportPeriodType.Daily
                Return first.ToString("dddd, MMM d, yyyy", ci)
            Case ReportPeriodType.Monthly
                Return first.ToString("MMMM yyyy", ci)
            Case ReportPeriodType.Quarterly
                ' Without the fiscal year start the quarter is labelled by its dates.
                Return "Quarter: " & DatesText(first, last)
            Case ReportPeriodType.Annual
                Return FiscalYearLabel(first) & " (" & DatesText(first, last) & ")"
            Case Else
                Return "Custom: " & DatesText(first, last)
        End Select
    End Function

    ''' <summary>"Oct 1 – Dec 31, 2026" (year written once when both dates share it), or one date.</summary>
    Public Shared Function CompactDatesText(first As Date, last As Date) As String
        Dim ci = Formatters.Culture
        If first = last Then Return first.ToString("MMM d, yyyy", ci)
        If first.Year <> last.Year Then Return DatesText(first, last)
        Return first.ToString("MMM d", ci) & " – " & last.ToString("MMM d, yyyy", ci)
    End Function

    ''' <summary>
    ''' Short period text for lists (Report History): "Dec 7, 2026", "December 2026", "Quarter: Oct 1 – Dec 31, 2026",
    ''' "FY 2026", "Custom: Dec 1 – Dec 7, 2026". Describe gives the full heading.
    ''' </summary>
    Public Shared Function ShortDescribe(periodType As String, first As Date, last As Date) As String
        Select Case Parse(periodType)
            Case ReportPeriodType.Daily
                Return first.ToString("MMM d, yyyy", Formatters.Culture)
            Case ReportPeriodType.Monthly
                Return first.ToString("MMMM yyyy", Formatters.Culture)
            Case ReportPeriodType.Quarterly
                Return "Quarter: " & CompactDatesText(first, last)
            Case ReportPeriodType.Annual
                Return FiscalYearLabel(first)
            Case Else
                Return "Custom: " & CompactDatesText(first, last)
        End Select
    End Function

    ''' <summary>Like Describe, but names the fiscal quarter ("Q3 FY 2026 (Jul 1 – Sep 30, 2026)") when the fiscal year start is known.</summary>
    Public Shared Function Describe(periodType As ReportPeriodType, first As Date, last As Date, fiscalMonth As Integer, fiscalDay As Integer) As String
        If periodType = ReportPeriodType.Quarterly Then
            Dim q As Integer = QuarterNumber(first, fiscalMonth, fiscalDay)
            Dim fy As Date = PeriodRange.FiscalYearStart(first, fiscalMonth, fiscalDay)
            Return $"Q{q} {FiscalYearLabel(fy)} ({DatesText(first, last)})"
        End If
        Return Describe(periodType.ToString(), first, last)
    End Function

End Class
