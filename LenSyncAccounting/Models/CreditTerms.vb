Imports System.Globalization

''' <summary>
''' Credit terms: how many days there are to pay, counted from the invoice / expense date (Phase 11.3).
''' 30 = "n/30"; 0 = due on receipt; Nothing = no terms recorded. Due date = date + terms. Terms only affect due
''' dates and overdue amounts, never a report total.
''' </summary>
Public NotInheritable Class CreditTerms

    Private Sub New()
    End Sub

    ''' <summary>Used when studio_settings can't be read (same as the column's default).</summary>
    Public Const DefaultDays As Integer = 30
    ''' <summary>Same limit as the database's CHECK constraints.</summary>
    Public Const MaxDays As Integer = 365

    Public Shared Function IsValid(days As Integer) As Boolean
        Return days >= 0 AndAlso days <= MaxDays
    End Function

    ''' <summary>"n/30", "On receipt" or "—": lists and exports.</summary>
    Public Shared Function Text(days As Integer?) As String
        If Not days.HasValue Then Return "—"
        Return If(days.Value = 0, "On receipt", "n/" & days.Value.ToString(CultureInfo.InvariantCulture))
    End Function

    ''' <summary>"n/30 (30 days)", "Due on receipt" or "—": the details dialogs.</summary>
    Public Shared Function LongText(days As Integer?) As String
        If Not days.HasValue Then Return "—"
        If days.Value = 0 Then Return "Due on receipt"
        Return Text(days) & " (" & Formatters.Count(days.Value, "day", "days") & ")"
    End Function

    Public Shared Function DueDate(fromDate As Date, days As Integer) As Date
        Return fromDate.Date.AddDays(days)
    End Function

    ''' <summary>
    ''' The terms behind a due date another system sent: the days between the two dates. Nothing when there is no
    ''' due date, or when the days are not valid terms.
    ''' </summary>
    Public Shared Function FromDueDate(fromDate As Date, due As Date?) As Integer?
        If Not due.HasValue Then Return Nothing
        Dim days As Integer = CInt((due.Value.Date - fromDate.Date).TotalDays)
        Return If(IsValid(days), days, CType(Nothing, Integer?))
    End Function

    ''' <summary>Past its due date with something still owed.</summary>
    Public Shared Function IsOverdue(due As Date?, balance As Decimal) As Boolean
        Return balance > 0D AndAlso due.HasValue AndAlso due.Value.Date < Date.Today
    End Function

    ''' <summary>Days past the due date while something is still owed; Nothing when it isn't overdue.</summary>
    Public Shared Function DaysOverdue(due As Date?, balance As Decimal) As Integer?
        If Not IsOverdue(due, balance) Then Return Nothing
        Return CInt((Date.Today - due.Value.Date).TotalDays)
    End Function

    ''' <summary>Reads typed terms: "30" or "n/30". Empty text = no terms (days = Nothing). False when it isn't 0 to 365 whole days.</summary>
    Public Shared Function TryParse(text As String, ByRef days As Integer?) As Boolean
        days = Nothing
        Dim t As String = If(text, "").Replace(" ", "")
        If t.StartsWith("n/", StringComparison.OrdinalIgnoreCase) Then
            t = t.Substring(2)
            If t.Length = 0 Then Return False
        End If
        If t.Length = 0 Then Return True
        Dim n As Integer
        If Not Integer.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, n) OrElse Not IsValid(n) Then Return False
        days = n
        Return True
    End Function
End Class
