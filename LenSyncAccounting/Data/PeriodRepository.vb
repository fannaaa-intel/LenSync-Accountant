Imports System.Globalization
Imports MySql.Data.MySqlClient

''' <summary>
''' Accounting periods (Settings > Accounting Periods): list, add a month, close, reopen. Administrators only (Session +
''' database). Closing makes every record dated inside the period read-only (the triggers check fn_period_is_closed).
''' Reopening (decided 2026-12-08) needs a reason, goes latest-first and is written to audit_log; the database
''' refuses a reopen without reopened_by / reopened_at / reopen_reason, or while a later period is still closed.
''' </summary>
Public NotInheritable Class PeriodRepository

    Private Sub New()
    End Sub

    Public Const Table As String = "accounting_periods"

    Public Shared Function List() As List(Of PeriodRow)
        SettingsGuard.RequireAdminNow("view the accounting periods")
        Dim rows As New List(Of PeriodRow)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(
                "SELECT p.id, p.period_name, p.start_date, p.end_date, p.status, COALESCE(cu.full_name, '') AS closed_by_name, p.closed_at, " &
                "       COALESCE(ru.full_name, '') AS reopened_by_name, p.reopened_at, COALESCE(p.reopen_reason, '') AS reopen_reason, COALESCE(p.notes, '') AS notes " &
                "FROM accounting_periods p LEFT JOIN users cu ON cu.id = p.closed_by LEFT JOIN users ru ON ru.id = p.reopened_by " &
                "ORDER BY p.start_date DESC", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        rows.Add(ReadRow(r))
                    End While
                End Using
            End Using
        End Using
        Return rows
    End Function

    Private Shared Function ReadRow(r As MySqlDataReader) As PeriodRow
        Return New PeriodRow With {
            .Id = Convert.ToInt32(r("id")),
            .Name = Convert.ToString(r("period_name")),
            .StartDate = Convert.ToDateTime(r("start_date")),
            .EndDate = Convert.ToDateTime(r("end_date")),
            .Status = Convert.ToString(r("status")),
            .ClosedByName = Convert.ToString(r("closed_by_name")),
            .ClosedAt = If(IsDBNull(r("closed_at")), CType(Nothing, DateTime?), Convert.ToDateTime(r("closed_at"))),
            .ReopenedByName = Convert.ToString(r("reopened_by_name")),
            .ReopenedAt = If(IsDBNull(r("reopened_at")), CType(Nothing, DateTime?), Convert.ToDateTime(r("reopened_at"))),
            .ReopenReason = Convert.ToString(r("reopen_reason")),
            .Notes = Convert.ToString(r("notes"))}
    End Function

    ''' <summary>The month after the latest period (or this month when there is none): what "Add period" suggests.</summary>
    Public Shared Function NextMonthStart() As Date
        SettingsGuard.RequireAdminNow("add accounting periods")
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand("SELECT MAX(end_date) FROM accounting_periods", conn)
                Dim v As Object = cmd.ExecuteScalar()
                If v Is Nothing OrElse IsDBNull(v) Then Return New Date(Date.Today.Year, Date.Today.Month, 1)
                Dim d As Date = Convert.ToDateTime(v).AddDays(1)
                Return New Date(d.Year, d.Month, 1)
            End Using
        End Using
    End Function

    ''' <summary>Adds the calendar month as an Open period ("January 2027"). Refuses overlaps (the trigger checks too).</summary>
    Public Shared Function AddMonth(year As Integer, month As Integer) As Integer
        SettingsGuard.RequireAdmin("add accounting periods")
        If month < 1 OrElse month > 12 OrElse year < 2000 OrElse year > 2100 Then Throw New SettingsActionException("Choose a month and a year between 2000 and 2100.")
        Dim start As New Date(year, month, 1)
        Dim [end] As Date = start.AddMonths(1).AddDays(-1)
        Dim name As String = start.ToString("MMMM yyyy", CultureInfo.InvariantCulture)
        Using conn = Db.GetConnection()
            Using tx = conn.BeginTransaction()
                SettingsGuard.RequireAdminInDb(conn, tx)
                Using cmd As New MySqlCommand("SELECT period_name FROM accounting_periods WHERE @s <= end_date AND @e >= start_date LIMIT 1", conn, tx)
                    cmd.Parameters.AddWithValue("@s", start)
                    cmd.Parameters.AddWithValue("@e", [end])
                    Dim v As Object = cmd.ExecuteScalar()
                    If v IsNot Nothing AndAlso Not IsDBNull(v) Then Throw New SettingsActionException($"{name} overlaps the existing period {v}.")
                End Using
                Dim id As Integer
                Using cmd As New MySqlCommand("INSERT INTO accounting_periods (period_name, start_date, end_date, status) VALUES (@n, @s, @e, 'Open'); SELECT LAST_INSERT_ID();", conn, tx)
                    cmd.Parameters.AddWithValue("@n", name)
                    cmd.Parameters.AddWithValue("@s", start)
                    cmd.Parameters.AddWithValue("@e", [end])
                    id = Convert.ToInt32(cmd.ExecuteScalar())
                End Using
                AuditService.Log(conn, tx, AuditService.Actions.Add, Table, id, Nothing,
                                 AuditService.Values("period_name", name, "start_date", start.ToString("yyyy-MM-dd"), "end_date", [end].ToString("yyyy-MM-dd"), "status", "Open"),
                                 $"Accounting period {name} added.")
                tx.Commit()
                Return id
            End Using
        End Using
    End Function

    ''' <summary>What is still pending / draft inside the period (the Close confirmation shows it).</summary>
    Public Shared Function GetCloseCheck(id As Integer) As PeriodCloseCheck
        SettingsGuard.RequireAdminNow("close accounting periods")
        Using conn = Db.GetConnection()
            Dim p As PeriodRow = ReadPeriod(conn, Nothing, id, lock:=False)
            Return CloseCheck(conn, Nothing, p)
        End Using
    End Function

    Private Shared Function CloseCheck(conn As MySqlConnection, tx As MySqlTransaction, p As PeriodRow) As PeriodCloseCheck
        Dim c As New PeriodCloseCheck With {.Period = p}
        Dim count = Function(sql As String) As Integer
                        Using cmd As New MySqlCommand(sql, conn, tx)
                            cmd.Parameters.AddWithValue("@s", p.StartDate)
                            cmd.Parameters.AddWithValue("@e", p.EndDate)
                            Return Convert.ToInt32(cmd.ExecuteScalar())
                        End Using
                    End Function
        c.UnverifiedRevenue = count("SELECT COUNT(*) FROM revenue_transactions WHERE is_deleted = 0 AND is_verified = 0 AND is_rejected = 0 AND payment_date BETWEEN @s AND @e")
        c.UnverifiedExpenses = count("SELECT COUNT(*) FROM expense_transactions WHERE is_deleted = 0 AND is_verified = 0 AND is_rejected = 0 AND expense_date BETWEEN @s AND @e")
        c.UnverifiedPayments = count("SELECT COUNT(*) FROM expense_payments p WHERE p.is_voided = 0 AND p.is_verified = 0 AND p.is_rejected = 0 AND p.payment_date BETWEEN @s AND @e " &
                                     "AND NOT EXISTS (SELECT 1 FROM expense_transactions e WHERE e.id = p.expense_transaction_id AND e.is_rejected = 1)")
        c.DraftJournals = count("SELECT COUNT(*) FROM journal_entries WHERE status = 'Draft' AND entry_date BETWEEN @s AND @e")
        Return c
    End Function

    Private Shared Function ReadPeriod(conn As MySqlConnection, tx As MySqlTransaction, id As Integer, lock As Boolean) As PeriodRow
        Using cmd As New MySqlCommand(
            "SELECT p.id, p.period_name, p.start_date, p.end_date, p.status, '' AS closed_by_name, p.closed_at, '' AS reopened_by_name, p.reopened_at, " &
            "       COALESCE(p.reopen_reason, '') AS reopen_reason, COALESCE(p.notes, '') AS notes FROM accounting_periods p WHERE p.id = @id" &
            If(lock, " FOR UPDATE", ""), conn, tx)
            cmd.Parameters.AddWithValue("@id", id)
            Using r = cmd.ExecuteReader()
                If Not r.Read() Then Throw New SettingsActionException("That accounting period no longer exists.")
                Return ReadRow(r)
            End Using
        End Using
    End Function

    ''' <summary>
    ''' Closes a period: everything dated in it becomes read-only. Refused when the period hasn't ended yet or an
    ''' earlier period is still open (close them in order). Pending / draft items don't block closing (the
    ''' confirmation lists them) but can't be approved or posted afterwards.
    ''' </summary>
    Public Shared Sub Close(id As Integer, notes As String)
        SettingsGuard.RequireAdmin("close accounting periods")
        notes = If(notes, "").Trim()
        If notes.Length > 255 Then Throw New SettingsActionException("The note can be at most 255 characters.")
        Using conn = Db.GetConnection()
            Using tx = conn.BeginTransaction()
                SettingsGuard.RequireAdminInDb(conn, tx)
                Dim p As PeriodRow = ReadPeriod(conn, tx, id, lock:=True)
                If p.IsClosed Then Throw New SettingsActionException($"{p.Name} is already closed.")
                If p.EndDate >= Date.Today Then
                    Throw New SettingsActionException($"{p.Name} hasn't ended yet (it runs until {Formatters.StudioDate(p.EndDate)}). Close it after its last day.")
                End If
                Using cmd As New MySqlCommand("SELECT period_name FROM accounting_periods WHERE status = 'Open' AND start_date < @s ORDER BY start_date LIMIT 1", conn, tx)
                    cmd.Parameters.AddWithValue("@s", p.StartDate)
                    Dim v As Object = cmd.ExecuteScalar()
                    If v IsNot Nothing AndAlso Not IsDBNull(v) Then
                        Throw New SettingsActionException($"{v} is still open. Close the periods in order: {v} first.")
                    End If
                End Using
                Dim check As PeriodCloseCheck = CloseCheck(conn, tx, p)
                Using cmd As New MySqlCommand(
                    "UPDATE accounting_periods SET status = 'Closed', closed_by = @me, closed_at = NOW(), notes = @n WHERE id = @id", conn, tx)
                    cmd.Parameters.AddWithValue("@me", Session.CurrentUser.Id)
                    cmd.Parameters.AddWithValue("@n", If(notes.Length = 0, CObj(DBNull.Value), notes))
                    cmd.Parameters.AddWithValue("@id", id)
                    cmd.ExecuteNonQuery()
                End Using
                AuditService.Log(conn, tx, AuditService.Actions.ClosePeriod, Table, id,
                                 AuditService.Values("status", "Open"),
                                 AuditService.Values("status", "Closed", "notes", If(notes.Length = 0, Nothing, notes),
                                                     "open_items", If(check.HasOpenItems, check.Describe(), "none")),
                                 $"Accounting period {p.Name} closed.")
                tx.Commit()
                AppLog.Info($"{Session.CurrentUser.Username} closed accounting period {p.Name}.")
            End Using
        End Using
    End Sub

    ''' <summary>
    ''' Reopens a closed period (administrator, required reason, latest closed period first). Records reopened_by,
    ''' reopened_at and the reason on the row and in audit_log.
    ''' </summary>
    Public Shared Sub Reopen(id As Integer, reason As String)
        SettingsGuard.RequireAdmin("reopen accounting periods")
        Dim problem As String = SettingsRules.ReopenReasonProblem(reason)
        If problem IsNot Nothing Then Throw New SettingsActionException(problem)
        reason = reason.Trim()
        Using conn = Db.GetConnection()
            Using tx = conn.BeginTransaction()
                SettingsGuard.RequireAdminInDb(conn, tx)
                Dim p As PeriodRow = ReadPeriod(conn, tx, id, lock:=True)
                If Not p.IsClosed Then Throw New SettingsActionException($"{p.Name} is already open.")
                Using cmd As New MySqlCommand("SELECT period_name FROM accounting_periods WHERE status = 'Closed' AND start_date > @s ORDER BY start_date DESC LIMIT 1", conn, tx)
                    cmd.Parameters.AddWithValue("@s", p.StartDate)
                    Dim v As Object = cmd.ExecuteScalar()
                    If v IsNot Nothing AndAlso Not IsDBNull(v) Then
                        Throw New SettingsActionException($"{v} is closed too and comes later. Reopen the latest closed period first ({v}).")
                    End If
                End Using
                ' A NEW reopened_at is required by the trigger: two reopens in the same second get the next second.
                Using cmd As New MySqlCommand(
                    "UPDATE accounting_periods SET status = 'Open', reopened_by = @me, " &
                    "       reopened_at = GREATEST(NOW(), COALESCE(reopened_at + INTERVAL 1 SECOND, NOW())), reopen_reason = @r WHERE id = @id", conn, tx)
                    cmd.Parameters.AddWithValue("@me", Session.CurrentUser.Id)
                    cmd.Parameters.AddWithValue("@r", reason)
                    cmd.Parameters.AddWithValue("@id", id)
                    cmd.ExecuteNonQuery()
                End Using
                AuditService.Log(conn, tx, AuditService.Actions.ReopenPeriod, Table, id,
                                 AuditService.Values("status", "Closed", "closed_at", p.ClosedAt),
                                 AuditService.Values("status", "Open", "reopen_reason", reason),
                                 $"Accounting period {p.Name} reopened: {reason}")
                tx.Commit()
                AppLog.Info($"{Session.CurrentUser.Username} reopened accounting period {p.Name}.")
            End Using
        End Using
    End Sub

End Class
