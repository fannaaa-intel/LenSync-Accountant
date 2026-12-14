Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Reflection
Imports System.Windows.Forms
Imports LenSyncAccounting
Imports MySql.Data.MySqlClient

' Phase 11 checks (client revision 4) against the TEST database; run.ps1 rebuilds it from schema.sql + seed.sql first.
' 11.1 Approval workflow and permissions (docs/REVISION_4_DECISIONS.md, S2 and S3). Approved = is_verified = 1.
' 11.2 Settings and small removals (items 3, 6, 7, 8, 9, 13, 14, 15, 17).
' Everything goes through the real repositories and screens as admin, staff1 or staff2. Exit code = failures.
Module Phase11Tests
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
        ' There is no Application.Run here: keep the UI thread's context between DoEvents calls, so the screens'
        ' Await continuations come back to this thread as they do in the app.
        WindowsFormsSynchronizationContext.AutoInstall = False
        Threading.SynchronizationContext.SetSynchronizationContext(New WindowsFormsSynchronizationContext())
        Try
            _settings = AuthService.GetSettingsOrDefaults()
            _method = FinancialService.Basis(_settings.AccountingMethod)
            Approval(UserRepository.GetByUsername("admin"), UserRepository.GetByUsername("staff1"), UserRepository.GetByUsername("staff2"))
            SmallRemovals(UserRepository.GetByUsername("admin"), UserRepository.GetByUsername("staff1"))
        Catch ex As Exception
            Fail("unexpected exception", ex.ToString())
        End Try
        Console.WriteLine()
        Console.WriteLine($"{_passed} passed, {_failed} failed")
        Environment.Exit(_failed)
    End Sub

    ''' <summary>Phase 11.2.</summary>
    Private Sub SmallRemovals(admin As User, staff1 As User)
        Section("11.2 Salaries (3)")
        LogIn(admin)
        Check("account 6040 and its category are both called Salaries; nothing is called Salaries and Wages",
              Scalar(Of String)("SELECT CONCAT(a.name, '|', c.name) FROM ledger_accounts a JOIN expense_categories c ON c.account_id = a.id WHERE a.code = '6040'") = "Salaries|Salaries" AndAlso
              Scalar(Of Integer)("SELECT (SELECT COUNT(*) FROM ledger_accounts WHERE name = 'Salaries and Wages') + (SELECT COUNT(*) FROM expense_categories WHERE name = 'Salaries and Wages')") = 0)
        Dim salaries As CategoryRow = CategoryRepository.List(CategoryKind.Expense).First(Function(c) c.Name = "Salaries")
        Check($"the sample salary expenses are in it ({salaries.UsageCount})", salaries.UsageCount > 0 AndAlso
              salaries.UsageCount = Scalar(Of Integer)("SELECT COUNT(*) FROM expense_transactions WHERE is_deleted = 0 AND expense_name LIKE 'Staff salaries%'"))

        Section("11.2 Settings sections (7)")
        Check("Categories and Accounting Periods are sections; Accounting is gone",
              SettingsRules.ParseSection("Categories") = SettingsSection.Categories AndAlso
              SettingsRules.ParseSection("Accounting Periods") = SettingsSection.AccountingPeriods AndAlso
              Not SettingsRules.ParseSection("Accounting").HasValue)
        Dim cats As New ucSettingsCategories()
        WithScreen(cats, Function() Not cats.Loaded,
            Sub()
                Dim rev As ThemedGrid = CType(Member(cats, "dgvRevenue"), ThemedGrid), exp As ThemedGrid = CType(Member(cats, "dgvExpense"), ThemedGrid)
                Check($"Categories lists every one ({rev.Rows.Count} revenue, {exp.Rows.Count} expense), with Add / Edit / Deactivate",
                      rev.Rows.Count = Scalar(Of Integer)("SELECT COUNT(*) FROM revenue_categories") AndAlso exp.Rows.Count = Scalar(Of Integer)("SELECT COUNT(*) FROM expense_categories") AndAlso
                      {"btnAddRevenue", "btnEditRevenue", "btnToggleRevenue", "btnAddExpense", "btnEditExpense", "btnToggleExpense"}.All(Function(n) CType(Member(cats, n), Control).Visible))
            End Sub)
        Dim per As New ucSettingsPeriods()
        WithScreen(per, Function() Not per.Loaded,
            Sub()
                Check($"Accounting Periods lists every one ({per.Periods.Count}), with Add / Close / Reopen",
                      per.Periods.Count > 0 AndAlso per.Periods.Count = Scalar(Of Integer)("SELECT COUNT(*) FROM accounting_periods") AndAlso
                      {"btnAddPeriod", "btnClosePeriod", "btnReopenPeriod"}.All(Function(n) CType(Member(per, n), Control).Visible))
            End Sub)
        Dim gen As New ucSettingsGeneral()
        WithScreen(gen, Function() Not gen.Loaded,
            Sub() Check("General shows the fiscal year start from the database (January 1)",
                        CType(Member(gen, "cboFyMonth"), RoundedDropDown).SelectedIndex = 0 AndAlso CType(Member(gen, "cboFyDay"), RoundedDropDown).SelectedIndex = 0))
        LogIn(staff1)
        Check("staff are still refused: sections, categories, periods and the threshold",
              Not New ucSettingsCategories().IsAllowed AndAlso Not New ucSettingsPeriods().IsAllowed AndAlso
              ExpectRefused(Sub() CategoryRepository.List(CategoryKind.Expense)) IsNot Nothing AndAlso ExpectRefused(Sub() PeriodRepository.Close(2, "")) IsNot Nothing AndAlso
              ExpectRefused(Sub() SettingsRepository.SaveEquipmentThreshold(1D)) IsNot Nothing)

        Section("11.2 System Information refreshes by itself (8, 15)")
        LogIn(admin)
        Dim sv As New ucSettings("System Information", "Test")
        Dim sys As ucSettingsSystem = CType(sv.CurrentPanel, ucSettingsSystem)
        WithScreen(sv, Function() Not sys.Loaded,
            Sub()
                Dim timer As Timer = CType(Member(sys, "tmrRefresh"), Timer)
                Dim loads As Integer = 0
                AddHandler sys.DataLoaded, Sub() loads += 1
                Check("open: the timer runs, once a minute; there is no Refresh button",
                      timer.Enabled AndAlso timer.Interval = 60000 AndAlso Not AllControls(sys).OfType(Of RoundedButton)().Any())
                sv.ShowSection(SettingsSection.General)
                Check("another section: the timer stops", Not timer.Enabled)
                sv.ShowSection(SettingsSection.SystemInfo)
                Check("the check doesn't run on the UI thread (showing the section returns before it is done)", loads = 0 AndAlso timer.Enabled)
                PumpUntil(Function() loads > 0)
                Check("back again: it checked by itself", loads = 1)
                timer.Interval = 200
                PumpUntil(Function() loads > 2)
                Check("a timer tick checks again", loads > 2)
                Dim shown As String = CType(Member(sys, "fields"), Control).AccessibleDescription
                Check("it shows the status, time and last backup, and no fixed details", shown.Contains("Status: Connected") AndAlso shown.Contains("Date / time") AndAlso
                      shown.Contains("Last backup") AndAlso Not shown.Contains(".NET") AndAlso Not shown.Contains("Windows:"), shown)
            End Sub)

        Section("11.2 Auto-logout and Remember me removed (13, 17)")
        Dim app As Assembly = GetType(frmLogin).Assembly
        Check("no IdleWatcher, no AutoLogoutMinutes setting, no AutoLogout kind",
              Not app.GetTypes().Any(Function(x) x.Name = "IdleWatcher") AndAlso GetType(StudioSettings).GetProperty("AutoLogoutMinutes") Is Nothing AndAlso
              Not [Enum].GetNames(GetType(LogoutKind)).Contains("AutoLogout"))
        Check("the database default is 0 and the setting is 0", Scalar(Of Integer)("SELECT auto_logout_minutes FROM studio_settings WHERE id = 1") = 0 AndAlso
              Scalar(Of String)("SELECT column_default FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = 'studio_settings' AND column_name = 'auto_logout_minutes'") = "0")
        Dim history = UserManagementRepository.GetLoginHistory(New LoginHistoryFilter With {.EventType = "Auto Logout", .FromDate = Date.Today.AddDays(-60), .ToExclusive = Date.Today.AddDays(1)})
        Check("old Auto Logout rows are still listed and still allowed in user_sessions", history.Count = 1 AndAlso
              Scalar(Of Integer)("SELECT COUNT(*) FROM user_sessions WHERE end_reason = 'Auto Logout'") = 1 AndAlso
              Not DbRefuses("UPDATE user_sessions SET end_reason = 'Auto Logout' WHERE end_reason = 'Auto Logout'"))
        Dim mySettings As Object = app.GetType("LenSyncAccounting.My.MySettings").GetProperty("Default").GetValue(Nothing)
        Dim saved As PropertyInfo = mySettings.GetType().GetProperty("RememberedUsername")
        saved.SetValue(mySettings, "someone")
        Using login As New frmLogin() With {.StartPosition = FormStartPosition.Manual, .WindowState = FormWindowState.Normal, .Location = New Point(-6000, -6000), .ShowInTaskbar = False}
            login.Show()
            PumpUntil(Function() False, 0.5)
            Check("login: no Remember me switch, the username starts empty and the saved one is cleared",
                  Not AllControls(login).OfType(Of ToggleSwitch)().Any() AndAlso CType(Member(login, "txtUsername"), RoundedTextBox).Text = "" AndAlso
                  CStr(saved.GetValue(mySettings)) = "")
        End Using

        Section("11.2 Camera icon and Security column removed (9, 6)")
        Check("the camera glyph is gone from Icons", GetType(Icons).GetField("Camera") Is Nothing)
        Dim um As New ucUserManagement(Nothing, "Test")
        WithScreen(um, Function() um.Data Is Nothing,
            Sub()
                Check("Users list and its export: no Security column", Not CType(Member(um, "dgvUsers"), ThemedGrid).Columns.Contains("colSecurity") AndAlso
                      Not um.BuildExportTable(ucUserManagement.Tab.Users).Columns.Any(Function(c) c.Header = "Security"))

                Section("11.2 Activity type filter (14)")
                um.CurrentTab = ucUserManagement.Tab.Activity
                PumpUntil(Function() um.AuditRows.Count > 0)
                For Each g In {AuditGroups.Add, AuditGroups.Edit, AuditGroups.Delete, AuditGroups.Other}
                    Dim group As String = g
                    Dim done As Boolean = False
                    Dim h As EventHandler = Sub() done = True
                    AddHandler um.TabLoaded, h
                    um.AuditType = group
                    PumpUntil(Function() done)
                    RemoveHandler um.TabLoaded, h
                    Dim listed As String() = CType(Member(um, "cboAuditAction"), RoundedDropDown).Items
                    Check($"screen: {group} shows only its own rows ({um.AuditRows.Count}) and actions",
                          done AndAlso um.AuditRows.All(Function(a) AuditGroups.GroupOf(a.Action) = group) AndAlso listed.Skip(1).All(Function(a) AuditGroups.GroupOf(a) = group))
                Next
                Check("the export names the type", um.BuildExportTable(ucUserManagement.Tab.Activity).FilterLines.Any(Function(l) l.StartsWith("Type: Other")))
            End Sub)
        Dim count = Function(g As String) UserManagementRepository.SearchAudit(New AuditFilter With {.Group = g, .FromDate = New Date(2000, 1, 1), .Limit = 100000}).Rows
        Dim total As Integer = count(AuditGroups.All).Count
        Dim parts As Integer() = {AuditGroups.Add, AuditGroups.Edit, AuditGroups.Delete, AuditGroups.Other}.Select(Function(g) count(g).Count).ToArray()
        Check($"every row is in exactly one type: {String.Join(" + ", parts)} = {total}", parts.Sum() = total AndAlso total = Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log"))
        Check("Add = Add, Import, Sign Up, Record Payment; Delete = Delete, Delete Backup, Void; an unknown action is Other",
              {"Add", "Import", "Sign Up", "Record Payment"}.All(Function(a) AuditGroups.GroupOf(a) = "Add") AndAlso
              {"Edit", "Adjust", "Change Password", "Reset Password"}.All(Function(a) AuditGroups.GroupOf(a) = "Edit") AndAlso
              {"Delete", "Delete Backup", "Void"}.All(Function(a) AuditGroups.GroupOf(a) = "Delete") AndAlso
              {"Approve", "Reject", "Post", "Something New"}.All(Function(a) AuditGroups.GroupOf(a) = "Other"))
    End Sub

    Private Sub Approval(admin As User, staff1 As User, staff2 As User)
        LogIn(admin)
        Dim opts As ExpenseFormOptions = ExpenseRepository.LoadFormOptions()
        Dim cat As Integer = opts.Categories.First(Function(c) c.Name = "Other Operating Expenses").Id
        Dim cash As Integer = opts.Methods.First(Function(m) m.Name = "Cash").Id
        Dim msg As String

        Section("1. The seeded Rejected expense: the reason reaches staff1")
        Dim seeded As Integer = Scalar(Of Integer)("SELECT id FROM expense_transactions WHERE is_rejected = 1")
        Dim sd As ExpenseDetail = ExpenseRepository.GetDetail(seeded)
        Check($"{sd.TransactionNo} is Rejected, with who, when and why", sd.ReviewText = "Rejected" AndAlso sd.RejectedBy.Length > 0 AndAlso
              sd.RejectedAt.HasValue AndAlso sd.RejectionReason.StartsWith("No receipt"), sd.RejectionReason)
        Dim a1 As AttentionCounts = Dash(staff1.Id).Attention
        Check("staff1's dashboard lists it with the reason", a1.MyRejectedExpenses = 1 AndAlso a1.MyLatestRejection.Contains(sd.TransactionNo) AndAlso
              a1.MyLatestRejection.Contains("No receipt"), a1.MyLatestRejection)
        Check("staff2's dashboard doesn't", Dash(staff2.Id).Attention.MyRejectedExpenses = 0)

        Section("2. Only the administrator approves and rejects")
        LogIn(staff1)
        Dim before As String = Totals()
        Dim e1 As Integer = ExpenseRepository.AddOperating(Expense("P11 ribbon", 500D, cat, cash)).Item1
        Check("an expense staff add starts Pending and changes no total", ExpenseRepository.GetDetail(e1).ReviewText = "Pending" AndAlso Totals() = before)
        Dim pendingRev As Integer = Scalar(Of Integer)("SELECT id FROM revenue_transactions WHERE is_verified = 0 AND is_rejected = 0 AND is_duplicate = 0 AND is_deleted = 0 ORDER BY id DESC LIMIT 1")
        Dim refusals As New List(Of String) From {
            ExpectRefused(Sub() ExpenseRepository.Approve({e1})), ExpectRefused(Sub() ExpenseRepository.Reject({e1}, "x")),
            ExpectRefused(Sub() RevenueRepository.Approve({pendingRev})), ExpectRefused(Sub() RevenueRepository.Reject({pendingRev}, "x")),
            ExpectRefused(Sub() ExpenseRepository.ApprovePayments({1})), ExpectRefused(Sub() ExpenseRepository.RejectPayments({1}, "x"))}
        Check("staff are refused all six (income, expenses, bill payments)", refusals.All(Function(m) m IsNot Nothing AndAlso m.StartsWith("Only the administrator")),
              String.Join(" | ", refusals))
        Check("…and nothing changed", ExpenseRepository.GetDetail(e1).ReviewText = "Pending")
        msg = ExpectRefused(Sub() ExpenseRepository.SoftDelete(e1, "mine"))
        Check("staff can't delete even their own expense", msg IsNot Nothing, msg)

        Section("3. Reject an expense: needs a reason, counts nowhere, isn't 'waiting' any more")
        LogIn(admin)
        msg = ExpectRefused(Sub() ExpenseRepository.Reject({e1}, "  "))
        Check("a reason is required", msg IsNot Nothing AndAlso msg.Contains("reason"), msg)
        Dim waiting As Integer = Dash().Attention.UnverifiedExpenses
        Dim st As FinancialService.StatementOptions = FinancialService.OptionsFor(ReportPeriodType.Monthly, New Date(Date.Today.Year, Date.Today.Month, 1),
                                                                                  New Date(Date.Today.Year, Date.Today.Month, 1).AddMonths(1).AddDays(-1))
        Dim excluded As Integer = FinancialService.BuildIncomeStatement(st).Excluded.Unverified
        Dim periodId As Integer = Scalar(Of Integer)("SELECT id FROM accounting_periods WHERE CURDATE() BETWEEN start_date AND end_date")
        Dim rj As ExpenseActionResult = ExpenseRepository.Reject({e1}, "Wrong amount: the receipt says 450")
        Dim d1 As ExpenseDetail = ExpenseRepository.GetDetail(e1)
        Check("rejected with the reason kept", rj.Done.Count = 1 AndAlso d1.ReviewText = "Rejected" AndAlso d1.RejectionReason.Contains("450"))
        Check("no total moves", Totals() = before)
        Check("it leaves the dashboard's waiting count", Dash().Attention.UnverifiedExpenses = waiting - 1)
        Check("…and the report's left-out count", FinancialService.BuildIncomeStatement(st).Excluded.Unverified = excluded - 1)
        Check("the Rejected filter lists it, the Pending one doesn't",
              Rows(ExpenseReview.Rejected).Any(Function(r) r.Id = e1) AndAlso Not Rows(ExpenseReview.Pending).Any(Function(r) r.Id = e1))
        Check("rejecting it twice is refused", ExpenseRepository.Reject({e1}, "again").Refused.Count = 1)
        msg = ExpectRefused(Sub() ExpenseRepository.RecordPayment(New ExpensePaymentInput With {.ExpenseId = seeded, .PaymentDate = Date.Today, .Amount = 100D, .MethodId = cash}))
        Check("no payment can be recorded on a Rejected bill", msg IsNot Nothing AndAlso msg.Contains("rejected"), msg)
        Check("audit_log has the Reject row with the reason", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM audit_log WHERE action = 'Reject' AND table_name = 'expense_transactions' AND record_id = {e1} AND new_values LIKE '%450%' AND user_id = {admin.Id}") = 1)

        Section("4. Staff edit only their own Pending / Rejected expense; a Rejected one goes back to Pending")
        LogIn(staff2)
        msg = ExpectRefused(Sub() ExpenseRepository.UpdateOperating(e1, Expense("P11 ribbon", 450D, cat, cash)))
        Check("staff2 can't edit staff1's expense", msg = ExpenseRules.NotYourExpense, msg)
        LogIn(staff1)
        ExpenseRepository.UpdateOperating(e1, Expense("P11 ribbon", 450D, cat, cash))
        Dim d2 As ExpenseDetail = ExpenseRepository.GetDetail(e1)
        Check("staff1 corrects it: Pending again, the rejection is cleared", d2.ReviewText = "Pending" AndAlso d2.TotalAmount = 450D AndAlso
              d2.RejectionReason = "" AndAlso Not d2.RejectedAt.HasValue, d2.ReviewText)
        Check("its payment follows the new amount", d2.PendingAmount = 450D AndAlso d2.OpenAmount = 0D)
        Dim edit As String = Scalar(Of String)($"SELECT CONCAT(old_values, ' => ', new_values) FROM audit_log WHERE action = 'Edit' AND table_name = 'expense_transactions' AND record_id = {e1} ORDER BY id DESC LIMIT 1")
        Check("the Edit audit row says Rejected → Pending and keeps the old reason", edit.Contains("Rejected") AndAlso edit.Contains("Pending") AndAlso edit.Contains("receipt says 450"), edit)
        ExpenseRepository.UpdateOperating(e1, Expense("P11 ribbon, red", 450D, cat, cash))
        Check("staff1 can edit it while it is Pending too", ExpenseRepository.GetDetail(e1).ExpenseName = "P11 ribbon, red")
        msg = ExpectRefused(Sub() ExpenseRepository.UpdateOperating(Scalar(Of Integer)("SELECT id FROM expense_transactions WHERE source = 'Inventory' AND is_verified = 0 LIMIT 1"),
                                                                    Expense("x", 1D, cat, Nothing)))
        Check("staff can't edit an import", msg IsNot Nothing, msg)
        LogIn(admin)
        Dim ap As ExpenseActionResult = ExpenseRepository.Approve({e1})
        Check("the administrator approves it: now it counts (year's expenses +450.00)", ap.Done.Count = 1 AndAlso
              Dash().Current.Expenses = Decimal.Parse(before.Split("|"c)(1), Globalization.CultureInfo.InvariantCulture) + 450D)
        Check("an Approved expense can't be rejected", ExpenseRepository.Reject({e1}, "late").Refused.Count = 1)
        LogIn(staff1)
        msg = ExpectRefused(Sub() ExpenseRepository.UpdateOperating(e1, Expense("P11 ribbon", 1D, cat, cash)))
        Check("staff1 can't edit it once Approved", msg IsNot Nothing AndAlso msg.Contains("approved"), msg)

        Section("5. Duplicate flags: staff only on Pending records")
        msg = ExpectRefused(Sub() ExpenseRepository.FlagDuplicate(e1, "staff tries"))
        Check("staff can't flag an Approved expense", msg IsNot Nothing AndAlso msg.Contains("approved"), msg)
        msg = ExpectRefused(Sub() ExpenseRepository.FlagDuplicate(seeded, "staff tries"))
        Check("…or a Rejected one", msg IsNot Nothing AndAlso msg.Contains("rejected"), msg)
        Dim e2 As Integer = ExpenseRepository.AddOperating(Expense("P11 tape", 60D, cat, Nothing)).Item1
        ExpenseRepository.FlagDuplicate(e2, "typed twice")
        msg = ExpectRefused(Sub() ExpenseRepository.UpdateOperating(e2, Expense("P11 tape", 61D, cat, Nothing)))
        Check("staff flag a Pending one; while flagged they can't edit it", msg = ExpenseRules.DuplicateNotEditable, msg)
        ExpenseRepository.UnflagDuplicate(e2)
        Check("staff unflag it: Pending again", ExpenseRepository.GetDetail(e2).ReviewText = "Pending")
        LogIn(admin)
        ExpenseRepository.Reject({e2}, "Not a studio expense")
        Check("the administrator can approve a Rejected record directly", ExpenseRepository.Approve({e2}).Done.Count = 1 AndAlso ExpenseRepository.GetDetail(e2).ReviewText = "Approved")

        Section("6. Income: a rejected payment no longer lowers what the customer owes")
        Exec("INSERT INTO billing_payments (source_ref, invoice_no, invoice_date, customer_name, service_name, invoice_total, amount_paid, balance_after, payment_date, " &
             "payment_method, payment_status, recorded_at) VALUES " &
             "('BP-T1101', 'INV-T11', CURDATE(), 'Phase 11 Client', 'Portrait Photography', 5000, 2000, 3000, CURDATE(), 'Cash', 'Partially Paid', NOW()), " &
             "('BP-T1102', 'INV-T11', CURDATE(), 'Phase 11 Client', 'Portrait Photography', 5000, 1000, 2000, CURDATE(), 'Cash', 'Partially Paid', NOW())")
        IntegrationService.RefreshFromBilling()
        Dim r1 As Integer = Scalar(Of Integer)("SELECT id FROM revenue_transactions WHERE source_ref = 'BP-T1101'")
        Dim r2 As Integer = Scalar(Of Integer)("SELECT id FROM revenue_transactions WHERE source_ref = 'BP-T1102'")
        RevenueRepository.Approve({r1})
        Dim revenueBefore As Decimal = Dash().Current.Revenue
        Check("two payments on one invoice: 2,000.00 left to collect", r1 > 0 AndAlso r2 > 0 AndAlso Balance("INV-T11") = 2000D, Balance("INV-T11").ToString())
        RevenueRepository.Reject({r2}, "No such payment in the OR booklet")
        Check("one rejected: 3,000.00 left to collect; revenue doesn't move", Balance("INV-T11") = 3000D AndAlso Dash().Current.Revenue = revenueBefore, Balance("INV-T11").ToString())
        Dim rd As RevenueDetail = RevenueRepository.GetDetail(r2)
        Check("the record shows Rejected with the reason", rd.ReviewText = "Rejected" AndAlso rd.RejectionReason.Contains("OR booklet") AndAlso rd.RejectedBy.Length > 0)
        IntegrationService.RefreshFromBilling()
        Check("refreshing again doesn't import it a second time", Scalar(Of Integer)("SELECT COUNT(*) FROM revenue_transactions WHERE source_ref = 'BP-T1102'") = 1)
        RevenueRepository.Approve({r2})
        Check("approved after all: 2,000.00 left, revenue +1,000.00", Balance("INV-T11") = 2000D AndAlso Dash().Current.Revenue = revenueBefore + 1000D)
        Check("history: Import, Reject, Approve", String.Join(", ", RevenueRepository.GetHistory(r2).Select(Function(h) h.Action)) = "Import, Reject, Approve",
              String.Join(", ", RevenueRepository.GetHistory(r2).Select(Function(h) h.Action)))

        Section("7. Bill payments: rejected is final, and frees the bill's balance for the right payment")
        Dim bill As Integer = ExpenseRepository.AddOperating(Expense("P11 printer repair", 1000D, cat, Nothing)).Item1
        ExpenseRepository.Approve({bill})
        Dim owed As Decimal = Dash().Attention.PayableBalance
        LogIn(staff1)
        Dim payNo As String = ExpenseRepository.RecordPayment(New ExpensePaymentInput With {.ExpenseId = bill, .PaymentDate = Date.Today, .Amount = 1000D, .MethodId = cash})
        Dim payId As Integer = Scalar(Of Integer)($"SELECT id FROM expense_payments WHERE payment_no = '{payNo}'")
        LogIn(admin)
        Check($"{payNo} waits for approval: payables don't move", ExpenseRepository.GetDetail(bill).OpenAmount = 0D AndAlso Dash().Attention.PayableBalance = owed)
        ExpenseRepository.RejectPayments({payId}, "Receipt says 800")
        Dim bd As ExpenseDetail = ExpenseRepository.GetDetail(bill)
        Check("rejected: 1,000.00 can be recorded again, payables unchanged", bd.OpenAmount = 1000D AndAlso bd.PendingAmount = 0D AndAlso bd.Balance = 1000D AndAlso Dash().Attention.PayableBalance = owed)
        Dim a2 As AttentionCounts = Dash(staff1.Id).Attention
        Check("staff1's dashboard shows the rejected payment and why", a2.MyRejectedPayments = 1 AndAlso a2.MyLatestRejection.Contains(payNo) AndAlso a2.MyLatestRejection.Contains("800"), a2.MyLatestRejection)
        Check("approving a rejected payment is refused", ExpenseRepository.ApprovePayments({payId}).Refused.Count = 1)
        Check("…by the database too", DbRefuses($"UPDATE expense_payments SET is_rejected = 0, is_verified = 1, verified_at = NOW() WHERE id = {payId}"))
        LogIn(staff1)
        Dim pay2 As String = ExpenseRepository.RecordPayment(New ExpensePaymentInput With {.ExpenseId = bill, .PaymentDate = Date.Today, .Amount = 800D, .MethodId = cash})
        Check("recording the right payment clears the dashboard row", Dash(staff1.Id).Attention.MyRejectedPayments = 0)
        LogIn(admin)
        ExpenseRepository.ApprovePayments({Scalar(Of Integer)($"SELECT id FROM expense_payments WHERE payment_no = '{pay2}'")})
        Check("approved: 200.00 still owed", ExpenseRepository.GetDetail(bill).Balance = 200D)
        Dim e3 As Integer = ExpenseRepository.AddOperating(Expense("P11 glue", 90D, cat, cash)).Item1
        Dim initial As Integer = Scalar(Of Integer)($"SELECT id FROM expense_payments WHERE expense_transaction_id = {e3}")
        Check("the payment that came with a Pending bill is decided with the bill", ExpenseRepository.RejectPayments({initial}, "x").Refused.Count = 1)

        Section("8. Closed months and the database's own rules")
        Dim closedRev As Integer = Scalar(Of Integer)("SELECT r.id FROM revenue_transactions r WHERE fn_period_is_closed(r.payment_date) LIMIT 1")
        Dim cr As RevenueActionResult = RevenueRepository.Reject({closedRev}, "closed")
        Check("a record in a closed month can't be rejected", cr.Refused.Count = 1 AndAlso cr.Refused(0).Contains("closed accounting period"), String.Join(" ", cr.Refused))
        Check("the database refuses Rejected without a reason", DbRefuses($"UPDATE expense_transactions SET is_rejected = 1, rejected_by = 1, rejected_at = NOW() WHERE id = {e3}"))
        Check("…and Approved and Rejected at once", DbRefuses($"UPDATE expense_transactions SET is_rejected = 1, rejected_by = 1, rejected_at = NOW(), rejection_reason = 'x' WHERE id = {e1}"))
        ExpenseRepository.Reject({e3}, "Checking the close list")
        Check("the period close check counts Pending only", PeriodRepository.GetCloseCheck(periodId).UnverifiedExpenses = Scalar(Of Integer)(
              "SELECT COUNT(*) FROM expense_transactions e JOIN accounting_periods p ON CURDATE() BETWEEN p.start_date AND p.end_date " &
              "WHERE e.is_deleted = 0 AND e.is_verified = 0 AND e.is_rejected = 0 AND e.expense_date BETWEEN p.start_date AND p.end_date"))

        Section("9. Screens: staff don't see Approve / Reject; the filters have the three statuses")
        For Each u In {admin, staff1}
            LogIn(u)
            Dim isAdmin As Boolean = u.IsAdmin
            Dim inc As New ucRevenue(Nothing, "T")
            WithScreen(inc, Function() inc.IsLoading,
                Sub() Check($"Income as {u.Username}: Approve and Reject {If(isAdmin, "shown", "hidden")}",
                            CType(Member(inc, "btnApprove"), Control).Visible = isAdmin AndAlso CType(Member(inc, "btnReject"), Control).Visible = isAdmin))
            Dim ex As New ucExpenses(Nothing, "T")
            WithScreen(ex, Function() ex.IsLoading,
                Sub() Check($"Expenses as {u.Username}: Approve and Reject {If(isAdmin, "shown", "hidden")}",
                            CType(Member(ex, "btnApprove"), Control).Visible = isAdmin AndAlso CType(Member(ex, "btnReject"), Control).Visible = isAdmin))
            Dim dlg As New frmExpenseDetails(bill)
            Dim loaded As Boolean = False
            AddHandler dlg.DataLoaded, Sub(s, e) loaded = True
            dlg.StartPosition = FormStartPosition.Manual
            dlg.Location = New Point(-6000, -6000)
            dlg.Show()
            CType(Member(dlg, "swTabs"), SegmentedSwitch).SelectedIndex = CInt(ExpenseDetailsTab.Payments)
            Dim until As DateTime = DateTime.Now.AddSeconds(10)
            Do While Not loaded AndAlso DateTime.Now < until
                Application.DoEvents()
            Loop
            Check($"Payments tab as {u.Username}: Approve, Reject and Void {If(isAdmin, "shown", "hidden")}",
                  {"btnApprovePay", "btnRejectPay", "btnVoidPay"}.All(Function(n) CType(Member(dlg, n), Control).Visible = isAdmin))
            dlg.Dispose()
        Next
        For Each t In {GetType(ucRevenue), GetType(ucExpenses)}
            Dim names As String() = CType(t.GetField("ReviewNames", BindingFlags.Static Or BindingFlags.NonPublic).GetValue(Nothing), String())
            Check($"{t.Name} Review filter: {String.Join(", ", names)}", names.Contains("Pending") AndAlso names.Contains("Approved") AndAlso names.Contains("Rejected") AndAlso
                  names(CInt(RevenueReview.Rejected)) = "Rejected" AndAlso names(CInt(ExpenseReview.Duplicates)) = "Duplicates")
        Next
    End Sub

    Private Function Rows(review As ExpenseReview) As List(Of ExpenseRow)
        Return ExpenseRepository.LoadRows(New ExpenseFilter With {.FromDate = Date.Today.AddYears(-1), .ToExclusive = Date.Today.AddDays(1), .Review = review})
    End Function

#Region "Helpers"

    Private Function Options() As RevenueRepository.PageOptions
        Return New RevenueRepository.PageOptions With {.Method = _method, .Today = Date.Today,
                                                       .FiscalStartMonth = _settings.FiscalYearStartMonth, .FiscalStartDay = _settings.FiscalYearStartDay}
    End Function

    Private Function Dash(Optional userId As Integer? = Nothing) As DashboardData
        Return DashboardRepository.Load(New DashboardRepository.Options With {
            .Period = DashboardPeriod.Year, .Today = Date.Today, .Method = _method, .FiscalStartMonth = _settings.FiscalYearStartMonth,
            .FiscalStartDay = _settings.FiscalYearStartDay, .IncludeAdminItems = Session.IsAdmin, .UserId = userId})
    End Function

    ''' <summary>What must not move when something is Pending or Rejected: the year's totals, receivables and payables.</summary>
    Private Function Totals() As String
        Dim d As DashboardData = Dash()
        Return String.Format(Globalization.CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}", d.Current.Revenue, d.Current.Expenses,
                             d.Attention.ReceivableBalance, d.Attention.PayableBalance)
    End Function

    Private Function Balance(invoiceNo As String) As Decimal
        Return Scalar(Of Decimal)($"SELECT COALESCE(MAX(balance), -1) FROM v_invoice_balances WHERE invoice_no = '{invoiceNo}'")
    End Function

    Private Function DbRefuses(sql As String) As Boolean
        Try
            Exec(sql)
            Return False
        Catch ex As MySqlException
            Return True
        End Try
    End Function

    Private Function Member(o As Object, name As String) As Object
        Return o.GetType().GetField(name, BindingFlags.Instance Or BindingFlags.NonPublic).GetValue(o)
    End Function

    Private Function AllControls(root As Control) As IEnumerable(Of Control)
        Return root.Controls.Cast(Of Control)().SelectMany(Function(c) {c}.Concat(AllControls(c)))
    End Function

    Private Sub PumpUntil(ready As Func(Of Boolean), Optional seconds As Double = 10)
        Dim until As DateTime = DateTime.Now.AddSeconds(seconds)
        Do
            Application.DoEvents()
            Threading.Thread.Sleep(10)
        Loop While Not ready() AndAlso DateTime.Now < until
    End Sub

    ''' <summary>Runs a screen off-screen until it has loaded, then looks at it.</summary>
    Private Sub WithScreen(c As Control, loading As Func(Of Boolean), look As Action)
        Using f As New Form With {.StartPosition = FormStartPosition.Manual, .Location = New Point(-6000, -6000), .Size = New Size(1366, 768),
                                  .ShowInTaskbar = False, .FormBorderStyle = FormBorderStyle.None}
            c.Dock = DockStyle.Fill
            f.Controls.Add(c)
            f.Show()
            Dim until As DateTime = DateTime.Now.AddSeconds(10)
            Do
                Application.DoEvents()
                Threading.Thread.Sleep(20)
            Loop While loading() AndAlso DateTime.Now < until
            look()
        End Using
    End Sub

    Private Function Expense(name As String, amount As Decimal, catId As Integer, methodId As Integer?, Optional ref As String = "") As OperatingExpenseInput
        Return New OperatingExpenseInput With {.ExpenseDate = Date.Today, .ExpenseName = name, .CategoryId = catId, .Amount = amount,
            .PaymentStatus = If(methodId.HasValue, ExpenseRules.StatusPaid, ExpenseRules.StatusUnpaid), .MethodId = methodId, .ReferenceNo = ref}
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
