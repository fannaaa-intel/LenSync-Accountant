Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Reflection
Imports System.Windows.Forms
Imports LenSyncAccounting
Imports MySql.Data.MySqlClient

' Phase 4 checks (Income monitoring) against the TEST database. run.ps1 rebuilds that database from
' database\schema.sql + seed.sql first: everything but the last 2 days imported, those rows waiting in
' staging, one seeded duplicate and the oldest month closed. Row numbers and dates are read from the
' database, so the checks hold whatever day the seed is run.
' Sections 1-8 call the real services and repositories as admin or staff1; sections 9-10 open the real
' Income screen off-screen and answer its dialogs from a timer. Exit code = number of failures.
Module Phase4Tests
    Private _passed As Integer
    Private _failed As Integer

    <STAThread>
    Sub Main()
        Console.OutputEncoding = System.Text.Encoding.UTF8
        Console.WriteLine("database: " & Db.DatabaseName)
        If Not Db.DatabaseName.EndsWith("_test", StringComparison.OrdinalIgnoreCase) Then
            Console.Error.WriteLine("Refusing to run: these tests change data. Point the config at a *_test database.")
            Environment.Exit(99)
        End If
        Dim admin As User = UserRepository.GetByUsername("admin")
        Dim staff As User = UserRepository.GetByUsername("staff1")
        Try
            RunAll(admin, staff)
        Catch ex As Exception
            Fail("unexpected exception", ex.ToString())
        End Try
        Console.WriteLine()
        Console.WriteLine($"{_passed} passed, {_failed} failed")
        Environment.Exit(_failed)
    End Sub

    Private Sub RunAll(admin As User, staff As User)
        LogIn(admin)
        Section("1. Refresh from Billing twice")
        Dim rev0 As Integer = Scalar(Of Integer)("SELECT COUNT(*) FROM revenue_transactions")
        Dim staged As Integer = Scalar(Of Integer)("SELECT COUNT(*) FROM billing_payments")
        Dim waiting As List(Of String) = Column(
            "SELECT b.source_ref FROM billing_payments b " &
            "WHERE NOT EXISTS (SELECT 1 FROM revenue_transactions r WHERE r.source_ref = b.source_ref) ORDER BY b.recorded_at, b.id")
        Dim n As Integer = waiting.Count
        Dim inList As String = "('" & String.Join("', '", waiting) & "')"
        Console.WriteLine($"   waiting in staging: {String.Join(", ", waiting)}")
        Check($"the seed leaves the last 2 days ({n} rows) for Refresh", n > 0 AndAlso rev0 + n = staged AndAlso
              Scalar(Of Integer)($"SELECT COUNT(*) FROM billing_payments WHERE source_ref IN {inList} AND recorded_at < CURDATE() - INTERVAL 2 DAY") = 0)
        Dim r1 As BillingImportResult = IntegrationService.RefreshFromBilling()
        Console.WriteLine("   first:  " & r1.Summary)
        Check($"first refresh imports the {n} waiting rows", r1.Imported = n AndAlso r1.Skipped = rev0 AndAlso r1.Failed = 0, r1.Summary)
        Check("new rows start unverified", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM revenue_transactions WHERE source_ref IN {inList} AND is_verified = 0") = n)
        Dim firstNo As String = $"REV-{rev0 + 1:000000}", lastNo As String = $"REV-{rev0 + n:000000}"
        Check($"REV numbers continue the sequence ({firstNo}..{lastNo})", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM revenue_transactions WHERE transaction_no BETWEEN '{firstNo}' AND '{lastNo}' AND source_ref IN {inList}") = n)
        Check("each imported row has an Import audit row", Scalar(Of Integer)(
              "SELECT COUNT(*) FROM audit_log WHERE action = 'Import' AND table_name = 'revenue_transactions' AND record_id IS NOT NULL") = n)
        Dim r2 As BillingImportResult = IntegrationService.RefreshFromBilling()
        Console.WriteLine("   second: " & r2.Summary)
        Check($"second refresh imports 0 and skips all {staged}", r2.Imported = 0 AndAlso r2.Skipped = staged, r2.Summary)
        Check($"still {staged} revenue rows", Scalar(Of Integer)("SELECT COUNT(*) FROM revenue_transactions") = staged)
        ' Auto-sync runs every 30 s, so a refresh that changes nothing writes no summary row (no log flooding).
        Check("a summary audit row only for the refresh that imported (none for the empty second one)", Scalar(Of Integer)(
              "SELECT COUNT(*) FROM audit_log WHERE action = 'Import' AND table_name = 'revenue_transactions' AND record_id IS NULL") = 1)

        ' A paid row that just came in, other than the one section 5 works on.
        Dim copySrc As String = Scalar(Of String)(
            $"SELECT source_ref FROM billing_payments WHERE source_ref IN {inList} AND amount_paid > 0 " &
            $"ORDER BY (source_ref = '{waiting(0)}'), recorded_at DESC, id DESC LIMIT 1")
        Dim invNo As String = Scalar(Of String)($"SELECT invoice_no FROM billing_payments WHERE source_ref = '{copySrc}'")
        Const CopyRef As String = "BP-99999"
        Section($"2. A staging copy of {copySrc} (as {CopyRef}) is imported and flagged")
        Dim paidBefore As Decimal = Scalar(Of Decimal)($"SELECT total_paid FROM v_invoice_balances WHERE invoice_no = '{invNo}'")
        Dim rowsBefore As Integer = Scalar(Of Integer)($"SELECT COUNT(*) FROM revenue_transactions WHERE invoice_no = '{invNo}' AND is_deleted = 0")
        Dim cols As String = String.Join(", ", Column("SELECT COLUMN_NAME FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() " &
                                                       "AND TABLE_NAME = 'billing_payments' AND COLUMN_NAME NOT IN ('id', 'source_ref') ORDER BY ORDINAL_POSITION"))
        Exec($"INSERT INTO billing_payments (source_ref, {cols}) SELECT '{CopyRef}', {cols} FROM billing_payments WHERE source_ref = '{copySrc}'")
        Dim r3 As BillingImportResult = IntegrationService.RefreshFromBilling()
        Console.WriteLine("   third:  " & r3.Summary)
        Check("imports 1 and flags 1", r3.Imported = 1 AndAlso r3.Flagged = 1, r3.Summary)
        Dim dupOf As String = Scalar(Of String)(
            "SELECT o.source_ref FROM revenue_transactions r JOIN revenue_transactions o ON o.id = r.duplicate_of_id " &
            $"WHERE r.source_ref = '{CopyRef}' AND r.is_duplicate = 1 AND r.is_verified = 0")
        Check($"{CopyRef} is flagged as a duplicate of the {copySrc} row", dupOf = copySrc, "duplicate_of → " & If(dupOf, "(none)"))
        Check($"the duplicate is not counted in the invoice balance ({invNo} paid stays {paidBefore:#,##0.00})",
              Scalar(Of Decimal)($"SELECT total_paid FROM v_invoice_balances WHERE invoice_no = '{invNo}'") = paidBefore)
        Dim invoiceRows As List(Of RevenueRow) = RevenueRepository.LoadRows(New RevenueFilter With {.InvoiceNo = invNo})
        Check($"View invoice lists the rows of {invNo} plus the duplicate", invoiceRows.Count = rowsBefore + 1 AndAlso
              invoiceRows.Where(Function(r) r.IsDuplicate).Count() = 1, invoiceRows.Count & " rows")

        Dim closedName As String = Scalar(Of String)("SELECT period_name FROM accounting_periods WHERE status = 'Closed' ORDER BY start_date LIMIT 1")
        Section($"3. Closed period ({closedName}) is read-only, with a friendly message")
        Dim sepId As Integer = Scalar(Of Integer)(
            "SELECT r.id FROM revenue_transactions r JOIN accounting_periods p ON p.status = 'Closed' " &
            "AND COALESCE(r.payment_date, r.invoice_date) BETWEEN p.start_date AND p.end_date " &
            "WHERE r.is_duplicate = 0 AND r.is_deleted = 0 ORDER BY r.id LIMIT 1")
        Dim auditBefore As Integer = Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log")
        Dim msg As String = ExpectRefused(Sub() RevenueRepository.FlagDuplicate(sepId, "test flag"))
        Console.WriteLine("   message: " & msg)
        Check($"flagging a {closedName} row is refused with the closed-period message",
              msg IsNot Nothing AndAlso msg.Contains("closed accounting period") AndAlso msg.Contains("read-only") AndAlso msg.Contains(closedName))
        Check($"the {closedName} row is unchanged", Scalar(Of Integer)($"SELECT is_duplicate FROM revenue_transactions WHERE id = {sepId}") = 0)
        Check("no audit row was written", Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log") = auditBefore)
        ' The closed-period check runs before the state checks, so these get the closed-period message
        ' (not "already verified" / "not flagged").
        Dim v As RevenueActionResult = RevenueRepository.Approve({sepId})
        Check($"Verify on a {closedName} row is refused with the closed-period message", v.Done.Count = 0 AndAlso v.Refused.Count = 1 AndAlso
              v.Refused(0).Contains("closed accounting period") AndAlso v.Refused(0).Contains("can't be approved"), String.Join(" ", v.Refused))
        msg = ExpectRefused(Sub() RevenueRepository.UnflagDuplicate(sepId))
        Check($"Unflag on a {closedName} row is refused with the closed-period message",
              msg IsNot Nothing AndAlso msg.Contains("closed accounting period") AndAlso msg.Contains("can't be unflagged"), msg)
        Check("still no audit row", Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log") = auditBefore)
        Dim trigger As Integer = 0
        Try
            Exec($"UPDATE revenue_transactions SET notes = 'direct edit' WHERE id = {sepId}")
        Catch ex As MySqlException
            trigger = ex.Number
        End Try
        Check("the database trigger also refuses a direct update (error 1644)", trigger = 1644, "error " & trigger)

        Section("4. Resolve is administrator-only")
        Dim rev117 As Integer = Scalar(Of Integer)("SELECT id FROM revenue_transactions WHERE is_duplicate = 1 AND is_deleted = 0 ORDER BY id LIMIT 1")
        LogIn(staff)
        msg = ExpectRefused(Sub() RevenueRepository.ResolveDuplicate(rev117, "staff tries"))
        Console.WriteLine("   message: " & msg)
        Check("staff is refused", msg IsNot Nothing AndAlso msg.StartsWith("Only the administrator"))
        Check("the seeded duplicate is still not deleted", Scalar(Of Integer)($"SELECT is_deleted FROM revenue_transactions WHERE id = {rev117}") = 0)

        Section("5. Only the administrator approves; staff flag and unflag Pending rows (with audit rows)")
        Dim newId As Integer = Scalar(Of Integer)($"SELECT id FROM revenue_transactions WHERE source_ref = '{waiting(0)}'")
        msg = ExpectRefused(Sub() RevenueRepository.Approve({newId}))
        Check("staff is refused Approve", msg IsNot Nothing AndAlso msg.StartsWith("Only the administrator"), msg)
        LogIn(admin)
        Dim vr As RevenueActionResult = RevenueRepository.Approve({newId})
        Check("the administrator approves an imported row", vr.Done.Count = 1 AndAlso
              Scalar(Of Integer)($"SELECT is_verified FROM revenue_transactions WHERE id = {newId}") = 1)
        Dim again As RevenueActionResult = RevenueRepository.Approve({newId})
        Check("approving it again is refused (already approved)", again.Done.Count = 0 AndAlso again.Refused.Count = 1)
        LogIn(staff)
        msg = ExpectRefused(Sub() RevenueRepository.FlagDuplicate(newId, ""))
        Check("staff can't flag an Approved row as a duplicate (it would leave the totals)", msg IsNot Nothing AndAlso msg.Contains("is approved") AndAlso
              Scalar(Of Integer)($"SELECT is_verified = 1 AND is_duplicate = 0 FROM revenue_transactions WHERE id = {newId}") = 1, msg)
        LogIn(admin)
        RevenueRepository.FlagDuplicate(newId, "")
        Check("the administrator's flag makes it a duplicate and no longer approved", Scalar(Of Integer)(
              $"SELECT is_duplicate = 1 AND is_verified = 0 FROM revenue_transactions WHERE id = {newId}") = 1)
        Dim verifyDup As RevenueActionResult = RevenueRepository.Approve({newId})
        Check("a flagged row can't be approved", verifyDup.Done.Count = 0)
        LogIn(staff)
        RevenueRepository.UnflagDuplicate(newId)
        Check("staff unflags it: Pending again", Scalar(Of Integer)($"SELECT is_duplicate FROM revenue_transactions WHERE id = {newId}") = 0)
        Dim history As List(Of AuditEntry) = RevenueRepository.GetHistory(newId)
        Dim actions As String = String.Join(", ", history.Select(Function(h) h.Action & "/" & h.Username))
        Console.WriteLine("   history: " & actions)
        Check("history has Import, Approve, Flag Duplicate (admin) and Unflag Duplicate (staff1)",
              actions = "Import/admin, Approve/admin, Flag Duplicate/admin, Unflag Duplicate/staff1", actions)

        Section($"6. Admin resolves the {CopyRef} duplicate (soft delete)")
        LogIn(admin)
        Dim dupId As Integer = Scalar(Of Integer)($"SELECT id FROM revenue_transactions WHERE source_ref = '{CopyRef}'")
        msg = ExpectRefused(Sub() RevenueRepository.ResolveDuplicate(newId, "not a duplicate"))
        Check("resolving a row that isn't flagged is refused", msg IsNot Nothing AndAlso msg.Contains("not flagged"), msg)
        msg = ExpectRefused(Sub() RevenueRepository.ResolveDuplicate(dupId, "   "))
        Check("a reason is required", msg IsNot Nothing AndAlso msg.Contains("reason"), msg)
        RevenueRepository.ResolveDuplicate(dupId, $"Same payment as {copySrc} (test)")
        Check("row is soft-deleted with who / when / why", Scalar(Of Integer)(
              $"SELECT is_deleted = 1 AND deleted_by = {admin.Id} AND deleted_at IS NOT NULL AND delete_reason LIKE 'Same payment%' " &
              $"FROM revenue_transactions WHERE id = {dupId}") = 1)
        Check("a Delete audit row was written", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM audit_log WHERE action = 'Delete' AND record_id = {dupId}") = 1)
        Dim resolved As List(Of RevenueRow) = RevenueRepository.LoadRows(New RevenueFilter With {
            .FromDate = RevenueRepository.AllDatesFrom, .ToExclusive = RevenueRepository.AllDatesTo, .Review = RevenueReview.Deleted})
        Check("Review: Resolved lists it", resolved.Any(Function(r) r.Id = dupId))

        Section("7. Totals match the dashboard (same report rules)")
        Dim s As StudioSettings = AuthService.GetSettingsOrDefaults()
        Dim method As AccountingMethod = FinancialService.Basis(s.AccountingMethod)
        For Each p As DashboardPeriod In [Enum].GetValues(GetType(DashboardPeriod))
            Dim range As PeriodRange = PeriodRange.For(p, Date.Today, s.FiscalYearStartMonth, s.FiscalYearStartDay)
            Dim page As RevenuePageData = RevenueRepository.LoadPage(
                New RevenueFilter With {.FromDate = range.Start, .ToExclusive = range.EndExclusive},
                New RevenueRepository.PageOptions With {.Method = method, .Today = Date.Today,
                                                       .FiscalStartMonth = s.FiscalYearStartMonth, .FiscalStartDay = s.FiscalYearStartDay})
            Dim dash As DashboardData = DashboardRepository.Load(New DashboardRepository.Options With {
                .Period = p, .Today = Date.Today, .Method = method,
                .FiscalStartMonth = s.FiscalYearStartMonth, .FiscalStartDay = s.FiscalYearStartDay, .IncludeAdminItems = True})
            Check($"{p}: Total Revenue {page.Summary.TotalRevenue:#,##0.00} = dashboard {dash.Current.Revenue:#,##0.00}, " &
                  $"period strip {page.PeriodTotals(CInt(p)).Amount:#,##0.00}",
                  page.Summary.TotalRevenue = dash.Current.Revenue AndAlso page.PeriodTotals(CInt(p)).Amount = dash.Current.Revenue)
            If p = DashboardPeriod.Year Then
                Check($"Outstanding {page.Summary.Outstanding:#,##0.00} = dashboard Receivables {dash.Attention.ReceivableBalance:#,##0.00}",
                      page.Summary.Outstanding = dash.Attention.ReceivableBalance)
                Dim svc As Decimal = page.Breakdowns.First(Function(b) b.Dimension = RevenueDimension.Service).Items.Sum(Function(i) i.Amount)
                Check($"breakdown by service adds up to the transaction revenue ({svc:#,##0.00})", svc = page.Summary.TransactionRevenue)
            End If
        Next

        Section("8. Search")
        Dim found As List(Of RevenueRow) = RevenueRepository.LoadRows(New RevenueFilter With {
            .FromDate = RevenueRepository.AllDatesFrom, .ToExclusive = RevenueRepository.AllDatesTo, .Search = invNo})
        Check($"search by invoice no. finds the open rows of {invNo} (resolved one hidden)",
              found.Count = rowsBefore AndAlso found.All(Function(r) r.InvoiceNo = invNo), found.Count & " rows")
        Dim pct As List(Of RevenueRow) = RevenueRepository.LoadRows(New RevenueFilter With {
            .FromDate = RevenueRepository.AllDatesFrom, .ToExclusive = RevenueRepository.AllDatesTo, .Search = "%"})
        Check("a % in the search is literal, not a wildcard", pct.Count = 0, pct.Count & " rows")

        Section("9. Income screen (UI): Flag on a closed-period row shows the friendly message")
        LogIn(admin)
        Dim rev1Id As Integer = Scalar(Of Integer)("SELECT id FROM revenue_transactions WHERE transaction_no = 'REV-000001'")
        Dim rev1Date As Date = Scalar(Of Date)($"SELECT COALESCE(payment_date, invoice_date) FROM revenue_transactions WHERE id = {rev1Id}")
        ' The screen imports from Billing when it opens (one summary Import row), so those rows are left out.
        Const NotRefresh As String = "SELECT COUNT(*) FROM audit_log WHERE NOT (action = 'Import' AND record_id IS NULL)"
        auditBefore = Scalar(Of Integer)(NotRefresh)
        Using host As Form = NewHost()
            Dim rev As ucRevenue = OpenIncome(host)
            If rev IsNot Nothing Then
                Dim loaded As Integer = 0
                AddHandler rev.DataLoaded, Sub(sender, e) loaded += 1
                rev.SetPreset(ucRevenue.DatePreset.AllDates)
                Check("All dates preset loads", PumpUntil(Function() loaded > 0, 30) AndAlso rev.SelectedPreset = ucRevenue.DatePreset.AllDates AndAlso
                      rev.CurrentFilter.FromDate <= RevenueRepository.AllDatesFrom)
                Check("admin has Resolve in the row menu", PrivateMember(Of ToolStripItem)(rev, "mnuResolve").Available)

                Dim grid As DataGridView = PrivateMember(Of DataGridView)(rev, "dgvRevenue")
                Dim target As DataGridViewRow = grid.Rows.Cast(Of DataGridViewRow)().
                    FirstOrDefault(Function(row) TypeOf row.Tag Is RevenueRow AndAlso DirectCast(row.Tag, RevenueRow).TransactionNo = "REV-000001")
                Check("REV-000001 is in the grid", target IsNot Nothing)
                If target IsNot Nothing Then
                    grid.ClearSelection()
                    target.Selected = True
                    Dim prompts As Integer = 0
                    Dim boxTitle As String = Nothing, boxText As String = Nothing
                    Dim answerer As New Timer With {.Interval = 100}
                    AddHandler answerer.Tick,
                        Sub()
                            For Each f As Form In Application.OpenForms.Cast(Of Form)().ToList()
                                If TypeOf f Is frmTextPrompt AndAlso f.Visible Then
                                    prompts += 1
                                    f.AcceptButton.PerformClick()          ' Flag, with an empty (optional) note
                                ElseIf TypeOf f Is frmMessage AndAlso f.Visible AndAlso boxTitle Is Nothing Then
                                    boxTitle = PrivateMember(Of Label)(f, "lblTitle").Text
                                    boxText = PrivateMember(Of Label)(f, "lblMessage").Text
                                    f.AcceptButton.PerformClick()
                                End If
                            Next
                        End Sub
                    answerer.Start()
                    loaded = 0
                    GetType(ucRevenue).GetMethod("FlagOrUnflagSelected", BindingFlags.Instance Or BindingFlags.NonPublic).Invoke(rev, Nothing)
                    Dim answered As Boolean = PumpUntil(Function() boxTitle IsNot Nothing, 30)
                    PumpUntil(Function() loaded > 0, 30)                  ' RunAction reloads after the message
                    answerer.Stop()
                    answerer.Dispose()
                    Console.WriteLine("   box: " & If(boxTitle, "(none)") & " / " & If(boxText, "(none)"))
                    Check("the Flag prompt was shown once and accepted", prompts = 1, prompts & " prompts")
                    Check("a warning box titled ""Flag duplicate"" appears", answered AndAlso boxTitle = "Flag duplicate", boxTitle)
                    Check("its message names the row, date and closed period",
                          boxText IsNot Nothing AndAlso boxText.StartsWith($"REV-000001 is dated {rev1Date:MMM d, yyyy}, in {closedName}, a closed accounting period"), boxText)
                    Check("REV-000001 is unchanged and no audit row was written",
                          Scalar(Of Integer)($"SELECT is_duplicate FROM revenue_transactions WHERE id = {rev1Id}") = 0 AndAlso
                          Scalar(Of Integer)(NotRefresh) = auditBefore)
                End If
            End If
        End Using

        Section("10. Income screen (UI): Staff has no Resolve action")
        LogIn(staff)
        Using host As Form = NewHost()
            Dim rev As ucRevenue = OpenIncome(host)
            If rev IsNot Nothing Then
                Dim item As ToolStripItem = PrivateMember(Of ToolStripItem)(rev, "mnuResolve")
                Check("Resolve is not in staff1's row menu", item IsNot Nothing AndAlso Not item.Available)
            End If
        End Using
    End Sub

#Region "Helpers"

    Private Sub LogIn(u As User)
        GetType(Session).GetMethod("Start", BindingFlags.Static Or BindingFlags.NonPublic).Invoke(Nothing, New Object() {u, 0})
        Console.WriteLine($"   (acting as {u.Username}, {u.Role})")
    End Sub

    Private Sub Section(title As String)
        Console.WriteLine()
        Console.WriteLine(title)
    End Sub

    Private Sub Check(name As String, ok As Boolean, Optional detail As String = Nothing)
        If ok Then
            _passed += 1
            Console.WriteLine("   PASS  " & name)
        Else
            Fail(name, detail)
        End If
    End Sub

    Private Sub Fail(name As String, detail As String)
        _failed += 1
        Console.WriteLine("   FAIL  " & name & If(String.IsNullOrEmpty(detail), "", "  [" & detail & "]"))
    End Sub

    ''' <summary>Runs an action that should be refused; returns the user message, or Nothing when it was not refused.</summary>
    Private Function ExpectRefused(work As Action) As String
        Try
            work()
            Return Nothing
        Catch ex As RevenueActionException
            Return ex.Message
        End Try
    End Function

    ''' <summary>A shown but off-screen window (1366 × 768) to host a screen; dialogs centre on it, so they stay off-screen too.</summary>
    Private Function NewHost() As Form
        Dim host As New Form With {.StartPosition = FormStartPosition.Manual, .Location = New Point(-5000, -5000),
                                   .Size = New Size(1366, 768), .ShowInTaskbar = False, .FormBorderStyle = FormBorderStyle.None}
        host.Show()
        Return host
    End Function

    ''' <summary>Adds a new Income screen (as the current Session user) to the host and waits for its first load.</summary>
    Private Function OpenIncome(host As Form) As ucRevenue
        Dim rev As New ucRevenue() With {.Dock = DockStyle.Fill}
        Dim loaded As Boolean = False
        AddHandler rev.DataLoaded, Sub(s, e) loaded = True
        host.Controls.Add(rev)
        Dim ok As Boolean = PumpUntil(Function() loaded, 30) AndAlso rev.Data IsNot Nothing
        Check("Income screen opens and loads", ok)
        Return If(ok, rev, Nothing)
    End Function

    ''' <summary>Runs the message loop until the condition holds; False after the timeout.</summary>
    Private Function PumpUntil(condition As Func(Of Boolean), seconds As Integer) As Boolean
        Dim sw As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
        While Not condition()
            If sw.Elapsed.TotalSeconds > seconds Then Return False
            Application.DoEvents()
            Threading.Thread.Sleep(10)
        End While
        Return True
    End Function

    ''' <summary>A private field (or Friend WithEvents property) of a form or control.</summary>
    Private Function PrivateMember(Of T As Class)(owner As Object, name As String) As T
        Const flags As BindingFlags = BindingFlags.Instance Or BindingFlags.NonPublic Or BindingFlags.Public
        Dim type As Type = owner.GetType()
        While type IsNot Nothing
            Dim f As FieldInfo = type.GetField(name, flags Or BindingFlags.DeclaredOnly)
            If f IsNot Nothing Then Return TryCast(f.GetValue(owner), T)
            Dim p As PropertyInfo = type.GetProperty(name, flags Or BindingFlags.DeclaredOnly)
            If p IsNot Nothing Then Return TryCast(p.GetValue(owner), T)
            type = type.BaseType
        End While
        Return Nothing
    End Function

    Private Function Scalar(Of T)(sql As String) As T
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                Dim v As Object = cmd.ExecuteScalar()
                If v Is Nothing OrElse IsDBNull(v) Then Return Nothing
                Return CType(Convert.ChangeType(v, GetType(T)), T)
            End Using
        End Using
    End Function

    Private Function Column(sql As String) As List(Of String)
        Dim list As New List(Of String)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        list.Add(Convert.ToString(r(0)))
                    End While
                End Using
            End Using
        End Using
        Return list
    End Function

    Private Sub Exec(sql As String)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.ExecuteNonQuery()
            End Using
        End Using
    End Sub

#End Region
End Module
