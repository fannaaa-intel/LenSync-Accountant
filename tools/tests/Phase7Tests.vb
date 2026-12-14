Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Drawing
Imports System.Drawing.Printing
Imports System.IO
Imports System.Linq
Imports System.Reflection
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Windows.Forms
Imports ClosedXML.Excel
Imports LenSyncAccounting
Imports MySql.Data.MySqlClient
Imports PdfSharp.Pdf
Imports PdfSharp.Pdf.Content
Imports PdfSharp.Pdf.Content.Objects
Imports PdfSharp.Pdf.IO

' Phase 7 checks (Financial Reports: the Income Statement) against the TEST database (run.ps1 rebuilds it from
' schema.sql + seed.sql first). The statement's totals are compared with totals worked out here with independent
' SQL written from docs/REPORT_RULES.md (not ReportRules), with the dashboard for the same dates, and with
' its own drill-downs. Posting / reversing an adjustment, verifying, soft-deleting and voiding are done through
' the real repositories. Saved reports must not change. Staff are refused. Exports are written to
' LENSYNC_SAMPLES (tools\samples) and opened again. Exit code = failures.
Module Phase7Tests
    Private _passed As Integer
    Private _failed As Integer
    Private _settings As StudioSettings
    Private _out As String

    <STAThread>
    Sub Main()
        Console.OutputEncoding = Encoding.UTF8
        Application.EnableVisualStyles()
        Console.WriteLine("database: " & Db.DatabaseName)
        If Not Db.DatabaseName.EndsWith("_test", StringComparison.OrdinalIgnoreCase) Then
            Console.Error.WriteLine("Refusing to run: these tests change data. Point the config at a *_test database.")
            Environment.Exit(99)
        End If
        _out = Environment.GetEnvironmentVariable("LENSYNC_SAMPLES")
        If String.IsNullOrEmpty(_out) Then _out = Path.Combine(Path.GetTempPath(), "LenSyncPhase7Tests")
        Directory.CreateDirectory(_out)
        Dim watchdog As New Thread(Sub()
                                       Thread.Sleep(TimeSpan.FromMinutes(6))
                                       Console.WriteLine("FAILED: Phase 7 tests timed out after 6 minutes")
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
        Dim today As Date = Date.Today
        Dim month As Tuple(Of Date, Date) = ReportPeriods.Range(ReportPeriodType.Monthly, today, fm, fd)
        Dim quarter As Tuple(Of Date, Date) = ReportPeriods.Range(ReportPeriodType.Quarterly, today, fm, fd)
        Dim year As Tuple(Of Date, Date) = ReportPeriods.Range(ReportPeriodType.Annual, today, fm, fd)
        Console.WriteLine($"   fiscal year starts {fm}/{fd}; month {month.Item1:yyyy-MM-dd}..{month.Item2:yyyy-MM-dd}, " &
                          $"quarter {quarter.Item1:yyyy-MM-dd}..{quarter.Item2:yyyy-MM-dd}")

        ' ---------------------------------------------------------------------------------------------
        Section("1. Periods: Daily, Monthly, fiscal Quarterly and Annual")
        Dim d As Tuple(Of Date, Date) = ReportPeriods.Range(ReportPeriodType.Daily, New Date(2026, 3, 15), 7, 1)
        Check("Daily = that day", d.Item1 = New Date(2026, 3, 15) AndAlso d.Item2 = d.Item1)
        Dim m As Tuple(Of Date, Date) = ReportPeriods.Range(ReportPeriodType.Monthly, New Date(2024, 2, 10), 7, 1)
        Check("Monthly = calendar month (Feb 2024 has 29 days)", m.Item1 = New Date(2024, 2, 1) AndAlso m.Item2 = New Date(2024, 2, 29))
        Dim q As Tuple(Of Date, Date) = ReportPeriods.Range(ReportPeriodType.Quarterly, New Date(2026, 3, 15), 7, 1)
        Check("fiscal year from Jul 1: Mar 15 is in Q3 = Jan 1 – Mar 31", q.Item1 = New Date(2026, 1, 1) AndAlso q.Item2 = New Date(2026, 3, 31),
              $"{q.Item1:yyyy-MM-dd}..{q.Item2:yyyy-MM-dd}")
        Check("…described as Q3 FY 2025–26", ReportPeriods.Describe(ReportPeriodType.Quarterly, q.Item1, q.Item2, 7, 1).StartsWith("Q3 FY 2025–26"),
              ReportPeriods.Describe(ReportPeriodType.Quarterly, q.Item1, q.Item2, 7, 1))
        Dim a As Tuple(Of Date, Date) = ReportPeriods.Range(ReportPeriodType.Annual, New Date(2026, 3, 15), 7, 1)
        Check("Annual = Jul 1, 2025 – Jun 30, 2026", a.Item1 = New Date(2025, 7, 1) AndAlso a.Item2 = New Date(2026, 6, 30))
        Dim cal As Tuple(Of Date, Date) = ReportPeriods.Range(ReportPeriodType.Quarterly, New Date(2026, 12, 7), 1, 1)
        Check("calendar fiscal year: Dec 7 is in Q4 = Oct 1 – Dec 31", cal.Item1 = New Date(2026, 10, 1) AndAlso cal.Item2 = New Date(2026, 12, 31))

        ' ---------------------------------------------------------------------------------------------
        Section("2. Independent SQL totals = the report (this month and this fiscal quarter)")
        Dim monthSt As IncomeStatement = FinancialService.BuildIncomeStatement(FinancialService.OptionsFor(ReportPeriodType.Monthly, month.Item1, month.Item2))
        CompareWithSql("month", monthSt)
        Dim quarterSt As IncomeStatement = FinancialService.BuildIncomeStatement(FinancialService.OptionsFor(ReportPeriodType.Quarterly, quarter.Item1, quarter.Item2))
        CompareWithSql("quarter", quarterSt)
        Check("the month has revenue and expenses to report (seed data)", monthSt.TotalRevenue > 0D AndAlso monthSt.OperatingExpenses > 0D)
        Dim annualSt As IncomeStatement = FinancialService.BuildIncomeStatement(FinancialService.OptionsFor(ReportPeriodType.Annual, year.Item1, year.Item2))
        CompareWithSql("fiscal year", annualSt)
        Dim excludedSql As Integer = Scalar(Of Integer)(
            $"SELECT (SELECT COUNT(*) FROM revenue_transactions WHERE is_deleted = 0 AND is_rejected = 0 AND (is_verified = 0 OR is_duplicate = 1) AND amount_paid > 0 {Range("payment_date", month)}) + " &
            "(SELECT COUNT(*) FROM expense_payments p JOIN expense_transactions e ON e.id = p.expense_transaction_id " &
            "  WHERE p.is_voided = 0 AND p.is_rejected = 0 AND e.is_deleted = 0 AND e.is_rejected = 0 AND (p.is_verified = 0 OR e.is_verified = 0 OR e.is_duplicate = 1) " &
            $"   AND NOT EXISTS (SELECT 1 FROM fixed_assets fa WHERE fa.expense_transaction_id = e.id) {Range("p.payment_date", month)}) + " &
            $"(SELECT COUNT(*) FROM journal_entries WHERE status = 'Draft' {Range("entry_date", month)})")
        Check($"warning counts what was left out ({monthSt.Excluded.Total} = SQL {excludedSql})", monthSt.Excluded.Total = excludedSql AndAlso
              (excludedSql = 0 OrElse monthSt.Excluded.WarningText().Contains("not included")), monthSt.Excluded.WarningText())

        ' ---------------------------------------------------------------------------------------------
        Section("3. Arithmetic, to the centavo")
        For Each st In {monthSt, quarterSt, annualSt}
            Dim name As String = st.PeriodLabel
            Check($"{name}: Revenue − Cost of Services = Gross Profit", st.TotalRevenue - st.CostOfServices = st.GrossProfit)
            Check($"{name}: Gross Profit − Operating Expenses = Net Income", st.GrossProfit - st.OperatingExpenses = st.NetIncome)
            Check($"{name}: total lines match the totals",
                  st.FindLine(FinancialService.KeyTotalRevenue).Amount = st.TotalRevenue AndAlso st.FindLine(FinancialService.KeyTotalCost).Amount = st.CostOfServices AndAlso
                  st.FindLine(FinancialService.KeyGrossProfit).Amount = st.GrossProfit AndAlso st.FindLine(FinancialService.KeyTotalOpex).Amount = st.OperatingExpenses AndAlso
                  st.FindLine(FinancialService.KeyNetIncome).Amount = st.NetIncome)
            Dim sectionsOk As Boolean = True
            For Each sec In {Tuple.Create(ReportRules.KindRevenue, st.TotalRevenue), Tuple.Create(ReportRules.KindCostOfServices, st.CostOfServices),
                             Tuple.Create(ReportRules.KindOperatingExpense, st.OperatingExpenses)}
                Dim details As Decimal = st.Lines.Where(Function(l) l.Section = sec.Item1 AndAlso l.Kind = StatementLineKind.Detail).Sum(Function(l) l.Amount.Value)
                If details <> sec.Item2 Then sectionsOk = False
            Next
            Check($"{name}: section lines add up to their totals", sectionsOk)
            Dim subOk As Boolean = True
            For Each det In st.Lines.Where(Function(l) l.Kind = StatementLineKind.Detail AndAlso l.Section = ReportRules.KindRevenue)
                Dim subs = st.Lines.Where(Function(l) l.Kind = StatementLineKind.SubDetail AndAlso l.AccountId = det.AccountId).ToList()
                If subs.Count > 0 AndAlso subs.Sum(Function(l) l.Amount.Value) <> det.Amount.Value Then subOk = False
            Next
            Check($"{name}: services under each revenue category add up to it", subOk)
            Dim pctOk As Boolean = st.TotalRevenue = 0D OrElse
                (st.FindLine(FinancialService.KeyTotalRevenue).PercentOfRevenue = 1D AndAlso
                 st.Lines.Where(Function(l) l.PercentOfRevenue.HasValue).All(Function(l) l.PercentOfRevenue.Value = l.Amount.Value / st.TotalRevenue))
            Check($"{name}: % of revenue = line ÷ Total Revenue (Total Revenue = 100.0%)", pctOk)
            Check($"{name}: order Revenue → Cost of Services → Gross Profit → Operating Expenses → Net",
                  Ordered(st, {"HEAD:REV", FinancialService.KeyTotalRevenue, "HEAD:COS", FinancialService.KeyTotalCost, FinancialService.KeyGrossProfit,
                               "HEAD:OPX", FinancialService.KeyTotalOpex, FinancialService.KeyNetIncome}))
        Next

        ' ---------------------------------------------------------------------------------------------
        Section("4. Dashboard Month / Year = the report for the same dates")
        For Each p In {DashboardPeriod.Month, DashboardPeriod.Year}
            Dim dd As DashboardData = Dash(p)
            Dim range As PeriodRange = PeriodRange.For(p, today, fm, fd)
            Dim st As IncomeStatement = FinancialService.BuildIncomeStatement(
                FinancialService.OptionsFor(ReportPeriodType.Custom, range.Start, range.EndExclusive.AddDays(-1)))
            Check($"{p} ({range.Start:yyyy-MM-dd}..{range.EndExclusive.AddDays(-1):yyyy-MM-dd}): revenue {dd.Current.Revenue:#,##0.00}, " &
                  $"expenses {dd.Current.Expenses:#,##0.00}, net {dd.Current.NetIncome:#,##0.00} match",
                  dd.Current.Revenue = st.TotalRevenue AndAlso dd.Current.CostOfServices = st.CostOfServices AndAlso
                  dd.Current.OperatingExpenses = st.OperatingExpenses AndAlso dd.Current.NetIncome = st.NetIncome,
                  $"report {st.TotalRevenue:#,##0.00} / {st.CostOfServices + st.OperatingExpenses:#,##0.00} / {st.NetIncome:#,##0.00}")
        Next

        ' ---------------------------------------------------------------------------------------------
        Section("5. Every line's drill-down adds up to the line")
        For Each st In {monthSt, quarterSt}
            Dim bad As New List(Of String)
            Dim n As Integer = 0
            For Each l In st.Lines.Where(Function(x) x.CanDrillDown)
                Dim rows As List(Of ReportFact) = FinancialService.GetDrillDown(st, l.Key)
                n += 1
                If rows.Sum(Function(r) r.Amount) <> l.Amount.Value OrElse rows.Count <> l.FactCount Then bad.Add($"{l.Key}: {rows.Sum(Function(r) r.Amount)} vs {l.Amount.Value}")
                Dim snap As List(Of ReportFact) = FinancialService.DrillDownFromSnapshot(st, l.Key)
                If snap.Sum(Function(r) r.Amount) <> l.Amount.Value Then bad.Add($"{l.Key} (snapshot)")
            Next
            Check($"{st.PeriodLabel}: {n} lines, live and snapshot drill-downs = line amounts", bad.Count = 0 AndAlso n > 8, String.Join("; ", bad))
        Next
        Dim netRows As List(Of ReportFact) = FinancialService.GetDrillDown(monthSt, FinancialService.KeyNetIncome)
        Check("Net Income drill-down: income rows positive, expense rows negative",
              netRows.Where(Function(r) r.Kind = ReportRules.KindRevenue).All(Function(r) r.Amount > 0D OrElse r.Source = ReportRules.SourceJournal) AndAlso
              netRows.Where(Function(r) r.Kind <> ReportRules.KindRevenue AndAlso r.Source <> ReportRules.SourceJournal).All(Function(r) r.Amount < 0D))
        Dim lineRows As List(Of frmReportLineDetails.DetailRow) = frmReportLineDetails.LoadRows(monthSt, monthSt.FindLine(FinancialService.KeyTotalOpex))
        Check("the drill-down dialog's rows add up to Total Operating Expenses", lineRows.Sum(Function(r) r.Amount) = monthSt.OperatingExpenses)

        ' ---------------------------------------------------------------------------------------------
        Section("6. Generate saves a snapshot to report_history with an audit row")
        Dim auditStart As Long = Scalar(Of Long)("SELECT COALESCE(MAX(id), 0) FROM audit_log")
        Dim saved As IncomeStatement = FinancialService.Generate(FinancialService.OptionsFor(ReportPeriodType.Monthly, month.Item1, month.Item2))
        Console.WriteLine($"   saved {saved.ReportNo} (id {saved.HistoryId})")
        Check("report no. RPT-000001 from document_sequences", saved.ReportNo = "RPT-000001" AndAlso
              Scalar(Of Integer)("SELECT next_no FROM document_sequences WHERE doc_type = 'RPT'") = 2, saved.ReportNo)
        Check("the row has the five totals, basis and excluded count", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM report_history WHERE id = {saved.HistoryId} AND total_revenue = {Sql(saved.TotalRevenue)} AND cost_of_services = {Sql(saved.CostOfServices)} " &
              $"AND gross_profit = {Sql(saved.GrossProfit)} AND operating_expenses = {Sql(saved.OperatingExpenses)} AND net_income = {Sql(saved.NetIncome)} " &
              $"AND accounting_method = 'Cash' AND requested_method = 'Cash' AND excluded_items = {saved.Excluded.Total} AND period_type = 'Monthly' " &
              $"AND generated_by = {admin.Id}") = 1)
        Check("one Generate audit row on report_history with the report's id", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM audit_log WHERE id > {auditStart} AND action = 'Generate' AND table_name = 'report_history' AND record_id = {saved.HistoryId}") = 1)
        Dim trig As Integer = 0
        Try
            Exec($"UPDATE report_history SET net_income = 0 WHERE id = {saved.HistoryId}")
        Catch ex As MySqlException
            trig = ex.Number
        End Try
        Check("a saved report can't be updated (trigger, error 1644)", trig = 1644, "error " & trig)
        trig = 0
        Try
            Exec($"DELETE FROM report_history WHERE id = {saved.HistoryId}")
        Catch ex As MySqlException
            trig = ex.Number
        End Try
        Check("…or deleted", trig = 1644, "error " & trig)

        ' ---------------------------------------------------------------------------------------------
        Section("7. Draft, Void, unverified and soft-deleted items have no effect")
        Dim base As IncomeStatement = Build(month)
        Dim opts As ExpenseFormOptions = ExpenseRepository.LoadFormOptions()
        Dim opCat As ExpenseCategoryItem = opts.Categories.First(Function(c) c.IsActive AndAlso c.AppliesTo <> ExpenseRules.SourceInventory AndAlso
                                                                         c.AccountType = ReportRules.KindOperatingExpense)
        Dim pay As LookupOption = opts.Methods.First()
        Dim payable As LedgerAccount = opts.Accounts.First(Function(x) x.Code = ExpenseRepository.AccountsPayableCode)
        Dim newExp As Tuple(Of Integer, String) = ExpenseRepository.AddOperating(New OperatingExpenseInput With {
            .ExpenseDate = today, .ExpenseName = "Phase 7 test: generator fuel", .CategoryId = opCat.Id, .Amount = 777.77D,
            .PaymentStatus = ExpenseRules.StatusPaid, .MethodId = pay.Id, .Payee = "Test station"})
        Dim s1 As IncomeStatement = Build(month)
        Check($"an unverified expense ({newExp.Item2}, ₱777.77) changes nothing", SameTotals(base, s1))
        Check("…but is counted in the warning", s1.Excluded.Unverified = base.Excluded.Unverified + 1)
        Dim excluded As List(Of ExcludedItem) = FinancialService.GetExcludedItems(s1)
        Check("…and listed by the warning's link", excluded.Any(Function(x) x.RefNo = newExp.Item2 AndAlso x.Reason = "Pending" AndAlso x.Amount = 777.77D))
        ExpenseRepository.SoftDelete(newExp.Item1, "Phase 7 test: entered twice")
        Dim s2 As IncomeStatement = Build(month)
        Check("soft-deleting it changes nothing, and it leaves the warning", SameTotals(base, s2) AndAlso s2.Excluded.Unverified = base.Excluded.Unverified)

        Dim revId As Integer = Scalar(Of Integer)(
            $"SELECT r.id FROM revenue_transactions r WHERE r.is_verified = 1 AND r.is_deleted = 0 AND r.is_duplicate = 0 AND r.amount_paid > 0 {Range("r.payment_date", month)} ORDER BY r.id LIMIT 1")
        Dim revAmt As Decimal = Scalar(Of Decimal)($"SELECT amount_paid FROM revenue_transactions WHERE id = {revId}")
        Exec($"UPDATE revenue_transactions SET is_deleted = 1, deleted_at = NOW(), deleted_by = {admin.Id} WHERE id = {revId}")
        Dim s3 As IncomeStatement = Build(month)
        Check($"a soft-deleted verified payment (₱{revAmt:#,##0.00}) drops out of revenue", s3.TotalRevenue = base.TotalRevenue - revAmt)
        Exec($"UPDATE revenue_transactions SET is_deleted = 0, deleted_at = NULL, deleted_by = NULL WHERE id = {revId}")
        Check("…and is back when restored", SameTotals(base, Build(month)))

        ' An unverified payment anywhere in this fiscal quarter (open period): verifying it adds exactly its amount.
        Dim unvId As Integer = Scalar(Of Integer)(
            $"SELECT r.id FROM revenue_transactions r WHERE r.is_verified = 0 AND r.is_deleted = 0 AND r.is_duplicate = 0 AND r.amount_paid > 0 {Range("r.payment_date", quarter)} " &
            "AND NOT EXISTS (SELECT 1 FROM accounting_periods ap WHERE ap.status = 'Closed' AND r.payment_date BETWEEN ap.start_date AND ap.end_date) ORDER BY r.id LIMIT 1")
        Check("the seed has an unverified payment this quarter", unvId > 0)
        If unvId > 0 Then
            Dim q0 As IncomeStatement = Build(quarter)
            Dim unvAmt As Decimal = Scalar(Of Decimal)($"SELECT amount_paid FROM revenue_transactions WHERE id = {unvId}")
            Dim vr As RevenueActionResult = RevenueRepository.Approve({unvId})
            Dim q1 As IncomeStatement = Build(quarter)
            Check($"verifying an unverified payment (₱{unvAmt:#,##0.00}) adds exactly that to the quarter's revenue and net income",
                  vr.Done.Count = 1 AndAlso q1.TotalRevenue = q0.TotalRevenue + unvAmt AndAlso q1.NetIncome = q0.NetIncome + unvAmt AndAlso
                  q1.Excluded.Unverified = q0.Excluded.Unverified - 1, String.Join(" ", vr.Refused))
            base = Build(month)
        End If
        ' A new expense this month, then verified: it counts from then on (and the saved RPT-000001 is now out of date).
        Dim exp2 As Tuple(Of Integer, String) = ExpenseRepository.AddOperating(New OperatingExpenseInput With {
            .ExpenseDate = today, .ExpenseName = "Phase 7 test: water refill", .CategoryId = opCat.Id, .Amount = 123.45D,
            .PaymentStatus = ExpenseRules.StatusPaid, .MethodId = pay.Id, .Payee = "Test water station"})
        Dim ev As ExpenseActionResult = ExpenseRepository.Approve({exp2.Item1})
        Dim s4 As IncomeStatement = Build(month)
        Check($"verifying a new expense ({exp2.Item2}, ₱123.45) adds exactly that to Operating Expenses",
              ev.Done.Count = 1 AndAlso s4.OperatingExpenses = base.OperatingExpenses + 123.45D AndAlso s4.NetIncome = base.NetIncome - 123.45D AndAlso
              s4.Excluded.Unverified = base.Excluded.Unverified, String.Join(" ", ev.Refused))
        base = s4

        ' ---------------------------------------------------------------------------------------------
        Section("8. Post an adjustment: the report moves; reverse it: the report is restored")
        Dim expId As Integer = Scalar(Of Integer)(
            "SELECT e.id FROM expense_transactions e JOIN expense_categories ec ON ec.id = e.expense_category_id JOIN ledger_accounts la ON la.id = ec.account_id " &
            "WHERE e.is_verified = 1 AND e.is_duplicate = 0 AND e.is_deleted = 0 AND e.source = 'Operating' " &
            "AND EXISTS (SELECT 1 FROM v_expense_balances b WHERE b.expense_id = e.id AND b.payment_status = 'Paid') " &
            "AND la.account_type = 'Operating Expense' " &
            "AND NOT EXISTS (SELECT 1 FROM accounting_periods ap WHERE ap.status = 'Closed' AND e.expense_date BETWEEN ap.start_date AND ap.end_date) " &
            "AND NOT EXISTS (SELECT 1 FROM expense_adjustments x WHERE x.expense_transaction_id = e.id) ORDER BY e.id DESC LIMIT 1")
        Dim book As ExpenseBookState = ExpenseRepository.GetBookState(expId)
        Const Delta As Decimal = 250.25D
        Dim jeNo As String = ExpenseRepository.CreateAdjustment(New ExpenseAdjustmentInput With {
            .ExpenseId = expId, .AdjustmentType = ExpenseRules.AdjustAmount, .NewAmount = book.BookedAmount + Delta,
            .BalancingAccountId = payable.Id, .EntryDate = today, .Reason = "Phase 7 test: late fee"})
        Dim jeId As Integer = Scalar(Of Integer)($"SELECT id FROM journal_entries WHERE entry_no = '{jeNo}'")
        Dim s5 As IncomeStatement = Build(month)
        Check($"Draft {jeNo} changes nothing", SameTotals(base, s5))
        Check("…and is counted as a draft journal entry in the warning", s5.Excluded.DraftJournals = base.Excluded.DraftJournals + 1,
              s5.Excluded.WarningText())
        JournalRepository.Post(jeId)
        Dim s6 As IncomeStatement = Build(month)
        Check($"posted: Operating Expenses +{Delta:#,##0.00}, Net Income −{Delta:#,##0.00}",
              s6.OperatingExpenses = base.OperatingExpenses + Delta AndAlso s6.NetIncome = base.NetIncome - Delta AndAlso s6.TotalRevenue = base.TotalRevenue,
              $"{base.OperatingExpenses} → {s6.OperatingExpenses}")
        Dim jeFacts As List(Of ReportFact) = s6.Facts.Where(Function(f) f.Source = ReportRules.SourceJournal AndAlso f.SourceId = jeId).ToList()
        Check($"its journal line is a fact on the expense's account ({jeFacts.Count} line, ₱{jeFacts.Sum(Function(f) f.Amount):#,##0.00})",
              jeFacts.Count = 1 AndAlso jeFacts(0).Amount = Delta AndAlso jeFacts(0).Kind = ReportRules.KindOperatingExpense)
        CompareWithSql("month after posting", s6)
        Dim afterPostSaved As IncomeStatement = FinancialService.Generate(FinancialService.OptionsFor(ReportPeriodType.Monthly, month.Item1, month.Item2))
        Dim revNo As String = JournalRepository.Reverse(jeId, "Phase 7 test: fee waived")
        Dim s7 As IncomeStatement = Build(month)
        Check($"reversed by {revNo}: totals are back where they were", SameTotals(base, s7),
              $"{base.OperatingExpenses} vs {s7.OperatingExpenses}")
        Check("…both entries are listed under the line (netting to zero)",
              s7.Facts.Where(Function(f) f.Source = ReportRules.SourceJournal AndAlso (f.RefNo = jeNo OrElse f.RefNo = revNo)).Sum(Function(f) f.Amount) = 0D AndAlso
              s7.Facts.Any(Function(f) f.RefNo = revNo))
        Dim voidId As Integer = Scalar(Of Integer)(
            "SELECT j.id FROM journal_entries j WHERE j.status = 'Draft' " &
            "AND NOT EXISTS (SELECT 1 FROM accounting_periods ap WHERE ap.status = 'Closed' AND j.entry_date BETWEEN ap.start_date AND ap.end_date) ORDER BY j.id LIMIT 1")
        Check("the seed has a Draft journal entry to void", voidId > 0)
        If voidId > 0 Then JournalRepository.Void(voidId, "Phase 7 test: not needed")
        Dim s8 As IncomeStatement = Build(month)
        Dim draftsLeft As Integer = Scalar(Of Integer)($"SELECT COUNT(*) FROM journal_entries WHERE status = 'Draft' {Range("entry_date", month)}")
        Check("a voided draft changes nothing and leaves the warning", SameTotals(base, s8) AndAlso s8.Excluded.DraftJournals = draftsLeft,
              $"{s8.Excluded.DraftJournals} vs {draftsLeft}")

        ' ---------------------------------------------------------------------------------------------
        Section("9. Saved reports stay as they were saved")
        Dim reopened As IncomeStatement = FinancialService.OpenHistory(saved.HistoryId)
        Check($"{saved.ReportNo} reopens with its saved totals although the data changed since",
              SameTotals(saved, reopened) AndAlso reopened.FromHistory AndAlso reopened.ReportNo = saved.ReportNo AndAlso Not SameTotals(saved, s8))
        Check("…every line and fact as saved", FinancialService.ToJson(reopened) = FinancialService.ToJson(saved))
        Dim snapOpex As List(Of ReportFact) = FinancialService.DrillDownFromSnapshot(reopened, FinancialService.KeyTotalOpex)
        Check("…its drill-downs show what was counted then", snapOpex.Sum(Function(f) f.Amount) = saved.OperatingExpenses AndAlso
              Not snapOpex.Any(Function(f) f.RefNo = jeNo))
        Dim reopenedPost As IncomeStatement = FinancialService.OpenHistory(afterPostSaved.HistoryId)
        Check($"{afterPostSaved.ReportNo} (after posting) still includes {jeNo} after the reversal",
              reopenedPost.OperatingExpenses = s6.OperatingExpenses AndAlso reopenedPost.Facts.Any(Function(f) f.RefNo = jeNo) AndAlso
              Not reopenedPost.Facts.Any(Function(f) f.RefNo = revNo))
        Check("opening it wrote a View audit row", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM audit_log WHERE id > {auditStart} AND action = 'View' AND table_name = 'report_history' AND record_id = {saved.HistoryId}") >= 1)
        Dim regen As IncomeStatement = FinancialService.Generate(FinancialService.OptionsFor(reopened.PeriodType, reopened.StartDate, reopened.EndDate), saved.HistoryId)
        Check($"Regenerate saves a new report ({regen.ReportNo}) with today's data, linked to {saved.ReportNo}",
              regen.ReportNo <> saved.ReportNo AndAlso regen.RegeneratedFromNo = saved.ReportNo AndAlso SameTotals(regen, s8) AndAlso
              Scalar(Of Integer)($"SELECT regenerated_from_id FROM report_history WHERE id = {regen.HistoryId}") = saved.HistoryId)
        Check("…and the old one is unchanged", SameTotals(FinancialService.OpenHistory(saved.HistoryId), saved))
        Dim hist As List(Of ReportHistoryItem) = FinancialService.ListHistory("")
        Check($"View Report History lists {hist.Count} reports, newest first", hist.Count = 3 AndAlso hist(0).ReportNo = regen.ReportNo AndAlso
              hist(0).RegeneratedFromNo = saved.ReportNo, String.Join(", ", hist.Select(Function(h) h.ReportNo)))
        Check("search by report no.", FinancialService.ListHistory(saved.ReportNo).Select(Function(h) h.ReportNo).SequenceEqual({saved.ReportNo}))
        Check("search by month name", FinancialService.ListHistory(month.Item1.ToString("MMMM yyyy", Globalization.CultureInfo.InvariantCulture)).Count = 3)
        Check("search by a date inside the range", FinancialService.ListHistory(today.ToString("yyyy-MM-dd")).Count = 3)
        Check("search by user", FinancialService.ListHistory(admin.Username).Count = 3 AndAlso FinancialService.ListHistory("staff1").Count = 0)
        Check("a search with % or _ matches literally", FinancialService.ListHistory("%").Count = 0 AndAlso FinancialService.ListHistory("_").Count = 0)

        ' ---------------------------------------------------------------------------------------------
        Section("10. Basis: cash only; accrual is greyed out")
        Dim threw As Boolean = False
        Try
            ReportRules.FactsSql(AccountingMethod.Accrual)
        Catch ex As NotSupportedException
            threw = True
        End Try
        Check("ReportRules refuses accrual (NotSupportedException)", threw)
        Check("FinancialService.Basis(""Accrual"") = Cash", FinancialService.Basis("Accrual") = AccountingMethod.Cash)
        Dim accOpts As FinancialService.StatementOptions = FinancialService.OptionsFor(ReportPeriodType.Monthly, month.Item1, month.Item2)
        accOpts.RequestedMethod = "Accrual"
        Dim acc As IncomeStatement = FinancialService.BuildIncomeStatement(accOpts)
        Check("with Settings on Accrual the report is cash and says so", acc.Basis = AccountingMethod.Cash AndAlso acc.RequestedBasis = AccountingMethod.Accrual AndAlso
              SameTotals(acc, s8) AndAlso acc.BasisDescription.Contains("Accrual"), acc.BasisDescription)

        ' ---------------------------------------------------------------------------------------------
        Dim closedName As String = Scalar(Of String)("SELECT period_name FROM accounting_periods WHERE status = 'Closed' ORDER BY start_date LIMIT 1")
        Dim closedStart As Date = Scalar(Of Date)("SELECT start_date FROM accounting_periods WHERE status = 'Closed' ORDER BY start_date LIMIT 1")
        Section($"11. Closed period badge ({closedName})")
        Dim closedSt As IncomeStatement = Build(ReportPeriods.Range(ReportPeriodType.Monthly, closedStart, fm, fd))
        Check($"a report on {closedName} names it as closed", closedSt.ClosedPeriods.Contains(closedName), String.Join(", ", closedSt.ClosedPeriods))
        Check("this month's report touches no closed period", s8.ClosedPeriods.Count = 0)
        CompareWithSql(closedName, closedSt)

        ' ---------------------------------------------------------------------------------------------
        Section("12. Screen: filters, Generate off the UI thread, statement grid")
        Dim studio As String = Scalar(Of String)("SELECT studio_name FROM studio_settings WHERE id = 1")
        Dim screen As New ucFinancialReports(NavContexts.GenerateReport, studio)
        Dim host As Form = MakeHost(screen)
        WaitFor(Function() screen.SettingsLoaded, "settings")
        Check("opens as admin with this month filled in", screen.IsAllowed AndAlso screen.PeriodType = ReportPeriodType.Monthly AndAlso
              screen.StartDate = month.Item1 AndAlso screen.EndDate = month.Item2, $"{screen.StartDate:yyyy-MM-dd}..{screen.EndDate:yyyy-MM-dd}")
        screen.SetFilters(ReportPeriodType.Quarterly, today)
        Check("Quarterly fills the fiscal quarter", screen.StartDate = quarter.Item1 AndAlso screen.EndDate = quarter.Item2)
        screen.SetFilters(ReportPeriodType.Monthly, today)
        Dim before As Integer = Scalar(Of Integer)("SELECT COUNT(*) FROM report_history")
        ' Await captures the context when GenerateNow starts: make it the WinForms one (showing the host form can
        ' leave a plain SynchronizationContext here), so the statement is shown on this thread and not on the thread pool.
        SynchronizationContext.SetSynchronizationContext(New WindowsFormsSynchronizationContext())
        screen.GenerateNow()
        WaitFor(Function() screen.Statement IsNot Nothing, "generate")
        Pump(300)
        Dim shown As IncomeStatement = screen.Statement
        Check("Generate shows the statement and saves it", shown IsNot Nothing AndAlso SameTotals(shown, s8) AndAlso
              Scalar(Of Integer)("SELECT COUNT(*) FROM report_history") = before + 1)
        Dim grid As DataGridView = screen.Grid
        Check("one grid row per statement line: Line, Amount, % of Revenue", shown IsNot Nothing AndAlso grid.Rows.Count = shown.Lines.Count AndAlso
              grid.Columns.Count = 3 AndAlso grid.Columns(2).HeaderText = "% of Revenue")
        Dim netRow As DataGridViewRow = grid.Rows.Cast(Of DataGridViewRow)().FirstOrDefault(Function(r) CType(r.Tag, StatementLine).Key = FinancialService.KeyNetIncome)
        Check("Net Income row shows the amount as ₱…", netRow IsNot Nothing AndAlso CStr(netRow.Cells(1).Value) = Formatters.StatementPeso(shown.NetIncome),
              If(netRow Is Nothing, "", CStr(netRow.Cells(1).Value)))
        host.Close()

        ' ---------------------------------------------------------------------------------------------
        Section("13. Export: Excel and PDF, negatives in red parentheses, audit on the report")
        ' A big verified expense today makes this month a net loss.
        Dim big As Tuple(Of Integer, String) = ExpenseRepository.AddOperating(New OperatingExpenseInput With {
            .ExpenseDate = today, .ExpenseName = "Phase 7 test: new studio lighting", .CategoryId = opCat.Id, .Amount = 5000000D,
            .PaymentStatus = ExpenseRules.StatusPaid, .MethodId = pay.Id, .Payee = "Test supplier"})
        ExpenseRepository.Approve({big.Item1})
        Dim loss As IncomeStatement = FinancialService.Generate(FinancialService.OptionsFor(ReportPeriodType.Monthly, month.Item1, month.Item2))
        Check($"a net loss is labelled Net Loss ({Formatters.StatementPeso(loss.NetIncome)})", loss.IsLoss AndAlso
              loss.FindLine(FinancialService.KeyNetIncome).Label = "Net Loss" AndAlso Formatters.StatementPeso(loss.NetIncome).StartsWith("(₱"))
        Dim table As ExportTable = ucFinancialReports.BuildExportTable(loss)
        Check("export table: Line / Amount / % of Revenue, one row per line, admin only, on report_history",
              table.Columns.Select(Function(c) c.Header).SequenceEqual({"Line", "Amount", "% of Revenue"}) AndAlso table.Rows.Count = loss.Lines.Count AndAlso
              table.RequiresAdmin AndAlso table.SourceTable = "report_history" AndAlso table.SourceRecordId = loss.HistoryId)
        Check("rows are marked: sections, subtotals, the bottom line",
              table.Rows.Where(Function(r) r.Mark = ExportRowMark.Section).Count() = 3 AndAlso table.Rows.Where(Function(r) r.Mark = ExportRowMark.Subtotal).Count() = 4 AndAlso
              table.Rows.Last().Mark = ExportRowMark.GrandTotal AndAlso table.Rows.Any(Function(r) r.Indent = 2))
        Check("the net loss text is (₱…)", ExportService.DisplayText(loss.NetIncome, table.Columns(1)) = Formatters.StatementPeso(loss.NetIncome))
        Dim header As ExportHeader = ExportHeader.Load()
        Dim baseName As String = ucFinancialReports.ExportFileName(loss)
        Check("file name Income_Statement_<from>_to_<to>_RPT-…", Regex.IsMatch(baseName, "^Income_Statement_\d{4}-\d{2}-\d{2}_to_\d{4}-\d{2}-\d{2}_RPT-\d{6}$"), baseName)
        Dim xlsx As String = Path.Combine(_out, baseName & ".xlsx")
        ExportService.Export(table, header, ExportFormat.Excel, xlsx)
        Using wb As New XLWorkbook(xlsx)
            Dim ws As IXLWorksheet = wb.Worksheet(1)
            Dim hr As Integer = FindRow(ws, 1, "Line")
            Dim netR As Integer = FindRow(ws, 1, "Net Loss")
            Dim revR As Integer = FindRow(ws, 1, "Total Revenue")
            Check("Excel: amounts are numbers, Net Loss = the report", netR > hr AndAlso CDec(ws.Cell(netR, 2).GetDouble()) = loss.NetIncome,
                  If(netR > 0, ws.Cell(netR, 2).GetString(), "no Net Loss row"))
            Check("Excel: amount format ₱#,##0.00;[Red](₱#,##0.00), percent 0.0%;[Red](0.0%)",
                  ws.Cell(netR, 2).Style.NumberFormat.Format = ExportService.ExcelPesoParensFormat AndAlso
                  ws.Cell(revR, 3).Style.NumberFormat.Format = "0.0%;[Red](0.0%)" AndAlso
                  ws.Cell(revR, 3).GetDouble() = 1.0, ws.Cell(netR, 2).Style.NumberFormat.Format & " / " & ws.Cell(revR, 3).Style.NumberFormat.Format)
            Check("Excel: section rows bold navy, bottom line with a double border",
                  ws.Cell(FindRow(ws, 1, "Revenue"), 1).Style.Font.Bold AndAlso ws.Cell(netR, 1).Style.Border.BottomBorder = XLBorderStyleValues.Double)
            Check("Excel: lines inside a section are indented", ws.Cell(revR - 1, 1).Style.Alignment.Indent > 0)
            Check("Excel: header names the period, basis and report no.", AllCells(ws, hr).Any(Function(s) s.StartsWith("Period: ")) AndAlso
                  AllCells(ws, hr).Any(Function(s) s.StartsWith("Basis: Cash")) AndAlso AllCells(ws, hr).Any(Function(s) s.Contains(loss.ReportNo)))
        End Using
        Dim pdf As String = Path.Combine(_out, baseName & ".pdf")
        ExportService.Export(table, header, ExportFormat.Pdf, pdf)
        Dim pages As List(Of String) = PdfPages(pdf)
        Dim allPdf As String = String.Join(" ", pages)
        Check($"PDF ({pages.Count} page(s)) has the lines and the net loss in parentheses",
              allPdf.Contains("Gross Profit") AndAlso allPdf.Contains("Net Loss") AndAlso AlNum(allPdf).Contains(AlNum(Formatters.StatementPeso(loss.NetIncome))) AndAlso
              allPdf.Contains("(₱"), allPdf.Substring(0, Math.Min(300, allPdf.Length)))
        Check("PDF is portrait (3 columns fit)", Not table.NeedsLandscape())
        Dim auditBefore As Long = Scalar(Of Long)("SELECT COALESCE(MAX(id), 0) FROM audit_log")
        ExportService.LogExport(table, ExportService.ActionExport, "PDF", Path.GetFileName(pdf))
        Check("the Export audit row is on report_history with the report's id", Scalar(Of Integer)(
              $"SELECT COUNT(*) FROM audit_log WHERE id > {auditBefore} AND action = 'Export' AND table_name = 'report_history' AND record_id = {loss.HistoryId}") = 1)
        Using doc As New ExportPrintDocument(table, header)
            Dim preview As New PreviewPrintController()
            doc.PrintController = preview
            doc.Print()
            Dim shots As PreviewPageInfo() = preview.GetPreviewPageInfo()
            Check($"print preview: {shots.Length} portrait page(s)", shots.Length >= 1 AndAlso Not doc.DefaultPageSettings.Landscape)
            If shots.Length > 0 Then SavePreview(shots(0).Image, Path.Combine(_out, "report_print_preview_page1.png"))
            For Each s In shots
                s.Image.Dispose()
            Next
        End Using

        ' ---------------------------------------------------------------------------------------------
        Section("14. Staff are refused")
        LogIn(staff)
        Dim o As FinancialService.StatementOptions = FinancialService.OptionsFor(ReportPeriodType.Monthly, month.Item1, month.Item2)
        Dim refused As New List(Of String)
        If ExpectRefused(Sub() FinancialService.BuildIncomeStatement(o)) Is Nothing Then refused.Add("BuildIncomeStatement")
        If ExpectRefused(Sub() FinancialService.Generate(o)) Is Nothing Then refused.Add("Generate")
        If ExpectRefused(Sub() FinancialService.GetDrillDown(loss, FinancialService.KeyNetIncome)) Is Nothing Then refused.Add("GetDrillDown")
        If ExpectRefused(Sub() FinancialService.GetExcludedItems(loss)) Is Nothing Then refused.Add("GetExcludedItems")
        If ExpectRefused(Sub() FinancialService.ListHistory("")) Is Nothing Then refused.Add("ListHistory")
        If ExpectRefused(Sub() FinancialService.OpenHistory(saved.HistoryId)) Is Nothing Then refused.Add("OpenHistory")
        If ExpectRefused(Sub() ExportService.CheckAllowed(table)) Is Nothing Then refused.Add("Export")
        Check("statement, drill-down, excluded items, history and export are refused", refused.Count = 0, "not refused: " & String.Join(", ", refused))
        Dim msg As String = ExpectRefused(Sub() FinancialService.Generate(o))
        Check("the message says administrator only", msg IsNot Nothing AndAlso msg.Contains("administrator"), msg)
        Check("no report saved by staff", Scalar(Of Integer)($"SELECT COUNT(*) FROM report_history WHERE generated_by = {staff.Id}") = 0)
        Check("the sidebar rule hides Financial Reports from staff", Not AppScreens.CanOpen(AppScreen.Reports) AndAlso AppScreens.IsAdminOnly(AppScreen.Reports))
        Dim staffScreen As New ucFinancialReports(Nothing, studio)
        Check("the screen re-checks the role: refused for staff", Not staffScreen.IsAllowed)
        staffScreen.Dispose()
        Check("staff still see the dashboard totals (same numbers)", SameTotals(FinancialService.GetTotals(AccountingMethod.Cash, month.Item1, month.Item2.AddDays(1)), loss))
    End Sub

#Region "Independent SQL (docs/REPORT_RULES.md §2 and §4)"

    Private Function Range(column As String, r As Tuple(Of Date, Date)) As String
        Return $"AND {column} >= '{r.Item1:yyyy-MM-dd}' AND {column} < '{r.Item2.AddDays(1):yyyy-MM-dd}'"
    End Function

    Private Sub CompareWithSql(name As String, st As IncomeStatement)
        Dim r As Tuple(Of Date, Date) = Tuple.Create(st.StartDate, st.EndDate)
        Dim rev As Decimal = Scalar(Of Decimal)(
            $"SELECT COALESCE(SUM(amount_paid), 0) FROM revenue_transactions WHERE is_verified = 1 AND is_deleted = 0 AND is_duplicate = 0 {Range("payment_date", r)}") +
            JournalSum("Revenue", "l.credit - l.debit", r)
        Dim cos As Decimal = ExpenseSum("Cost of Services", r) + JournalSum("Cost of Services", "l.debit - l.credit", r)
        Dim opx As Decimal = ExpenseSum("Operating Expense", r) + JournalSum("Operating Expense", "l.debit - l.credit", r)
        Check($"{name}: Revenue {rev:#,##0.00}, Cost of Services {cos:#,##0.00}, Operating Expenses {opx:#,##0.00}, Net {rev - cos - opx:#,##0.00} = SQL",
              st.TotalRevenue = rev AndAlso st.CostOfServices = cos AndAlso st.OperatingExpenses = opx AndAlso st.NetIncome = rev - cos - opx,
              $"report {st.TotalRevenue:#,##0.00} / {st.CostOfServices:#,##0.00} / {st.OperatingExpenses:#,##0.00} / {st.NetIncome:#,##0.00}")
    End Sub

    Private Function ExpenseSum(accountType As String, r As Tuple(Of Date, Date)) As Decimal
        Return Scalar(Of Decimal)(
            "SELECT COALESCE(SUM(p.amount), 0) FROM expense_payments p JOIN expense_transactions e ON e.id = p.expense_transaction_id " &
            "JOIN expense_categories c ON c.id = e.expense_category_id " &
            $"JOIN ledger_accounts a ON a.id = c.account_id WHERE a.account_type = '{accountType}' AND e.is_verified = 1 AND e.is_deleted = 0 " &
            "AND p.is_verified = 1 AND p.is_voided = 0 AND NOT EXISTS (SELECT 1 FROM fixed_assets fa WHERE fa.expense_transaction_id = e.id) " &
            $"AND e.is_duplicate = 0 {Range("p.payment_date", r)}")
    End Function

    Private Function JournalSum(accountType As String, amount As String, r As Tuple(Of Date, Date)) As Decimal
        Return Scalar(Of Decimal)(
            $"SELECT COALESCE(SUM({amount}), 0) FROM journal_entry_lines l JOIN journal_entries j ON j.id = l.journal_entry_id " &
            $"JOIN ledger_accounts a ON a.id = l.account_id WHERE j.status = 'Posted' AND a.account_type = '{accountType}' {Range("j.entry_date", r)}")
    End Function

    Private Function Build(r As Tuple(Of Date, Date)) As IncomeStatement
        Return FinancialService.BuildIncomeStatement(FinancialService.OptionsFor(ReportPeriodType.Custom, r.Item1, r.Item2))
    End Function

    Private Function SameTotals(a As IncomeStatement, b As IncomeStatement) As Boolean
        Return a.TotalRevenue = b.TotalRevenue AndAlso a.CostOfServices = b.CostOfServices AndAlso a.OperatingExpenses = b.OperatingExpenses AndAlso
               a.GrossProfit = b.GrossProfit AndAlso a.NetIncome = b.NetIncome
    End Function

    Private Function SameTotals(a As PeriodTotals, b As IncomeStatement) As Boolean
        Return a.Revenue = b.TotalRevenue AndAlso a.CostOfServices = b.CostOfServices AndAlso a.OperatingExpenses = b.OperatingExpenses AndAlso a.NetIncome = b.NetIncome
    End Function

    Private Function Ordered(st As IncomeStatement, keys As String()) As Boolean
        Dim idx As List(Of Integer) = keys.Select(Function(k) st.Lines.FindIndex(Function(l) l.Key = k)).ToList()
        If idx.Any(Function(i) i < 0) Then Return False
        For i As Integer = 1 To idx.Count - 1
            If idx(i) <= idx(i - 1) Then Return False
        Next
        Return idx.Last() = st.Lines.Count - 1
    End Function

    Private Function Sql(v As Decimal) As String
        Return v.ToString(Globalization.CultureInfo.InvariantCulture)
    End Function

    Private Function Dash(p As DashboardPeriod) As DashboardData
        Return DashboardRepository.Load(New DashboardRepository.Options With {
            .Period = p, .Today = Date.Today, .Method = FinancialService.Basis(_settings.AccountingMethod),
            .FiscalStartMonth = _settings.FiscalYearStartMonth, .FiscalStartDay = _settings.FiscalYearStartDay, .IncludeAdminItems = True})
    End Function

#End Region

#Region "UI, Excel and PDF helpers"

    Private Function MakeHost(c As Control) As Form
        Dim f As New Form With {.StartPosition = FormStartPosition.Manual, .Location = New Point(-6000, -6000),
                                .Size = New Size(1366, 768), .ShowInTaskbar = False, .FormBorderStyle = FormBorderStyle.None}
        c.Dock = DockStyle.Fill
        f.Controls.Add(c)
        f.Show()
        Return f
    End Function

    Private Sub Pump(ms As Integer)
        Dim sw As Stopwatch = Stopwatch.StartNew()
        While sw.ElapsedMilliseconds < ms
            Application.DoEvents()
            Thread.Sleep(10)
        End While
    End Sub

    Private Sub WaitFor(cond As Func(Of Boolean), what As String)
        Dim sw As Stopwatch = Stopwatch.StartNew()
        While sw.ElapsedMilliseconds < 30000
            Application.DoEvents()
            If cond() Then Return
            Thread.Sleep(10)
        End While
        Fail("timed out waiting for " & what, "")
    End Sub

    Private Sub SavePreview(img As Image, file As String)
        Dim w As Integer = CInt(img.Width / 100.0 * 110), h As Integer = CInt(img.Height / 100.0 * 110)
        If TypeOf img Is Imaging.Metafile Then
            Dim mf As Imaging.Metafile = DirectCast(img, Imaging.Metafile)
            Dim hdr As Imaging.MetafileHeader = mf.GetMetafileHeader()
            w = CInt(mf.Width / hdr.DpiX * 110) : h = CInt(mf.Height / hdr.DpiY * 110)
        End If
        Using bmp As New Bitmap(w, h)
            Using g As Graphics = Graphics.FromImage(bmp)
                g.Clear(Color.White)
                g.DrawImage(img, 0, 0, w, h)
            End Using
            bmp.Save(file, Imaging.ImageFormat.Png)
        End Using
        Console.WriteLine("   saved " & file)
    End Sub

    Private Function FindRow(ws As IXLWorksheet, col As Integer, text As String) As Integer
        For r As Integer = 1 To ws.LastRowUsed().RowNumber()
            If ws.Cell(r, col).GetString() = text Then Return r
        Next
        Return -1
    End Function

    Private Function AllCells(ws As IXLWorksheet, beforeRow As Integer) As List(Of String)
        Dim list As New List(Of String)
        For r As Integer = 1 To beforeRow - 1
            list.Add(ws.Cell(r, 1).GetString())
        Next
        Return list
    End Function

    Private Function AlNum(s As String) As String
        Return Regex.Replace(s, "[^\p{L}\p{N}]", "")
    End Function

    ''' <summary>The text of each page: Tj / TJ strings mapped through each font's ToUnicode CMap (as Phase 6).</summary>
    Private Function PdfPages(file As String) As List(Of String)
        Dim result As New List(Of String)
        Using doc As PdfDocument = PdfReader.Open(file, PdfDocumentOpenMode.Import)
            For Each page As PdfPage In doc.Pages
                Dim maps As New Dictionary(Of String, Dictionary(Of Integer, String))
                Dim fonts As PdfDictionary = page.Resources.Elements.GetDictionary("/Font")
                If fonts IsNot Nothing Then
                    For Each key As String In fonts.Elements.Keys
                        Dim fdict As PdfDictionary = fonts.Elements.GetDictionary(key)
                        Dim tu As PdfDictionary = If(fdict Is Nothing, Nothing, fdict.Elements.GetDictionary("/ToUnicode"))
                        If tu IsNot Nothing AndAlso tu.Stream IsNot Nothing Then maps(key) = ParseCMap(Encoding.ASCII.GetString(tu.Stream.UnfilteredValue))
                    Next
                End If
                Dim sb As New StringBuilder()
                Dim font As String = ""
                Walk(ContentReader.ReadContent(page), maps, font, sb)
                result.Add(Regex.Replace(sb.ToString(), "\s+", " "))
            Next
        End Using
        Return result
    End Function

    Private Sub Walk(seq As CSequence, maps As Dictionary(Of String, Dictionary(Of Integer, String)), ByRef font As String, sb As StringBuilder)
        For Each obj As CObject In seq
            Dim op As COperator = TryCast(obj, COperator)
            If op Is Nothing Then
                Dim inner As CSequence = TryCast(obj, CSequence)
                If inner IsNot Nothing Then Walk(inner, maps, font, sb)
                Continue For
            End If
            Select Case op.OpCode.Name
                Case "Tf"
                    font = CType(op.Operands(0), CName).Name
                Case "Tj", "'", """"
                    AppendString(op.Operands(op.Operands.Count - 1), maps, font, sb)
                Case "TJ"
                    For Each item As CObject In CType(op.Operands(0), CArray)
                        AppendString(item, maps, font, sb)
                    Next
                Case "ET", "Td", "TD", "T*"
                    If sb.Length > 0 AndAlso sb(sb.Length - 1) <> " "c Then sb.Append(" "c)
            End Select
        Next
    End Sub

    Private Sub AppendString(obj As CObject, maps As Dictionary(Of String, Dictionary(Of Integer, String)), font As String, sb As StringBuilder)
        Dim s As CString = TryCast(obj, CString)
        If s Is Nothing Then Return
        Dim map As Dictionary(Of Integer, String) = Nothing
        If Not maps.TryGetValue(font, map) Then
            sb.Append(s.Value)
            Return
        End If
        Dim v As String = s.Value
        For i As Integer = 0 To v.Length - 2 Step 2
            Dim code As Integer = AscW(v(i)) * 256 + AscW(v(i + 1))
            Dim text As String = Nothing
            If map.TryGetValue(code, text) Then sb.Append(text)
        Next
    End Sub

    Private Function ParseCMap(cmap As String) As Dictionary(Of Integer, String)
        Dim map As New Dictionary(Of Integer, String)
        For Each block As Match In Regex.Matches(cmap, "beginbfchar(.*?)endbfchar", RegexOptions.Singleline)
            For Each m As Match In Regex.Matches(block.Groups(1).Value, "<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>")
                map(Convert.ToInt32(m.Groups(1).Value, 16)) = HexText(m.Groups(2).Value)
            Next
        Next
        For Each block As Match In Regex.Matches(cmap, "beginbfrange(.*?)endbfrange", RegexOptions.Singleline)
            For Each m As Match In Regex.Matches(block.Groups(1).Value, "<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>")
                Dim a As Integer = Convert.ToInt32(m.Groups(1).Value, 16), b As Integer = Convert.ToInt32(m.Groups(2).Value, 16)
                Dim u As Integer = Convert.ToInt32(m.Groups(3).Value, 16)
                For c As Integer = a To b
                    map(c) = Char.ConvertFromUtf32(u + c - a)
                Next
            Next
        Next
        Return map
    End Function

    Private Function HexText(hex As String) As String
        Dim sb As New StringBuilder()
        For i As Integer = 0 To hex.Length - 4 Step 4
            sb.Append(ChrW(Convert.ToInt32(hex.Substring(i, 4), 16)))
        Next
        Return sb.ToString()
    End Function

#End Region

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

#End Region
End Module
