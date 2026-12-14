Imports System.Collections.Generic
Imports System.Linq
Imports System.Reflection
Imports System.Text
Imports System.Threading
Imports System.Windows.Forms
Imports LenSyncAccounting
Imports MySql.Data.MySqlClient

' Accounting goals check (docs/PHASES.md › Accounting goals check, evidence in docs/ACCOUNTING_GOALS.md) against the
' TEST database (run.ps1 rebuilds it from schema.sql + seed.sql first). Only the items the Phase 4–7 suites don't
' already cover:
'   1. income pesos traced Billing staging → revenue_transactions → report line → drill-down
'   2. expense pesos traced: an Inventory purchase, an operating expense and a posted adjustment
'   3. receivables per customer and payables per supplier from independent SQL (not the views) = views = dashboard
'   4. last month's Income Statement = the raw verified rows added up here
'   5. Staff are refused User Management (real screen + repository since Phase 8), Settings and Journal Entries
'      (and Financial Reports); they reach My Account
'   6. unverified imports and likely duplicates are flagged on the dashboard (the only section that changes data:
'      it runs Refresh from Billing / Inventory last)
' The IDs are printed so the doc can quote them. Exit code = failures.
Module GoalsTests
    Private _passed As Integer
    Private _failed As Integer
    Private _settings As StudioSettings

    <STAThread>
    Sub Main()
        Console.OutputEncoding = Encoding.UTF8
        Console.WriteLine("database: " & Db.DatabaseName)
        If Not Db.DatabaseName.EndsWith("_test", StringComparison.OrdinalIgnoreCase) Then
            Console.Error.WriteLine("Refusing to run: point the config at a *_test database.")
            Environment.Exit(99)
        End If
        Dim watchdog As New Thread(Sub()
                                       Thread.Sleep(TimeSpan.FromMinutes(3))
                                       Console.WriteLine("FAILED: goals tests timed out after 3 minutes")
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
        LogIn(admin)
        Dim fm As Integer = _settings.FiscalYearStartMonth, fd As Integer = _settings.FiscalYearStartDay
        ' Last full month: every seeded row in it older than 21 days is verified, and JE-000001 (Posted) is in it.
        Dim month As Tuple(Of Date, Date) = ReportPeriods.Range(ReportPeriodType.Monthly, Date.Today.AddMonths(-1), fm, fd)
        Dim r As String = $"'{month.Item1:yyyy-MM-dd}' AND '{month.Item2:yyyy-MM-dd}'"
        Console.WriteLine($"   month checked: {month.Item1:yyyy-MM-dd}..{month.Item2:yyyy-MM-dd}")
        Dim st As IncomeStatement = FinancialService.BuildIncomeStatement(FinancialService.OptionsFor(ReportPeriodType.Monthly, month.Item1, month.Item2))

        ' ---------------------------------------------------------------------------------------------
        Section("1. Income traceability: Billing payment → revenue transaction → report line → drill-down")
        Dim revIds As List(Of Integer) = Ints(
            "SELECT r.id FROM revenue_transactions r " &
            $"WHERE r.is_verified = 1 AND r.is_deleted = 0 AND r.is_duplicate = 0 AND r.amount_paid > 0 AND r.payment_date BETWEEN {r} " &
            "  AND r.id = (SELECT MIN(x.id) FROM revenue_transactions x WHERE x.revenue_category_id = r.revenue_category_id " &
            $"             AND x.is_verified = 1 AND x.is_deleted = 0 AND x.is_duplicate = 0 AND x.amount_paid > 0 AND x.payment_date BETWEEN {r}) " &
            "ORDER BY r.revenue_category_id LIMIT 3")
        Check("three verified payments in three revenue categories", revIds.Count = 3, String.Join(",", revIds))
        For Each id In revIds
            Dim row As Dictionary(Of String, Object) = Row1(
                "SELECT b.id AS bp_id, b.source_ref AS bp_ref, b.invoice_no AS bp_inv, b.amount_paid AS bp_amt, b.payment_date AS bp_date, " &
                "       r.transaction_no, r.source_ref, r.invoice_no, r.amount_paid, r.payment_date, r.service_name, rc.name AS category, rc.account_id " &
                "FROM revenue_transactions r JOIN revenue_categories rc ON rc.id = r.revenue_category_id " &
                $"LEFT JOIN billing_payments b ON b.id = r.billing_payment_id WHERE r.id = {id}")
            Dim amt As Decimal = CDec(row("amount_paid"))
            Dim lineKey As String = FinancialService.AccountKey(ReportRules.KindRevenue, CInt(row("account_id")))
            Dim line As StatementLine = st.FindLine(lineKey)
            Dim svcLine As StatementLine = st.FindLine(FinancialService.ServiceKey(CInt(row("account_id")), CStr(row("service_name"))))
            Dim fact As ReportFact = If(line Is Nothing, Nothing, FinancialService.GetDrillDown(st, lineKey).
                FirstOrDefault(Function(f) f.Source = ReportRules.SourceIncome AndAlso f.SourceId = id))
            Console.WriteLine($"   billing_payments #{row("bp_id")} {row("bp_ref")} {row("bp_inv")} ₱{row("bp_amt"):#,##0.00} {CDate(row("bp_date")):yyyy-MM-dd} → " &
                              $"revenue_transactions #{id} {row("transaction_no")} ₱{amt:#,##0.00} → line ""{line?.Label}"" ₱{line?.Amount:#,##0.00} " &
                              $"(service ""{svcLine?.Label}"" ₱{svcLine?.Amount:#,##0.00}) → drill-down fact {fact?.RefNo} ₱{fact?.Amount:#,##0.00}")
            Check($"{row("transaction_no")}: same source_ref, invoice, amount and date as billing_payments #{row("bp_id")}",
                  Not IsDBNull(row("bp_id")) AndAlso CStr(row("bp_ref")) = CStr(row("source_ref")) AndAlso CStr(row("bp_inv")) = CStr(row("invoice_no")) AndAlso
                  CDec(row("bp_amt")) = amt AndAlso CDate(row("bp_date")) = CDate(row("payment_date")))
            Check($"{row("transaction_no")}: in the drill-down of ""{line?.Label}"" (and of its service line) for ₱{amt:#,##0.00}",
                  fact IsNot Nothing AndAlso fact.Amount = amt AndAlso svcLine IsNot Nothing AndAlso
                  FinancialService.GetDrillDown(st, svcLine.Key).Any(Function(f) f.SourceId = id AndAlso f.Amount = amt))
        Next
        Dim untraced As Integer = Scalar(Of Integer)(
            "SELECT COUNT(*) FROM revenue_transactions r LEFT JOIN billing_payments b ON b.id = r.billing_payment_id " &
            "WHERE r.is_deleted = 0 AND (b.id IS NULL OR b.source_ref <> r.source_ref OR b.amount_paid <> r.amount_paid " &
            "      OR NOT (b.payment_date <=> r.payment_date) OR b.invoice_total <> r.invoice_total)")
        Check("every revenue row links to its Billing row with the same amounts (0 that don't)", untraced = 0, untraced.ToString())
        Dim revFacts As Decimal = st.Facts.Where(Function(f) f.Source = ReportRules.SourceIncome).Sum(Function(f) f.Amount)
        Dim fromBilling As Decimal = Scalar(Of Decimal)(
            "SELECT COALESCE(SUM(b.amount_paid), 0) FROM revenue_transactions r JOIN billing_payments b ON b.id = r.billing_payment_id " &
            $"WHERE r.is_verified = 1 AND r.is_deleted = 0 AND r.is_duplicate = 0 AND b.payment_date BETWEEN {r}")
        Check($"the month's income facts ₱{revFacts:#,##0.00} = the Billing payments behind them ₱{fromBilling:#,##0.00}", revFacts = fromBilling)

        ' ---------------------------------------------------------------------------------------------
        Section("2. Expense traceability: Inventory purchase, operating expense, posted adjustment")
        ' Phase 7.5: an expense reaches the cash-basis report through its verified payments (one fact per payment,
        ' line_id = payment id). The first payment of an Inventory purchase is Inventory's amount paid.
        Dim invId As Integer = Scalar(Of Integer)(
            "SELECT MIN(e.id) FROM expense_transactions e JOIN expense_payments p ON p.expense_transaction_id = e.id AND p.is_initial = 1 " &
            "  AND p.is_verified = 1 AND p.is_voided = 0 " &
            "WHERE e.source = 'Inventory' AND e.is_verified = 1 AND e.is_deleted = 0 " &
            $"AND e.is_duplicate = 0 AND p.payment_date BETWEEN {r} " &
            "AND NOT EXISTS (SELECT 1 FROM fixed_assets fa WHERE fa.expense_transaction_id = e.id) " &
            "AND NOT EXISTS (SELECT 1 FROM expense_adjustments a WHERE a.expense_transaction_id = e.id)")
        Dim inv As Dictionary(Of String, Object) = Row1(
            "SELECT p.id AS ip_id, p.source_ref AS ip_ref, p.purchase_ref_no, p.total_amount AS ip_total, p.amount_paid AS ip_paid, p.purchase_date, " &
            "       e.transaction_no, e.source_ref, e.total_amount, e.expense_date, ec.name AS category, ec.account_id, " &
            "       y.id AS pay_id, y.payment_no, y.amount AS pay_amount, y.payment_date AS pay_date, y.source AS pay_source, y.source_ref AS pay_ref " &
            "FROM expense_transactions e JOIN expense_categories ec ON ec.id = e.expense_category_id " &
            "JOIN expense_payments y ON y.expense_transaction_id = e.id AND y.is_initial = 1 AND y.is_voided = 0 " &
            $"LEFT JOIN inventory_purchases p ON p.id = e.inventory_purchase_id WHERE e.id = {invId}")
        Dim invFact As ReportFact = FindFact(st, ReportRules.SourceExpense, invId, CInt(inv("pay_id")))
        Dim invLine As StatementLine = LineOf(st, invFact)
        Console.WriteLine($"   inventory_purchases #{inv("ip_id")} {inv("ip_ref")} {inv("purchase_ref_no")} ₱{inv("ip_paid"):#,##0.00} paid {CDate(inv("purchase_date")):yyyy-MM-dd} → " &
                          $"expense_transactions #{invId} {inv("transaction_no")} ({inv("category")}) → expense_payments {inv("payment_no")} ₱{inv("pay_amount"):#,##0.00} " &
                          $"→ line ""{invLine?.Label}"" ₱{invLine?.Amount:#,##0.00} → drill-down {invFact?.RefNo} ₱{invFact?.Amount:#,##0.00}")
        Check($"{inv("transaction_no")}: same source_ref, total and date as inventory_purchases #{inv("ip_id")}; its first payment = Inventory's amount paid, same date and ref",
              Not IsDBNull(inv("ip_id")) AndAlso CStr(inv("ip_ref")) = CStr(inv("source_ref")) AndAlso CDec(inv("ip_total")) = CDec(inv("total_amount")) AndAlso
              CDate(inv("purchase_date")) = CDate(inv("expense_date")) AndAlso CDec(inv("ip_paid")) = CDec(inv("pay_amount")) AndAlso
              CDate(inv("pay_date")) = CDate(inv("purchase_date")) AndAlso CStr(inv("pay_source")) = "Inventory" AndAlso CStr(inv("pay_ref")) = CStr(inv("ip_ref")))
        Check($"{inv("transaction_no")}: payment {inv("payment_no")} is in the drill-down of its category's line for ₱{CDec(inv("pay_amount")):#,##0.00}",
              invFact IsNot Nothing AndAlso invFact.Amount = CDec(inv("pay_amount")) AndAlso invLine IsNot Nothing AndAlso invLine.AccountId = CInt(inv("account_id")))

        Dim opId As Integer = Scalar(Of Integer)(
            "SELECT MIN(e.id) FROM expense_transactions e JOIN expense_payments p ON p.expense_transaction_id = e.id AND p.is_initial = 1 " &
            "  AND p.is_verified = 1 AND p.is_voided = 0 " &
            "WHERE e.source = 'Operating' AND e.is_verified = 1 AND e.is_deleted = 0 " &
            $"AND e.is_duplicate = 0 AND p.payment_date BETWEEN {r}")
        Dim op As Dictionary(Of String, Object) = Row1(
            "SELECT e.transaction_no, e.expense_name, e.reference_no, e.expense_date, ec.name AS category, ec.account_id, u.username, " &
            "       y.id AS pay_id, y.payment_no, y.amount AS pay_amount, y.payment_date AS pay_date " &
            "FROM expense_transactions e JOIN expense_categories ec ON ec.id = e.expense_category_id LEFT JOIN users u ON u.id = e.created_by " &
            "JOIN expense_payments y ON y.expense_transaction_id = e.id AND y.is_initial = 1 AND y.is_voided = 0 " &
            $"WHERE e.id = {opId}")
        Dim opFact As ReportFact = FindFact(st, ReportRules.SourceExpense, opId, CInt(op("pay_id")))
        Dim opLine As StatementLine = LineOf(st, opFact)
        Console.WriteLine($"   operating expense #{opId} {op("transaction_no")} ""{op("expense_name")}"" receipt {op("reference_no")} by {op("username")} " &
                          $"paid {op("payment_no")} ₱{op("pay_amount"):#,##0.00} {CDate(op("pay_date")):yyyy-MM-dd} ({op("category")}) → line ""{opLine?.Label}"" ₱{opLine?.Amount:#,##0.00} " &
                          $"→ drill-down {opFact?.RefNo} ₱{opFact?.Amount:#,##0.00}")
        Check($"{op("transaction_no")}: entered by a user, its payment {op("payment_no")} is in the drill-down of its category's line for ₱{CDec(op("pay_amount")):#,##0.00}",
              Not IsDBNull(op("username")) AndAlso opFact IsNot Nothing AndAlso opFact.Amount = CDec(op("pay_amount")) AndAlso
              opLine IsNot Nothing AndAlso opLine.AccountId = CInt(op("account_id")))

        Dim jeId As Integer = Scalar(Of Integer)($"SELECT MIN(id) FROM journal_entries WHERE status = 'Posted' AND entry_date BETWEEN {r}")
        Dim je As Dictionary(Of String, Object) = Row1(
            "SELECT je.entry_no, je.entry_date, je.reference, a.id AS adj_id, a.adjustment_type, e.id AS exp_id, e.transaction_no AS exp_no " &
            "FROM journal_entries je LEFT JOIN expense_adjustments a ON a.journal_entry_id = je.id " &
            $"LEFT JOIN expense_transactions e ON e.id = a.expense_transaction_id WHERE je.id = {jeId}")
        Console.WriteLine($"   expense_adjustments #{je("adj_id")} ({je("adjustment_type")}) on #{je("exp_id")} {je("exp_no")} → journal_entries #{jeId} {je("entry_no")} " &
                          $"Posted {CDate(je("entry_date")):yyyy-MM-dd}")
        Dim jeLines As List(Of Dictionary(Of String, Object)) = Rows(
            "SELECT l.id, l.line_no, la.code, la.name, la.account_type, l.debit, l.credit FROM journal_entry_lines l " &
            $"JOIN ledger_accounts la ON la.id = l.account_id WHERE l.journal_entry_id = {jeId} ORDER BY l.line_no")
        Dim jeOk As Boolean = jeLines.Count >= 2
        For Each l In jeLines
            Dim signed As Decimal = CDec(l("debit")) - CDec(l("credit"))     ' expense accounts: debit − credit
            Dim f As ReportFact = FindFact(st, ReportRules.SourceJournal, jeId, CInt(l("id")))
            Dim ln As StatementLine = LineOf(st, f)
            Console.WriteLine($"      line #{l("id")} {l("code")} {l("name")} Dr {l("debit"):#,##0.00} Cr {l("credit"):#,##0.00} → line ""{ln?.Label}"" ₱{ln?.Amount:#,##0.00} " &
                              $"→ drill-down {f?.RefNo} ₱{f?.Amount:#,##0.00}")
            If f Is Nothing OrElse f.Amount <> signed OrElse ln Is Nothing Then jeOk = False
        Next
        Check($"{je("entry_no")}: each line is in its account's drill-down (debit +, credit −) and the entry nets to zero",
              jeOk AndAlso jeLines.Sum(Function(l) CDec(l("debit")) - CDec(l("credit"))) = 0D AndAlso Not IsDBNull(je("adj_id")))
        Dim untracedExp As Integer = Scalar(Of Integer)(
            "SELECT COUNT(*) FROM expense_transactions e LEFT JOIN inventory_purchases p ON p.id = e.inventory_purchase_id " &
            "WHERE e.is_deleted = 0 AND ((e.source = 'Inventory' AND (p.id IS NULL OR p.source_ref <> e.source_ref " &
            "      OR p.total_amount <> e.total_amount OR p.purchase_date <> e.expense_date " &
            "      OR LEAST(p.amount_paid, p.total_amount) <> (SELECT COALESCE(SUM(y.amount), 0) FROM expense_payments y " &
            "                                                 WHERE y.expense_transaction_id = e.id AND y.is_initial = 1 AND y.is_voided = 0 " &
            "                                                   AND y.source = 'Inventory' AND y.source_ref = p.source_ref AND y.payment_date = p.purchase_date))) " &
            "   OR (e.source = 'Operating' AND (e.created_by IS NULL OR e.source_ref IS NOT NULL)))")
        Check("every Inventory row links to its staging row with the same amounts; every operating row has who entered it (0 that don't)",
              untracedExp = 0, untracedExp.ToString())

        ' ---------------------------------------------------------------------------------------------
        Section("3. Receivables per customer and payables per supplier: independent SQL = views = dashboard")
        ' Billed − paid per customer, worked out without v_invoice_balances: each invoice's total once, minus every payment.
        Dim arSql As List(Of Dictionary(Of String, Object)) = Rows(
            "SELECT c.customer_name, c.billed, p.paid, c.billed - p.paid AS balance FROM " &
            " (SELECT customer_name, SUM(invoice_total) AS billed FROM " &
            "   (SELECT DISTINCT invoice_no, customer_name, invoice_total FROM revenue_transactions WHERE is_deleted = 0 AND is_duplicate = 0) i " &
            "  GROUP BY customer_name) c " &
            "JOIN (SELECT customer_name, SUM(amount_paid) AS paid FROM revenue_transactions WHERE is_deleted = 0 AND is_duplicate = 0 GROUP BY customer_name) p " &
            "  ON p.customer_name = c.customer_name " &
            "WHERE c.billed - p.paid <> 0 ORDER BY balance DESC, c.customer_name")
        Dim arView As Dictionary(Of String, Decimal) = Rows(
            "SELECT customer_name, SUM(balance) AS balance FROM v_invoice_balances WHERE balance > 0 GROUP BY customer_name").
            ToDictionary(Function(x) CStr(x("customer_name")), Function(x) CDec(x("balance")))
        For Each rw In arSql
            Console.WriteLine($"      {rw("customer_name"),-28} billed {CDec(rw("billed")),12:#,##0.00}  paid {CDec(rw("paid")),12:#,##0.00}  balance {CDec(rw("balance")),12:#,##0.00}")
        Next
        Dim arMismatch As List(Of String) = arSql.Where(Function(x) Not arView.ContainsKey(CStr(x("customer_name"))) OrElse arView(CStr(x("customer_name"))) <> CDec(x("balance"))).
            Select(Function(x) CStr(x("customer_name"))).ToList()
        Check($"{arSql.Count} customers owe money; each balance = v_invoice_balances, none overpaid",
              arMismatch.Count = 0 AndAlso arSql.Count = arView.Count AndAlso arSql.All(Function(x) CDec(x("balance")) > 0D), String.Join(", ", arMismatch))
        ' The same, from the Billing System's own rows (staging) for the payments LenSync imported.
        Dim arBilling As Decimal = Scalar(Of Decimal)(
            "SELECT COALESCE(SUM(t.total - t.paid), 0) FROM (SELECT b.invoice_no, MAX(b.invoice_total) AS total, SUM(b.amount_paid) AS paid " &
            "FROM billing_payments b JOIN revenue_transactions r ON r.billing_payment_id = b.id AND r.is_deleted = 0 AND r.is_duplicate = 0 GROUP BY b.invoice_no) t")
        Dim d As DashboardData = Dash(DashboardPeriod.Month)
        Dim arTotal As Decimal = arSql.Sum(Function(x) CDec(x("balance")))
        Check($"Receivables ₱{arTotal:#,##0.00} = Billing's own rows ₱{arBilling:#,##0.00} = dashboard tile ₱{d.Attention.ReceivableBalance:#,##0.00}",
              arTotal = arBilling AndAlso arTotal = d.Attention.ReceivableBalance)
        Dim pending As Decimal = Scalar(Of Decimal)(
            "SELECT COALESCE(SUM(t.total - t.paid), 0) FROM (SELECT invoice_no, MAX(invoice_total) AS total, SUM(amount_paid) AS paid FROM billing_payments " &
            "WHERE source_ref NOT IN (SELECT source_ref FROM revenue_transactions WHERE is_duplicate = 1) GROUP BY invoice_no) t")
        Console.WriteLine($"      (all of Billing's rows, incl. the 2 days not refreshed yet: ₱{pending:#,##0.00})")

        ' Phase 7.5: paid = the bill's verified, non-voided payments (worked out here without v_expense_balances); only verified
        ' bills with something left to pay are owed.
        Dim apSql As List(Of Dictionary(Of String, Object)) = Rows(
            "SELECT COALESCE(e.supplier_name, '(No supplier)') AS supplier, SUM(e.total_amount) AS owed, SUM(x.paid) AS paid, " &
            "       SUM(e.total_amount - x.paid) AS balance, " &
            "       SUM(CASE WHEN e.due_date < CURDATE() THEN e.total_amount - x.paid ELSE 0 END) AS overdue " &
            "FROM expense_transactions e " &
            "JOIN (SELECT t.id, (SELECT COALESCE(SUM(y.amount), 0) FROM expense_payments y WHERE y.expense_transaction_id = t.id " &
            "                      AND y.is_verified = 1 AND y.is_voided = 0) AS paid FROM expense_transactions t) x ON x.id = e.id " &
            "WHERE e.is_deleted = 0 AND e.is_duplicate = 0 AND e.is_verified = 1 AND e.total_amount - x.paid > 0 " &
            "GROUP BY e.supplier_id, COALESCE(e.supplier_name, '(No supplier)') ORDER BY balance DESC")
        Dim apView As Dictionary(Of String, Decimal) = Rows("SELECT supplier_name, balance FROM v_supplier_payables").
            ToDictionary(Function(x) CStr(x("supplier_name")), Function(x) CDec(x("balance")))
        For Each rw In apSql
            Console.WriteLine($"      {rw("supplier"),-34} owed {CDec(rw("owed")),12:#,##0.00}  paid {CDec(rw("paid")),12:#,##0.00}  balance {CDec(rw("balance")),12:#,##0.00}  overdue {CDec(rw("overdue")),10:#,##0.00}")
        Next
        Dim apMismatch As List(Of String) = apSql.Where(Function(x) Not apView.ContainsKey(CStr(x("supplier"))) OrElse apView(CStr(x("supplier"))) <> CDec(x("balance"))).
            Select(Function(x) CStr(x("supplier"))).ToList()
        Check($"{apSql.Count} suppliers / payees are owed money; each balance = v_supplier_payables",
              apMismatch.Count = 0 AndAlso apSql.Count = apView.Count, String.Join(", ", apMismatch))
        Dim apTotal As Decimal = apSql.Sum(Function(x) CDec(x("balance")))
        Dim apOverdue As Decimal = apSql.Sum(Function(x) CDec(x("overdue")))
        ' Inventory's own rows (total − what it says was paid) minus the later payments recorded in LenSync.
        Dim apStaging As Decimal = Scalar(Of Decimal)(
            "SELECT COALESCE(SUM(z.bal), 0) FROM (SELECT p.total_amount - LEAST(p.amount_paid, p.total_amount) " &
            "   - (SELECT COALESCE(SUM(y.amount), 0) FROM expense_payments y WHERE y.expense_transaction_id = e.id AND y.is_initial = 0 " &
            "        AND y.is_verified = 1 AND y.is_voided = 0) AS bal " &
            " FROM inventory_purchases p " &
            " JOIN expense_transactions e ON e.inventory_purchase_id = p.id AND e.is_deleted = 0 AND e.is_duplicate = 0 AND e.is_verified = 1) z WHERE z.bal > 0")
        Dim apOperating As Decimal = Scalar(Of Decimal)(
            "SELECT COALESCE(SUM(z.bal), 0) FROM (SELECT e.total_amount - (SELECT COALESCE(SUM(y.amount), 0) FROM expense_payments y " &
            "   WHERE y.expense_transaction_id = e.id AND y.is_verified = 1 AND y.is_voided = 0) AS bal FROM expense_transactions e " &
            " WHERE e.source = 'Operating' AND e.is_deleted = 0 AND e.is_duplicate = 0 AND e.is_verified = 1) z WHERE z.bal > 0")
        Check($"Payables ₱{apTotal:#,##0.00} (Inventory's own rows ₱{apStaging:#,##0.00} + operating ₱{apOperating:#,##0.00}) = dashboard tile ₱{d.Attention.PayableBalance:#,##0.00}, " &
              $"overdue ₱{apOverdue:#,##0.00} = ₱{d.Attention.OverduePayables:#,##0.00}",
              apTotal = d.Attention.PayableBalance AndAlso apTotal = apStaging + apOperating AndAlso apOverdue = d.Attention.OverduePayables)

        ' ---------------------------------------------------------------------------------------------
        Section($"4. Income Statement for {month.Item1:MMMM yyyy}: raw verified rows added up here = the report")
        Dim raw As List(Of Dictionary(Of String, Object)) = Rows(
            "SELECT 'Revenue' AS kind, la.name AS account, r.amount_paid AS amount FROM revenue_transactions r " &
            "JOIN revenue_categories c ON c.id = r.revenue_category_id JOIN ledger_accounts la ON la.id = c.account_id " &
            $"WHERE r.is_verified = 1 AND r.is_deleted = 0 AND r.is_duplicate = 0 AND r.amount_paid > 0 AND r.payment_date BETWEEN {r} " &
            "UNION ALL SELECT la.account_type, la.name, p.amount FROM expense_payments p JOIN expense_transactions e ON e.id = p.expense_transaction_id " &
            "JOIN expense_categories c ON c.id = e.expense_category_id JOIN ledger_accounts la ON la.id = c.account_id " &
            $"WHERE p.is_verified = 1 AND p.is_voided = 0 AND e.is_verified = 1 AND e.is_deleted = 0 AND e.is_duplicate = 0 AND p.payment_date BETWEEN {r} " &
            "  AND NOT EXISTS (SELECT 1 FROM fixed_assets fa WHERE fa.expense_transaction_id = e.id) " &
            "  AND la.account_type IN ('Cost of Services', 'Operating Expense') " &
            "UNION ALL SELECT la.account_type, la.name, IF(la.account_type = 'Revenue', l.credit - l.debit, l.debit - l.credit) FROM journal_entry_lines l " &
            "JOIN journal_entries je ON je.id = l.journal_entry_id JOIN ledger_accounts la ON la.id = l.account_id " &
            $"WHERE je.status = 'Posted' AND je.entry_date BETWEEN {r} AND la.account_type IN ('Revenue', 'Cost of Services', 'Operating Expense')")
        ' Added up in VB, row by row (not with SQL SUM).
        Dim byAccount As New SortedDictionary(Of String, Decimal)
        Dim rowCount As New Dictionary(Of String, Integer)
        For Each rw In raw
            Dim k As String = CStr(rw("kind")) & " | " & CStr(rw("account"))
            If Not byAccount.ContainsKey(k) Then byAccount(k) = 0D : rowCount(k) = 0
            byAccount(k) += CDec(rw("amount"))
            rowCount(k) += 1
        Next
        For Each k In byAccount.Keys
            Console.WriteLine($"      {k,-52} {rowCount(k),3} rows  {byAccount(k),12:#,##0.00}")
        Next
        Dim hRev As Decimal = byAccount.Where(Function(p) p.Key.StartsWith("Revenue")).Sum(Function(p) p.Value)
        Dim hCos As Decimal = byAccount.Where(Function(p) p.Key.StartsWith("Cost of Services")).Sum(Function(p) p.Value)
        Dim hOpx As Decimal = byAccount.Where(Function(p) p.Key.StartsWith("Operating Expense")).Sum(Function(p) p.Value)
        Console.WriteLine($"      by hand: Revenue {hRev:#,##0.00} − Cost of Services {hCos:#,##0.00} = Gross Profit {hRev - hCos:#,##0.00}; " &
                          $"− Operating Expenses {hOpx:#,##0.00} = Net {hRev - hCos - hOpx:#,##0.00}")
        Console.WriteLine($"      report:  Revenue {st.TotalRevenue:#,##0.00} − Cost of Services {st.CostOfServices:#,##0.00} = Gross Profit {st.GrossProfit:#,##0.00}; " &
                          $"− Operating Expenses {st.OperatingExpenses:#,##0.00} = Net {st.NetIncome:#,##0.00}")
        For Each l In st.Lines.Where(Function(x) x.Kind = StatementLineKind.Detail)
            Console.WriteLine($"      report line {l.Section,-18} {l.Label,-34} {l.Amount,12:#,##0.00}")
        Next
        Check("Revenue, Cost of Services, Gross Profit, Operating Expenses and Net match to the centavo",
              st.TotalRevenue = hRev AndAlso st.CostOfServices = hCos AndAlso st.GrossProfit = hRev - hCos AndAlso
              st.OperatingExpenses = hOpx AndAlso st.NetIncome = hRev - hCos - hOpx)
        Dim lineBad As New List(Of String)
        For Each l In st.Lines.Where(Function(x) x.Kind = StatementLineKind.Detail)
            Dim k As String = l.Section & " | " & Scalar(Of String)($"SELECT name FROM ledger_accounts WHERE id = {l.AccountId.Value}")
            If Not byAccount.ContainsKey(k) OrElse byAccount(k) <> l.Amount.Value Then lineBad.Add(l.Label)
        Next
        Check("every account line matches its hand total, and no hand total is missing from the report",
              lineBad.Count = 0 AndAlso Enumerable.Count(st.Lines, Function(q) q.Kind = StatementLineKind.Detail) = Enumerable.Count(byAccount, Function(p) p.Value <> 0D),
              String.Join(", ", lineBad))

        ' ---------------------------------------------------------------------------------------------
        Section("5. Staff: can record, cannot open Financial Reports, User Management, Settings or Journal Entries")
        LogIn(staff)
        Dim adminOnly As AppScreen() = {AppScreen.Reports, AppScreen.Users, AppScreen.Settings, AppScreen.JournalEntries}
        Check("the sidebar / Navigate rule refuses Reports, Users, Settings and Journal Entries for staff",
              adminOnly.All(Function(s) AppScreens.IsAdminOnly(s) AndAlso Not AppScreens.CanOpen(s)))
        Check("staff can open Dashboard, Income, Expenses and My Account",
              {AppScreen.Dashboard, AppScreen.Income, AppScreen.Expenses, AppScreen.MyAccount}.All(Function(s) AppScreens.CanOpen(s)))
        Using p As New ucSettings(Nothing, "Test")
            Dim refusal As String = Nothing
            Try
                SettingsRepository.GetAll()
            Catch ex As ActionRefusedException
                refusal = ex.Message
            End Try
            Check("the Settings screen re-checks the role (IsAllowed False, no section shown) and SettingsRepository.GetAll refuses staff",
                  Not p.IsAllowed AndAlso p.CurrentPanel Is Nothing AndAlso refusal IsNot Nothing, refusal)
        End Using
        Using um As New ucUserManagement(Nothing, "Test")
            Check("the real User Management screen (Phase 8) re-checks the role: refused for staff", Not um.IsAllowed)
        End Using
        Dim umRefused As Boolean = False
        Try
            UserManagementRepository.LoadPage()
        Catch ex As ActionRefusedException
            umRefused = True
        End Try
        Check("…and its repository refuses staff too (UserManagementRepository.LoadPage)", umRefused)
        Check("staff reach My Account (the real screen; their own row only)", AccountService.GetMyAccount().Id = staff.Id)
        Using rep As New ucFinancialReports(Nothing, "Test")
            Check("Financial Reports re-checks the role: refused for staff", Not rep.IsAllowed)
        End Using
        LogIn(admin)
        Check("…and the admin can open all of them", adminOnly.All(Function(s) AppScreens.CanOpen(s)))

        ' ---------------------------------------------------------------------------------------------
        Section("6. Unverified imports and likely duplicates are flagged on the dashboard (Needs attention)")
        Dim sqlCounts As Func(Of Integer()) = Function() {
            Scalar(Of Integer)("SELECT COUNT(*) FROM revenue_transactions WHERE is_deleted = 0 AND is_duplicate = 0 AND is_verified = 0 AND is_rejected = 0"),
            Scalar(Of Integer)("SELECT COUNT(*) FROM expense_transactions WHERE is_deleted = 0 AND is_duplicate = 0 AND is_verified = 0 AND is_rejected = 0"),
            Scalar(Of Integer)("SELECT COUNT(*) FROM revenue_transactions WHERE is_deleted = 0 AND is_duplicate = 1"),
            Scalar(Of Integer)("SELECT COUNT(*) FROM expense_transactions WHERE is_deleted = 0 AND is_duplicate = 1")}
        Dim a0 As AttentionCounts = Dash(DashboardPeriod.Month).Attention
        Dim c0 As Integer() = sqlCounts()
        Check($"dashboard: {a0.UnverifiedRevenue} income · {a0.UnverifiedExpenses} expense to verify, {a0.DuplicateRevenue} · {a0.DuplicateExpenses} likely duplicates = SQL",
              a0.UnverifiedRevenue = c0(0) AndAlso a0.UnverifiedExpenses = c0(1) AndAlso a0.DuplicateRevenue = c0(2) AndAlso a0.DuplicateExpenses = c0(3) AndAlso
              c0(0) > 0 AndAlso c0(1) > 0 AndAlso c0(2) = 1 AndAlso c0(3) = 1)
        Dim thisMonth As Tuple(Of Date, Date) = ReportPeriods.Range(ReportPeriodType.Monthly, Date.Today, fm, fd)
        Dim cur0 As IncomeStatement = FinancialService.BuildIncomeStatement(FinancialService.OptionsFor(ReportPeriodType.Monthly, thisMonth.Item1, thisMonth.Item2))
        Dim br As BillingImportResult = IntegrationService.RefreshFromBilling()
        Dim ir = IntegrationService.RefreshFromInventory()
        Dim a1 As AttentionCounts = Dash(DashboardPeriod.Month).Attention
        Console.WriteLine($"   Refresh: Billing {br.Summary} | Inventory {ir.Summary}")
        Check($"after Refresh the dashboard's to-verify counts go up by exactly the rows imported ({br.Imported} income, {ir.Imported} expense)",
              br.Imported > 0 AndAlso a1.UnverifiedRevenue = a0.UnverifiedRevenue + br.Imported AndAlso
              a1.UnverifiedExpenses = a0.UnverifiedExpenses + ir.Imported)
        Dim cur1 As IncomeStatement = FinancialService.BuildIncomeStatement(FinancialService.OptionsFor(ReportPeriodType.Monthly, thisMonth.Item1, thisMonth.Item2))
        Check($"…and this month's report totals don't move until they are verified (they are counted in its warning: {cur0.Excluded.Unverified} → {cur1.Excluded.Unverified})",
              cur1.TotalRevenue = cur0.TotalRevenue AndAlso cur1.CostOfServices = cur0.CostOfServices AndAlso cur1.OperatingExpenses = cur0.OperatingExpenses AndAlso
              cur1.Excluded.Unverified >= cur0.Excluded.Unverified + br.Imported)
    End Sub

#Region "Helpers"

    Private Function FindFact(st As IncomeStatement, source As String, sourceId As Integer, lineId As Integer?) As ReportFact
        Return st.Facts.FirstOrDefault(Function(f) f.Source = source AndAlso f.SourceId = sourceId AndAlso (Not lineId.HasValue OrElse f.LineId = lineId.Value))
    End Function

    ''' <summary>The account line whose drill-down holds the fact (found through GetDrillDown, as the screen does).</summary>
    Private Function LineOf(st As IncomeStatement, fact As ReportFact) As StatementLine
        If fact Is Nothing Then Return Nothing
        For Each l In st.Lines.Where(Function(x) x.Kind = StatementLineKind.Detail)
            If FinancialService.GetDrillDown(st, l.Key).Any(Function(f) f.Source = fact.Source AndAlso f.SourceId = fact.SourceId AndAlso f.LineId = fact.LineId) Then Return l
        Next
        Return Nothing
    End Function

    Private Function Dash(p As DashboardPeriod) As DashboardData
        Return DashboardRepository.Load(New DashboardRepository.Options With {
            .Period = p, .Today = Date.Today, .Method = FinancialService.Basis(_settings.AccountingMethod),
            .FiscalStartMonth = _settings.FiscalYearStartMonth, .FiscalStartDay = _settings.FiscalYearStartDay, .IncludeAdminItems = True})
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

    Private Function Scalar(Of T)(sql As String) As T
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                Dim v As Object = cmd.ExecuteScalar()
                If v Is Nothing OrElse IsDBNull(v) Then Return Nothing
                Return CType(Convert.ChangeType(v, GetType(T)), T)
            End Using
        End Using
    End Function

    Private Function Rows(sql As String) As List(Of Dictionary(Of String, Object))
        Dim list As New List(Of Dictionary(Of String, Object))
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                Using rd = cmd.ExecuteReader()
                    While rd.Read()
                        Dim d As New Dictionary(Of String, Object)(StringComparer.OrdinalIgnoreCase)
                        For i = 0 To rd.FieldCount - 1
                            d(rd.GetName(i)) = rd.GetValue(i)
                        Next
                        list.Add(d)
                    End While
                End Using
            End Using
        End Using
        Return list
    End Function

    Private Function Row1(sql As String) As Dictionary(Of String, Object)
        Return Rows(sql).First()
    End Function

    Private Function Ints(sql As String) As List(Of Integer)
        Return Rows(sql).Select(Function(x) Convert.ToInt32(x.Values.First())).ToList()
    End Function

#End Region
End Module
