Imports System.Globalization

''' <summary>Shared display formats: pesos (₱#,##0.00), percent changes, short dates.</summary>
Public NotInheritable Class Formatters

    Private Sub New()
    End Sub

    ''' <summary>Peso sign + Philippine number format, whatever the PC's regional settings are.</summary>
    Public Shared ReadOnly Culture As CultureInfo = CultureInfo.GetCultureInfo("en-PH")
    Public Const PesoFormat As String = "₱#,##0.00"

    ''' <summary>₱12,345.00; negatives as −₱1,234.00.</summary>
    Public Shared Function Peso(amount As Decimal) As String
        If amount < 0 Then Return "−" & Math.Abs(amount).ToString(PesoFormat, Culture)
        Return amount.ToString(PesoFormat, Culture)
    End Function

    ''' <summary>Statements (REPORT_RULES.md §5): ₱12,345.00; negatives in parentheses, (₱1,234.00).</summary>
    Public Shared Function StatementPeso(amount As Decimal) As String
        If amount < 0 Then Return "(" & (-amount).ToString(PesoFormat, Culture) & ")"
        Return amount.ToString(PesoFormat, Culture)
    End Function

    ''' <summary>Statements: a percentage like Percent, negatives in parentheses to match the amounts: (12.5%).</summary>
    Public Shared Function StatementPercent(fraction As Decimal) As String
        If fraction < 0 Then Return "(" & Percent(-fraction) & ")"
        Return Percent(fraction)
    End Function

    ''' <summary>A fraction as a percentage with one decimal: 0.253 → "25.3%".</summary>
    Public Shared Function Percent(fraction As Decimal) As String
        Return (Math.Round(fraction * 100D, 1, MidpointRounding.AwayFromZero)).ToString("#,##0.0", Culture) & "%"
    End Function

    ''' <summary>+₱1,234.00 / −₱1,234.00 (amounts in transaction lists).</summary>
    Public Shared Function SignedPeso(amount As Decimal) As String
        If amount < 0 Then Return "−" & Math.Abs(amount).ToString(PesoFormat, Culture)
        Return "+" & amount.ToString(PesoFormat, Culture)
    End Function

    ''' <summary>
    ''' Change from previous to current as a percentage, or Nothing when there is nothing to compare
    ''' with (previous = 0). Uses |previous| so a loss turning into a smaller loss reads as an increase.
    ''' </summary>
    Public Shared Function PercentChange(current As Decimal, previous As Decimal) As Decimal?
        If previous = 0D Then Return Nothing
        Return (current - previous) / Math.Abs(previous) * 100D
    End Function

    ''' <summary>"▲ 12.4%", "▼ 3.0%", "0.0%", or "New" when there was nothing before.</summary>
    Public Shared Function ChangeText(change As Decimal?, current As Decimal) As String
        If Not change.HasValue Then Return If(current = 0D, "No change", "New")
        Dim c As Decimal = Math.Round(change.Value, 1)
        If c > 0D Then Return "▲ " & c.ToString("#,##0.0", Culture) & "%"
        If c < 0D Then Return "▼ " & Math.Abs(c).ToString("#,##0.0", Culture) & "%"
        Return "0.0%"
    End Function

    ''' <summary>"Dec 3", or "Dec 3, 2025" when not this year.</summary>
    Public Shared Function ShortDate(d As Date) As String
        If d.Year = Date.Today.Year Then Return d.ToString("MMM d", Culture)
        Return d.ToString("MMM d, yyyy", Culture)
    End Function

    ''' <summary>"Dec 1 – 3", "Nov 28 – Dec 3", "Dec 3" (inclusive end).</summary>
    Public Shared Function DateRange(first As Date, last As Date) As String
        If first = last Then Return ShortDate(first)
        If first.Year = last.Year AndAlso first.Month = last.Month Then
            Return first.ToString("MMM d", Culture) & " – " & last.Day.ToString(Culture) &
                   If(last.Year = Date.Today.Year, "", ", " & last.Year.ToString(Culture))
        End If
        Return ShortDate(first) & " – " & ShortDate(last)
    End Function

    ''' <summary>
    ''' Reads a typed amount: "1500", "1,500.50", "₱1,500" (spaces, commas and the peso sign are ignored).
    ''' False for anything else, negatives or more than 2 decimal places.
    ''' </summary>
    Public Shared Function TryParseAmount(text As String, ByRef value As Decimal) As Boolean
        value = 0D
        Dim t As String = If(text, "").Replace("₱", "").Replace(",", "").Replace(" ", "").Trim()
        If t.Length = 0 Then Return False
        Dim v As Decimal
        If Not Decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, v) Then Return False
        If Decimal.Round(v, 2) <> v Then Return False
        value = v
        Return True
    End Function

    ''' <summary>An amount for an input box: "1,500.00" (no peso sign).</summary>
    Public Shared Function AmountInput(amount As Decimal) As String
        Return amount.ToString("#,##0.00", Culture)
    End Function

    ''' <summary>"1 invoice" / "3 invoices".</summary>
    Public Shared Function Count(n As Integer, singular As String, plural As String) As String
        Return n.ToString("#,##0", Culture) & " " & If(n = 1, singular, plural)
    End Function

End Class
