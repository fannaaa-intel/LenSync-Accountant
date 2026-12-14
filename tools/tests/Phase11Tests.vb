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
' 11.3 Credit terms (item 1).
' 11.4 Receivables and Payables screens (item 2).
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
            Terms(UserRepository.GetByUsername("admin"), UserRepository.GetByUsername("staff1"))
            Outstanding(UserRepository.GetByUsername("admin"), UserRepository.GetByUsername("staff1"))
        Catch ex As Exception
            Fail("unexpected exception", ex.ToString())
        End Try
        Console.WriteLine()
        Console.WriteLine($"{_passed} passed, {_failed} failed")
        Environment.Exit(_failed)
    End Sub

    ''' <summary>Phase 11.4.</summary>
    Private Sub Outstanding(admin As User, staff1 As User)
        Section("11.4 Names (2)")
        LogIn(admin)
        Check("the screens are called Receivables and Payables", AppScreens.Title(AppScreen.Income) = "Receivables" AndAlso AppScreens.Title(AppScreen.Expenses) = "Payables")
        Using main As New frmMain() With {.StartPosition = FormStartPosition.Manual, .WindowState = FormWindowState.Normal, .Location = New Point(-6000, -6000), .ShowInTaskbar = False}
            Dim texts As List(Of String) = AllControls(main).Select(Function(c) c.Text).ToList()
            Check("sidebar: Receivables and Payables, no Income or Expenses", texts.Contains("Receivables") AndAlso texts.Contains("Payables") AndAlso
                  Not texts.Contains("Income") AndAlso Not texts.Contains("Expenses"))
        End Using
        Dim st As IncomeStatement = FinancialService.BuildIncomeStatement(FinancialService.OptionsFor(ReportPeriodType.Monthly, New Date(Date.Today.Year, Date.Today.Month, 1),
                                        New Date(Date.Today.Year, Date.Today.Month, 1).AddMonths(1).AddDays(-1)))
        Dim labels As String = String.Join("|", st.Lines.Select(Function(l) l.Label))
        Check("the Income Statement keeps its words", st.ReportType = "Income Statement" AndAlso labels.Contains("Revenue") AndAlso labels.Contains("Operating Expenses") AndAlso
              Not labels.Contains("Receivables") AndAlso Not labels.Contains("Payables"), labels)

        For Each u In {admin, staff1}
            LogIn(u)
            Section($"11.4 Receivables > Outstanding, as {u.Username}")
            Dim rev As New ucRevenue(Nothing, "Test")
            WithScreen(rev, Function() rev.Data Is Nothing OrElse rev.IsLoading,
                Sub()
                    Dim a As AttentionCounts = Dash().Attention
                    Dim g As ThemedGrid = CType(Member(rev, "dgvOutstanding"), ThemedGrid)
                    Dim list As List(Of OutstandingInvoice) = rev.Data.Outstanding
                    Check("it opens on Outstanding", rev.View = ucRevenue.ListView.Outstanding AndAlso g.Visible AndAlso Not CType(Member(rev, "dgvRevenue"), Control).Visible)
                    Check($"one row per open invoice ({list.Count}); balances add up to the dashboard's Receivables ({a.ReceivableBalance:#,##0.00})",
                          list.Count = a.InvoicesWithBalance AndAlso g.Rows.Count = list.Count AndAlso list.Select(Function(i) i.InvoiceNo).Distinct().Count() = list.Count AndAlso
                          list.Sum(Function(i) i.Newest.InvoiceBalance) = a.ReceivableBalance)
                    Check($"the overdue ones add up to the dashboard's overdue ({a.OverdueReceivables:#,##0.00})",
                          a.OverdueReceivables > 0D AndAlso list.Where(Function(i) i.DaysOverdue.HasValue).Sum(Function(i) i.Newest.InvoiceBalance) = a.OverdueReceivables)
                    Dim dues As List(Of Date) = list.Where(Function(i) i.Newest.DueDate.HasValue).Select(Function(i) i.Newest.DueDate.Value).ToList()
                    Check("sorted by due date", dues.SequenceEqual(dues.OrderBy(Function(x) x)) AndAlso list.Take(dues.Count).All(Function(i) i.Newest.DueDate.HasValue))
                    Check("days overdue = today − due date; empty when not overdue", list.All(Function(i) If(i.DaysOverdue, 0) = Math.Max(0, CInt((Date.Today - If(i.Newest.DueDate, Date.Today)).TotalDays))))
                    Check("Terms, Due Date, Days Overdue and Balance are shown, and fit", {"colTerms", "colDue", "colDays", "colBalance"}.All(Function(c) g.Columns(c).Visible) AndAlso
                          g.Columns.GetColumnsWidth(DataGridViewElementStates.Visible) <= g.ClientSize.Width)
                    Check($"Approve and Reject: {If(u.IsAdmin, "shown", "hidden")}", CType(Member(rev, "btnApprove"), Control).Visible = u.IsAdmin AndAlso CType(Member(rev, "btnReject"), Control).Visible = u.IsAdmin)
                    Dim t As ExportTable = rev.BuildExportTable()
                    Check("export: its own title, columns and file name", t.Title = "Receivables — Outstanding" AndAlso t.Rows.Count = list.Count AndAlso rev.ExportFileName().StartsWith("Receivables_Outstanding_") AndAlso
                          {"Terms", "Due Date", "Days Overdue", "Balance", "Paid", "Invoice Date"}.All(Function(h) t.ColumnIndex(h) >= 0), String.Join(", ", t.Columns.Select(Function(c) c.Header)))
                    rev.View = ucRevenue.ListView.AllTransactions
                    Check("All transactions: the full list with its status tabs and filters", CType(Member(rev, "dgvRevenue"), Control).Visible AndAlso Not g.Visible AndAlso
                          CType(Member(rev, "swStatus"), Control).Visible AndAlso rev.BuildExportTable().Title = "Receivables — All transactions")
                End Sub)

            Section($"11.4 Payables > Outstanding, as {u.Username}")
            Dim exp As New ucExpenses(Nothing, "Test")
            WithScreen(exp, Function() exp.Data Is Nothing OrElse exp.IsLoading,
                Sub()
                    Dim a As AttentionCounts = Dash().Attention
                    Dim g As ThemedGrid = CType(Member(exp, "dgvOutstanding"), ThemedGrid)
                    Dim list As List(Of ExpenseRow) = exp.Data.Outstanding
                    Dim approved As List(Of ExpenseRow) = list.Where(Function(r) r.IsVerified).ToList()
                    Check("it opens on Outstanding", exp.View = ucExpenses.ListView.Outstanding AndAlso g.Visible AndAlso Not CType(Member(exp, "dgvExpenses"), Control).Visible)
                    Check($"approved bills ({approved.Count}) add up to the dashboard's Payables ({a.PayableBalance:#,##0.00}), overdue {a.OverduePayables:#,##0.00}",
                          approved.Count = a.UnpaidSupplierBills AndAlso approved.Sum(Function(r) r.OutstandingBalance) = a.PayableBalance AndAlso
                          approved.Where(Function(r) r.DaysOverdue.HasValue).Sum(Function(r) r.Balance) = a.OverduePayables)
                    Dim pending As List(Of ExpenseRow) = list.Where(Function(r) Not r.IsVerified).ToList()
                    Check($"unpaid Pending bills are listed too ({pending.Count}); no rejected, duplicate or fully paid ones", pending.Count > 0 AndAlso pending.All(Function(r) r.IsPending) AndAlso
                          list.All(Function(r) r.OutstandingBalance > 0D AndAlso Not r.IsRejected AndAlso Not r.IsDuplicate AndAlso Not r.IsDeleted))
                    Dim dues As List(Of Date) = list.Where(Function(r) r.DueDate.HasValue).Select(Function(r) r.DueDate.Value).ToList()
                    Check("sorted by due date; bills without one come last", dues.SequenceEqual(dues.OrderBy(Function(x) x)) AndAlso list.Take(dues.Count).All(Function(r) r.DueDate.HasValue))
                    Check("Terms, Due Date, Days Overdue and Balance are shown, and fit", {"colTerms", "colDue", "colDays", "colBalance"}.All(Function(c) g.Columns(c).Visible) AndAlso
                          g.Columns.GetColumnsWidth(DataGridViewElementStates.Visible) <= g.ClientSize.Width)
                    Dim t As ExportTable = exp.BuildExportTable()
                    Check("export: its own title and file name; the totals row is the Payables amount", t.Title = "Payables — Outstanding" AndAlso t.Rows.Count = list.Count AndAlso
                          exp.ExportFileName().StartsWith("Payables_Outstanding_") AndAlso t.TotalsLabel.Contains(approved.Count & " approved"))
                    exp.View = ucExpenses.ListView.AllTransactions
                    Check("All transactions: the full list with its source tabs and filters", CType(Member(exp, "dgvExpenses"), Control).Visible AndAlso Not g.Visible AndAlso
                          CType(Member(exp, "swSource"), Control).Visible AndAlso exp.BuildExportTable().Title = "Payables — All transactions")
                End Sub)
        Next

        Section("11.4 Dashboard links open the right view")
        LogIn(admin)
        For Each link In {Tuple.Create(NavContexts.ReceivablesTile, ucRevenue.ListView.Outstanding), Tuple.Create(NavContexts.BalancesDue, ucRevenue.ListView.Outstanding),
                          Tuple.Create(NavContexts.WithPeriod(NavContexts.RevenueTile, DashboardPeriod.Year), ucRevenue.ListView.AllTransactions),
                          Tuple.Create(NavContexts.ImportsToVerify, ucRevenue.ListView.AllTransactions), Tuple.Create(NavContexts.LikelyDuplicates, ucRevenue.ListView.AllTransactions)}
            Using r As New ucRevenue(link.Item1, "T")
                Check($"Receivables from ""{link.Item1}"": {link.Item2}", r.View = link.Item2)
            End Using
        Next
        For Each link In {Tuple.Create(NavContexts.PayablesTile, ucExpenses.ListView.Outstanding), Tuple.Create(NavContexts.UnpaidSupplierBills, ucExpenses.ListView.Outstanding),
                          Tuple.Create(NavContexts.WithPeriod(NavContexts.ExpensesTile, DashboardPeriod.Year), ucExpenses.ListView.AllTransactions),
                          Tuple.Create(NavContexts.PaymentsToVerify, ucExpenses.ListView.AllTransactions), Tuple.Create(NavContexts.MyRejectedExpenses, ucExpenses.ListView.AllTransactions)}
            Using x As New ucExpenses(link.Item1, "T")
                Check($"Payables from ""{link.Item1}"": {link.Item2}", x.View = link.Item2)
            End Using
        Next

        Section("11.4 Approving from Outstanding")
        Bill("O1", "INV-O1", 3, "NULL", 200D)
        Bill("O2", "INV-O1", 3, "NULL", 300D)
        Bill("O3", "INV-O1", 3, "NULL", 100D)
        IntegrationService.RefreshFromBilling()
        Dim rejectId As Integer = Scalar(Of Integer)("SELECT id FROM revenue_transactions WHERE source_ref = 'O3'")
        RevenueRepository.Reject({rejectId}, "no such payment")
        Dim inv As New ucRevenue(Nothing, "Test")
        WithScreen(inv, Function() inv.Data Is Nothing OrElse inv.IsLoading,
            Sub()
                Dim g As ThemedGrid = CType(Member(inv, "dgvOutstanding"), ThemedGrid)
                Dim row As DataGridViewRow = g.Rows.Cast(Of DataGridViewRow)().First(Function(x) CStr(x.Cells(0).Value) = "INV-O1")
                Dim o As OutstandingInvoice = CType(row.Tag, OutstandingInvoice)
                Check("an invoice with two Pending payments and a rejected one is one row: paid 500, balance 500, Pending",
                      o.Records.Count = 2 AndAlso o.Newest.InvoicePaid = 500D AndAlso o.Newest.InvoiceBalance = 500D AndAlso o.ReviewText = "Pending")
                g.ClearSelection()
                row.Selected = True
                Dim picked = CType(GetType(ucRevenue).GetMethod("SelectedRows", BindingFlags.Instance Or BindingFlags.NonPublic).Invoke(inv, Nothing), List(Of RevenueRow))
                Check("Approve takes both Pending payments and never the rejected one", picked.Count = 2 AndAlso Not picked.Any(Function(x) x.Id = rejectId) AndAlso
                      CType(Member(inv, "btnApprove"), Control).Enabled AndAlso CType(Member(inv, "btnApprove"), Control).Text = "Approve (2)")
                Check("flagging is left to All transactions when an invoice has several records", Not CType(Member(inv, "mnuFlag"), ToolStripItem).Enabled)
                RevenueRepository.Approve(picked.Select(Function(x) x.Id))
            End Sub)
        Check("after approving, the balance stays 500 and the invoice isn't Pending any more", Balance("INV-O1") = 500D AndAlso
              Scalar(Of Integer)("SELECT COUNT(*) FROM revenue_transactions WHERE invoice_no = 'INV-O1' AND is_verified = 1") = 2)
        LogIn(staff1)
        Dim cat As Integer = ExpenseRepository.LoadFormOptions().Categories.First(Function(c) c.Name = "Other Operating Expenses").Id
        Dim input As OperatingExpenseInput = Expense("P11 outstanding", 900D, cat, Nothing)
        input.TermsDays = 0
        input.ExpenseDate = Date.Today.AddDays(-2)
        Dim billId As Integer = ExpenseRepository.AddOperating(input).Item1
        Dim owedBefore As Decimal = Dash().Attention.PayableBalance
        Dim find = Function() ExpenseRepository.LoadRows(New ExpenseFilter With {.Outstanding = True, .Search = "P11 outstanding"}).SingleOrDefault()
        Check("a bill staff add (unpaid, due on receipt, 2 days ago) is listed as Pending, 2 days overdue", find() IsNot Nothing AndAlso find().IsPending AndAlso If(find().DaysOverdue, 0) = 2)
        LogIn(admin)
        ExpenseRepository.Approve({billId})
        Check("approved: the dashboard's Payables go up by 900.00", Dash().Attention.PayableBalance = owedBefore + 900D AndAlso find().IsVerified)
        Dim cash As Integer = ExpenseRepository.LoadFormOptions().Methods.First(Function(m) m.Name = "Cash").Id
        ExpenseRepository.RecordPayment(New ExpensePaymentInput With {.ExpenseId = billId, .PaymentDate = Date.Today, .Amount = 900D, .MethodId = cash})
        Check("a recorded payment waits for approval: the bill stays until then", find() IsNot Nothing AndAlso find().Balance = 900D)
        ExpenseRepository.ApprovePayments({Scalar(Of Integer)($"SELECT MAX(id) FROM expense_payments WHERE expense_transaction_id = {billId}")})
        Check("payment approved: it leaves Outstanding and Payables", find() Is Nothing AndAlso Dash().Attention.PayableBalance = owedBefore)
    End Sub

    ''' <summary>Phase 11.3.</summary>
    Private Sub Terms(admin As User, staff1 As User)
        Section("11.3 Reading and showing terms (1)")
        Dim n As Integer? = Nothing
        Check("30, n/30 and N / 30 are 30 days; 0 is due on receipt; empty is no terms",
              {"30", "n/30", "N / 30"}.All(Function(x) CreditTerms.TryParse(x, n) AndAlso n.Equals(30)) AndAlso
              CreditTerms.TryParse("0", n) AndAlso n.Equals(0) AndAlso CreditTerms.TryParse(" ", n) AndAlso Not n.HasValue)
        Check("-1, 366, 2.5, n/ and words are refused", {"-1", "366", "2.5", "n/", "soon"}.All(Function(x) Not CreditTerms.TryParse(x, n)))
        Check("shown as n/30, On receipt and —", CreditTerms.Text(30) = "n/30" AndAlso CreditTerms.Text(0) = "On receipt" AndAlso CreditTerms.Text(Nothing) = "—")
        Check("due today isn't overdue, yesterday is, and a paid one never is", Not CreditTerms.IsOverdue(Date.Today, 1D) AndAlso
              CreditTerms.IsOverdue(Date.Today.AddDays(-1), 1D) AndAlso Not CreditTerms.IsOverdue(Date.Today.AddDays(-1), 0D))

        Section("11.3 Default credit terms in Settings")
        LogIn(admin)
        Dim s As StudioSettings = SettingsRepository.GetAll()
        Check("the default is 30", s.DefaultCreditTermsDays = 30)
        s.DefaultCreditTermsDays = 366
        Check("366 days is refused", ExpectRefused(Sub() SettingsRepository.SaveGeneral(s, False)) IsNot Nothing)
        Dim gen As New ucSettingsGeneral()
        WithScreen(gen, Function() Not gen.Loaded,
            Sub()
                Dim box As RoundedTextBox = CType(Member(gen, "txtTerms"), RoundedTextBox)
                Check("General shows 30", box.Text = "30")
                box.Text = "abc"
                GetType(ucSettingsGeneral).GetMethod("Save", BindingFlags.Instance Or BindingFlags.NonPublic).Invoke(gen, Nothing)
                Check("text that isn't a number is refused and marked", box.HasError AndAlso Scalar(Of Integer)("SELECT default_credit_terms_days FROM studio_settings") = 30)
            End Sub)
        s.DefaultCreditTermsDays = 20
        SettingsRepository.SaveGeneral(s, False)
        Check("saved as 20, with the old and new value in the audit trail", SettingsRepository.GetAll().DefaultCreditTermsDays = 20 AndAlso
              Scalar(Of String)("SELECT CONCAT(old_values, new_values) FROM audit_log ORDER BY id DESC LIMIT 1").Contains("default_credit_terms_days"))
        LogIn(staff1)
        Check("staff can't change it", ExpectRefused(Sub() SettingsRepository.SaveGeneral(s, False)) IsNot Nothing)

        Section("11.3 Import from Billing")
        LogIn(admin)
        IntegrationService.RefreshFromBilling()
        Dim before As PeriodTotals = Dash().Current
        Dim overdueBefore As Decimal = Dash().Attention.OverdueReceivables
        Bill("T1", "INV-T1", 45, "7")
        Bill("T2", "INV-T2", 45, "NULL")
        Bill("T3", "INV-T3", 0, "0")
        Bill("T4", "INV-T4", 0, "999")
        IntegrationService.RefreshFromBilling()
        Check("Billing sent 7: n/7, due 7 days after the invoice date", TermsOf("INV-T1") = "7|7", TermsOf("INV-T1"))
        Check("Billing sent none: the default from Settings (n/20)", TermsOf("INV-T2") = "20|20", TermsOf("INV-T2"))
        Check("Billing sent 0: due on receipt, on the invoice date", TermsOf("INV-T3") = "0|0", TermsOf("INV-T3"))
        Check("Billing sent 999 (not valid): imported with the default", TermsOf("INV-T4") = "20|20", TermsOf("INV-T4"))
        Dim late As Decimal = Dash().Attention.OverdueReceivables
        Check($"both 45-day-old invoices are overdue on the dashboard (+{late - overdueBefore:#,##0.00}); the two from today aren't", late - overdueBefore = 2000D)
        Check("no revenue or expense total moved", Dash().Current.Revenue = before.Revenue AndAlso Dash().Current.Expenses = before.Expenses)
        s.DefaultCreditTermsDays = 10
        SettingsRepository.SaveGeneral(s, False)
        Bill("T5", "INV-T2", 45, "NULL", 400D)
        IntegrationService.RefreshFromBilling()
        Check("the default changed to 10: a later payment of an invoice already here keeps its n/20",
              Scalar(Of Integer)("SELECT COUNT(*) FROM revenue_transactions WHERE invoice_no = 'INV-T2' AND credit_terms_days = 20") = 2)
        Check("…and only its unpaid 600.00 is overdue", Dash().Attention.OverdueReceivables - overdueBefore = 1600D)
        Bill("T6", "INV-T1", 45, "90", 100D)
        IntegrationService.RefreshFromBilling()
        Check("Billing sends longer terms with a later payment: the invoice follows the newest (n/90, no longer overdue)",
              Scalar(Of Integer)("SELECT credit_terms_days FROM v_invoice_balances WHERE invoice_no = 'INV-T1'") = 90 AndAlso Dash().Attention.OverdueReceivables - overdueBefore = 600D)
        Exec("CREATE TABLE zz_terms AS SELECT id, credit_terms_days FROM billing_payments")
        Exec("ALTER TABLE billing_payments DROP COLUMN credit_terms_days")
        Exec(BillSql("T7", "INV-T7", 0, Nothing, 0D))
        Dim r7 As BillingImportResult = IntegrationService.RefreshFromBilling()
        Exec("ALTER TABLE billing_payments ADD COLUMN credit_terms_days SMALLINT NULL AFTER payment_status")
        Exec("UPDATE billing_payments b JOIN zz_terms z ON z.id = b.id SET b.credit_terms_days = z.credit_terms_days")
        Exec("DROP TABLE zz_terms")
        Check("a Billing System without the field at all: still imports, with the default (n/10)", r7.Imported = 1 AndAlso TermsOf("INV-T7") = "10|10", r7.Summary)
        Check("the database refuses terms over 365 and a due date before the invoice",
              DbRefuses("UPDATE revenue_transactions SET credit_terms_days = 366 WHERE invoice_no = 'INV-T7'") AndAlso
              DbRefuses("UPDATE revenue_transactions SET due_date = invoice_date - INTERVAL 1 DAY WHERE invoice_no = 'INV-T7'"))

        Section("11.3 Import from Inventory")
        IntegrationService.RefreshFromInventory()
        Check("a purchase keeps the due date Inventory sent, with the days up to it as terms; none sent = no terms",
              Scalar(Of Integer)("SELECT COUNT(*) FROM expense_transactions e JOIN inventory_purchases p ON p.source_ref = e.source_ref AND e.source = 'Inventory' " &
                                 "WHERE NOT (e.due_date <=> p.due_date) OR NOT (e.credit_terms_days <=> DATEDIFF(p.due_date, p.purchase_date))") = 0 AndAlso
              Scalar(Of Integer)("SELECT COUNT(*) FROM expense_transactions WHERE source = 'Inventory' AND credit_terms_days IS NOT NULL") > 0)

        Section("11.3 Add and edit an operating expense")
        LogIn(staff1)
        Dim cat As Integer = ExpenseRepository.LoadFormOptions().Categories.First(Function(c) c.Name = "Other Operating Expenses").Id
        Dim input As OperatingExpenseInput = Expense("P11 terms", 300D, cat, Nothing)
        input.TermsDays = 15
        input.DueDate = Date.Today.AddDays(99)
        Dim id As Integer = ExpenseRepository.AddOperating(input).Item1
        Dim d As ExpenseDetail = ExpenseRepository.GetDetail(id)
        Check("n/15: due date = date + 15, whatever due date was passed", d.TermsDays.Equals(15) AndAlso d.DueDate.Value = Date.Today.AddDays(15))
        input.ExpenseDate = Date.Today.AddDays(-1)
        ExpenseRepository.UpdateOperating(id, input)
        Check("a new expense date moves the due date", ExpenseRepository.GetDetail(id).DueDate.Value = Date.Today.AddDays(14))
        Dim audit As String = Scalar(Of String)($"SELECT CONCAT(old_values, new_values) FROM audit_log WHERE table_name = 'expense_transactions' AND record_id = {id} ORDER BY id DESC LIMIT 1")
        Check("the audit trail has the old and new due date, and only what changed", audit.Contains("due_date") AndAlso Not audit.Contains("credit_terms_days"), audit)
        input.TermsDays = Nothing
        input.DueDate = Date.Today.AddDays(3)
        ExpenseRepository.UpdateOperating(id, input)
        d = ExpenseRepository.GetDetail(id)
        Check("no terms: the typed due date is kept", Not d.TermsDays.HasValue AndAlso d.DueDate.Value = Date.Today.AddDays(3))
        input.TermsDays = 400
        Check("400 days is refused", ExpectRefused(Sub() ExpenseRepository.UpdateOperating(id, input)) IsNot Nothing)
        Exec($"UPDATE expense_transactions SET credit_terms_days = 30 WHERE id = {id}")
        input.TermsDays = 30
        input.ExpenseName = "P11 terms renamed"
        ExpenseRepository.UpdateOperating(id, input)
        Check("a record from before 11.3 (n/30, other due date) keeps its due date when only the name changes", ExpenseRepository.GetDetail(id).DueDate.Value = Date.Today.AddDays(3))

        For Each edit In {False, True}
            Dim editing As Boolean = edit
            Dim loaded As Boolean = False
            Using dlg As New frmAddOperatingExpense(If(editing, id, CType(Nothing, Integer?))) With {.StartPosition = FormStartPosition.Manual, .Location = New Point(-6000, -6000), .ShowInTaskbar = False}
                AddHandler dlg.DataLoaded, Sub() loaded = True
                dlg.Show()
                PumpUntil(Function() loaded)
                Dim box As RoundedTextBox = CType(Member(dlg, "txtTerms"), RoundedTextBox)
                Dim due As RoundedDatePicker = CType(Member(dlg, "dtpDue"), RoundedDatePicker)
                Dim start As Date = CType(Member(dlg, "dtpDate"), RoundedDatePicker).Value
                If editing Then
                    Check("Edit form: shows n/30 and the saved due date", box.Text = "n/30" AndAlso due.Value = Date.Today.AddDays(3) AndAlso Not due.Enabled, box.Text & " " & due.Value)
                Else
                    Check("Add form: terms start empty and the due date can be picked", box.Text = "" AndAlso due.Enabled AndAlso due.IsEmpty)
                End If
                box.Text = "7"
                Check("…type 7: the due date fills in and is read-only", Not due.Enabled AndAlso Not due.IsEmpty AndAlso due.Value = start.AddDays(7))
                box.Text = "x"
                Check("…text that isn't a number: no due date", due.IsEmpty AndAlso Not due.Enabled)
                box.Text = ""
                Check("…cleared: the due date can be picked again", due.Enabled AndAlso due.IsEmpty)
            End Using
        Next

        Section("11.3 Lists and exports")
        LogIn(admin)
        Dim rev As New ucRevenue(Nothing, "Test")
        WithScreen(rev, Function() rev.Data Is Nothing,
            Sub()
                rev.View = ucRevenue.ListView.AllTransactions
                Dim g As ThemedGrid = CType(Member(rev, "dgvRevenue"), ThemedGrid)
                Dim t As ExportTable = rev.BuildExportTable()
                Check("Income at 1366: Terms and Due Date fit without a sideways scroll bar", g.Columns("colTerms").Visible AndAlso g.Columns("colDue").Visible AndAlso
                      g.Columns.GetColumnsWidth(DataGridViewElementStates.Visible) <= g.ClientSize.Width, g.Columns.GetColumnsWidth(DataGridViewElementStates.Visible) & " of " & g.ClientSize.Width)
                Check("…the export has them, and Method and Paid as well", {"Terms", "Due Date", "Method", "Paid"}.All(Function(h) t.ColumnIndex(h) >= 0))
                Check("…and the summary names the overdue amount", rev.Data.Summary.OverdueReceivables = Dash().Attention.OverdueReceivables AndAlso rev.Data.Summary.OverdueReceivables > 0D)
            End Sub)
        Dim exp As New ucExpenses(Nothing, "Test")
        WithScreen(exp, Function() exp.Data Is Nothing,
            Sub()
                exp.View = ucExpenses.ListView.AllTransactions
                Dim g As ThemedGrid = CType(Member(exp, "dgvExpenses"), ThemedGrid)
                For tab As Integer = 0 To 2
                    CType(Member(exp, "swSource"), Object).SelectedIndex = tab
                    PumpUntil(Function() Not exp.IsLoading)
                    Dim t As ExportTable = exp.BuildExportTable()
                    Check($"Expenses tab {tab + 1} at 1366: Terms and Due Date fit; the export has every column of the tab", g.Columns("colTerms").Visible AndAlso g.Columns("colDue").Visible AndAlso
                          g.Columns.GetColumnsWidth(DataGridViewElementStates.Visible) <= g.ClientSize.Width AndAlso
                          {"Terms", "Due Date", "Method"}.All(Function(h) t.ColumnIndex(h) >= 0) AndAlso t.ColumnIndex("Qty × Price") >= 0 = (tab = 1),
                          g.Columns.GetColumnsWidth(DataGridViewElementStates.Visible) & " of " & g.ClientSize.Width & ": " & String.Join(", ", t.Columns.Select(Function(c) c.Header)))
                Next
            End Sub)
    End Sub

    ''' <summary>"terms|days from invoice date to due date" of an invoice's newest income record.</summary>
    Private Function TermsOf(invoiceNo As String) As String
        Return Scalar(Of String)($"SELECT CONCAT(credit_terms_days, '|', DATEDIFF(due_date, invoice_date)) FROM revenue_transactions WHERE invoice_no = '{invoiceNo}' ORDER BY id DESC LIMIT 1")
    End Function

    ''' <summary>A ₱1,000.00 Billing row, daysAgo old (terms: SQL text; Nothing = leave the field out).</summary>
    Private Sub Bill(ref As String, invoiceNo As String, daysAgo As Integer, terms As String, Optional paid As Decimal = 0D)
        Exec(BillSql(ref, invoiceNo, daysAgo, terms, paid))
    End Sub

    Private Function BillSql(ref As String, invoiceNo As String, daysAgo As Integer, terms As String, paid As Decimal) As String
        Return "INSERT INTO billing_payments (source_ref, invoice_no, invoice_date, customer_name, service_name, invoice_total, amount_paid, balance_after, " &
               "payment_date, payment_method, payment_status, recorded_at" & If(terms Is Nothing, "", ", credit_terms_days") & ") VALUES (" &
               $"'{ref}', '{invoiceNo}', CURDATE() - INTERVAL {daysAgo} DAY, 'Terms Test', 'Portrait Photography', 1000, {paid}, {1000D - paid}, " &
               If(paid > 0D, "CURDATE(), 'Cash', 'Partially Paid'", "NULL, NULL, 'Unpaid'") & ", NOW()" & If(terms Is Nothing, "", ", " & terms) & ")"
    End Function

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
