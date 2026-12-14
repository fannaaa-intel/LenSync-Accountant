Imports System.Collections.Generic
Imports System.Linq
Imports System.Reflection
Imports System.Text
Imports System.Threading
Imports LenSyncAccounting
Imports MySql.Data.MySqlClient

' Phase 7.5 checks (payments against bills, fixed assets and depreciation) against the TEST database (run.ps1
' rebuilds it from schema.sql + seed.sql first). Amounts are compared with totals worked out here with independent
' SQL written from docs/REPORT_RULES.md, and every action goes through the real repositories. Staff are refused
' where the rules say so; the database triggers are tried directly too. Exit code = failures.
Module Phase75Tests
    Private _passed As Integer
    Private _failed As Integer
    Private _settings As StudioSettings
    Private _admin As User

    Sub Main()
        Console.OutputEncoding = Encoding.UTF8
        Console.WriteLine("database: " & Db.DatabaseName)
        If Not Db.DatabaseName.EndsWith("_test", StringComparison.OrdinalIgnoreCase) Then
            Console.Error.WriteLine("Refusing to run: these tests change data. Point the config at a *_test database.")
            Environment.Exit(99)
        End If
        Dim watchdog As New Thread(Sub()
                                       Thread.Sleep(TimeSpan.FromMinutes(4))
                                       Console.WriteLine("FAILED: Phase 7.5 tests timed out after 4 minutes")
                                       Console.Out.Flush()
                                       Environment.Exit(98)
                                   End Sub) With {.IsBackground = True}
        watchdog.Start()
        Try
            _settings = AuthService.GetSettingsOrDefaults()
            RunAll(UserRepository.GetByUsername("admin"), UserRepository.GetByUsername("staff1"))
        Catch ex As Exception
            Fail("unexpected exception", ex.ToString())
        End Try
        Console.WriteLine()
        Console.WriteLine($"{_passed} passed, {_failed} failed")
        Environment.Exit(_failed)
    End Sub

    Private Sub RunAll(admin As User, staff As User)
        _admin = admin
        Dim today As Date = Date.Today
        Dim thisMonth As Date = FixedAssetRules.MonthStart(today)
        Dim lastMonth As Date = thisMonth.AddMonths(-1)
        Dim twoAgo As Date = thisMonth.AddMonths(-2)
        Dim closedMonth As Date = Scalar(Of Date)("SELECT MIN(start_date) FROM accounting_periods WHERE status = 'Closed'")
        Console.WriteLine($"   today {today:yyyy-MM-dd}; last month {lastMonth:yyyy-MM}; closed period starts {closedMonth:yyyy-MM-dd}")
        Dim cash As Integer = Scalar(Of Integer)("SELECT id FROM payment_methods WHERE name = 'Cash'")
        Dim gcash As Integer = Scalar(Of Integer)("SELECT id FROM payment_methods WHERE name = 'GCash'")
        Dim payable As Integer = Scalar(Of Integer)("SELECT id FROM ledger_accounts WHERE code = '2000'")

        ' ---------------------------------------------------------------------------------------------
        Section("1. Rules without the database: status, default adjustment date, straight-line arithmetic")
        Check("StatusFor: 0 of 100 = Unpaid, 40 = Partially Paid, 100 = Paid",
              ExpenseRules.StatusFor(100D, 0D) = "Unpaid" AndAlso ExpenseRules.StatusFor(100D, 40D) = "Partially Paid" AndAlso ExpenseRules.StatusFor(100D, 100D) = "Paid")
        Dim exp As New Date(2026, 11, 12), tdy As New Date(2026, 12, 8)
        Check("default adjustment date: the expense date when its period is open",
              ExpenseRules.DefaultAdjustmentDate(exp, False, tdy) = exp)
        Check("default adjustment date: today when the expense's period is closed",
              ExpenseRules.DefaultAdjustmentDate(exp, True, tdy) = tdy)
        Check("default adjustment date: today when the expense is dated after today",
              ExpenseRules.DefaultAdjustmentDate(New Date(2026, 12, 20), False, tdy) = tdy)
        Dim st0 As New Date(2026, 10, 1)
        Check("60,000 over 36 months: month 1 = 1,666.67, month 2 = 3,333.33 to date",
              FixedAssetRules.ScheduledToDate(68000D, 8000D, 36, st0, st0) = 1666.67D AndAlso
              FixedAssetRules.ScheduledToDate(68000D, 8000D, 36, st0, st0.AddMonths(1)) = 3333.33D)
        Check("never past cost − salvage (month 36 and month 40 = 60,000.00); nothing before the start",
              FixedAssetRules.ScheduledToDate(68000D, 8000D, 36, st0, st0.AddMonths(35)) = 60000D AndAlso
              FixedAssetRules.ScheduledToDate(68000D, 8000D, 36, st0, st0.AddMonths(39)) = 60000D AndAlso
              FixedAssetRules.ScheduledToDate(68000D, 8000D, 36, st0, st0.AddMonths(-1)) = 0D)
        Dim cam As New FixedAssetRow With {.Id = 1, .AssetNo = "FA-T", .Cost = 68000D, .SalvageValue = 8000D, .UsefulLifeMonths = 36,
                                           .DepreciationStart = st0, .Status = FixedAssetRules.StatusActive}
        Dim sched As List(Of DepreciationScheduleLine) = FixedAssetRepository.BuildSchedule(cam, New List(Of Tuple(Of Date, Integer, String, String)))
        Check("the schedule has 36 months adding up to 60,000.00 and ends at the salvage value",
              sched.Count = 36 AndAlso sched.Sum(Function(l) l.Scheduled) = 60000D AndAlso sched.Last().BookValueAfter = 8000D)
        Dim catchUp As DepreciationPlanLine = FixedAssetRepository.PlanLine(cam, 0D, Nothing, st0.AddMonths(2))
        Check("three months never run are caught up in one line (5,000.00, 3 months)",
              catchUp IsNot Nothing AndAlso catchUp.Amount = 5000D AndAlso catchUp.MonthsCovered = 3)
        Check("a line never goes past cost − salvage (59,999 done → 1.00 left; 60,000 done → nothing)",
              FixedAssetRepository.PlanLine(cam, 59999D, st0.AddMonths(30), st0.AddMonths(40)).Amount = 1D AndAlso
              FixedAssetRepository.PlanLine(cam, 60000D, st0.AddMonths(35), st0.AddMonths(40)) Is Nothing)

        ' ---------------------------------------------------------------------------------------------
        Section("2. Seed: partial payment, a bill paid in two payments, the capitalised camera")
        LogIn(admin)
        Dim elecId As Integer = Scalar(Of Integer)(
            "SELECT id FROM expense_transactions WHERE supplier_name = 'Electric cooperative' " &
            $"AND expense_date >= '{lastMonth:yyyy-MM-dd}' AND expense_date < '{thisMonth:yyyy-MM-dd}'")
        Dim elec As ExpenseDetail = ExpenseRepository.GetDetail(elecId)
        Dim elecPaid As Decimal = PaidSql(elecId)
        Console.WriteLine($"   {elec.TransactionNo}: total {elec.TotalAmount:#,##0.00}, paid {elec.AmountPaid:#,##0.00}, balance {elec.Balance:#,##0.00}, {elec.PaymentStatus}")
        Check($"{elec.TransactionNo} (Electric cooperative) is Partially Paid; paid = its verified payments ({elecPaid:#,##0.00}), balance = total − paid",
              elec.PaymentStatus = "Partially Paid" AndAlso elec.AmountPaid = elecPaid AndAlso elecPaid > 0D AndAlso elec.Balance = elec.TotalAmount - elecPaid)
        Dim led As Dictionary(Of String, Object) = Row1(
            "SELECT e.id, e.total_amount, COUNT(p.id) AS n, SUM(p.amount) AS paid, SUM(p.is_initial) AS initial FROM expense_transactions e " &
            "JOIN expense_payments p ON p.expense_transaction_id = e.id AND p.is_voided = 0 AND p.is_verified = 1 " &
            "WHERE e.is_verified = 1 GROUP BY e.id, e.total_amount HAVING COUNT(p.id) >= 2 AND SUM(p.amount) = e.total_amount ORDER BY e.id LIMIT 1")
        Check("a bill is fully paid by two verified payments (the first from Inventory, the second recorded here)",
              led IsNot Nothing AndAlso CInt(led("n")) = 2 AndAlso CInt(led("initial")) = 1 AndAlso
              ExpenseRepository.GetDetail(CInt(led("id"))).PaymentStatus = "Paid")
        Dim camRow As FixedAssetRow = FixedAssetRepository.LoadPage(today).Assets.First(Function(a) a.AssetNo = "FA-000001")
        Check($"FA-000001 (camera): accumulated 3,333.33 from two posted runs, book value 64,666.67 ({camRow.Accumulated:#,##0.00} / {camRow.BookValue:#,##0.00})",
              camRow.Accumulated = 3333.33D AndAlso camRow.BookValue = 64666.67D AndAlso camRow.LastPostedMonth = lastMonth)
        Check("depreciation is up to date through last month (nothing due)", DueThrough(lastMonth) = 0D)
        Check("the camera's expense is not an expense on either basis", Scalar(Of Integer)(
              "SELECT COUNT(*) FROM (" & ReportRules.ExpenseFactsSql(AccountingMethod.Accrual).Replace("@from", "'2000-01-01'").Replace("@to", "'2100-01-01'") &
              $") f WHERE f.source_id = {camRow.ExpenseId.Value}") = 0 AndAlso Scalar(Of Integer)(
              "SELECT COUNT(*) FROM (" & ReportRules.ExpenseFactsSql(AccountingMethod.Cash).Replace("@from", "'2000-01-01'").Replace("@to", "'2100-01-01'") &
              $") f WHERE f.source_id = {camRow.ExpenseId.Value}") = 0)
        Check("payables = independent SQL over verified bills and verified payments", PayablesView() = PayablesSql(), $"{PayablesView()} vs {PayablesSql()}")

        ' ---------------------------------------------------------------------------------------------
        Section("3. Record payment (staff): checks, unverified until verified, then it counts")
        LogIn(staff)
        Dim open As Decimal = elec.OpenAmount
        Dim msg As String = ExpectRefused(Sub() ExpenseRepository.RecordPayment(Pay(elecId, today, open + 0.01D, cash)))
        Check("more than the open amount is refused", msg IsNot Nothing AndAlso msg.Contains("left to pay"), msg)
        msg = ExpectRefused(Sub() ExpenseRepository.RecordPayment(Pay(elecId, elec.ExpenseDate.AddDays(-1), 100D, cash)))
        Check("a payment dated before the bill is refused", msg IsNot Nothing AndAlso msg.Contains("before the bill"), msg)
        msg = ExpectRefused(Sub() ExpenseRepository.RecordPayment(Pay(elecId, today.AddDays(1), 100D, cash)))
        Check("a payment dated in the future is refused", msg IsNot Nothing AndAlso msg.Contains("future"), msg)
        msg = ExpectRefused(Sub() ExpenseRepository.RecordPayment(Pay(elecId, today, 100D, Nothing)))
        Check("the payment method is required", msg IsNot Nothing AndAlso msg.Contains("payment method"), msg)
        msg = ExpectRefused(Sub() ExpenseRepository.RecordPayment(Pay(elecId, today, 100D, gcash)))
        Check("GCash needs a reference no.", msg IsNot Nothing AndAlso msg.Contains("reference"), msg)
        msg = ExpectRefused(Sub() ExpenseRepository.RecordPayment(Pay(elecId, today, 0D, cash)))
        Check("a zero amount is refused", msg IsNot Nothing, msg)

        Dim payablesBefore As Decimal = PayablesView()
        Dim cashBefore As Decimal = Statement(thisMonth).OperatingExpenses
        Dim payNo As String = ExpenseRepository.RecordPayment(Pay(elecId, today, 1000D, cash, "OR-T-1"))
        Dim payId As Integer = Scalar(Of Integer)($"SELECT id FROM expense_payments WHERE payment_no = '{payNo}'")
        Dim afterRecord As ExpenseDetail = ExpenseRepository.GetDetail(elecId)
        Check($"staff recorded {payNo}: unverified, so paid and balance don't change, 1,000.00 waits as 'to verify'",
              afterRecord.AmountPaid = elec.AmountPaid AndAlso afterRecord.Balance = elec.Balance AndAlso afterRecord.PendingAmount = 1000D AndAlso
              Scalar(Of Integer)($"SELECT is_verified FROM expense_payments WHERE id = {payId}") = 0)
        LogIn(admin)
        Check("…payables and this month's expenses don't change yet", PayablesView() = payablesBefore AndAlso Statement(thisMonth).OperatingExpenses = cashBefore)
        Check("…the dashboard counts it as a payment to verify", Dash().Attention.UnverifiedPayments >= 1)
        LogIn(staff)
        msg = ExpectRefused(Sub() ExpenseRepository.ApprovePayments({payId}))
        Check("staff can't approve a payment", msg IsNot Nothing AndAlso msg.Contains("administrator"), msg)
        LogIn(admin)
        Dim vr As ExpenseActionResult = ExpenseRepository.ApprovePayments({payId})
        Check("the administrator approves it", vr.Done.Count = 1, String.Join(" ", vr.Refused))
        LogIn(admin)
        Dim afterVerify As ExpenseDetail = ExpenseRepository.GetDetail(elecId)
        Dim stNow As IncomeStatement = Statement(thisMonth)
        Check("verified: paid +1,000.00, balance −1,000.00, payables −1,000.00",
              afterVerify.AmountPaid = elec.AmountPaid + 1000D AndAlso afterVerify.Balance = elec.Balance - 1000D AndAlso PayablesView() = payablesBefore - 1000D)
        Check("…cash basis: this month's Operating Expenses +1,000.00 (dated by the payment, not the bill)",
              stNow.OperatingExpenses = cashBefore + 1000D, $"{cashBefore:#,##0.00} → {stNow.OperatingExpenses:#,##0.00}")
        Check("…the dashboard's Expenses for this month = the report", Dash().Current.Expenses = stNow.CostOfServices + stNow.OperatingExpenses)
        Check("…payables still = independent SQL", PayablesView() = PayablesSql())
        Check("verifying it again is refused", ExpenseRepository.ApprovePayments({payId}).Refused.Count = 1)

        LogIn(staff)
        msg = ExpectRefused(Sub() ExpenseRepository.VoidPayment(payId, "staff tries"))
        Check("staff can't void a payment", msg IsNot Nothing AndAlso msg.Contains("administrator"), msg)
        LogIn(admin)
        msg = ExpectRefused(Sub() ExpenseRepository.VoidPayment(payId, "  "))
        Check("voiding needs a reason", msg IsNot Nothing AndAlso msg.Contains("reason"), msg)
        ExpenseRepository.VoidPayment(payId, "Phase 7.5 test: recorded on the wrong bill")
        Dim afterVoid As ExpenseDetail = ExpenseRepository.GetDetail(elecId)
        Check("voided: paid and balance are back, the row is kept with who / why",
              afterVoid.AmountPaid = elec.AmountPaid AndAlso afterVoid.Balance = elec.Balance AndAlso Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM expense_payments WHERE id = {payId} AND is_voided = 1 AND voided_by IS NOT NULL AND void_reason LIKE 'Phase 7.5%'") = 1)
        Check("…this month's expenses are back too", Statement(thisMonth).OperatingExpenses = cashBefore)
        Check("the database refuses deleting a payment", DbRefuses($"DELETE FROM expense_payments WHERE id = {payId}"))
        Check("the database refuses changing a payment's amount",
              DbRefuses($"UPDATE expense_payments SET amount = amount + 1 WHERE id = (SELECT MIN(id) FROM (SELECT id FROM expense_payments WHERE is_voided = 0) x)"))
        Check("the database refuses an overpayment inserted directly", DbRefuses(
              "INSERT INTO expense_payments (payment_no, expense_transaction_id, payment_date, amount, source) " &
              $"VALUES ('PAY-T-OVER', {elecId}, CURDATE(), {(afterVoid.OpenAmount + 1D).ToString(Globalization.CultureInfo.InvariantCulture)}, 'LenSync')"))
        Check("audit_log has Record Payment, Verify and Void rows for the payment", Scalar(Of Integer)(
              $"SELECT COUNT(DISTINCT action) FROM audit_log WHERE table_name = 'expense_payments' AND record_id = {payId} " &
              "AND action IN ('Record Payment', 'Approve', 'Void')") = 3)
        Check("…and they show in the bill's history", ExpenseRepository.GetHistory(elecId).Any(Function(h) h.Description.Contains(payNo)))

        ' Closed periods: close last month for a moment.
        Dim ledLater As Dictionary(Of String, Object) = Row1(
            $"SELECT id, payment_date FROM expense_payments WHERE is_initial = 0 AND is_voided = 0 AND payment_date < '{thisMonth:yyyy-MM-dd}' ORDER BY id LIMIT 1")
        Exec($"UPDATE accounting_periods SET status = 'Closed', closed_at = NOW(), closed_by = {admin.Id} WHERE start_date = '{lastMonth:yyyy-MM-dd}'")
        msg = ExpectRefused(Sub() ExpenseRepository.RecordPayment(Pay(elecId, lastMonth.AddDays(20), 100D, cash)))
        Check("a payment dated in a closed period is refused", msg IsNot Nothing AndAlso msg.Contains("closed"), msg)
        If ledLater IsNot Nothing Then
            msg = ExpectRefused(Sub() ExpenseRepository.VoidPayment(CInt(ledLater("id")), "closed test"))
            Check("a payment in a closed period can't be voided", msg IsNot Nothing AndAlso msg.Contains("closed"), msg)
        End If
        Dim lateNo As String = ExpenseRepository.RecordPayment(Pay(elecId, today, 50D, cash))
        Check("a payment dated today on a bill from the closed month is fine (the payment's own date counts)", lateNo IsNot Nothing)
        ExpenseRepository.VoidPayment(Scalar(Of Integer)($"SELECT id FROM expense_payments WHERE payment_no = '{lateNo}'"), "closed-period test")
        Exec($"UPDATE accounting_periods SET reopened_at = GREATEST(NOW(), COALESCE(reopened_at, NOW()) + INTERVAL 1 SECOND), reopened_by = closed_by, reopen_reason = 'test cleanup', status = 'Open' WHERE status = 'Closed' AND start_date = '{lastMonth:yyyy-MM-dd}'")

        ' ---------------------------------------------------------------------------------------------
        Section("4. Cash vs accrual expense facts (ReportRules.ExpenseFactsSql)")
        For Each m In {lastMonth, twoAgo}
            Dim cashSql As Decimal = Scalar(Of Decimal)(
                "SELECT COALESCE(SUM(p.amount), 0) FROM expense_payments p JOIN expense_transactions e ON e.id = p.expense_transaction_id " &
                "WHERE p.is_verified = 1 AND p.is_voided = 0 AND e.is_verified = 1 AND e.is_deleted = 0 AND e.is_duplicate = 0 " &
                "AND NOT EXISTS (SELECT 1 FROM fixed_assets fa WHERE fa.expense_transaction_id = e.id) " &
                $"AND p.payment_date >= '{m:yyyy-MM-dd}' AND p.payment_date < '{m.AddMonths(1):yyyy-MM-dd}'")
            Dim accrualSql As Decimal = Scalar(Of Decimal)(
                "SELECT COALESCE(SUM(e.total_amount), 0) FROM expense_transactions e WHERE e.is_verified = 1 AND e.is_deleted = 0 AND e.is_duplicate = 0 " &
                "AND NOT EXISTS (SELECT 1 FROM fixed_assets fa WHERE fa.expense_transaction_id = e.id) " &
                $"AND e.expense_date >= '{m:yyyy-MM-dd}' AND e.expense_date < '{m.AddMonths(1):yyyy-MM-dd}'")
            Dim cashRule As Decimal = FactSum(AccountingMethod.Cash, m)
            Dim accrualRule As Decimal = FactSum(AccountingMethod.Accrual, m)
            Check($"{m:MMM yyyy}: cash {cashRule:#,##0.00} = verified payments dated in the month; accrual {accrualRule:#,##0.00} = bills dated in the month",
                  cashRule = cashSql AndAlso accrualRule = accrualSql, $"SQL {cashSql:#,##0.00} / {accrualSql:#,##0.00}")
        Next
        Check("the two bases differ when a bill is paid in a later month (last month: unpaid electric balance)",
              FactSum(AccountingMethod.Accrual, lastMonth) <> FactSum(AccountingMethod.Cash, lastMonth))
        Dim notSupported As Boolean = False
        Try
            ReportRules.FactsSql(AccountingMethod.Accrual)
        Catch ex As NotSupportedException
            notSupported = True
        End Try
        Check("the full statement stays cash only (FactsSql refuses accrual; FinancialService.AccrualAvailable = False)",
              notSupported AndAlso Not FinancialService.AccrualAvailable AndAlso FinancialService.Basis("Accrual") = AccountingMethod.Cash)
        Dim stLast As IncomeStatement = Statement(lastMonth)
        Dim depAcc As Integer = Scalar(Of Integer)("SELECT id FROM ledger_accounts WHERE code = '6095'")
        Dim depLine As StatementLine = stLast.Lines.FirstOrDefault(Function(l) l.AccountId.HasValue AndAlso l.AccountId.Value = depAcc AndAlso l.HasAmount)
        Check("last month's statement shows Depreciation Expense 1,666.66 under Operating Expenses",
              depLine IsNot Nothing AndAlso depLine.Amount.Value = 1666.66D AndAlso depLine.Section.Contains("Operating"),
              If(depLine Is Nothing, "no line", $"{depLine.Section} {depLine.Amount}"))
        Check("…and the dashboard's Expenses for last month = the report", DashTotals(lastMonth).Expenses = stLast.CostOfServices + stLast.OperatingExpenses)

        ' ---------------------------------------------------------------------------------------------
        Section("5. Inventory import: what Inventory says was paid becomes the first payment")
        Exec("INSERT INTO inventory_purchases (source_ref, purchase_ref_no, supplier_name, item_description, category_name, purchase_date, quantity, " &
             " unit_price, total_amount, amount_paid, payment_method, payment_status, due_date, recorded_at) VALUES " &
             "('IP-T7501', 'PO-T7501', 'Phase 7.5 Supplier', 'Studio strobe kit 3-light', 'Equipment', CURDATE(), 1, 15000, 15000, 5000, 'Cash', " &
             " 'Partially Paid', CURDATE() + INTERVAL 30 DAY, NOW())")
        Dim imp As InventoryImportResult = IntegrationService.RefreshFromInventory()
        Dim strobeId As Integer = Scalar(Of Integer)("SELECT id FROM expense_transactions WHERE source = 'Inventory' AND source_ref = 'IP-T7501'")
        Dim strobePay As Dictionary(Of String, Object) = Row1($"SELECT * FROM expense_payments WHERE expense_transaction_id = {strobeId}")
        Check($"imported ({imp.Summary}); its first payment: 5,000.00, Inventory, same ref and date, initial, unverified",
              strobeId > 0 AndAlso strobePay IsNot Nothing AndAlso CDec(strobePay("amount")) = 5000D AndAlso CStr(strobePay("source")) = "Inventory" AndAlso
              CStr(strobePay("source_ref")) = "IP-T7501" AndAlso CDate(strobePay("payment_date")) = today AndAlso
              Convert.ToBoolean(strobePay("is_initial")) AndAlso Not Convert.ToBoolean(strobePay("is_verified")))
        Dim imp2 As InventoryImportResult = IntegrationService.RefreshFromInventory()
        Check("refreshing again skips it: still one payment", imp2.Imported = 0 AndAlso
              Scalar(Of Integer)($"SELECT COUNT(*) FROM expense_payments WHERE expense_transaction_id = {strobeId}") = 1)
        Dim vs As ExpenseActionResult = ExpenseRepository.Approve({strobeId})
        Dim strobe As ExpenseDetail = ExpenseRepository.GetDetail(strobeId)
        Check("verifying the bill verifies the payment that came with it: Partially Paid, balance 10,000.00",
              vs.Done.Count = 1 AndAlso strobe.PaymentStatus = "Partially Paid" AndAlso strobe.Balance = 10000D AndAlso strobe.PendingAmount = 0D)

        ' ---------------------------------------------------------------------------------------------
        Section("6. Operating expenses: the paid amount is the initial payment; edits replace it")
        Dim opCat As Integer = Scalar(Of Integer)("SELECT id FROM expense_categories WHERE name = 'Other Operating Expenses'")
        Dim added As Tuple(Of Integer, String) = ExpenseRepository.AddOperating(New OperatingExpenseInput With {
            .ExpenseDate = today, .ExpenseName = "Phase 7.5 printer ink", .CategoryId = opCat, .Amount = 1200D, .AmountPaid = 500D,
            .PaymentStatus = ExpenseRules.StatusPartial, .MethodId = cash, .Payee = "Ink shop"})
        Check($"{added.Item2}: one initial payment of 500.00 (LenSync, unverified)", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM expense_payments WHERE expense_transaction_id = {added.Item1} AND amount = 500 AND is_initial = 1 AND source = 'LenSync' AND is_verified = 0") = 1)
        ExpenseRepository.UpdateOperating(added.Item1, New OperatingExpenseInput With {
            .ExpenseDate = today, .ExpenseName = "Phase 7.5 printer ink", .CategoryId = opCat, .Amount = 1200D, .AmountPaid = 600D,
            .PaymentStatus = ExpenseRules.StatusPartial, .MethodId = cash, .Payee = "Ink shop"})
        Check("editing the paid amount voids the old initial payment and records 600.00", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM expense_payments WHERE expense_transaction_id = {added.Item1} AND is_voided = 1 AND amount = 500 AND void_reason LIKE 'Replaced by edit%'") = 1 AndAlso
              Scalar(Of Integer)($"SELECT COUNT(*) FROM expense_payments WHERE expense_transaction_id = {added.Item1} AND is_voided = 0 AND amount = 600 AND is_initial = 1") = 1)
        ExpenseRepository.RecordPayment(Pay(added.Item1, today, 100D, cash))
        msg = ExpectRefused(Sub() ExpenseRepository.UpdateOperating(added.Item1, New OperatingExpenseInput With {
            .ExpenseDate = today, .ExpenseName = "Phase 7.5 printer ink", .CategoryId = opCat, .Amount = 1200D, .AmountPaid = 700D,
            .PaymentStatus = ExpenseRules.StatusPartial, .MethodId = cash, .Payee = "Ink shop"}))
        Check("with a later payment, changing the payment fields in Edit is refused", msg IsNot Nothing AndAlso msg.Contains("Payments tab"), msg)
        msg = ExpectRefused(Sub() ExpenseRepository.UpdateOperating(added.Item1, New OperatingExpenseInput With {
            .ExpenseDate = today, .ExpenseName = "Phase 7.5 printer ink", .CategoryId = opCat, .Amount = 650D, .AmountPaid = 600D,
            .PaymentStatus = ExpenseRules.StatusPartial, .MethodId = cash, .Payee = "Ink shop"}))
        Check("…and the amount can't go below the payments (700.00)", msg IsNot Nothing AndAlso msg.Contains("can't be less"), msg)
        ExpenseRepository.UpdateOperating(added.Item1, New OperatingExpenseInput With {
            .ExpenseDate = today, .ExpenseName = "Phase 7.5 printer ink (black)", .CategoryId = opCat, .Amount = 1200D, .AmountPaid = 600D,
            .PaymentStatus = ExpenseRules.StatusPartial, .MethodId = cash, .Payee = "Ink shop"})
        Check("…other fields can still be edited; the payments stay as they are", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM expense_payments WHERE expense_transaction_id = {added.Item1} AND is_voided = 0") = 2)

        ' ---------------------------------------------------------------------------------------------
        Section("7. Capitalise (admin): threshold, category, verified; leaves the P&L, payments still reduce payables")
        Dim small As Integer = Scalar(Of Integer)(
            "SELECT e.id FROM expense_transactions e JOIN expense_categories c ON c.id = e.expense_category_id WHERE c.can_capitalise = 1 " &
            "AND e.is_verified = 1 AND e.is_deleted = 0 AND e.is_duplicate = 0 AND e.total_amount < 10000 " &
            "AND NOT EXISTS (SELECT 1 FROM fixed_assets fa WHERE fa.expense_transaction_id = e.id) ORDER BY e.id LIMIT 1")
        Check("an equipment purchase below ₱10,000 can't be capitalised", FixedAssetRepository.GetCandidate(small).Problem.Contains("threshold"),
              FixedAssetRepository.GetCandidate(small).Problem)
        Check("an operating expense (category can't be capitalised) can't", FixedAssetRepository.GetCandidate(elecId).Problem.Contains("can't be capitalised"))
        Check("an unverified expense can't", FixedAssetRepository.GetCandidate(added.Item1).Problem.Contains("isn't approved"))
        LogIn(staff)
        msg = ExpectRefused(Sub() FixedAssetRepository.Capitalise(New CapitaliseInput With {.ExpenseId = strobeId}))
        Check("staff can't capitalise", msg IsNot Nothing AndAlso msg.Contains("administrator"), msg)
        msg = ExpectRefused(Sub() FixedAssetRepository.LoadPage(today))
        Check("staff can't open Fixed Assets", msg IsNot Nothing, msg)
        msg = ExpectRefused(Sub() FixedAssetRepository.PostDepreciation(lastMonth, today))
        Check("staff can't post depreciation", msg IsNot Nothing, msg)
        LogIn(admin)
        Dim cashBeforeCap As Decimal = Statement(thisMonth).OperatingExpenses + Statement(thisMonth).CostOfServices
        Dim payablesBeforeCap As Decimal = PayablesView()
        msg = ExpectRefused(Sub() FixedAssetRepository.Capitalise(New CapitaliseInput With {
            .ExpenseId = strobeId, .AssetName = "Strobe kit", .Category = "Lighting", .SalvageValue = 15000D, .UsefulLifeMonths = 36,
            .DepreciationStart = thisMonth.AddMonths(1)}))
        Check("salvage value must be below the cost", msg IsNot Nothing AndAlso msg.Contains("salvage"), msg)
        msg = ExpectRefused(Sub() FixedAssetRepository.Capitalise(New CapitaliseInput With {
            .ExpenseId = strobeId, .AssetName = "Strobe kit", .Category = "Lighting", .SalvageValue = 0D, .UsefulLifeMonths = 36,
            .DepreciationStart = thisMonth.AddDays(3)}))
        Check("depreciation must start on the first of a month", msg IsNot Nothing AndAlso msg.Contains("first day"), msg)
        Dim faNo As String = FixedAssetRepository.Capitalise(New CapitaliseInput With {
            .ExpenseId = strobeId, .AssetName = "Studio strobe kit", .Category = "Lighting", .SalvageValue = 3000D, .UsefulLifeMonths = 24,
            .DepreciationStart = thisMonth.AddMonths(1), .Notes = "Phase 7.5 test"})
        Dim afterCap As Decimal = Statement(thisMonth).OperatingExpenses + Statement(thisMonth).CostOfServices
        Check($"capitalised as {faNo}: this month's expenses drop by its 5,000.00 payment", afterCap = cashBeforeCap - 5000D,
              $"{cashBeforeCap:#,##0.00} → {afterCap:#,##0.00}")
        Check("…payables don't change (the studio still owes 10,000.00)", PayablesView() = payablesBeforeCap)
        Dim pay2 As String = ExpenseRepository.RecordPayment(Pay(strobeId, today, 4000D, cash))
        ExpenseRepository.ApprovePayments({Scalar(Of Integer)($"SELECT id FROM expense_payments WHERE payment_no = '{pay2}'")})
        Check("a later payment on it reduces payables by 4,000.00 but adds nothing to expenses",
              PayablesView() = payablesBeforeCap - 4000D AndAlso Statement(thisMonth).OperatingExpenses + Statement(thisMonth).CostOfServices = afterCap)
        Check("capitalising twice is refused", FixedAssetRepository.GetCandidate(strobeId).Problem.Contains(faNo))
        msg = ExpectRefused(Sub() ExpenseRepository.CreateAdjustment(New ExpenseAdjustmentInput With {
            .ExpenseId = strobeId, .AdjustmentType = ExpenseRules.AdjustAmount, .NewAmount = 1D, .BalancingAccountId = payable,
            .EntryDate = today, .Reason = "test"}))
        Check("a capitalised expense can't be adjusted", msg IsNot Nothing AndAlso msg.Contains("capitalised"), msg)
        msg = ExpectRefused(Sub() ExpenseRepository.FlagDuplicate(strobeId, "test"))
        Check("…or flagged as a duplicate", msg IsNot Nothing AndAlso msg.Contains("capitalised"), msg)
        Check("audit_log has the Capitalise row", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM audit_log WHERE table_name = 'fixed_assets' AND action = 'Capitalise' AND new_values LIKE '%{faNo}%'") = 1)

        ' ---------------------------------------------------------------------------------------------
        Section("8. Depreciation runs: one per month, catch-up, closed periods, the cap")
        Check("this month isn't over yet: refused", FixedAssetRepository.PlanDepreciation(thisMonth, today).Problem.Contains("isn't over"))
        Check("last month already has its run: refused", FixedAssetRepository.PlanDepreciation(lastMonth, today).Problem.Contains("already run"))
        Check("a closed month is refused", FixedAssetRepository.PlanDepreciation(closedMonth, today).Problem.Contains("closed"))
        Check("the database allows one active run per month", DbRefuses(
              "INSERT INTO depreciation_runs (period_month, journal_entry_id, total_amount, created_by) " &
              $"SELECT period_month, journal_entry_id, total_amount, created_by FROM depreciation_runs WHERE period_month = '{lastMonth:yyyy-MM-dd}'"))
        Check("the database refuses depreciation past cost − salvage", DbRefuses(
              "INSERT INTO depreciation_run_lines (run_id, fixed_asset_id, months_covered, amount) " &
              $"SELECT r.id, 1, 1, 70000 FROM depreciation_runs r WHERE r.period_month = '{lastMonth:yyyy-MM-dd}' AND r.is_active = 1"))
        ' Undo the two seeded runs (reverse both posted entries): the months are missing again and get caught up.
        Dim runEntries As List(Of Integer) = Ints("SELECT journal_entry_id FROM depreciation_runs WHERE is_active = 1 ORDER BY period_month")
        For Each je In runEntries
            JournalRepository.Reverse(je, "Phase 7.5 test: redo depreciation")
        Next
        Check("reversing the posted runs deactivates them: 3,333.33 due through last month again", DueThrough(lastMonth) = 3333.33D, DueThrough(lastMonth).ToString())
        Dim att As AttentionCounts = Dash().Attention
        Check($"the dashboard says ""Depreciation not posted for {FixedAssetRules.MonthName(lastMonth)}"" (admin)",
              att.DepreciationDueMonth.HasValue AndAlso att.DepreciationDueMonth.Value = lastMonth AndAlso att.DepreciationDueAmount = 3333.33D)
        LogIn(staff)
        Check("…but not for Staff", Not Dash(False).Attention.DepreciationDueMonth.HasValue)
        LogIn(admin)
        Dim plan As DepreciationPlan = FixedAssetRepository.PlanDepreciation(lastMonth, today)
        Check("the plan catches up both months for the camera (3,333.33, 2 months); the new strobe kit starts next month",
              plan.Problem = "" AndAlso plan.Lines.Count = 1 AndAlso plan.Lines(0).AssetNo = "FA-000001" AndAlso plan.Lines(0).Amount = 3333.33D AndAlso
              plan.Lines(0).MonthsCovered = 2, plan.Problem)
        Dim jeNo As String = FixedAssetRepository.PostDepreciation(lastMonth, today)
        Dim je1 As Dictionary(Of String, Object) = Row1($"SELECT * FROM journal_entries WHERE entry_no = '{jeNo}'")
        Dim lines As List(Of Dictionary(Of String, Object)) = Rows(
            "SELECT la.code, l.debit, l.credit FROM journal_entry_lines l JOIN ledger_accounts la ON la.id = l.account_id " &
            $"WHERE l.journal_entry_id = {je1("id")} ORDER BY l.line_no")
        Check($"{jeNo}: a Draft 'Depreciation' entry dated {lastMonth.AddMonths(1).AddDays(-1):MMM d}, reference DEP-{lastMonth:yyyy-MM}",
              CStr(je1("status")) = "Draft" AndAlso CStr(je1("entry_type")) = "Depreciation" AndAlso CDate(je1("entry_date")) = lastMonth.AddMonths(1).AddDays(-1) AndAlso
              CStr(je1("reference")) = $"DEP-{lastMonth:yyyy-MM}")
        Check("…Dr 6095 Depreciation Expense 3,333.33 / Cr 1510 Accumulated Depreciation 3,333.33",
              lines.Count = 2 AndAlso CStr(lines(0)("code")) = "6095" AndAlso CDec(lines(0)("debit")) = 3333.33D AndAlso
              CStr(lines(1)("code")) = "1510" AndAlso CDec(lines(1)("credit")) = 3333.33D)
        Check("a second run for the same month is refused while the draft is active",
              ExpectRefused(Sub() FixedAssetRepository.PostDepreciation(lastMonth, today)) IsNot Nothing)
        Check("the draft doesn't count yet: book value 68,000.00, 3,333.33 pending",
              CamAsset(today).BookValue = 68000D AndAlso CamAsset(today).Pending = 3333.33D)
        Dim depBefore As Decimal = LineAmount(Statement(lastMonth), depAcc)
        JournalRepository.Post(CInt(je1("id")))
        Check("posted: book value 64,666.67 again, and last month's Depreciation Expense +3,333.33",
              CamAsset(today).BookValue = 64666.67D AndAlso LineAmount(Statement(lastMonth), depAcc) = depBefore + 3333.33D,
              $"{depBefore} → {LineAmount(Statement(lastMonth), depAcc)}")
        Check("nothing is due any more; two months ago has nothing left to run (caught up)",
              DueThrough(lastMonth) = 0D AndAlso FixedAssetRepository.PlanDepreciation(twoAgo, today).Problem.Contains("Nothing to depreciate"))
        Check("audit_log has Depreciate rows for the run and the asset", Scalar(Of Integer)(
              "SELECT COUNT(*) FROM audit_log WHERE action = 'Depreciate' AND table_name IN ('depreciation_runs', 'fixed_assets') " &
              $"AND new_values LIKE '%{jeNo}%'") = 2)

        ' ---------------------------------------------------------------------------------------------
        Section("9. Dispose (admin)")
        Dim strobeAsset As Integer = Scalar(Of Integer)($"SELECT id FROM fixed_assets WHERE asset_no = '{faNo}'")
        LogIn(staff)
        msg = ExpectRefused(Sub() FixedAssetRepository.Dispose(strobeAsset, today, "test"))
        Check("staff can't dispose", msg IsNot Nothing, msg)
        LogIn(admin)
        msg = ExpectRefused(Sub() FixedAssetRepository.Dispose(strobeAsset, today, " "))
        Check("disposing needs a reason", msg IsNot Nothing AndAlso msg.Contains("reason"), msg)
        msg = ExpectRefused(Sub() FixedAssetRepository.Dispose(camRow.Id, twoAgo.AddDays(14), "test"))
        Check("the camera can't be disposed before a month already depreciated", msg IsNot Nothing AndAlso msg.Contains("already includes"), msg)
        FixedAssetRepository.Dispose(strobeAsset, today, "Phase 7.5 test: sold")
        Dim strobeAfter As FixedAssetRow = FixedAssetRepository.GetAsset(strobeAsset)
        Check($"{faNo} is Disposed with the date and reason; the database refuses changing it afterwards",
              strobeAfter.Status = "Disposed" AndAlso strobeAfter.DisposedDate = today AndAlso
              DbRefuses($"UPDATE fixed_assets SET asset_name = 'x' WHERE id = {strobeAsset}"))
        Check("it's never depreciated after that: no line for it next month", FixedAssetRepository.PlanLine(strobeAfter, 0D, Nothing, thisMonth.AddMonths(1)) IsNot Nothing AndAlso
              Not FixedAssetRepository.PlanDepreciation(thisMonth.AddMonths(1), thisMonth.AddMonths(2)).Lines.Any(Function(l) l.AssetId = strobeAsset))
        Check("the database refuses deleting an asset", DbRefuses($"DELETE FROM fixed_assets WHERE id = {strobeAsset}"))
        Check("audit_log has the Dispose row", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM audit_log WHERE table_name = 'fixed_assets' AND action = 'Dispose' AND record_id = {strobeAsset}") = 1)

        ' ---------------------------------------------------------------------------------------------
        Section("10. Dashboard: unpaid bills from real payment balances")
        Dim att2 As AttentionCounts = Dash().Attention
        Dim openBills As Integer = Scalar(Of Integer)(
            "SELECT COUNT(*) FROM expense_transactions e WHERE e.is_verified = 1 AND e.is_deleted = 0 AND e.is_duplicate = 0 " &
            "AND e.total_amount > (SELECT COALESCE(SUM(p.amount), 0) FROM expense_payments p WHERE p.expense_transaction_id = e.id AND p.is_verified = 1 AND p.is_voided = 0)")
        Check($"Unpaid supplier bills {att2.UnpaidSupplierBills} = verified bills with a balance by independent SQL ({openBills}); amount = {PayablesSql():#,##0.00}",
              att2.UnpaidSupplierBills = openBills AndAlso att2.PayableBalance = PayablesSql())
        Check("payments to verify = independent SQL", att2.UnverifiedPayments = Scalar(Of Integer)(
              "SELECT COUNT(*) FROM expense_payments p JOIN expense_transactions e ON e.id = p.expense_transaction_id " &
              "WHERE p.is_voided = 0 AND p.is_verified = 0 AND p.is_rejected = 0 AND e.is_deleted = 0 AND e.is_duplicate = 0 AND e.is_rejected = 0 AND (e.is_verified = 1 OR p.is_initial = 0)"))
    End Sub

#Region "Helpers"

    Private Function Pay(expenseId As Integer, d As Date, amount As Decimal, methodId As Integer?, Optional ref As String = "") As ExpensePaymentInput
        Return New ExpensePaymentInput With {.ExpenseId = expenseId, .PaymentDate = d, .Amount = amount, .MethodId = methodId, .ReferenceNo = ref}
    End Function

    Private Function PaidSql(expenseId As Integer) As Decimal
        Return Scalar(Of Decimal)($"SELECT COALESCE(SUM(amount), 0) FROM expense_payments WHERE expense_transaction_id = {expenseId} AND is_verified = 1 AND is_voided = 0")
    End Function

    Private Function PayablesView() As Decimal
        Return Scalar(Of Decimal)("SELECT COALESCE(SUM(balance), 0) FROM v_supplier_payables")
    End Function

    ''' <summary>Verified bills, minus their verified non-voided payments, only where something is left.</summary>
    Private Function PayablesSql() As Decimal
        Return Scalar(Of Decimal)(
            "SELECT COALESCE(SUM(z.bal), 0) FROM (SELECT e.total_amount - (SELECT COALESCE(SUM(p.amount), 0) FROM expense_payments p " &
            "  WHERE p.expense_transaction_id = e.id AND p.is_verified = 1 AND p.is_voided = 0) AS bal FROM expense_transactions e " &
            " WHERE e.is_verified = 1 AND e.is_deleted = 0 AND e.is_duplicate = 0) z WHERE z.bal > 0")
    End Function

    Private Function FactSum(method As AccountingMethod, m As Date) As Decimal
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand("SELECT COALESCE(SUM(f.amount), 0) FROM (" & ReportRules.ExpenseFactsSql(method) & ") f", conn)
                cmd.Parameters.AddWithValue("@from", m)
                cmd.Parameters.AddWithValue("@to", m.AddMonths(1))
                Return Convert.ToDecimal(cmd.ExecuteScalar())
            End Using
        End Using
    End Function

    Private Function DueThrough(m As Date) As Decimal
        Using conn = Db.GetConnection()
            Return FixedAssetRepository.DueThrough(conn, Nothing, m)
        End Using
    End Function

    Private Function CamAsset(today As Date) As FixedAssetRow
        Return FixedAssetRepository.LoadPage(today).Assets.First(Function(a) a.AssetNo = "FA-000001")
    End Function

    ''' <summary>The month's Income Statement (built as the administrator, then the current user is restored).</summary>
    Private Function Statement(m As Date) As IncomeStatement
        Dim prev As User = Session.CurrentUser
        Dim start As MethodInfo = GetType(Session).GetMethod("Start", BindingFlags.Static Or BindingFlags.NonPublic)
        If Not Session.IsAdmin Then start.Invoke(Nothing, New Object() {_admin, 0})
        Try
            Return FinancialService.BuildIncomeStatement(FinancialService.OptionsFor(ReportPeriodType.Monthly, m, m.AddMonths(1).AddDays(-1)))
        Finally
            If prev IsNot Nothing AndAlso prev.Id <> Session.CurrentUser.Id Then start.Invoke(Nothing, New Object() {prev, 0})
        End Try
    End Function

    Private Function LineAmount(st As IncomeStatement, accountId As Integer) As Decimal
        Return st.Lines.Where(Function(l) l.AccountId.HasValue AndAlso l.AccountId.Value = accountId AndAlso l.HasAmount).Sum(Function(l) l.Amount.Value)
    End Function

    Private Function Dash(Optional admin As Boolean = True) As DashboardData
        Return DashboardRepository.Load(New DashboardRepository.Options With {
            .Period = DashboardPeriod.Month, .Today = Date.Today, .Method = FinancialService.Basis(_settings.AccountingMethod),
            .FiscalStartMonth = _settings.FiscalYearStartMonth, .FiscalStartDay = _settings.FiscalYearStartDay, .IncludeAdminItems = admin})
    End Function

    Private Function DashTotals(m As Date) As PeriodTotals
        Return FinancialService.GetTotals(FinancialService.Basis(_settings.AccountingMethod), m, m.AddMonths(1))
    End Function

    ''' <summary>True when the statement is refused by a trigger, a constraint or a key (the database protects the rule itself).</summary>
    Private Function DbRefuses(sql As String) As Boolean
        Try
            Exec(sql)
            Return False
        Catch ex As MySqlException
            Console.WriteLine($"      (refused: {ex.Message})")
            Return True
        End Try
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

    Private Sub Exec(sql As String)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.ExecuteNonQuery()
            End Using
        End Using
    End Sub

    Private Function Rows(sql As String) As List(Of Dictionary(Of String, Object))
        Dim list As New List(Of Dictionary(Of String, Object))
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        Dim d As New Dictionary(Of String, Object)
                        For i As Integer = 0 To r.FieldCount - 1
                            d(r.GetName(i)) = r.GetValue(i)
                        Next
                        list.Add(d)
                    End While
                End Using
            End Using
        End Using
        Return list
    End Function

    Private Function Row1(sql As String) As Dictionary(Of String, Object)
        Return Rows(sql).FirstOrDefault()
    End Function

    Private Function Ints(sql As String) As List(Of Integer)
        Return Rows(sql).Select(Function(d) Convert.ToInt32(d.Values.First())).ToList()
    End Function

#End Region

End Module
