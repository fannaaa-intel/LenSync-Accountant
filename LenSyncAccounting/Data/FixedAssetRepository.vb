Imports System.Globalization
Imports MySql.Data.MySqlClient

''' <summary>
''' The fixed-asset register and straight-line depreciation (Phase 7.5). ADMINISTRATOR ONLY, checked here and
''' not only by hiding buttons.
'''   Capitalise:  an approved equipment expense of at least the threshold (studio_settings) becomes an asset. It
'''                leaves the P&amp;L on both bases (ReportRules.NotCapitalised); its payments still reduce payables.
'''   Depreciate:  one run per month (DB-enforced), as a Draft journal entry Dr Depreciation Expense /
'''                Cr Accumulated Depreciation that an admin posts in Journal Entries. Missed months are caught up
'''                in the next run; never past cost - salvage; closed periods refused.
'''   Dispose:     stops future depreciation. No gain / loss entry yet (docs/REPORT_RULES.md §4).
''' Every change writes audit_log in the same transaction. Call everything off the UI thread.
''' </summary>
Public NotInheritable Class FixedAssetRepository

    Private Sub New()
    End Sub

    Private Const JournalTable As String = "journal_entries"

#Region "Read"

    Private Const AssetSelect As String =
        "SELECT fa.*, b.accumulated, b.pending, b.last_posted_month, " &
        "       COALESCE(e.transaction_no, '') AS expense_no, COALESCE(e.supplier_name, '') AS supplier_name, " &
        "       COALESCE(cu.full_name, '') AS created_by_name, COALESCE(du.full_name, '') AS disposed_by_name " &
        "FROM fixed_assets fa " &
        "JOIN v_fixed_asset_balances b ON b.fixed_asset_id = fa.id " &
        "LEFT JOIN expense_transactions e ON e.id = fa.expense_transaction_id " &
        "LEFT JOIN users cu ON cu.id = fa.created_by " &
        "LEFT JOIN users du ON du.id = fa.disposed_by "

    Private Shared Function ReadAsset(r As MySqlDataReader) As FixedAssetRow
        Return New FixedAssetRow With {
            .Id = Convert.ToInt32(r("id")),
            .AssetNo = Convert.ToString(r("asset_no")),
            .AssetName = Convert.ToString(r("asset_name")),
            .Category = Convert.ToString(r("asset_category")),
            .ExpenseId = If(IsDBNull(r("expense_transaction_id")), CType(Nothing, Integer?), Convert.ToInt32(r("expense_transaction_id"))),
            .ExpenseNo = Convert.ToString(r("expense_no")),
            .SupplierName = Convert.ToString(r("supplier_name")),
            .PurchaseDate = Convert.ToDateTime(r("purchase_date")).Date,
            .Cost = Convert.ToDecimal(r("cost")),
            .SalvageValue = Convert.ToDecimal(r("salvage_value")),
            .UsefulLifeMonths = Convert.ToInt32(r("useful_life_months")),
            .DepreciationStart = Convert.ToDateTime(r("depreciation_start")).Date,
            .Status = Convert.ToString(r("status")),
            .DisposedDate = If(IsDBNull(r("disposed_date")), CType(Nothing, Date?), Convert.ToDateTime(r("disposed_date")).Date),
            .DisposeReason = If(IsDBNull(r("dispose_reason")), "", Convert.ToString(r("dispose_reason"))),
            .DisposedBy = Convert.ToString(r("disposed_by_name")),
            .Notes = If(IsDBNull(r("notes")), "", Convert.ToString(r("notes"))),
            .Accumulated = Convert.ToDecimal(r("accumulated")),
            .Pending = Convert.ToDecimal(r("pending")),
            .LastPostedMonth = If(IsDBNull(r("last_posted_month")), CType(Nothing, Date?), Convert.ToDateTime(r("last_posted_month")).Date),
            .CreatedBy = Convert.ToString(r("created_by_name")),
            .CreatedAt = Convert.ToDateTime(r("created_at"))}
    End Function

    Private Shared Function LoadAssets(conn As MySqlConnection, tx As MySqlTransaction) As List(Of FixedAssetRow)
        Dim list As New List(Of FixedAssetRow)
        Using cmd As New MySqlCommand(AssetSelect & "ORDER BY fa.status, fa.purchase_date DESC, fa.id DESC", conn, tx)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(ReadAsset(r))
                End While
            End Using
        End Using
        Return list
    End Function

    ''' <summary>Everything the Fixed Assets screen shows (admin only).</summary>
    Public Shared Function LoadPage(today As Date) As FixedAssetPageData
        RequireAdmin("open Fixed Assets")
        Dim data As New FixedAssetPageData With {.SuggestedMonth = FixedAssetRules.MonthStart(today).AddMonths(-1)}
        Using conn = Db.GetConnection()
            data.Assets = LoadAssets(conn, Nothing)
            data.Threshold = LoadThreshold(conn, Nothing)
            data.DueThroughSuggested = DueThrough(conn, Nothing, data.SuggestedMonth)
            Using cmd As New MySqlCommand(
                "SELECT r.period_month, je.entry_no, je.status, r.total_amount FROM depreciation_runs r " &
                "JOIN journal_entries je ON je.id = r.journal_entry_id WHERE r.is_active = 1 ORDER BY r.period_month DESC", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        data.Runs.Add(New DepreciationRunInfo With {
                            .Month = Convert.ToDateTime(r("period_month")).Date,
                            .EntryNo = Convert.ToString(r("entry_no")),
                            .Status = Convert.ToString(r("status")),
                            .Total = Convert.ToDecimal(r("total_amount"))})
                    End While
                End Using
            End Using
        End Using
        Return data
    End Function

    Public Shared Function GetAsset(id As Integer) As FixedAssetRow
        RequireAdmin("open fixed assets")
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(AssetSelect & "WHERE fa.id = @id", conn)
                cmd.Parameters.AddWithValue("@id", id)
                Using r = cmd.ExecuteReader()
                    If Not r.Read() Then Return Nothing
                    Return ReadAsset(r)
                End Using
            End Using
        End Using
    End Function

    Public Shared Function GetHistory(id As Integer) As List(Of AuditEntry)
        Return AuditService.GetHistory(FixedAssetRules.Table, id)
    End Function

    ''' <summary>capitalisation_threshold, set in Fixed Assets > Threshold (₱10,000 when missing).</summary>
    Private Shared Function LoadThreshold(conn As MySqlConnection, tx As MySqlTransaction) As Decimal
        Using cmd As New MySqlCommand("SELECT capitalisation_threshold FROM studio_settings WHERE id = 1", conn, tx)
            Dim v As Object = cmd.ExecuteScalar()
            Return If(v Is Nothing OrElse IsDBNull(v), FixedAssetRules.DefaultThreshold, Convert.ToDecimal(v))
        End Using
    End Function

    ''' <summary>One run line of an asset: the month of the run, months it covers, amount, entry and its status.</summary>
    Private NotInheritable Class RunLine
        Public Month As Date
        Public MonthsCovered As Integer
        Public Amount As Decimal
        Public EntryNo As String
        Public Status As String
    End Class

    Private Shared Function LoadRunLines(conn As MySqlConnection, tx As MySqlTransaction, Optional assetId As Integer? = Nothing) As Dictionary(Of Integer, List(Of RunLine))
        Dim map As New Dictionary(Of Integer, List(Of RunLine))
        Dim sql As String =
            "SELECT l.fixed_asset_id, r.period_month, l.months_covered, l.amount, je.entry_no, je.status " &
            "FROM depreciation_run_lines l JOIN depreciation_runs r ON r.id = l.run_id " &
            "JOIN journal_entries je ON je.id = r.journal_entry_id " &
            "WHERE r.is_active = 1" & If(assetId.HasValue, " AND l.fixed_asset_id = @a", "") & " ORDER BY r.period_month"
        Using cmd As New MySqlCommand(sql, conn, tx)
            If assetId.HasValue Then cmd.Parameters.AddWithValue("@a", assetId.Value)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    Dim id As Integer = Convert.ToInt32(r("fixed_asset_id"))
                    If Not map.ContainsKey(id) Then map(id) = New List(Of RunLine)
                    map(id).Add(New RunLine With {
                        .Month = Convert.ToDateTime(r("period_month")).Date,
                        .MonthsCovered = Convert.ToInt32(r("months_covered")),
                        .Amount = Convert.ToDecimal(r("amount")),
                        .EntryNo = Convert.ToString(r("entry_no")),
                        .Status = Convert.ToString(r("status"))})
                End While
            End Using
        End Using
        Return map
    End Function

    ''' <summary>
    ''' The asset's month-by-month plan (start to end of its useful life, or to its disposal month), with the run
    ''' that covered each month.
    ''' </summary>
    Public Shared Function GetSchedule(id As Integer) As List(Of DepreciationScheduleLine)
        RequireAdmin("open fixed assets")
        Dim a As FixedAssetRow = GetAsset(id)
        If a Is Nothing Then Return New List(Of DepreciationScheduleLine)
        Dim runs As List(Of RunLine)
        Using conn = Db.GetConnection()
            Dim map = LoadRunLines(conn, Nothing, id)
            runs = If(map.ContainsKey(id), map(id), New List(Of RunLine))
        End Using
        Return BuildSchedule(a, runs.Select(Function(l) Tuple.Create(l.Month, l.MonthsCovered, l.EntryNo, l.Status)).ToList())
    End Function

    ''' <summary>The schedule arithmetic, free of database code (tests call it). runs: (month, months covered, entry no., status).</summary>
    Public Shared Function BuildSchedule(a As FixedAssetRow, runs As IList(Of Tuple(Of Date, Integer, String, String))) As List(Of DepreciationScheduleLine)
        Dim list As New List(Of DepreciationScheduleLine)
        Dim first As Date = FixedAssetRules.MonthStart(a.DepreciationStart)
        Dim last As Date = a.LastMonth
        If a.DisposedDate.HasValue Then
            Dim d As Date = FixedAssetRules.MonthStart(a.DisposedDate.Value)
            If d < last Then last = d
        End If
        Dim m As Date = first
        Dim previous As Decimal = 0D
        While m <= last
            Dim toDate As Decimal = FixedAssetRules.ScheduledToDate(a.Cost, a.SalvageValue, a.UsefulLifeMonths, a.DepreciationStart, m)
            Dim line As New DepreciationScheduleLine With {
                .Month = m, .Scheduled = toDate - previous, .ScheduledToDate = toDate, .BookValueAfter = a.Cost - toDate}
            Dim month As Date = m
            Dim run = runs.FirstOrDefault(Function(r) r.Item1 >= month AndAlso r.Item1.AddMonths(-(r.Item2 - 1)) <= month)
            If run IsNot Nothing Then
                line.EntryNo = run.Item3
                line.State = If(run.Item1 = month, run.Item4, run.Item4 & " (caught up)")
            End If
            list.Add(line)
            previous = toDate
            m = m.AddMonths(1)
        End While
        Return list
    End Function

#End Region

#Region "Capitalise"

    ''' <summary>What the Capitalise dialog shows for an expense, with Problem filled when it can't be capitalised.</summary>
    Public Shared Function GetCandidate(expenseId As Integer) As CapitaliseCandidate
        RequireAdmin("capitalise expenses")
        Using conn = Db.GetConnection()
            Return LoadCandidate(conn, Nothing, expenseId)
        End Using
    End Function

    Private Shared Function LoadCandidate(conn As MySqlConnection, tx As MySqlTransaction, expenseId As Integer) As CapitaliseCandidate
        Const sql As String =
            "SELECT e.id, e.transaction_no, e.expense_name, COALESCE(e.supplier_name, '') AS supplier_name, e.expense_date, e.total_amount, " &
            "       e.is_verified, e.is_deleted, e.is_duplicate, ec.name AS category_name, ec.can_capitalise, b.amount_paid, " &
            "       COALESCE(fa.asset_no, '') AS asset_no, " &
            "       (SELECT COUNT(*) FROM expense_adjustments a JOIN journal_entries j ON j.id = a.journal_entry_id " &
            "         WHERE a.expense_transaction_id = e.id AND j.status IN ('Draft', 'Posted')) AS adjustments, " &
            "       (SELECT ap.period_name FROM accounting_periods ap WHERE ap.status = 'Closed' " &
            "          AND e.expense_date BETWEEN ap.start_date AND ap.end_date LIMIT 1) AS closed_expense, " &
            "       (SELECT ap.period_name FROM expense_payments p JOIN accounting_periods ap ON ap.status = 'Closed' " &
            "          AND p.payment_date BETWEEN ap.start_date AND ap.end_date " &
            "         WHERE p.expense_transaction_id = e.id AND p.is_voided = 0 AND p.is_verified = 1 LIMIT 1) AS closed_payment " &
            "FROM expense_transactions e " &
            "JOIN expense_categories ec ON ec.id = e.expense_category_id " &
            "JOIN v_expense_balances b ON b.expense_id = e.id " &
            "LEFT JOIN fixed_assets fa ON fa.expense_transaction_id = e.id " &
            "WHERE e.id = @id"
        Dim c As New CapitaliseCandidate With {.ExpenseId = expenseId}
        Dim verified, deleted, duplicate, canCap As Boolean
        Dim assetNo, closedExpense, closedPayment As String
        Dim adjustments As Integer
        Using cmd As New MySqlCommand(sql, conn, tx)
            cmd.Parameters.AddWithValue("@id", expenseId)
            Using r = cmd.ExecuteReader()
                If Not r.Read() Then
                    c.Problem = "This record no longer exists. Press F5 to reload the list."
                    Return c
                End If
                c.TransactionNo = Convert.ToString(r("transaction_no"))
                c.ExpenseName = Convert.ToString(r("expense_name"))
                c.SupplierName = Convert.ToString(r("supplier_name"))
                c.CategoryName = Convert.ToString(r("category_name"))
                c.ExpenseDate = Convert.ToDateTime(r("expense_date")).Date
                c.Cost = Convert.ToDecimal(r("total_amount"))
                c.AmountPaid = Convert.ToDecimal(r("amount_paid"))
                verified = Convert.ToBoolean(r("is_verified"))
                deleted = Convert.ToBoolean(r("is_deleted"))
                duplicate = Convert.ToBoolean(r("is_duplicate"))
                canCap = Convert.ToBoolean(r("can_capitalise"))
                assetNo = Convert.ToString(r("asset_no"))
                adjustments = Convert.ToInt32(r("adjustments"))
                closedExpense = If(IsDBNull(r("closed_expense")), "", Convert.ToString(r("closed_expense")))
                closedPayment = If(IsDBNull(r("closed_payment")), "", Convert.ToString(r("closed_payment")))
            End Using
        End Using
        c.Threshold = LoadThreshold(conn, tx)
        Using cmd As New MySqlCommand("SELECT DISTINCT asset_category FROM fixed_assets ORDER BY 1", conn, tx)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    c.Categories.Add(Convert.ToString(r(0)))
                End While
            End Using
        End Using
        For Each d In {"Camera", "Lens", "Lighting", "Computer", "Studio furniture", "Other equipment"}
            If Not c.Categories.Contains(d, StringComparer.OrdinalIgnoreCase) Then c.Categories.Add(d)
        Next

        c.Problem = CapitaliseProblem(c, verified, deleted, duplicate, canCap, assetNo, adjustments, closedExpense, closedPayment)
        Return c
    End Function

    ''' <summary>Why the expense can't be capitalised (written for the user), or "" (tests call it).</summary>
    Public Shared Function CapitaliseProblem(c As CapitaliseCandidate, verified As Boolean, deleted As Boolean, duplicate As Boolean,
                                             categoryCanCapitalise As Boolean, assetNo As String, adjustments As Integer,
                                             closedExpensePeriod As String, closedPaymentPeriod As String) As String
        If assetNo.Length > 0 Then Return $"{c.TransactionNo} is already fixed asset {assetNo}."
        If deleted Then Return $"{c.TransactionNo} was deleted; it can't be capitalised."
        If duplicate Then Return $"{c.TransactionNo} is flagged as a likely duplicate; it can't be capitalised."
        If Not verified Then Return $"{c.TransactionNo} isn't approved yet. Approve it first; only expenses in the books can be capitalised."
        If Not categoryCanCapitalise Then
            Return $"{c.CategoryName} expenses can't be capitalised. Only categories marked ""can be capitalised"" in Settings > Categories (such as Equipment) can."
        End If
        If c.Cost < c.Threshold Then
            Return $"{c.TransactionNo} costs {Formatters.Peso(c.Cost)}, below the capitalisation threshold of {Formatters.Peso(c.Threshold)} (Settings). Smaller items stay expenses."
        End If
        If adjustments > 0 Then Return $"{c.TransactionNo} has journal adjustments. Reverse or void them before capitalising it."
        If closedExpensePeriod.Length > 0 Then
            Return $"{c.TransactionNo} is in {closedExpensePeriod}, a closed accounting period. Capitalising it would change a closed period's figures."
        End If
        If closedPaymentPeriod.Length > 0 Then
            Return $"{c.TransactionNo} has a payment in {closedPaymentPeriod}, a closed accounting period. Capitalising it would change a closed period's figures."
        End If
        Return ""
    End Function

    ''' <summary>Checks the dialog's fields; returns the problem (written for the user) or Nothing.</summary>
    Public Shared Function ValidateCapitalise(input As CapitaliseInput, cost As Decimal, purchaseDate As Date) As String
        If input Is Nothing Then Return "Nothing to save."
        Dim name As String = If(input.AssetName, "").Trim()
        If name.Length = 0 Then Return "Type the asset name (for example ""Mirrorless camera body"")."
        If name.Length > FixedAssetRules.MaxNameLength Then Return $"The asset name can be up to {FixedAssetRules.MaxNameLength} characters."
        Dim cat As String = If(input.Category, "").Trim()
        If cat.Length = 0 Then Return "Choose or type the asset category (Camera, Lens, Lighting…)."
        If cat.Length > FixedAssetRules.MaxCategoryLength Then Return $"The asset category can be up to {FixedAssetRules.MaxCategoryLength} characters."
        If input.SalvageValue < 0D Then Return "The salvage value can't be negative."
        If Decimal.Round(input.SalvageValue, 2) <> input.SalvageValue Then Return "Amounts can have at most 2 decimal places."
        If input.SalvageValue >= cost Then Return $"The salvage value must be less than the cost ({Formatters.Peso(cost)})."
        If input.UsefulLifeMonths < 1 OrElse input.UsefulLifeMonths > FixedAssetRules.MaxLifeMonths Then
            Return $"The useful life must be between 1 and {FixedAssetRules.MaxLifeMonths} months."
        End If
        If input.DepreciationStart.Day <> 1 Then Return "Depreciation starts on the first day of a month."
        If input.DepreciationStart < FixedAssetRules.MonthStart(purchaseDate) Then Return "Depreciation can't start before the month the asset was bought."
        If If(input.Notes, "").Length > FixedAssetRules.MaxNotesLength Then Return $"The notes can be up to {FixedAssetRules.MaxNotesLength} characters."
        Return Nothing
    End Function

    ''' <summary>Turns the expense into a fixed asset (ADMIN ONLY). Returns the new FA- number.</summary>
    Public Shared Function Capitalise(input As CapitaliseInput) As String
        RequireAdmin("capitalise expenses")
        If input Is Nothing Then Throw New FixedAssetActionException("Nothing to save.")
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    Using cmd As New MySqlCommand("SELECT id FROM expense_transactions WHERE id = @id FOR UPDATE", conn, tx)
                        cmd.Parameters.AddWithValue("@id", input.ExpenseId)
                        cmd.ExecuteScalar()
                    End Using
                    Dim c As CapitaliseCandidate = LoadCandidate(conn, tx, input.ExpenseId)
                    If c.Problem.Length > 0 Then Throw New FixedAssetActionException(c.Problem)
                    Dim problem As String = ValidateCapitalise(input, c.Cost, c.ExpenseDate)
                    If problem IsNot Nothing Then Throw New FixedAssetActionException(problem)
                    Dim assetAcc As Integer = AccountId(conn, tx, FixedAssetRules.AssetAccountCode)
                    Dim accumAcc As Integer = AccountId(conn, tx, FixedAssetRules.AccumulatedAccountCode)
                    Dim expAcc As Integer = AccountId(conn, tx, FixedAssetRules.DepreciationAccountCode)

                    Dim no As String = IntegrationService.NextNumber(conn, tx, "FA")
                    Dim newId As Integer
                    Using cmd As New MySqlCommand(
                        "INSERT INTO fixed_assets (asset_no, asset_name, asset_category, expense_transaction_id, purchase_date, cost, salvage_value, " &
                        " useful_life_months, depreciation_start, asset_account_id, accumulated_account_id, expense_account_id, status, notes, created_by) " &
                        "VALUES (@no, @name, @cat, @exp, @pd, @cost, @salv, @life, @start, @aa, @acc, @ea, 'Active', @notes, @u)", conn, tx)
                        cmd.Parameters.AddWithValue("@no", no)
                        cmd.Parameters.AddWithValue("@name", input.AssetName.Trim())
                        cmd.Parameters.AddWithValue("@cat", input.Category.Trim())
                        cmd.Parameters.AddWithValue("@exp", input.ExpenseId)
                        cmd.Parameters.AddWithValue("@pd", c.ExpenseDate)
                        cmd.Parameters.AddWithValue("@cost", c.Cost)
                        cmd.Parameters.AddWithValue("@salv", input.SalvageValue)
                        cmd.Parameters.AddWithValue("@life", input.UsefulLifeMonths)
                        cmd.Parameters.AddWithValue("@start", input.DepreciationStart.Date)
                        cmd.Parameters.AddWithValue("@aa", assetAcc)
                        cmd.Parameters.AddWithValue("@acc", accumAcc)
                        cmd.Parameters.AddWithValue("@ea", expAcc)
                        cmd.Parameters.AddWithValue("@notes", If(String.IsNullOrWhiteSpace(input.Notes), DBNull.Value, CObj(input.Notes.Trim())))
                        cmd.Parameters.AddWithValue("@u", Session.CurrentUser.Id)
                        cmd.ExecuteNonQuery()
                        newId = CInt(cmd.LastInsertedId)
                    End Using
                    AuditService.Log(conn, tx, AuditService.Actions.Capitalise, FixedAssetRules.Table, newId, Nothing,
                                     AuditService.Values("asset_no", no, "expense", c.TransactionNo, "asset_name", input.AssetName.Trim(),
                                                         "asset_category", input.Category.Trim(), "cost", c.Cost, "salvage_value", input.SalvageValue,
                                                         "useful_life_months", input.UsefulLifeMonths, "depreciation_start", input.DepreciationStart.Date),
                                     $"Capitalised {c.TransactionNo} ({c.ExpenseName}, {Formatters.Peso(c.Cost)}) as fixed asset {no}: " &
                                     $"{input.UsefulLifeMonths} months, salvage {Formatters.Peso(input.SalvageValue)}, from " &
                                     $"{FixedAssetRules.MonthName(input.DepreciationStart)}. It no longer counts as an expense; depreciation does.")
                    tx.Commit()
                    Return no
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1644
            Throw New FixedAssetActionException(ex.Message)
        Catch ex As MySqlException When ex.Number = 1062
            Throw New FixedAssetActionException("This expense was capitalised a moment ago. Press F5 to reload.")
        End Try
    End Function

    Private Shared Function AccountId(conn As MySqlConnection, tx As MySqlTransaction, code As String) As Integer
        Using cmd As New MySqlCommand("SELECT id FROM ledger_accounts WHERE code = @c", conn, tx)
            cmd.Parameters.AddWithValue("@c", code)
            Dim v As Object = cmd.ExecuteScalar()
            If v Is Nothing OrElse IsDBNull(v) Then
                Throw New FixedAssetActionException($"Ledger account {code} is missing. Run database migration 002 (or re-run seed.sql).")
            End If
            Return Convert.ToInt32(v)
        End Using
    End Function

#End Region

#Region "Dispose"

    ''' <summary>Marks the asset disposed (ADMIN ONLY, date and reason): no depreciation for months after it.</summary>
    Public Shared Sub Dispose(id As Integer, disposedDate As Date, reason As String)
        RequireAdmin("dispose of fixed assets")
        Dim why As String = If(reason, "").Trim()
        If why.Length = 0 Then Throw New FixedAssetActionException("Type the reason (sold, broken, lost…).")
        If why.Length > 255 Then why = why.Substring(0, 255)
        Dim d As Date = disposedDate.Date
        If d > Date.Today Then Throw New FixedAssetActionException("The disposal date can't be in the future.")
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    Dim a As FixedAssetRow
                    Using cmd As New MySqlCommand(AssetSelect & "WHERE fa.id = @id", conn, tx)
                        cmd.Parameters.AddWithValue("@id", id)
                        Using r = cmd.ExecuteReader()
                            If Not r.Read() Then Throw New FixedAssetActionException("This asset no longer exists. Press F5 to reload.")
                            a = ReadAsset(r)
                        End Using
                    End Using
                    If Not a.IsActive Then Throw New FixedAssetActionException($"{a.AssetNo} was disposed of already.")
                    If d < a.PurchaseDate Then Throw New FixedAssetActionException("The disposal date can't be before the purchase date.")
                    Dim closed As String = AccountingPeriods.ClosedPeriodName(conn, tx, d)
                    If closed IsNot Nothing Then
                        Throw New FixedAssetActionException(AccountingPeriods.ClosedMessage("The disposal", d, closed, "dated there"))
                    End If
                    ' Depreciation already run for months after the disposal month would be wrong: void / reverse it first.
                    Dim lastRun As Object
                    Using cmd As New MySqlCommand(
                        "SELECT MAX(r.period_month) FROM depreciation_run_lines l JOIN depreciation_runs r ON r.id = l.run_id " &
                        "WHERE l.fixed_asset_id = @id AND r.is_active = 1", conn, tx)
                        cmd.Parameters.AddWithValue("@id", id)
                        lastRun = cmd.ExecuteScalar()
                    End Using
                    If lastRun IsNot Nothing AndAlso Not IsDBNull(lastRun) AndAlso Convert.ToDateTime(lastRun).Date > FixedAssetRules.MonthStart(d) Then
                        Throw New FixedAssetActionException(
                            $"Depreciation for {FixedAssetRules.MonthName(Convert.ToDateTime(lastRun))} already includes {a.AssetNo}. " &
                            "Void or reverse that depreciation entry first, or use a later disposal date.")
                    End If
                    Using cmd As New MySqlCommand(
                        "UPDATE fixed_assets SET status = 'Disposed', disposed_date = @d, disposed_by = @u, disposed_at = NOW(), dispose_reason = @why " &
                        "WHERE id = @id AND status = 'Active'", conn, tx)
                        cmd.Parameters.AddWithValue("@d", d)
                        cmd.Parameters.AddWithValue("@u", Session.CurrentUser.Id)
                        cmd.Parameters.AddWithValue("@why", why)
                        cmd.Parameters.AddWithValue("@id", id)
                        If cmd.ExecuteNonQuery() <> 1 Then Throw New FixedAssetActionException("The asset changed while you were working. Press F5 and try again.")
                    End Using
                    AuditService.Log(conn, tx, AuditService.Actions.Dispose, FixedAssetRules.Table, id,
                                     AuditService.Values("status", FixedAssetRules.StatusActive),
                                     AuditService.Values("status", FixedAssetRules.StatusDisposed, "disposed_date", d, "dispose_reason", why,
                                                         "book_value", a.BookValue),
                                     $"Disposed of {a.AssetNo} ({a.AssetName}) on {d.ToString("MMM d, yyyy", Formatters.Culture)}, book value " &
                                     $"{Formatters.Peso(a.BookValue)}: {why}. No more depreciation after {FixedAssetRules.MonthName(d)}.")
                    tx.Commit()
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1644
            Throw New FixedAssetActionException(ex.Message)
        End Try
    End Sub

#End Region

#Region "Depreciation"

    ''' <summary>
    ''' The amount of each asset that depreciation for month would cover (the dialog's preview and Post use the
    ''' same plan): scheduled from the start through month, minus what active runs (Draft or Posted) already cover.
    ''' Problem is filled when the month can't be run.
    ''' </summary>
    Public Shared Function PlanDepreciation(month As Date, today As Date) As DepreciationPlan
        RequireAdmin("post depreciation")
        Using conn = Db.GetConnection()
            Return Plan(conn, Nothing, month, today)
        End Using
    End Function

    Private Shared Function Plan(conn As MySqlConnection, tx As MySqlTransaction, month As Date, today As Date) As DepreciationPlan
        Dim m As Date = FixedAssetRules.MonthStart(month)
        Dim p As New DepreciationPlan With {.Month = m}
        Dim name As String = FixedAssetRules.MonthName(m)
        If FixedAssetRules.MonthEnd(m) > today.Date Then
            p.Problem = $"{name} isn't over yet. Depreciation is posted after the month ends."
            Return p
        End If
        Dim closed As String = AccountingPeriods.ClosedPeriodName(conn, tx, FixedAssetRules.MonthEnd(m))
        If closed IsNot Nothing Then
            p.Problem = $"{name} is in {closed}, a closed accounting period. Closed periods are read-only."
            Return p
        End If
        Using cmd As New MySqlCommand(
            "SELECT je.entry_no, je.status FROM depreciation_runs r JOIN journal_entries je ON je.id = r.journal_entry_id " &
            "WHERE r.active_month = @m", conn, tx)
            cmd.Parameters.AddWithValue("@m", m)
            Using r = cmd.ExecuteReader()
                If r.Read() Then
                    p.Problem = $"Depreciation for {name} was already run: {r("entry_no")} ({r("status")}). " &
                                "To redo it, void the draft (or reverse the posted entry) in Journal Entries first."
                    Return p
                End If
            End Using
        End Using
        Dim runs = LoadRunLines(conn, tx)
        For Each a In LoadAssets(conn, tx).Where(Function(x) x.IsActive).OrderBy(Function(x) x.AssetNo)
            Dim lines As List(Of RunLine) = If(runs.ContainsKey(a.Id), runs(a.Id), New List(Of RunLine))
            Dim line As DepreciationPlanLine = PlanLine(a, lines.Sum(Function(l) l.Amount),
                                                        If(lines.Count = 0, CType(Nothing, Date?), lines.Max(Function(l) l.Month)), m)
            If line IsNot Nothing Then p.Lines.Add(line)
        Next
        If p.Lines.Count = 0 Then p.Problem = $"Nothing to depreciate for {name}: no active asset has depreciation due up to that month."
        Return p
    End Function

    ''' <summary>One asset's line for a run (Nothing when nothing is due). Pure arithmetic; tests call it.</summary>
    Public Shared Function PlanLine(a As FixedAssetRow, alreadyRun As Decimal, lastRunMonth As Date?, month As Date) As DepreciationPlanLine
        Dim m As Date = FixedAssetRules.MonthStart(month)
        Dim scheduled As Decimal = FixedAssetRules.ScheduledToDate(a.Cost, a.SalvageValue, a.UsefulLifeMonths, a.DepreciationStart, m)
        Dim amount As Decimal = Math.Min(scheduled, a.Depreciable) - alreadyRun
        If amount <= 0D Then Return Nothing
        Dim first As Date = If(lastRunMonth.HasValue AndAlso lastRunMonth.Value >= FixedAssetRules.MonthStart(a.DepreciationStart),
                               lastRunMonth.Value.AddMonths(1), FixedAssetRules.MonthStart(a.DepreciationStart))
        Dim covered As Integer = Math.Max(1, FixedAssetRules.MonthsElapsed(first, m))
        Return New DepreciationPlanLine With {.AssetId = a.Id, .AssetNo = a.AssetNo, .AssetName = a.AssetName, .Amount = amount, .MonthsCovered = covered}
    End Function

    ''' <summary>Depreciation due through month that no active run covers yet (all active assets). 0 when up to date.</summary>
    Public Shared Function DueThrough(conn As MySqlConnection, tx As MySqlTransaction, month As Date) As Decimal
        Dim runs = LoadRunLines(conn, tx)
        Dim total As Decimal = 0D
        For Each a In LoadAssets(conn, tx).Where(Function(x) x.IsActive)
            Dim lines As List(Of RunLine) = If(runs.ContainsKey(a.Id), runs(a.Id), New List(Of RunLine))
            Dim line As DepreciationPlanLine = PlanLine(a, lines.Sum(Function(l) l.Amount),
                                                        If(lines.Count = 0, CType(Nothing, Date?), lines.Max(Function(l) l.Month)), month)
            If line IsNot Nothing Then total += line.Amount
        Next
        Return total
    End Function

    ''' <summary>
    ''' Creates the month's depreciation run (ADMIN ONLY): a Draft journal entry dated the month's last day,
    ''' Dr Depreciation Expense per asset / Cr Accumulated Depreciation, plus the run and its lines. It counts
    ''' once an admin posts it in Journal Entries. Returns the JE- number.
    ''' </summary>
    Public Shared Function PostDepreciation(month As Date, today As Date) As String
        RequireAdmin("post depreciation")
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    ' Serialise runs: lock the asset rows first.
                    Using cmd As New MySqlCommand("SELECT id FROM fixed_assets WHERE status = 'Active' FOR UPDATE", conn, tx)
                        cmd.ExecuteNonQuery()
                    End Using
                    Dim p As DepreciationPlan = Plan(conn, tx, month, today)
                    If p.Problem.Length > 0 Then Throw New FixedAssetActionException(p.Problem)
                    Dim expAcc As Integer = AccountId(conn, tx, FixedAssetRules.DepreciationAccountCode)
                    Dim accumAcc As Integer = AccountId(conn, tx, FixedAssetRules.AccumulatedAccountCode)
                    Dim name As String = FixedAssetRules.MonthName(p.Month)
                    Dim entryNo As String = IntegrationService.NextNumber(conn, tx, "JE")
                    Dim reference As String = "DEP-" & p.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture)
                    Dim description As String = $"Depreciation for {name} ({p.Lines.Count} asset(s), straight-line)"
                    Dim entryId As Integer
                    Using cmd As New MySqlCommand(
                        "INSERT INTO journal_entries (entry_no, entry_date, reference, description, entry_type, status, created_by) " &
                        "VALUES (@no, @d, @ref, @desc, @type, 'Draft', @u)", conn, tx)
                        cmd.Parameters.AddWithValue("@no", entryNo)
                        cmd.Parameters.AddWithValue("@d", p.EntryDate)
                        cmd.Parameters.AddWithValue("@ref", reference)
                        cmd.Parameters.AddWithValue("@desc", description)
                        cmd.Parameters.AddWithValue("@type", FixedAssetRules.JournalType)
                        cmd.Parameters.AddWithValue("@u", Session.CurrentUser.Id)
                        cmd.ExecuteNonQuery()
                        entryId = CInt(cmd.LastInsertedId)
                    End Using
                    Dim lines As New List(Of JournalLineInput)
                    Dim shortMonth As String = p.Month.ToString("MMM yyyy", Formatters.Culture)
                    For Each l In p.Lines
                        Dim text As String = $"{l.AssetNo} {l.AssetName}: {shortMonth}" & If(l.MonthsCovered > 1, $" ({l.MonthsCovered} months)", "")
                        If text.Length > 255 Then text = text.Substring(0, 255)
                        lines.Add(New JournalLineInput With {.AccountId = expAcc, .Description = text, .Debit = l.Amount})
                    Next
                    lines.Add(New JournalLineInput With {.AccountId = accumAcc, .Description = "Accumulated depreciation, " & shortMonth, .Credit = p.Total})
                    JournalRepository.InsertLines(conn, tx, entryId, lines)

                    Dim runId As Integer
                    Using cmd As New MySqlCommand(
                        "INSERT INTO depreciation_runs (period_month, journal_entry_id, total_amount, is_active, created_by) VALUES (@m, @je, @t, 1, @u)", conn, tx)
                        cmd.Parameters.AddWithValue("@m", p.Month)
                        cmd.Parameters.AddWithValue("@je", entryId)
                        cmd.Parameters.AddWithValue("@t", p.Total)
                        cmd.Parameters.AddWithValue("@u", Session.CurrentUser.Id)
                        cmd.ExecuteNonQuery()
                        runId = CInt(cmd.LastInsertedId)
                    End Using
                    For Each l In p.Lines
                        Using cmd As New MySqlCommand(
                            "INSERT INTO depreciation_run_lines (run_id, fixed_asset_id, months_covered, amount) VALUES (@r, @a, @n, @amt)", conn, tx)
                            cmd.Parameters.AddWithValue("@r", runId)
                            cmd.Parameters.AddWithValue("@a", l.AssetId)
                            cmd.Parameters.AddWithValue("@n", l.MonthsCovered)
                            cmd.Parameters.AddWithValue("@amt", l.Amount)
                            cmd.ExecuteNonQuery()
                        End Using
                    Next
                    AuditService.Log(conn, tx, AuditService.Actions.Depreciate, FixedAssetRules.RunTable, runId, Nothing,
                                     AuditService.Values("month", p.Month, "journal_entry", entryNo, "total", p.Total, "assets", p.Lines.Count),
                                     $"Depreciation for {name}: Draft {entryNo}, {Formatters.Peso(p.Total)} on {p.Lines.Count} asset(s). It counts once posted.")
                    AuditService.Log(conn, tx, AuditService.Actions.Add, JournalTable, entryId, Nothing,
                                     AuditService.Values("entry_no", entryNo, "entry_date", p.EntryDate, "entry_type", FixedAssetRules.JournalType,
                                                         "status", JournalRules.StatusDraft, "reference", reference, "total_debit", p.Total, "total_credit", p.Total),
                                     $"Draft {entryNo} created by Post depreciation for {name} ({lines.Count} lines, {Formatters.Peso(p.Total)}).")
                    For Each l In p.Lines
                        AuditService.Log(conn, tx, AuditService.Actions.Depreciate, FixedAssetRules.Table, l.AssetId, Nothing,
                                         AuditService.Values("month", p.Month, "journal_entry", entryNo, "amount", l.Amount, "months_covered", l.MonthsCovered),
                                         $"{l.AssetNo}: depreciation of {Formatters.Peso(l.Amount)} for {name} in Draft {entryNo}" &
                                         If(l.MonthsCovered > 1, $" (catches up {l.MonthsCovered} months).", "."))
                    Next
                    tx.Commit()
                    Return entryNo
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1644
            Throw New FixedAssetActionException(ex.Message)
        Catch ex As MySqlException When ex.Number = 1062
            Throw New FixedAssetActionException($"Depreciation for {FixedAssetRules.MonthName(month)} was run a moment ago. Press F5 to reload.")
        End Try
    End Function

#End Region

#Region "Helpers"

    Private Shared Sub RequireAdmin(what As String)
        If Not Session.IsLoggedIn Then Throw New FixedAssetActionException("You are not logged in.")
        If Not Session.IsAdmin Then
            AppLog.Warn($"{Session.CurrentUser.Username} was refused: {what}; administrators only.")
            Throw New FixedAssetActionException("Fixed assets and depreciation are for the administrator (owner) only.")
        End If
    End Sub

#End Region

End Class
