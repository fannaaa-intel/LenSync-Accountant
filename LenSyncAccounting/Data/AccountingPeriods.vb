Imports MySql.Data.MySqlClient

''' <summary>
''' The closed-period rule as the app checks it before the database triggers would (same test as
''' fn_period_is_closed), so the user gets a friendly message naming the period instead of error 1644.
''' </summary>
Public NotInheritable Class AccountingPeriods

    Private Sub New()
    End Sub

    ''' <summary>Name of the Closed period that contains d ("November 2026"), or Nothing when the date is open.</summary>
    Public Shared Function ClosedPeriodName(conn As MySqlConnection, tx As MySqlTransaction, d As Date) As String
        Using cmd As New MySqlCommand(
            "SELECT period_name FROM accounting_periods WHERE status = 'Closed' AND @d BETWEEN start_date AND end_date " &
            "ORDER BY start_date LIMIT 1", conn, tx)
            cmd.Parameters.AddWithValue("@d", d.Date)
            Dim v As Object = cmd.ExecuteScalar()
            Return If(v Is Nothing OrElse IsDBNull(v), Nothing, Convert.ToString(v))
        End Using
    End Function

    ''' <summary>Same check on its own connection (dialogs use it to warn before saving).</summary>
    Public Shared Function ClosedPeriodName(d As Date) As String
        Using conn = Db.GetConnection()
            Return ClosedPeriodName(conn, Nothing, d)
        End Using
    End Function

    ''' <summary>
    ''' "EXP-000012 is dated Sep 5, 2026, in September 2026, a closed accounting period. Closed periods are
    ''' read-only, so it can't be approved. ..." subject = what is dated; verb completes "so it can't be ...".
    ''' </summary>
    Public Shared Function ClosedMessage(subject As String, d As Date, periodName As String, verb As String) As String
        Dim period As String = If(String.IsNullOrEmpty(periodName), "a closed accounting period", periodName & ", a closed accounting period")
        Return $"{subject} is dated {d.ToString("MMM d, yyyy", Formatters.Culture)}, in {period}. " &
               $"Closed periods are read-only, so it can't be {verb}. The administrator can reopen the period in Settings > Accounting Periods if a correction is really needed."
    End Function

End Class
