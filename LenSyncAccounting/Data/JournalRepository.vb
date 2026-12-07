Imports System.Globalization
Imports MySql.Data.MySqlClient

''' <summary>
''' Journal entries (Phase 5): list, lines, Post, Reverse and Void. ADMIN ONLY, checked here as well as by
''' hiding the screen. Rules (the database triggers back every one of them up):
'''   * new entries start as Draft; only a balanced Draft (2+ lines, debits = credits) can be posted;
'''   * a Posted entry is never changed: it is cancelled by Reverse, which creates a new posted entry with the
'''     debits and credits swapped, linked to the original (reverses_entry_id), dated today;
'''   * an entry can be reversed once, and a reversal is never reversed itself;
'''   * a Draft that shouldn't be posted is voided (kept, with the reason);
'''   * nothing is dated inside a closed accounting period (friendly message, not error 1644).
''' Only Posted lines count in the totals (ReportRules), so posting changes the dashboard. Every action
''' writes audit_log rows (on the entry, and on the expense it adjusts) in the same transaction.
''' </summary>
Public NotInheritable Class JournalRepository

    Private Sub New()
    End Sub

    Public Const RowLimit As Integer = 2000
    Private Const Table As String = "journal_entries"
    Private Const ExpenseTable As String = "expense_transactions"

#Region "Read"

    ''' <summary>Active ledger accounts, by code.</summary>
    Public Shared Function LoadAccounts(conn As MySqlConnection, Optional tx As MySqlTransaction = Nothing) As List(Of LedgerAccount)
        Dim list As New List(Of LedgerAccount)
        Using cmd As New MySqlCommand("SELECT id, code, name, account_type FROM ledger_accounts WHERE is_active = 1 ORDER BY code", conn, tx)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(New LedgerAccount With {
                        .Id = Convert.ToInt32(r("id")), .Code = Convert.ToString(r("code")),
                        .Name = Convert.ToString(r("name")), .AccountType = Convert.ToString(r("account_type"))})
                End While
            End Using
        End Using
        Return list
    End Function

    Private Const EntrySelect As String =
        "SELECT j.id, j.entry_no, j.entry_date, COALESCE(j.reference, '') AS reference, j.description, j.entry_type, j.status, " &
        "       j.created_at, j.posted_at, COALESCE(j.void_reason, '') AS void_reason, j.related_expense_id, " &
        "       COALESCE(cu.full_name, '') AS created_by, COALESCE(pu.full_name, '') AS posted_by, " &
        "       COALESCE(o.entry_no, '') AS reverses_no, COALESCE(rv.entry_no, '') AS reversed_by, " &
        "       COALESCE(e.transaction_no, '') AS expense_no, " &
        "       COALESCE(t.debit, 0) AS total_debit, COALESCE(t.credit, 0) AS total_credit, COALESCE(t.n, 0) AS line_count, " &
        "       (SELECT ap.period_name FROM accounting_periods ap WHERE ap.status = 'Closed' " &
        "          AND j.entry_date BETWEEN ap.start_date AND ap.end_date LIMIT 1) AS closed_period " &
        "FROM journal_entries j " &
        "LEFT JOIN (SELECT journal_entry_id, SUM(debit) AS debit, SUM(credit) AS credit, COUNT(*) AS n " &
        "           FROM journal_entry_lines GROUP BY journal_entry_id) t ON t.journal_entry_id = j.id " &
        "LEFT JOIN users cu ON cu.id = j.created_by " &
        "LEFT JOIN users pu ON pu.id = j.approved_by " &
        "LEFT JOIN journal_entries o ON o.id = j.reverses_entry_id " &
        "LEFT JOIN journal_entries rv ON rv.reverses_entry_id = j.id " &
        "LEFT JOIN expense_transactions e ON e.id = j.related_expense_id "

    ''' <summary>Entries for the filter, newest first.</summary>
    Public Shared Function LoadEntries(filter As JournalFilter) As List(Of JournalEntryRow)
        RequireAdmin("open Journal Entries")
        Dim where As New List(Of String) From {"j.entry_date >= @from AND j.entry_date < @to"}
        Select Case filter.Status
            Case JournalStatusFilter.Draft : where.Add("j.status = 'Draft'")
            Case JournalStatusFilter.Posted : where.Add("j.status = 'Posted'")
            Case JournalStatusFilter.Void : where.Add("j.status = 'Void'")
        End Select
        If Not String.IsNullOrWhiteSpace(filter.Search) Then
            where.Add("(j.entry_no LIKE @q OR j.reference LIKE @q OR j.description LIKE @q OR e.transaction_no LIKE @q)")
        End If
        Dim sql As String = EntrySelect & "WHERE " & String.Join(" AND ", where) & " ORDER BY j.entry_date DESC, j.id DESC LIMIT @limit"
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@from", filter.FromDate.Date)
                cmd.Parameters.AddWithValue("@to", filter.ToExclusive.Date)
                cmd.Parameters.AddWithValue("@q", "%" & If(filter.Search, "").Trim().Replace("\", "\\").Replace("%", "\%").Replace("_", "\_") & "%")
                cmd.Parameters.AddWithValue("@limit", RowLimit)
                Return ReadEntries(cmd)
            End Using
        End Using
    End Function

    Public Shared Function GetEntry(id As Integer) As JournalEntryRow
        Using conn = Db.GetConnection()
            Return GetEntry(conn, Nothing, id)
        End Using
    End Function

    Private Shared Function GetEntry(conn As MySqlConnection, tx As MySqlTransaction, id As Integer) As JournalEntryRow
        Using cmd As New MySqlCommand(EntrySelect & "WHERE j.id = @id", conn, tx)
            cmd.Parameters.AddWithValue("@id", id)
            Return ReadEntries(cmd).FirstOrDefault()
        End Using
    End Function

    Private Shared Function ReadEntries(cmd As MySqlCommand) As List(Of JournalEntryRow)
        Dim list As New List(Of JournalEntryRow)
        Using r = cmd.ExecuteReader()
            While r.Read()
                list.Add(New JournalEntryRow With {
                    .Id = Convert.ToInt32(r("id")),
                    .EntryNo = Convert.ToString(r("entry_no")),
                    .EntryDate = Convert.ToDateTime(r("entry_date")).Date,
                    .Reference = Convert.ToString(r("reference")),
                    .Description = Convert.ToString(r("description")),
                    .EntryType = Convert.ToString(r("entry_type")),
                    .Status = Convert.ToString(r("status")),
                    .TotalDebit = Convert.ToDecimal(r("total_debit")),
                    .TotalCredit = Convert.ToDecimal(r("total_credit")),
                    .LineCount = Convert.ToInt32(r("line_count")),
                    .CreatedBy = Convert.ToString(r("created_by")),
                    .CreatedAt = Convert.ToDateTime(r("created_at")),
                    .PostedBy = Convert.ToString(r("posted_by")),
                    .PostedAt = If(IsDBNull(r("posted_at")), CType(Nothing, DateTime?), Convert.ToDateTime(r("posted_at"))),
                    .VoidReason = Convert.ToString(r("void_reason")),
                    .ReversesEntryNo = Convert.ToString(r("reverses_no")),
                    .ReversedByNo = Convert.ToString(r("reversed_by")),
                    .RelatedExpenseId = If(IsDBNull(r("related_expense_id")), CType(Nothing, Integer?), Convert.ToInt32(r("related_expense_id"))),
                    .RelatedExpenseNo = Convert.ToString(r("expense_no")),
                    .ClosedPeriodName = If(IsDBNull(r("closed_period")), "", Convert.ToString(r("closed_period")))})
            End While
        End Using
        Return list
    End Function

    ''' <summary>The debit / credit lines of one entry.</summary>
    Public Shared Function GetLines(entryId As Integer) As List(Of JournalLine)
        Using conn = Db.GetConnection()
            Return GetLines(conn, Nothing, entryId)
        End Using
    End Function

    Private Shared Function GetLines(conn As MySqlConnection, tx As MySqlTransaction, entryId As Integer) As List(Of JournalLine)
        Dim list As New List(Of JournalLine)
        Using cmd As New MySqlCommand(
            "SELECT l.line_no, l.account_id, la.code, la.name, la.account_type, COALESCE(l.description, '') AS description, l.debit, l.credit " &
            "FROM journal_entry_lines l JOIN ledger_accounts la ON la.id = l.account_id " &
            "WHERE l.journal_entry_id = @id ORDER BY l.line_no", conn, tx)
            cmd.Parameters.AddWithValue("@id", entryId)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(New JournalLine With {
                        .LineNo = Convert.ToInt32(r("line_no")),
                        .AccountId = Convert.ToInt32(r("account_id")),
                        .AccountCode = Convert.ToString(r("code")),
                        .AccountName = Convert.ToString(r("name")),
                        .AccountType = Convert.ToString(r("account_type")),
                        .Description = Convert.ToString(r("description")),
                        .Debit = Convert.ToDecimal(r("debit")),
                        .Credit = Convert.ToDecimal(r("credit"))})
                End While
            End Using
        End Using
        Return list
    End Function

    Public Shared Function GetHistory(entryId As Integer) As List(Of AuditEntry)
        Return AuditService.GetHistory(Table, entryId)
    End Function

#End Region

#Region "Write"

    ''' <summary>Adds lines 1..n to a Draft entry (inside the caller's transaction).</summary>
    Friend Shared Sub InsertLines(conn As MySqlConnection, tx As MySqlTransaction, entryId As Integer, lines As IList(Of JournalLineInput))
        Dim n As Integer = 0
        For Each l In lines
            n += 1
            Using cmd As New MySqlCommand(
                "INSERT INTO journal_entry_lines (journal_entry_id, line_no, account_id, description, debit, credit) " &
                "VALUES (@je, @n, @acc, @desc, @dr, @cr)", conn, tx)
                cmd.Parameters.AddWithValue("@je", entryId)
                cmd.Parameters.AddWithValue("@n", n)
                cmd.Parameters.AddWithValue("@acc", l.AccountId)
                Dim text As String = If(l.Description, "")
                If text.Length > 255 Then text = text.Substring(0, 255)
                cmd.Parameters.AddWithValue("@desc", If(text.Length = 0, DBNull.Value, CObj(text)))
                cmd.Parameters.AddWithValue("@dr", l.Debit)
                cmd.Parameters.AddWithValue("@cr", l.Credit)
                cmd.ExecuteNonQuery()
            End Using
        Next
    End Sub

    ''' <summary>
    ''' Posts a balanced Draft. From now on its lines count in the totals and it can't be changed (only
    ''' reversed). ADMIN ONLY.
    ''' </summary>
    Public Shared Sub Post(entryId As Integer)
        RequireAdmin("post journal entries")
        RunAction(entryId, "posted",
            Sub(conn, tx, e)
                If e.Status = JournalRules.StatusPosted Then Throw New JournalActionException($"{e.EntryNo} is already posted. Posted entries can't be changed; reverse it instead.")
                If e.Status = JournalRules.StatusVoid Then Throw New JournalActionException($"{e.EntryNo} was voided; it can't be posted.")
                If Not e.IsBalanced Then
                    Throw New JournalActionException($"{e.EntryNo} can't be posted: it needs at least two lines and total debits " &
                                                     $"({Formatters.Peso(e.TotalDebit)}) must equal total credits ({Formatters.Peso(e.TotalCredit)}).")
                End If
                Execute(conn, tx, "UPDATE journal_entries SET status = 'Posted', approved_by = @u, posted_at = NOW() WHERE id = @id",
                        "@u", Session.CurrentUser.Id, "@id", e.Id)
                AuditService.Log(conn, tx, AuditService.Actions.Post, Table, e.Id,
                                 AuditService.Values("status", JournalRules.StatusDraft),
                                 AuditService.Values("status", JournalRules.StatusPosted, "posted_by", Session.CurrentUser.Username,
                                                     "posted_at", DateTime.Now, "total", e.TotalDebit),
                                 $"Posted {e.EntryNo} ({e.EntryType}, {Formatters.Peso(e.TotalDebit)}, dated {e.EntryDate:yyyy-MM-dd}): it now counts in the totals.")
                If e.RelatedExpenseId.HasValue Then
                    AuditService.Log(conn, tx, AuditService.Actions.Post, ExpenseTable, e.RelatedExpenseId.Value, Nothing,
                                     AuditService.Values("journal_entry", e.EntryNo, "status", JournalRules.StatusPosted),
                                     $"Adjustment {e.EntryNo} posted: {e.Description}")
                End If
            End Sub)
    End Sub

    ''' <summary>
    ''' Cancels a posted entry with a new, posted Reversal entry dated today: same accounts, debits and
    ''' credits swapped, linked to the original. The two net to zero. ADMIN ONLY. Returns the new JE- number.
    ''' </summary>
    Public Shared Function Reverse(entryId As Integer, reason As String) As String
        RequireAdmin("reverse journal entries")
        Dim why As String = If(reason, "").Trim()
        If why.Length = 0 Then Throw New JournalActionException("Type the reason for reversing this entry.")
        If why.Length > 255 Then why = why.Substring(0, 255)
        Dim today As Date = Date.Today
        Dim newNo As String = Nothing
        RunAction(entryId, "reversed",
            Sub(conn, tx, e)
                If e.Status <> JournalRules.StatusPosted Then
                    Throw New JournalActionException($"{e.EntryNo} is {e.Status}. Only posted entries are reversed" &
                                                     If(e.Status = JournalRules.StatusDraft, "; a draft that shouldn't count can simply be voided.", "."))
                End If
                If e.EntryType = JournalRules.TypeReversal Then
                    Throw New JournalActionException($"{e.EntryNo} is itself a reversal (of {e.ReversesEntryNo}). It can't be reversed.")
                End If
                If e.ReversedByNo.Length > 0 Then Throw New JournalActionException($"{e.EntryNo} was already reversed by {e.ReversedByNo}.")
                Dim closed As String = AccountingPeriods.ClosedPeriodName(conn, tx, today)
                If closed IsNot Nothing Then
                    Throw New JournalActionException(AccountingPeriods.ClosedMessage("The reversal", today, closed, "dated there"))
                End If

                Dim lines As List(Of JournalLine) = GetLines(conn, tx, e.Id)
                newNo = IntegrationService.NextNumber(conn, tx, "JE")
                Dim description As String = $"Reversal of {e.EntryNo}: {why}"
                If description.Length > 500 Then description = description.Substring(0, 500)
                Dim newId As Integer
                Using cmd As New MySqlCommand(
                    "INSERT INTO journal_entries (entry_no, entry_date, reference, description, entry_type, related_expense_id, related_revenue_id, " &
                    " reverses_entry_id, status, created_by) " &
                    "SELECT @no, @d, entry_no, @desc, 'Reversal', related_expense_id, related_revenue_id, id, 'Draft', @u " &
                    "FROM journal_entries WHERE id = @id", conn, tx)
                    cmd.Parameters.AddWithValue("@no", newNo)
                    cmd.Parameters.AddWithValue("@d", today)
                    cmd.Parameters.AddWithValue("@desc", description)
                    cmd.Parameters.AddWithValue("@u", Session.CurrentUser.Id)
                    cmd.Parameters.AddWithValue("@id", e.Id)
                    cmd.ExecuteNonQuery()
                    newId = CInt(cmd.LastInsertedId)
                End Using
                InsertLines(conn, tx, newId, lines.Select(Function(l) New JournalLineInput With {
                    .AccountId = l.AccountId, .Description = "Reverses " & e.EntryNo & " line " & l.LineNo,
                    .Debit = l.Credit, .Credit = l.Debit}).ToList())
                Execute(conn, tx, "UPDATE journal_entries SET status = 'Posted', approved_by = @u, posted_at = NOW() WHERE id = @id",
                        "@u", Session.CurrentUser.Id, "@id", newId)

                AuditService.Log(conn, tx, AuditService.Actions.Reverse, Table, e.Id,
                                 AuditService.Values("reversed_by", Nothing),
                                 AuditService.Values("reversed_by", newNo, "reason", why),
                                 $"Reversed {e.EntryNo} with {newNo} dated {today:yyyy-MM-dd}: {why}")
                AuditService.Log(conn, tx, AuditService.Actions.Add, Table, newId, Nothing,
                                 AuditService.Values("entry_no", newNo, "entry_type", JournalRules.TypeReversal, "reverses", e.EntryNo,
                                                     "status", JournalRules.StatusPosted, "total", e.TotalDebit),
                                 $"{newNo} created and posted: reversal of {e.EntryNo} ({Formatters.Peso(e.TotalDebit)}).")
                If e.RelatedExpenseId.HasValue Then
                    AuditService.Log(conn, tx, AuditService.Actions.Reverse, ExpenseTable, e.RelatedExpenseId.Value, Nothing,
                                     AuditService.Values("journal_entry", e.EntryNo, "reversed_by", newNo, "reason", why),
                                     $"Adjustment {e.EntryNo} reversed by {newNo}: {why}")
                End If
            End Sub)
        Return newNo
    End Function

    ''' <summary>Voids a Draft (kept, with the reason; never counts). ADMIN ONLY.</summary>
    Public Shared Sub Void(entryId As Integer, reason As String)
        RequireAdmin("void journal entries")
        Dim why As String = If(reason, "").Trim()
        If why.Length = 0 Then Throw New JournalActionException("Type the reason for voiding this draft.")
        If why.Length > 255 Then why = why.Substring(0, 255)
        RunAction(entryId, "voided",
            Sub(conn, tx, e)
                If e.Status = JournalRules.StatusPosted Then
                    Throw New JournalActionException($"{e.EntryNo} is posted. Posted entries can't be changed or voided; reverse it instead.")
                End If
                If e.Status = JournalRules.StatusVoid Then Throw New JournalActionException($"{e.EntryNo} was voided already.")
                Execute(conn, tx, "UPDATE journal_entries SET status = 'Void', voided_by = @u, voided_at = NOW(), void_reason = @why WHERE id = @id",
                        "@u", Session.CurrentUser.Id, "@why", why, "@id", e.Id)
                AuditService.Log(conn, tx, AuditService.Actions.Void, Table, e.Id,
                                 AuditService.Values("status", JournalRules.StatusDraft),
                                 AuditService.Values("status", JournalRules.StatusVoid, "void_reason", why),
                                 $"Voided draft {e.EntryNo}: {why}")
                If e.RelatedExpenseId.HasValue Then
                    AuditService.Log(conn, tx, AuditService.Actions.Void, ExpenseTable, e.RelatedExpenseId.Value, Nothing,
                                     AuditService.Values("journal_entry", e.EntryNo, "status", JournalRules.StatusVoid, "reason", why),
                                     $"Adjustment {e.EntryNo} voided (never posted): {why}")
                End If
            End Sub)
    End Sub

#End Region

#Region "Helpers"

    Private Shared Sub RequireAdmin(what As String)
        If Not Session.IsLoggedIn Then Throw New JournalActionException("You are not logged in.")
        If Not Session.IsAdmin Then
            AppLog.Warn($"{Session.CurrentUser.Username} was refused: {what}; administrators only.")
            Throw New JournalActionException("Journal entries are for the administrator (owner) only.")
        End If
    End Sub

    ''' <summary>Locks the entry, refuses closed periods with a friendly message, runs the work, commits.</summary>
    Private Shared Sub RunAction(entryId As Integer, verb As String, work As Action(Of MySqlConnection, MySqlTransaction, JournalEntryRow))
        Dim e As JournalEntryRow = Nothing
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    Using cmd As New MySqlCommand("SELECT id FROM journal_entries WHERE id = @id FOR UPDATE", conn, tx)
                        cmd.Parameters.AddWithValue("@id", entryId)
                        If cmd.ExecuteScalar() Is Nothing Then Throw New JournalActionException("This entry no longer exists. Press F5 to reload the list.")
                    End Using
                    e = GetEntry(conn, tx, entryId)
                    ' Reversal is dated today, so only the other actions are blocked by the entry's own closed date.
                    If e.ClosedPeriodName.Length > 0 AndAlso verb <> "reversed" Then
                        Throw New JournalActionException(AccountingPeriods.ClosedMessage(e.EntryNo, e.EntryDate, e.ClosedPeriodName, verb))
                    End If
                    work(conn, tx, e)
                    tx.Commit()
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1644
            ' A trigger caught it (closed period, posted entry, unbalanced lines): pass its message on.
            Throw New JournalActionException(If(e IsNot Nothing AndAlso e.ClosedPeriodName.Length > 0,
                                                AccountingPeriods.ClosedMessage(e.EntryNo, e.EntryDate, e.ClosedPeriodName, verb),
                                                ex.Message))
        Catch ex As MySqlException When ex.Number = 1062
            Throw New JournalActionException("Someone else changed this entry a moment ago. Press F5 and try again.")
        End Try
    End Sub

    Private Shared Sub Execute(conn As MySqlConnection, tx As MySqlTransaction, sql As String, ParamArray pairs As Object())
        Using cmd As New MySqlCommand(sql, conn, tx)
            For i As Integer = 0 To pairs.Length - 2 Step 2
                cmd.Parameters.AddWithValue(Convert.ToString(pairs(i), CultureInfo.InvariantCulture), pairs(i + 1))
            Next
            If cmd.ExecuteNonQuery() <> 1 Then Throw New JournalActionException("The entry changed while you were working. Press F5 and try again.")
        End Using
    End Sub

#End Region

End Class
