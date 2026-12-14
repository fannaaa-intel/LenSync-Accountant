Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Reflection
Imports LenSyncAccounting
Imports MySql.Data.MySqlClient

' Phase 5 checks (Expense monitoring + journal entries) against the TEST database. run.ps1 rebuilds that
' database from database\schema.sql + seed.sql first: everything but the last 2 days imported, those
' purchases waiting in staging, the oldest month closed, JE-000001 Posted and JE-000002 Draft. Row
' numbers and dates are read from the database, so the checks hold whatever day the seed is run.
' Everything goes through the real repositories and services as admin or staff1. Exit code = failures.
Module Phase5Tests
    Private _passed As Integer
    Private _failed As Integer
    Private _settings As StudioSettings
    Private _method As AccountingMethod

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
        Dim attachDir As String = Path.Combine(Path.GetTempPath(), "LenSyncPhase5Tests-" & Guid.NewGuid().ToString("N").Substring(0, 8))
        Try
            _settings = AuthService.GetSettingsOrDefaults()
            _method = FinancialService.Basis(_settings.AccountingMethod)
            RunAll(admin, staff, attachDir)
        Catch ex As Exception
            Fail("unexpected exception", ex.ToString())
        Finally
            Try
                Exec("UPDATE accounting_periods SET reopened_at = GREATEST(NOW(), COALESCE(reopened_at, NOW()) + INTERVAL 1 SECOND), reopened_by = closed_by, reopen_reason = 'test cleanup', status = 'Open', closed_by = NULL, closed_at = NULL WHERE status = 'Closed' AND CURDATE() BETWEEN start_date AND end_date")
            Catch
            End Try
            Try
                If Directory.Exists(attachDir) Then Directory.Delete(attachDir, True)
            Catch
            End Try
        End Try
        Console.WriteLine()
        Console.WriteLine($"{_passed} passed, {_failed} failed")
        Environment.Exit(_failed)
    End Sub

    Private Sub RunAll(admin As User, staff As User, attachDir As String)
        LogIn(admin)
        Dim auditStart As Long = Scalar(Of Long)("SELECT COALESCE(MAX(id), 0) FROM audit_log")
        Dim opts As ExpenseFormOptions = ExpenseRepository.LoadFormOptions()
        Dim opCat As ExpenseCategoryItem = opts.Categories.First(Function(c) c.IsActive AndAlso c.AppliesTo <> ExpenseRules.SourceInventory)
        Dim opCat2 As ExpenseCategoryItem = opts.Categories.First(Function(c) c.IsActive AndAlso c.AppliesTo <> ExpenseRules.SourceInventory AndAlso c.Id <> opCat.Id)
        Dim method As LookupOption = opts.Methods.First()
        Dim payable As LedgerAccount = opts.Accounts.First(Function(a) a.Code = ExpenseRepository.AccountsPayableCode)

        ' ---------------------------------------------------------------------------------------------
        Section("1. Refresh from Inventory twice, then a staging copy is flagged")
        Dim exp0 As Integer = Scalar(Of Integer)("SELECT COUNT(*) FROM expense_transactions WHERE source = 'Inventory'")
        Dim staged As Integer = Scalar(Of Integer)("SELECT COUNT(*) FROM inventory_purchases")
        Dim waiting As List(Of String) = Column(
            "SELECT p.source_ref FROM inventory_purchases p WHERE NOT EXISTS " &
            "(SELECT 1 FROM expense_transactions e WHERE e.source = 'Inventory' AND e.source_ref = p.source_ref) ORDER BY p.recorded_at, p.id")
        Dim n As Integer = waiting.Count
        Console.WriteLine($"   waiting in staging: {String.Join(", ", waiting)}")
        Check($"the seed leaves {n} purchase(s) for Refresh", n > 0 AndAlso exp0 + n = staged)
        Dim r1 As InventoryImportResult = IntegrationService.RefreshFromInventory()
        Console.WriteLine("   first:  " & r1.Summary)
        Check($"first refresh imports the {n} waiting row(s)", r1.Imported = n AndAlso r1.Failed = 0 AndAlso r1.Skipped = exp0, r1.Summary)
        Dim r2 As InventoryImportResult = IntegrationService.RefreshFromInventory()
        Console.WriteLine("   second: " & r2.Summary)
        Check("second refresh imports 0", r2.Imported = 0 AndAlso r2.Skipped = staged, r2.Summary)

        Dim lastRef As String = waiting.Last()
        Const CopyRef As String = "IP-99999"
        Dim cols As String = String.Join(", ", Column("SELECT COLUMN_NAME FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() " &
                                                       "AND TABLE_NAME = 'inventory_purchases' AND COLUMN_NAME NOT IN ('id', 'source_ref') ORDER BY ORDINAL_POSITION"))
        Exec($"INSERT INTO inventory_purchases (source_ref, {cols}) SELECT '{CopyRef}', {cols} FROM inventory_purchases WHERE source_ref = '{lastRef}'")
        Dim r3 As InventoryImportResult = IntegrationService.RefreshFromInventory()
        Console.WriteLine("   third:  " & r3.Summary)
        Check($"a copy of {lastRef} as {CopyRef}: imports 1, flags 1", r3.Imported = 1 AndAlso r3.Flagged = 1, r3.Summary)
        Dim dupOf As String = Scalar(Of String)(
            "SELECT o.source_ref FROM expense_transactions e JOIN expense_transactions o ON o.id = e.duplicate_of_id " &
            $"WHERE e.source_ref = '{CopyRef}' AND e.is_duplicate = 1 AND e.is_verified = 0")
        Check($"{CopyRef} is flagged as a duplicate of {lastRef}", dupOf = lastRef, "duplicate_of → " & If(dupOf, "(none)"))
        Dim invId As Integer = Scalar(Of Integer)($"SELECT id FROM expense_transactions WHERE source = 'Inventory' AND source_ref = '{lastRef}'")
        Dim dupId As Integer = Scalar(Of Integer)($"SELECT id FROM expense_transactions WHERE source_ref = '{CopyRef}'")

        ' A verified, fully paid expense in an open period, never adjusted (Adjust / Post / Reverse work on it).
        Dim verifiedId As Integer = Scalar(Of Integer)(
            "SELECT e.id FROM expense_transactions e WHERE e.is_verified = 1 AND e.is_duplicate = 0 AND e.is_deleted = 0 " &
            "AND EXISTS (SELECT 1 FROM v_expense_balances b WHERE b.expense_id = e.id AND b.payment_status = 'Paid') AND e.source = 'Operating' " &
            "AND NOT EXISTS (SELECT 1 FROM accounting_periods ap WHERE ap.status = 'Closed' AND e.expense_date BETWEEN ap.start_date AND ap.end_date) " &
            "AND NOT EXISTS (SELECT 1 FROM expense_adjustments a WHERE a.expense_transaction_id = e.id) ORDER BY e.id DESC LIMIT 1")

        ' ---------------------------------------------------------------------------------------------
        Section("2. Staff: refused for Delete, Adjust, Approve and editing others' expenses; can Add")
        LogIn(staff)
        Dim tmpRoot As String = attachDir
        AttachmentService.Root = tmpRoot
        Dim receipt As String = Path.Combine(Path.GetTempPath(), "lensync-receipt-" & Guid.NewGuid().ToString("N").Substring(0, 6) & ".png")
        File.WriteAllBytes(receipt, New Byte() {&H89, &H50, &H4E, &H47, &HD, &HA, &H1A, &HA, 0, 0, 0, 0})
        Dim inputA As New OperatingExpenseInput With {
            .ExpenseDate = Date.Today, .ExpenseName = "Test electric bill", .CategoryId = opCat.Id, .Amount = 1234.5D,
            .PaymentStatus = ExpenseRules.StatusPaid, .MethodId = method.Id, .ReferenceNo = "OR-TEST-1", .Payee = "Cagelco",
            .NewAttachmentPath = receipt}

        Dim msg As String = ExpectRefused(Sub() ExpenseRepository.UpdateOperating(verifiedId, inputA))
        Check("staff is refused UpdateOperating on an expense they didn't add", msg IsNot Nothing AndAlso msg.StartsWith("You can edit only"), msg)
        msg = ExpectRefused(Sub() ExpenseRepository.SoftDelete(dupId, "staff tries"))
        Check("staff is refused SoftDelete", msg IsNot Nothing AndAlso msg.StartsWith("Only the administrator"), msg)
        msg = ExpectRefused(Sub() ExpenseRepository.CreateAdjustment(New ExpenseAdjustmentInput With {
            .ExpenseId = verifiedId, .AdjustmentType = ExpenseRules.AdjustReclassification, .NewCategoryId = opCat2.Id,
            .EntryDate = Date.Today, .Reason = "staff tries"}))
        Check("staff is refused CreateAdjustment", msg IsNot Nothing AndAlso msg.StartsWith("Only the administrator"), msg)
        msg = ExpectRefused(Sub() JournalRepository.Post(Scalar(Of Integer)("SELECT id FROM journal_entries WHERE status = 'Draft' LIMIT 1")))
        Check("staff is refused Post", msg IsNot Nothing, msg)

        Dim nextExp As Integer = Scalar(Of Integer)("SELECT next_no FROM document_sequences WHERE doc_type = 'EXP'")
        Dim added As Tuple(Of Integer, String) = ExpenseRepository.AddOperating(inputA)
        Dim idA As Integer = added.Item1
        Console.WriteLine($"   added {added.Item2} (sequence said {nextExp})")
        Check("staff adds an operating expense", idA > 0 AndAlso Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM expense_transactions WHERE id = {idA} AND source = 'Operating' AND is_verified = 0 AND created_by = {staff.Id}") = 1)
        Check($"its number comes from document_sequences ({added.Item2})",
              added.Item2 = $"EXP-{nextExp:000000}" AndAlso Scalar(Of Integer)("SELECT next_no FROM document_sequences WHERE doc_type = 'EXP'") = nextExp + 1)
        Dim relA As String = Scalar(Of String)($"SELECT attachment_path FROM expense_transactions WHERE id = {idA}")
        Console.WriteLine("   attachment_path: " & If(relA, "(null)"))
        Check("only a relative path is stored", relA IsNot Nothing AndAlso Not Path.IsPathRooted(relA) AndAlso Not relA.Contains(":") AndAlso
              Not relA.Contains("..") AndAlso relA.StartsWith("receipts/") AndAlso relA.Contains(added.Item2), relA)
        Check("the receipt was copied into the attachments folder", relA IsNot Nothing AndAlso
              File.Exists(Path.Combine(tmpRoot, relA.Replace("/"c, Path.DirectorySeparatorChar))) AndAlso
              AttachmentService.FullPath(relA).StartsWith(tmpRoot, StringComparison.OrdinalIgnoreCase))

        msg = ExpectRefused(Sub() ExpenseRepository.Approve({invId}))
        Check("staff is refused Approve", msg IsNot Nothing AndAlso msg.StartsWith("Only the administrator"), msg)
        LogIn(admin)
        Dim vr As ExpenseActionResult = ExpenseRepository.Approve({invId})
        Check($"the administrator approves the imported {lastRef} row", vr.Done.Count = 1 AndAlso
              Scalar(Of Integer)($"SELECT is_verified FROM expense_transactions WHERE id = {invId}") = 1, String.Join(" ", vr.Refused))
        Dim again As ExpenseActionResult = ExpenseRepository.Approve({invId})
        Check("approving it again is refused", again.Done.Count = 0 AndAlso again.Refused.Count = 1)
        Dim vdup As ExpenseActionResult = ExpenseRepository.Approve({dupId})
        Check("a flagged duplicate can't be approved", vdup.Done.Count = 0 AndAlso vdup.Refused.Count = 1)

        ' ---------------------------------------------------------------------------------------------
        Section("3. Edit rules (admin)")
        LogIn(admin)
        msg = ExpectRefused(Sub() ExpenseRepository.UpdateOperating(invId, inputA))
        Check("Edit is refused on an Inventory row", msg IsNot Nothing AndAlso msg.Contains("Inventory System"), msg)
        msg = ExpectRefused(Sub() ExpenseRepository.UpdateOperating(verifiedId, inputA))
        Check("Edit is refused on a verified row", msg IsNot Nothing AndAlso msg.Contains("is approved"), msg)
        Dim same As New OperatingExpenseInput With {
            .ExpenseDate = inputA.ExpenseDate, .ExpenseName = inputA.ExpenseName, .CategoryId = inputA.CategoryId, .Amount = inputA.Amount,
            .PaymentStatus = inputA.PaymentStatus, .MethodId = inputA.MethodId, .ReferenceNo = inputA.ReferenceNo, .Payee = inputA.Payee}
        msg = ExpectRefused(Sub() ExpenseRepository.UpdateOperating(idA, same))
        Check("an edit that changes nothing says ""Nothing was changed.""", msg = "Nothing was changed.", msg)
        Dim receipt2 As String = Path.ChangeExtension(receipt, ".pdf")
        File.WriteAllBytes(receipt2, System.Text.Encoding.ASCII.GetBytes("%PDF-1.4" & vbLf & "%%EOF"))
        same.ExpenseName = "Test electric bill - December"
        same.Amount = 1300D
        same.NewAttachmentPath = receipt2
        ExpenseRepository.UpdateOperating(idA, same)
        Dim relA2 As String = Scalar(Of String)($"SELECT attachment_path FROM expense_transactions WHERE id = {idA}")
        Check("a real edit saves the new values and the new receipt", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM expense_transactions WHERE id = {idA} AND expense_name = 'Test electric bill - December' AND total_amount = 1300") = 1 AndAlso
              relA2 IsNot Nothing AndAlso relA2 <> relA AndAlso relA2.EndsWith(".pdf"))
        Check("the old receipt file is kept", File.Exists(AttachmentService.FullPath(relA)))
        Dim editAudit As String = Scalar(Of String)(
            $"SELECT new_values FROM audit_log WHERE action = 'Edit' AND table_name = 'expense_transactions' AND record_id = {idA} ORDER BY id DESC LIMIT 1")
        Check("the Edit audit row has only the changed fields", editAudit IsNot Nothing AndAlso editAudit.Contains("expense_name") AndAlso
              editAudit.Contains("total_amount") AndAlso Not editAudit.Contains("payment_status"), editAudit)

        ' Flag + delete another new expense (audit rows for Flag Duplicate and Delete).
        Dim added2 As Tuple(Of Integer, String) = ExpenseRepository.AddOperating(New OperatingExpenseInput With {
            .ExpenseDate = Date.Today, .ExpenseName = "Test water bill", .CategoryId = opCat.Id, .Amount = 400D,
            .PaymentStatus = ExpenseRules.StatusUnpaid})
        ExpenseRepository.FlagDuplicate(added2.Item1, "entered twice (test)")
        msg = ExpectRefused(Sub() ExpenseRepository.SoftDelete(added2.Item1, "  "))
        Check("delete needs a reason", msg IsNot Nothing AndAlso msg.Contains("reason"), msg)
        ExpenseRepository.SoftDelete(added2.Item1, "Entered twice (test)")
        ExpenseRepository.SoftDelete(dupId, $"Same purchase as {lastRef} (test)")
        Check("both are soft-deleted (row kept, is_deleted = 1, who / why)", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM expense_transactions WHERE id IN ({added2.Item1}, {dupId}) AND is_deleted = 1 AND deleted_by = {admin.Id} AND delete_reason IS NOT NULL") = 2)
        msg = ExpectRefused(Sub() ExpenseRepository.SoftDelete(verifiedId, "test"))
        Check("a verified expense can't be deleted", msg IsNot Nothing AndAlso msg.Contains("Adjust"), msg)

        ExpenseRepository.Approve({idA})
        msg = ExpectRefused(Sub() ExpenseRepository.UpdateOperating(idA, inputA))
        Check("once verified, the new expense can't be edited", msg IsNot Nothing AndAlso msg.Contains("is approved"), msg)

        ' ---------------------------------------------------------------------------------------------
        Section("4. Adjust creates a Draft journal entry; totals don't move")
        Dim before As PeriodTotals = Dash(DashboardPeriod.Month).Current
        Dim st As ExpenseBookState = ExpenseRepository.GetBookState(verifiedId)
        Const Delta As Decimal = 150D
        Dim drafts0 As Integer = Scalar(Of Integer)("SELECT COUNT(*) FROM journal_entries WHERE status = 'Draft'")
        Dim jeNo As String = ExpenseRepository.CreateAdjustment(New ExpenseAdjustmentInput With {
            .ExpenseId = verifiedId, .AdjustmentType = ExpenseRules.AdjustAmount, .NewAmount = st.BookedAmount + Delta,
            .BalancingAccountId = payable.Id, .EntryDate = Date.Today, .Reason = "Supplier added a late fee (test)"})
        Dim jeId As Integer = Scalar(Of Integer)($"SELECT id FROM journal_entries WHERE entry_no = '{jeNo}'")
        Console.WriteLine($"   {st.TransactionNo}: booked {st.BookedAmount:#,##0.00} → {st.BookedAmount + Delta:#,##0.00} as {jeNo}")
        Check($"{jeNo} is a Draft linked to {st.TransactionNo}", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM journal_entries WHERE id = {jeId} AND status = 'Draft' AND related_expense_id = {verifiedId}") = 1)
        Check("an expense_adjustments row points at it", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM expense_adjustments WHERE expense_transaction_id = {verifiedId} AND journal_entry_id = {jeId} AND new_amount = {st.BookedAmount + Delta}") = 1)
        Dim lines As List(Of JournalLine) = JournalRepository.GetLines(jeId)
        Check("its lines balance and credit Accounts Payable", lines.Count = 2 AndAlso lines.Sum(Function(l) l.Debit) = Delta AndAlso
              lines.Sum(Function(l) l.Credit) = Delta AndAlso lines.Any(Function(l) l.AccountId = payable.Id AndAlso l.Credit = Delta))
        Check("the expense row itself didn't change", Scalar(Of Decimal)($"SELECT total_amount FROM expense_transactions WHERE id = {verifiedId}") = st.TotalAmount)
        Dim draftDash As PeriodTotals = Dash(DashboardPeriod.Month).Current
        Check($"dashboard totals unchanged by the draft ({before.Expenses:#,##0.00})", draftDash.Expenses = before.Expenses AndAlso draftDash.NetIncome = before.NetIncome)
        msg = ExpectRefused(Sub() ExpenseRepository.CreateAdjustment(New ExpenseAdjustmentInput With {
            .ExpenseId = verifiedId, .AdjustmentType = ExpenseRules.AdjustReclassification, .NewCategoryId = opCat2.Id,
            .EntryDate = Date.Today, .Reason = "second"}))
        Check("a second adjustment waits until the draft is posted or voided", msg IsNot Nothing AndAlso msg.Contains("waiting to be posted"), msg)
        Dim drafts As List(Of JournalEntryRow) = JournalRepository.LoadEntries(New JournalFilter With {
            .FromDate = Date.Today.AddYears(-1), .ToExclusive = Date.Today.AddDays(1), .Status = JournalStatusFilter.Draft})
        Check("Journal Entries (Draft) lists it", drafts.Any(Function(j) j.Id = jeId AndAlso j.CanPost))
        Dim attn As DashboardData = Dash(DashboardPeriod.Month)
        Check($"dashboard Draft journal entries = {drafts0 + 1}", attn.Attention.DraftJournalEntries = drafts0 + 1 AndAlso
              attn.Attention.DraftJournalEntries = Scalar(Of Integer)("SELECT COUNT(*) FROM journal_entries WHERE status = 'Draft'"),
              attn.Attention.DraftJournalEntries.ToString())

        ' ---------------------------------------------------------------------------------------------
        Section("5. Post: totals move by the adjustment, everywhere")
        JournalRepository.Post(jeId)
        Check($"{jeNo} is Posted", Scalar(Of String)($"SELECT status FROM journal_entries WHERE id = {jeId}") = "Posted")
        For Each p As DashboardPeriod In [Enum].GetValues(GetType(DashboardPeriod))
            Dim d As DashboardData = Dash(p)
            Dim page As ExpensePageData = ExpensePage(p)
            Check($"{p}: expense page {page.Summary.TotalExpenses:#,##0.00} = strip {page.PeriodTotals(CInt(p)).Amount:#,##0.00} = dashboard {d.Current.Expenses:#,##0.00}",
                  page.Summary.TotalExpenses = d.Current.Expenses AndAlso page.PeriodTotals(CInt(p)).Amount = d.Current.Expenses)
            If p = DashboardPeriod.Month Then
                Check($"Month: expenses +{Delta:#,##0.00} ({before.Expenses:#,##0.00} → {d.Current.Expenses:#,##0.00}), net income -{Delta:#,##0.00}",
                      d.Current.Expenses = before.Expenses + Delta AndAlso d.Current.NetIncome = before.NetIncome - Delta)
                Check("the posted lines show as journal adjustments on the expense page", page.Summary.JournalAdjustments <> 0D,
                      page.Summary.JournalAdjustments.ToString())
            End If
            If p = DashboardPeriod.Year Then
                Check($"Payables {page.Summary.Payables:#,##0.00} = dashboard {d.Attention.PayableBalance:#,##0.00}",
                      page.Summary.Payables = d.Attention.PayableBalance)
            End If
        Next
        Dim bs As ExpenseBookState = ExpenseRepository.GetBookState(verifiedId)
        Check("the expense's book amount includes the adjustment", bs.BookedAmount = st.BookedAmount + Delta AndAlso bs.PostedAdjustments = 1,
              bs.BookedAmount.ToString())

        ' ---------------------------------------------------------------------------------------------
        Section("6. A posted entry can't be edited, posted again or voided")
        Dim trigger As Integer = 0
        Try
            Exec($"UPDATE journal_entries SET description = 'direct edit' WHERE id = {jeId}")
        Catch ex As MySqlException
            trigger = ex.Number
        End Try
        Check("a direct UPDATE is refused by the trigger (error 1644)", trigger = 1644, "error " & trigger)
        msg = ExpectRefused(Sub() JournalRepository.Void(jeId, "test"))
        Check("Void is refused", msg IsNot Nothing AndAlso msg.Contains("reverse it instead"), msg)
        msg = ExpectRefused(Sub() JournalRepository.Post(jeId))
        Check("Post is refused", msg IsNot Nothing AndAlso msg.Contains("already posted"), msg)

        ' ---------------------------------------------------------------------------------------------
        Section("7. Reverse")
        msg = ExpectRefused(Sub() JournalRepository.Reverse(jeId, "  "))
        Check("a reason is required", msg IsNot Nothing AndAlso msg.Contains("reason"), msg)
        Dim revNo As String = JournalRepository.Reverse(jeId, "Late fee was waived (test)")
        Dim revId As Integer = Scalar(Of Integer)($"SELECT id FROM journal_entries WHERE entry_no = '{revNo}'")
        Console.WriteLine($"   {jeNo} reversed by {revNo}")
        Check($"{revNo} is a posted Reversal of {jeNo}", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM journal_entries WHERE id = {revId} AND status = 'Posted' AND entry_type = 'Reversal' AND reverses_entry_id = {jeId}") = 1)
        Dim all As IEnumerable(Of JournalLine) = JournalRepository.GetLines(jeId).Concat(JournalRepository.GetLines(revId))
        Dim net As Boolean = all.GroupBy(Function(l) l.AccountId).All(Function(g) g.Sum(Function(l) l.Debit - l.Credit) = 0D)
        Check("original + reversal lines net to zero per account", net)
        Dim afterRev As PeriodTotals = Dash(DashboardPeriod.Month).Current
        Check($"totals are back to {before.Expenses:#,##0.00} / net {before.NetIncome:#,##0.00}",
              afterRev.Expenses = before.Expenses AndAlso afterRev.NetIncome = before.NetIncome)
        msg = ExpectRefused(Sub() JournalRepository.Reverse(jeId, "again"))
        Check("a second reverse is refused", msg IsNot Nothing AndAlso msg.Contains("already reversed"), msg)
        msg = ExpectRefused(Sub() JournalRepository.Reverse(revId, "reverse the reversal"))
        Check("the reversal itself can't be reversed", msg IsNot Nothing AndAlso msg.Contains("itself a reversal"), msg)

        ' ---------------------------------------------------------------------------------------------
        Dim closedName As String = Scalar(Of String)("SELECT period_name FROM accounting_periods WHERE status = 'Closed' ORDER BY start_date LIMIT 1")
        Dim closedStart As Date = Scalar(Of Date)("SELECT start_date FROM accounting_periods WHERE status = 'Closed' ORDER BY start_date LIMIT 1")
        Section($"8. Closed period ({closedName}) is read-only, with a friendly message")
        Dim closedOp As Integer = Scalar(Of Integer)(
            "SELECT e.id FROM expense_transactions e JOIN accounting_periods ap ON ap.status = 'Closed' " &
            "AND e.expense_date BETWEEN ap.start_date AND ap.end_date WHERE e.source = 'Operating' AND e.is_deleted = 0 ORDER BY e.id LIMIT 1")
        Dim auditBefore As Integer = Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log")
        Dim cv As ExpenseActionResult = ExpenseRepository.Approve({closedOp})
        Check($"Verify on a {closedName} row is refused with the closed-period message", cv.Done.Count = 0 AndAlso cv.Refused.Count = 1 AndAlso
              cv.Refused(0).Contains("closed accounting period") AndAlso cv.Refused(0).Contains(closedName), String.Join(" ", cv.Refused))
        msg = ExpectRefused(Sub() ExpenseRepository.UpdateOperating(closedOp, inputA))
        Check($"UpdateOperating on a {closedName} row is refused", msg IsNot Nothing AndAlso msg.Contains("closed accounting period") AndAlso
              msg.Contains(closedName), msg)
        Dim inClosed As New OperatingExpenseInput With {
            .ExpenseDate = closedStart.AddDays(3), .ExpenseName = "Back-dated bill", .CategoryId = opCat.Id, .Amount = 99D,
            .PaymentStatus = ExpenseRules.StatusUnpaid}
        msg = ExpectRefused(Sub() ExpenseRepository.AddOperating(inClosed))
        Check($"AddOperating dated in {closedName} is refused", msg IsNot Nothing AndAlso msg.Contains("closed accounting period") AndAlso
              msg.Contains(closedName), msg)
        Check("no audit row was written", Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log") = auditBefore)

        Dim thisMonth As String = Scalar(Of String)("SELECT period_name FROM accounting_periods WHERE CURDATE() BETWEEN start_date AND end_date")
        Check("the current month has an accounting period", thisMonth IsNot Nothing)
        Dim je2No As String = ExpenseRepository.CreateAdjustment(New ExpenseAdjustmentInput With {
            .ExpenseId = verifiedId, .AdjustmentType = ExpenseRules.AdjustReclassification, .NewCategoryId = opCat2.Id,
            .EntryDate = Date.Today, .Reason = "Wrong category (test)"})
        Dim je2Id As Integer = Scalar(Of Integer)($"SELECT id FROM journal_entries WHERE entry_no = '{je2No}'")
        Exec($"UPDATE accounting_periods SET status = 'Closed', closed_by = {admin.Id}, closed_at = NOW() WHERE CURDATE() BETWEEN start_date AND end_date")
        Try
            msg = ExpectRefused(Sub() JournalRepository.Post(je2Id))
            Console.WriteLine("   message: " & msg)
            Check($"posting draft {je2No} while {thisMonth} is closed is refused with the friendly message",
                  msg IsNot Nothing AndAlso msg.Contains("closed accounting period") AndAlso msg.Contains(thisMonth) AndAlso msg.Contains("posted"), msg)
            Check($"{je2No} is still a Draft", Scalar(Of String)($"SELECT status FROM journal_entries WHERE id = {je2Id}") = "Draft")
        Finally
            Exec("UPDATE accounting_periods SET reopened_at = GREATEST(NOW(), COALESCE(reopened_at, NOW()) + INTERVAL 1 SECOND), reopened_by = closed_by, reopen_reason = 'test cleanup', status = 'Open', closed_by = NULL, closed_at = NULL WHERE status = 'Closed' AND CURDATE() BETWEEN start_date AND end_date")
        End Try
        JournalRepository.Void(je2Id, "Not needed (test)")
        Check($"after reopening, {je2No} can be voided", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM journal_entries WHERE id = {je2Id} AND status = 'Void' AND void_reason IS NOT NULL") = 1)
        msg = ExpectRefused(Sub() JournalRepository.Post(je2Id))
        Check("a voided entry can't be posted", msg IsNot Nothing AndAlso msg.Contains("voided"), msg)

        ' ---------------------------------------------------------------------------------------------
        Section("9. Audit trail")
        For Each action In {"Add", "Edit", "Delete", "Approve", "Flag Duplicate", "Adjust", "Post", "Reverse", "Void"}
            Dim c As Integer = Scalar(Of Integer)($"SELECT COUNT(*) FROM audit_log WHERE table_name = 'expense_transactions' AND action = '{action}' " &
                                                  $"AND id > {auditStart}")
            Check($"audit_log has {action} rows for expenses ({c})", c > 0)
        Next
        Check("journal_entries has Add / Post / Reverse / Void audit rows", Scalar(Of Integer)(
              $"SELECT COUNT(DISTINCT action) FROM audit_log WHERE table_name = 'journal_entries' AND id > {auditStart} AND action IN ('Add', 'Post', 'Reverse', 'Void')") = 4)
        Dim history As String = String.Join(", ", ExpenseRepository.GetHistory(idA).Select(Function(h) h.Action & "/" & h.Username))
        Console.WriteLine("   history: " & history)
        ' Phase 7.5: the history also lists the bill's payments. The edit changed the amount of a Paid bill, so its
        ' payment was replaced (old one voided, new one recorded); Verify also verified the new payment.
        Const expectedHistory As String = "Add/staff1, Record Payment/staff1, Void/admin, Edit/admin, Record Payment/admin, Approve/admin, Approve/admin"
        Check($"{added.Item2} history: {expectedHistory}", history = expectedHistory, history)

        ' ---------------------------------------------------------------------------------------------
        Section("10. Search and tabs")
        Dim ops As ExpensePageData = ExpenseRepository.LoadPage(New ExpenseFilter With {
            .FromDate = Date.Today.AddYears(-1), .ToExclusive = Date.Today.AddDays(1), .Source = ExpenseSource.Operating}, Options())
        Check("Operating tab has only operating rows", ops.Rows.Count > 0 AndAlso ops.Rows.All(Function(r) r.IsOperating))
        Dim inv As ExpensePageData = ExpenseRepository.LoadPage(New ExpenseFilter With {
            .FromDate = Date.Today.AddYears(-1), .ToExclusive = Date.Today.AddDays(1), .Source = ExpenseSource.Inventory}, Options())
        Check("Inventory tab has only inventory rows", inv.Rows.Count > 0 AndAlso inv.Rows.All(Function(r) Not r.IsOperating))
        Dim found As List(Of ExpenseRow) = ExpenseRepository.LoadRows(New ExpenseFilter With {
            .FromDate = Date.Today.AddYears(-1), .ToExclusive = Date.Today.AddDays(1), .Search = "OR-TEST-1"})
        Check("search by reference finds the new expense", found.Count = 1 AndAlso found(0).Id = idA, found.Count & " rows")
        Dim pct As List(Of ExpenseRow) = ExpenseRepository.LoadRows(New ExpenseFilter With {
            .FromDate = Date.Today.AddYears(-1), .ToExclusive = Date.Today.AddDays(1), .Search = "%"})
        Check("a % in the search is literal", pct.Count = 0, pct.Count & " rows")

        Try
            File.Delete(receipt)
            File.Delete(receipt2)
        Catch
        End Try
    End Sub

#Region "Helpers"

    Private Function Options() As RevenueRepository.PageOptions
        Return New RevenueRepository.PageOptions With {.Method = _method, .Today = Date.Today,
                                                       .FiscalStartMonth = _settings.FiscalYearStartMonth, .FiscalStartDay = _settings.FiscalYearStartDay}
    End Function

    Private Function Dash(p As DashboardPeriod) As DashboardData
        Return DashboardRepository.Load(New DashboardRepository.Options With {
            .Period = p, .Today = Date.Today, .Method = _method,
            .FiscalStartMonth = _settings.FiscalYearStartMonth, .FiscalStartDay = _settings.FiscalYearStartDay, .IncludeAdminItems = True})
    End Function

    Private Function ExpensePage(p As DashboardPeriod) As ExpensePageData
        Dim range As PeriodRange = PeriodRange.For(p, Date.Today, _settings.FiscalYearStartMonth, _settings.FiscalYearStartDay)
        Return ExpenseRepository.LoadPage(New ExpenseFilter With {.FromDate = range.Start, .ToExclusive = range.EndExclusive}, Options())
    End Function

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
        Catch ex As ActionRefusedException
            Return ex.Message
        End Try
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
