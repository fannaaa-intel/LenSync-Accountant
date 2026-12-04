Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Reflection
Imports System.Windows.Forms
Imports LenSyncAccounting
Imports MySql.Data.MySqlClient

' Phase 4 checks (Income monitoring) against the TEST database. run.ps1 rebuilds that database from
' database\schema.sql + seed.sql first, so every run starts from the same 134 imported rows, 10 waiting
' staging rows (BP-10135..BP-10144), REV-000117 flagged as a duplicate of REV-000116 and September 2026 closed.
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
        Dim r1 As BillingImportResult = IntegrationService.RefreshFromBilling()
        Console.WriteLine("   first:  " & r1.Summary)
        Check("first refresh imports the 10 waiting rows", r1.Imported = 10 AndAlso r1.Skipped = rev0 AndAlso r1.Failed = 0, r1.Summary)
        Check("new rows start unverified", Scalar(Of Integer)(
              "SELECT COUNT(*) FROM revenue_transactions WHERE source_ref BETWEEN 'BP-10135' AND 'BP-10144' AND is_verified = 0") = 10)
        Check("REV numbers continue the sequence (REV-000135..144)", Scalar(Of Integer)(
              "SELECT COUNT(*) FROM revenue_transactions WHERE transaction_no BETWEEN 'REV-000135' AND 'REV-000144'") = 10)
        Check("each imported row has an Import audit row", Scalar(Of Integer)(
              "SELECT COUNT(*) FROM audit_log WHERE action = 'Import' AND table_name = 'revenue_transactions' AND record_id IS NOT NULL") = 10)
        Dim r2 As BillingImportResult = IntegrationService.RefreshFromBilling()
        Console.WriteLine("   second: " & r2.Summary)
        Check("second refresh imports 0 and skips all 144", r2.Imported = 0 AndAlso r2.Skipped = 144, r2.Summary)
        Check("still 144 revenue rows", Scalar(Of Integer)("SELECT COUNT(*) FROM revenue_transactions") = 144)
        Check("one summary audit row per refresh", Scalar(Of Integer)(
              "SELECT COUNT(*) FROM audit_log WHERE action = 'Import' AND record_id IS NULL") = 2)

        Section("2. A staging copy of BP-10139 (as BP-10145) is imported and flagged")
        Dim cols As String = String.Join(", ", Column("SELECT COLUMN_NAME FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() " &
                                                       "AND TABLE_NAME = 'billing_payments' AND COLUMN_NAME NOT IN ('id', 'source_ref') ORDER BY ORDINAL_POSITION"))
        Exec($"INSERT INTO billing_payments (source_ref, {cols}) SELECT 'BP-10145', {cols} FROM billing_payments WHERE source_ref = 'BP-10139'")
        Dim r3 As BillingImportResult = IntegrationService.RefreshFromBilling()
        Console.WriteLine("   third:  " & r3.Summary)
        Check("imports 1 and flags 1", r3.Imported = 1 AndAlso r3.Flagged = 1, r3.Summary)
        Dim dupOf As String = Scalar(Of String)(
            "SELECT o.source_ref FROM revenue_transactions r JOIN revenue_transactions o ON o.id = r.duplicate_of_id " &
            "WHERE r.source_ref = 'BP-10145' AND r.is_duplicate = 1 AND r.is_verified = 0")
        Check("BP-10145 is flagged as a duplicate of the BP-10139 row", dupOf = "BP-10139", "duplicate_of → " & If(dupOf, "(none)"))
        Check("the duplicate is not counted in the invoice balance (INV-02110 paid stays 1,500)",
              Scalar(Of Decimal)("SELECT total_paid FROM v_invoice_balances WHERE invoice_no = 'INV-02110'") = 1500D)
        Dim invoiceRows As List(Of RevenueRow) = RevenueRepository.LoadRows(New RevenueFilter With {.InvoiceNo = "INV-02110"})
        Check("View invoice lists both rows of INV-02110", invoiceRows.Count = 2 AndAlso invoiceRows.Where(Function(r) r.IsDuplicate).Count() = 1)

        Section("3. Closed period (September 2026) is read-only, with a friendly message")
        Dim sepId As Integer = Scalar(Of Integer)(
            "SELECT id FROM revenue_transactions WHERE COALESCE(payment_date, invoice_date) BETWEEN '2026-09-01' AND '2026-09-30' " &
            "AND is_duplicate = 0 AND is_deleted = 0 ORDER BY id LIMIT 1")
        Dim auditBefore As Integer = Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log")
        Dim msg As String = ExpectRefused(Sub() RevenueRepository.FlagDuplicate(sepId, "test flag"))
        Console.WriteLine("   message: " & msg)
        Check("flagging a September row is refused with the closed-period message",
              msg IsNot Nothing AndAlso msg.Contains("closed accounting period") AndAlso msg.Contains("read-only") AndAlso msg.Contains("September 2026"))
        Check("the September row is unchanged", Scalar(Of Integer)($"SELECT is_duplicate FROM revenue_transactions WHERE id = {sepId}") = 0)
        Check("no audit row was written", Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log") = auditBefore)
        ' The closed-period check runs before the state checks, so these get the closed-period message
        ' (not "already verified" / "not flagged").
        Dim v As RevenueActionResult = RevenueRepository.Verify({sepId})
        Check("Verify on a September row is refused with the closed-period message", v.Done.Count = 0 AndAlso v.Refused.Count = 1 AndAlso
              v.Refused(0).Contains("closed accounting period") AndAlso v.Refused(0).Contains("can't be verified"), String.Join(" ", v.Refused))
        msg = ExpectRefused(Sub() RevenueRepository.UnflagDuplicate(sepId))
        Check("Unflag on a September row is refused with the closed-period message",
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
        Dim rev117 As Integer = Scalar(Of Integer)("SELECT id FROM revenue_transactions WHERE transaction_no = 'REV-000117'")
        LogIn(staff)
        msg = ExpectRefused(Sub() RevenueRepository.ResolveDuplicate(rev117, "staff tries"))
        Console.WriteLine("   message: " & msg)
        Check("staff is refused", msg IsNot Nothing AndAlso msg.StartsWith("Only the administrator"))
        Check("REV-000117 is still not deleted", Scalar(Of Integer)($"SELECT is_deleted FROM revenue_transactions WHERE id = {rev117}") = 0)

        Section("5. Staff can verify, flag and unflag (with audit rows)")
        Dim newId As Integer = Scalar(Of Integer)("SELECT id FROM revenue_transactions WHERE source_ref = 'BP-10135'")
        Dim vr As RevenueActionResult = RevenueRepository.Verify({newId})
        Check("staff verifies an imported row", vr.Done.Count = 1 AndAlso
              Scalar(Of Integer)($"SELECT is_verified FROM revenue_transactions WHERE id = {newId}") = 1)
        Dim again As RevenueActionResult = RevenueRepository.Verify({newId})
        Check("verifying it again is refused (already verified)", again.Done.Count = 0 AndAlso again.Refused.Count = 1)
        RevenueRepository.FlagDuplicate(newId, "")
        Check("flag makes it a duplicate and unverified", Scalar(Of Integer)(
              $"SELECT is_duplicate = 1 AND is_verified = 0 FROM revenue_transactions WHERE id = {newId}") = 1)
        Dim verifyDup As RevenueActionResult = RevenueRepository.Verify({newId})
        Check("a flagged row can't be verified", verifyDup.Done.Count = 0)
        RevenueRepository.UnflagDuplicate(newId)
        Check("unflag clears the flag", Scalar(Of Integer)($"SELECT is_duplicate FROM revenue_transactions WHERE id = {newId}") = 0)
        Dim history As List(Of AuditEntry) = RevenueRepository.GetHistory(newId)
        Dim actions As String = String.Join(", ", history.Select(Function(h) h.Action & "/" & h.Username))
        Console.WriteLine("   history: " & actions)
        Check("history has Import, Verify, Flag Duplicate, Unflag Duplicate (staff1)",
              actions = "Import/admin, Verify/staff1, Flag Duplicate/staff1, Unflag Duplicate/staff1", actions)

        Section("6. Admin resolves the BP-10145 duplicate (soft delete)")
        LogIn(admin)
        Dim dupId As Integer = Scalar(Of Integer)("SELECT id FROM revenue_transactions WHERE source_ref = 'BP-10145'")
        msg = ExpectRefused(Sub() RevenueRepository.ResolveDuplicate(newId, "not a duplicate"))
        Check("resolving a row that isn't flagged is refused", msg IsNot Nothing AndAlso msg.Contains("not flagged"), msg)
        msg = ExpectRefused(Sub() RevenueRepository.ResolveDuplicate(dupId, "   "))
        Check("a reason is required", msg IsNot Nothing AndAlso msg.Contains("reason"), msg)
        RevenueRepository.ResolveDuplicate(dupId, "Same payment as BP-10139 (test)")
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
        Dim method As AccountingMethod = ReportRules.ParseMethod(s.AccountingMethod)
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
            .FromDate = RevenueRepository.AllDatesFrom, .ToExclusive = RevenueRepository.AllDatesTo, .Search = "INV-02110"})
        Check("search by invoice no. finds the open rows of INV-02110 (resolved one hidden)", found.Count = 1, found.Count & " rows")
        Dim pct As List(Of RevenueRow) = RevenueRepository.LoadRows(New RevenueFilter With {
            .FromDate = RevenueRepository.AllDatesFrom, .ToExclusive = RevenueRepository.AllDatesTo, .Search = "%"})
        Check("a % in the search is literal, not a wildcard", pct.Count = 0, pct.Count & " rows")

        Section("9. Income screen (UI): Flag on a closed-period row shows the friendly message")
        LogIn(admin)
        Dim rev1Id As Integer = Scalar(Of Integer)("SELECT id FROM revenue_transactions WHERE transaction_no = 'REV-000001'")
        auditBefore = Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log")
        Using host As Form = NewHost()
            Dim rev As ucRevenue = OpenIncome(host)
            If rev IsNot Nothing Then
                Dim loaded As Integer = 0
                AddHandler rev.DataLoaded, Sub(sender, e) loaded += 1
                rev.SetPreset(ucRevenue.DatePreset.AllDates)
                Check("All dates preset loads", PumpUntil(Function() loaded > 0, 30) AndAlso rev.SelectedPreset = ucRevenue.DatePreset.AllDates AndAlso
                      rev.CurrentFilter.FromDate <= RevenueRepository.AllDatesFrom)
                Check("admin sees the Resolve button", PrivateMember(Of Control)(rev, "btnResolve").Visible)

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
                          boxText IsNot Nothing AndAlso boxText.StartsWith("REV-000001 is dated Sep 4, 2026, in September 2026, a closed accounting period"), boxText)
                    Check("REV-000001 is unchanged and no audit row was written",
                          Scalar(Of Integer)($"SELECT is_duplicate FROM revenue_transactions WHERE id = {rev1Id}") = 0 AndAlso
                          Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log") = auditBefore)
                End If
            End If
        End Using

        Section("10. Income screen (UI): Staff has no Resolve button")
        LogIn(staff)
        Using host As Form = NewHost()
            Dim rev As ucRevenue = OpenIncome(host)
            If rev IsNot Nothing Then
                Dim btn As Control = PrivateMember(Of Control)(rev, "btnResolve")
                Check("btnResolve is hidden for staff1", btn IsNot Nothing AndAlso Not btn.Visible)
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
