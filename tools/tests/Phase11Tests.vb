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
' 11.5 Cancel confirmation (item 4).
' 11.6 Revenue vs Expenses report (item 5).
' 11.7 Dashboard (S1, items 5, 10, 11, 12).
' 11.8 Backup and restore (item 16).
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
            CancelQuestion(UserRepository.GetByUsername("admin"), UserRepository.GetByUsername("staff1"))
            StaffEdit(UserRepository.GetByUsername("staff1"), UserRepository.GetByUsername("staff2"))
            RevenueVsExpenses(UserRepository.GetByUsername("admin"), UserRepository.GetByUsername("staff1"))
            DashboardRoles(UserRepository.GetByUsername("admin"), UserRepository.GetByUsername("staff1"), UserRepository.GetByUsername("staff2"))
            BackupFile(UserRepository.GetByUsername("admin"))   ' last: it replaces the whole test database
        Catch ex As Exception
            Fail("unexpected exception", ex.ToString())
        End Try
        Console.WriteLine()
        Console.WriteLine($"{_passed} passed, {_failed} failed")
        Environment.Exit(_failed)
    End Sub

    Private Const CancelText As String = "Are you sure you want to cancel?"
    Private Const WM_KEYDOWN As Integer = &H100, WM_SYSCOMMAND As Integer = &H112, SC_CLOSE As Integer = &HF060

    <Runtime.InteropServices.DllImport("user32.dll")>
    Private Function PostMessage(hWnd As IntPtr, msg As Integer, wParam As IntPtr, lParam As IntPtr) As Boolean
    End Function

    ''' <summary>Phase 11.5: every input dialog, opened modally as in the app and closed with Cancel, X and Esc.</summary>
    Private Sub CancelQuestion(admin As User, staff1 As User)
        LogIn(admin)
        Dim all As List(Of ExpenseRow) = ExpenseRepository.LoadRows(New ExpenseFilter With {.FromDate = RevenueRepository.AllDatesFrom, .ToExclusive = RevenueRepository.AllDatesTo})
        Dim cat As Integer = ExpenseRepository.LoadFormOptions().Categories.First(Function(c) c.Name = "Other Operating Expenses").Id
        Dim input As OperatingExpenseInput = Expense("P11 cancel", 300D, cat, Nothing, "R-1")
        input.TermsDays = 30
        Dim editId As Integer = ExpenseRepository.AddOperating(input).Item1
        Dim adjustId As Integer = all.First(Function(r) r.CanAdjust AndAlso ExpenseRepository.GetBookState(r.Id).DraftAdjustments = 0).Id
        SettingsRepository.SaveEquipmentThreshold(500D)      ' so a sample purchase can be capitalised
        Dim capId As Integer = all.First(Function(r) FixedAssetRepository.GetCandidate(r.Id).Problem.Length = 0).Id
        Dim asset As FixedAssetRow = FixedAssetRepository.LoadPage(Date.Today).Assets.First(Function(x) x.IsActive)
        Dim user As UserRow = UserManagementRepository.GetUser(staff1.Id)
        Dim policy As PasswordPolicy = _settings.GetPasswordPolicy()
        Dim expenseCat As CategoryRow = CategoryRepository.List(CategoryKind.Expense).First()
        Dim prompt = Function() CType(Activator.CreateInstance(GetType(frmTextPrompt), BindingFlags.Instance Or BindingFlags.NonPublic, Nothing,
                                      New Object() {"Test", "Reject", "Why?", "Reason", "", "Reject", True, True}, Nothing), frmBaseDialog)

        Dim dialogs As New List(Of Tuple(Of String, Func(Of frmBaseDialog), String)) From {
            Tuple.Create("Add Operating Expense", CType(Function() New frmAddOperatingExpense(), Func(Of frmBaseDialog)), "cboCategory"),
            Tuple.Create("Edit Operating Expense", CType(Function() New frmAddOperatingExpense(editId), Func(Of frmBaseDialog)), "txtPayee"),
            Tuple.Create("Record payment", CType(Function() New frmRecordPayment(editId), Func(Of frmBaseDialog)), "txtNotes"),
            Tuple.Create("Adjust expense", CType(Function() New frmExpenseAdjustment(adjustId), Func(Of frmBaseDialog)), "txtReason"),
            Tuple.Create("Capitalise", CType(Function() New frmCapitaliseExpense(capId), Func(Of frmBaseDialog)), "txtLife"),
            Tuple.Create("Dispose of an asset", CType(Function() New frmDisposeAsset(asset), Func(Of frmBaseDialog)), "txtReason"),
            Tuple.Create("Post depreciation", CType(Function() New frmPostDepreciation(), Func(Of frmBaseDialog)), "cboMonth"),
            Tuple.Create("Capitalisation threshold", CType(Function() New frmEquipmentThreshold(10000D), Func(Of frmBaseDialog)), "txtThreshold"),
            Tuple.Create("Add accounting period", CType(Function() New frmAddPeriod(New Date(2030, 1, 1)), Func(Of frmBaseDialog)), "cboYear"),
            Tuple.Create("Add category", CType(Function() New frmCategoryEditor(New CategoryRow With {.Kind = CategoryKind.Revenue}), Func(Of frmBaseDialog)), "txtName"),
            Tuple.Create("Edit category", CType(Function() New frmCategoryEditor(expenseCat), Func(Of frmBaseDialog)), "chkCapitalise"),
            Tuple.Create("Restore backup", CType(Function() New frmRestoreBackup("x.lensync", Nothing), Func(Of frmBaseDialog)), "txtConfirm"),
            Tuple.Create("Reason / note prompt", CType(prompt, Func(Of frmBaseDialog)), "txtValue"),
            Tuple.Create("Add user", CType(Function() New frmUserEditor(UserEditorMode.Add), Func(Of frmBaseDialog)), "cboRole"),
            Tuple.Create("Edit user", CType(Function() New frmUserEditor(UserEditorMode.Edit, staff1.Id), Func(Of frmBaseDialog)), "txtContact"),
            Tuple.Create("Reset password", CType(Function() New frmResetUserPassword(user), Func(Of frmBaseDialog)), "txtPassword"),
            Tuple.Create("Sign up", CType(Function() New frmSignUp(policy), Func(Of frmBaseDialog)), "chkTerms"),
            Tuple.Create("Forgot password", CType(Function() New frmForgotPassword("staff1", policy), Func(Of frmBaseDialog)), "txtAccount"),
            Tuple.Create("Set a new password", CType(Function() New frmChangePassword("staff1", policy), Func(Of frmBaseDialog)), "txtConfirmPassword")}

        Section("11.5 Cancel, X and Esc on every input dialog (4)")
        For Each d In dialogs
            Dim problems As New List(Of String)
            For Each how In {"Cancel", "X", "Esc"}
                Dim way As String = how
                Dim clean As ModalRun = RunModal(d.Item2.Invoke(), False, Sub(dlg) CloseBy(dlg, way))
                If clean.Questions.Count <> 0 OrElse clean.Result <> DialogResult.Cancel Then problems.Add($"{way}, unchanged: {clean}")
                Dim kept As Boolean = False
                Dim dirty As ModalRun = RunModal(d.Item2.Invoke(), True,
                    Sub(dlg) Change(Member(dlg, d.Item3)),
                    Sub(dlg) CloseBy(dlg, way),
                    Sub(dlg)
                        kept = dlg.Visible AndAlso dlg.IsDirty
                        CloseBy(dlg, way)
                    End Sub)
                If Not kept OrElse dirty.Result <> DialogResult.Cancel OrElse dirty.Questions.Count <> 2 OrElse dirty.Questions.Any(Function(q) q <> CancelText & " Yes/No") Then
                    problems.Add($"{way}, changed: kept={kept} {dirty}")
                End If
            Next
            Check($"{d.Item1}: unchanged closes at once; changed asks, No keeps it open, Yes closes it", problems.Count = 0, String.Join("; ", problems))
        Next

        Dim neverAsk As Type() = {GetType(frmMessage), GetType(frmBusy), GetType(frmCardDialog), GetType(frmExpenseDetails), GetType(frmRevenueDetails),
                                  GetType(frmFixedAssetDetails), GetType(frmReportHistory), GetType(frmReportLineDetails)}
        Dim covered As New HashSet(Of Type)(neverAsk)
        For Each d In dialogs
            Using dlg As frmBaseDialog = d.Item2.Invoke()
                covered.Add(dlg.GetType())
            End Using
        Next
        Dim missing As String = String.Join(", ", GetType(frmBaseDialog).Assembly.GetTypes().Where(Function(x) x.IsSubclassOf(GetType(frmBaseDialog)) AndAlso Not covered.Contains(x)).Select(Function(x) x.Name))
        Check("no dialog was left out of this list", missing = "", missing)
        Dim view As ModalRun = RunModal(New frmUserEditor(UserEditorMode.View, staff1.Id), False, Sub(dlg) CloseBy(dlg, "Cancel"))
        Check("View user: never asks", view.Questions.Count = 0, view.ToString())

        Section("11.5 Saving and an ended session don't ask (4)")
        Dim saved As ModalRun = RunModal(prompt(), False, Sub(dlg) CType(Member(dlg, "txtValue"), RoundedTextBox).Text = "because", Sub(dlg) dlg.AcceptButton.PerformClick())
        Check("a reason prompt, OK", saved.Questions.Count = 0 AndAlso saved.Result = DialogResult.OK, saved.ToString())
        saved = RunModal(New frmAddOperatingExpense(editId), False, Sub(dlg) CType(Member(dlg, "txtPayee"), RoundedTextBox).Text = "Saved payee",
                         Sub(dlg) CType(Member(dlg, "btnSave"), Button).PerformClick())
        Check("Edit Operating Expense, Save Changes", saved.Questions.Count = 0 AndAlso saved.Result = DialogResult.OK AndAlso ExpenseRepository.GetDetail(editId).SupplierName = "Saved payee", saved.ToString())
        saved = RunModal(New frmCategoryEditor(New CategoryRow With {.Kind = CategoryKind.Revenue}), False, Sub(dlg) CType(Member(dlg, "txtName"), RoundedTextBox).Text = "P11 Drone",
                         Sub(dlg) dlg.AcceptButton.PerformClick())
        Check("Add category, saved", saved.Questions.Count = 0 AndAlso saved.Result = DialogResult.OK, saved.ToString())
        Dim ended As ModalRun = RunModal(New frmSignUp(policy), False, Sub(dlg) Change(Member(dlg, "txtEmail")), Sub(dlg) dlg.CloseWithoutAsking())
        Check("changed, then the administrator ends the session: closes without asking", ended.Questions.Count = 0 AndAlso ended.Result = DialogResult.Cancel, ended.ToString())
        ended = RunModal(New frmSignUp(policy), False, Sub(dlg) Change(Member(dlg, "txtEmail")), Sub(dlg) CloseBy(dlg, "Cancel"), endSessionDuringQuestion:=True)
        Check("…also while the question is on screen", ended.Questions.Count = 1 AndAlso ended.Result = DialogResult.Cancel AndAlso Not ended.TimedOut, ended.ToString())

        Section("11.5 Add Operating Expense checks every field (4)")
        For Each edit In {False, True}
            Dim loaded As Boolean = False
            Using dlg As New frmAddOperatingExpense(If(edit, editId, CType(Nothing, Integer?))) With {.StartPosition = FormStartPosition.Manual, .Location = New Point(-6000, -6000), .ShowInTaskbar = False}
                AddHandler dlg.DataLoaded, Sub() loaded = True
                dlg.Show()
                PumpUntil(Function() loaded)
                Dim mode As String = If(edit, "Edit", "Add")
                Check($"{mode}: no Clear or Reset button; nothing changed after loading", Not AllControls(dlg).Any(Function(c) c.Text = "Clear" OrElse c.Text = "Reset") AndAlso Not dlg.IsDirty)
                Dim missed As New List(Of String)
                For Each name In {"dtpDate", "txtTerms", "dtpDue", "txtName", "cboCategory", "txtAmount", "cboStatus", "cboMethod", "txtPaid", "txtRef", "txtPayee", "txtDescription"}
                    Dim undo As Action = Change(Member(dlg, name))
                    If Not dlg.IsDirty Then missed.Add(name & " not noticed")
                    undo()
                    If dlg.IsDirty Then missed.Add(name & " still changed after putting it back")
                Next
                Dim path As FieldInfo = GetType(frmAddOperatingExpense).GetField("_attachPath", BindingFlags.Instance Or BindingFlags.NonPublic)
                path.SetValue(dlg, "C:\receipt.jpg")
                If Not dlg.IsDirty Then missed.Add("receipt not noticed")
                path.SetValue(dlg, "")
                Check($"{mode}: every field and the receipt; putting the value back = not changed", missed.Count = 0, String.Join(", ", missed))
                If edit Then
                    Dim terms As RoundedTextBox = CType(Member(dlg, "txtTerms"), RoundedTextBox)
                    Dim before As String = terms.Text
                    terms.Text = "30"
                    Check("Edit: only clicking into Credit Terms (n/30 shown as 30) isn't a change", before = "n/30" AndAlso Not dlg.IsDirty)
                End If
            End Using
        Next

        Section("11.5 Clear stays on search and filters (4)")
        For Each screen In New Control() {New ucRevenue(Nothing, "T"), New ucExpenses(Nothing, "T"), New ucJournalEntries(), New ucFinancialReports()}
            Check($"{screen.GetType().Name} still has Clear", AllControls(screen).OfType(Of RoundedButton)().Any(Function(b) b.Text = "Clear"))
            screen.Dispose()
        Next
    End Sub

    ''' <summary>Phase 11.6.</summary>
    Private Sub RevenueVsExpenses(admin As User, staff1 As User)
        LogIn(admin)
        Dim fm As Integer = _settings.FiscalYearStartMonth, fd As Integer = _settings.FiscalYearStartDay
        Dim today As Date = Date.Today
        Dim month As Tuple(Of Date, Date) = ReportPeriods.Range(ReportPeriodType.Monthly, today, fm, fd)
        Dim year As Tuple(Of Date, Date) = ReportPeriods.Range(ReportPeriodType.Annual, today, fm, fd)
        Dim ranges As New List(Of Tuple(Of String, Date, Date)) From {
            Tuple.Create("this month", month.Item1, month.Item2),
            Tuple.Create("last month", month.Item1.AddMonths(-1), month.Item1.AddDays(-1)),
            Tuple.Create("this quarter", ReportPeriods.Range(ReportPeriodType.Quarterly, today, fm, fd).Item1, ReportPeriods.Range(ReportPeriodType.Quarterly, today, fm, fd).Item2),
            Tuple.Create("this fiscal year", year.Item1, year.Item2),
            Tuple.Create("today", today, today),
            Tuple.Create("45 days across months", today.AddDays(-50), today.AddDays(-6)),
            Tuple.Create("five years", today.AddYears(-5), today),
            Tuple.Create("a period with nothing", New Date(2001, 1, 1), New Date(2001, 1, 31))}

        Section("11.9 No Cash / Accrual choice on Financial Reports (7)")
        Using reportScreen As New ucFinancialReports()
            Check("no switch to pick a basis", Not AllControls(reportScreen).OfType(Of SegmentedSwitch)().Any(Function(x) x.Items.Contains("Accrual")))
        End Using

        Section("11.6 Totals equal the Income Statement, the dashboard's calculation and hand-written SQL")
        For Each r In ranges
            CompareReports(r.Item1, r.Item2, r.Item3)
        Next
        For Each p As DashboardPeriod In [Enum].GetValues(GetType(DashboardPeriod))
            Dim d As DashboardData = DashboardRepository.Load(New DashboardRepository.Options With {
                .Period = p, .Today = today, .Method = _method, .FiscalStartMonth = fm, .FiscalStartDay = fd, .IncludeAdminItems = True})
            Dim c As IncomeStatement = Comparison(d.Range.Start, d.Range.EndExclusive.AddDays(-1))
            Check($"dashboard {p}: revenue {d.Current.Revenue:#,##0.00}, expenses {d.Current.Expenses:#,##0.00}, net = the report",
                  c.TotalRevenue = d.Current.Revenue AndAlso c.TotalExpenses = d.Current.Expenses AndAlso c.NetIncome = d.Current.NetIncome)
        Next

        Section("11.6 Only approved transactions and posted journals count; still equal after each change")
        Dim cat As Integer = ExpenseRepository.LoadFormOptions().Categories.First(Function(x) x.Name = "Other Operating Expenses").Id
        Dim cash As LookupOption = ExpenseRepository.LoadFormOptions().Methods.First(Function(x) Not x.RequiresReference)
        Dim before As IncomeStatement = Comparison(month.Item1, month.Item2)
        Dim id As Integer = ExpenseRepository.AddOperating(Expense("P11.6 report", 432.1D, cat, cash.Id)).Item1
        Dim after As IncomeStatement = Comparison(month.Item1, month.Item2)
        Check("a Pending expense changes nothing and is counted as left out", after.TotalExpenses = before.TotalExpenses AndAlso after.Facts.Count = before.Facts.Count AndAlso
              after.Excluded.Unverified = before.Excluded.Unverified + 1)
        ExpenseRepository.Approve({id})
        after = Comparison(month.Item1, month.Item2)
        Check("approved: expenses +432.10, one more transaction", after.TotalExpenses = before.TotalExpenses + 432.1D AndAlso
              after.Facts.Where(Function(f) f.Source = ReportRules.SourceExpense AndAlso f.SourceId = id).Sum(Function(f) f.Amount) = 432.1D)
        Dim rejected As Integer = ExpenseRepository.AddOperating(Expense("P11.6 rejected", 99D, cat, cash.Id)).Item1
        ExpenseRepository.Reject({rejected}, "test")
        Check("a Rejected expense isn't in it", Comparison(month.Item1, month.Item2).TotalExpenses = after.TotalExpenses)
        CompareReports("this month, after the changes", month.Item1, month.Item2)

        Section("11.6 Drill-down adds up")
        Dim full As IncomeStatement = Comparison(year.Item1, year.Item2)
        Dim wrong As List(Of String) = full.Lines.Where(Function(l) l.CanDrillDown).
            Where(Function(l) FinancialService.GetDrillDown(full, l.Key).Sum(Function(f) f.Amount) <> l.Amount.Value OrElse
                              FinancialService.DrillDownFromSnapshot(full, l.Key).Sum(Function(f) f.Amount) <> l.Amount.Value).Select(Function(l) l.Key).ToList()
        Check($"every category and total ({full.Lines.Where(Function(l) l.CanDrillDown).Count()}), live and from the snapshot", wrong.Count = 0, String.Join(", ", wrong))

        Section("11.6 Report History")
        Dim saved As IncomeStatement = FinancialService.Generate(FinancialService.OptionsFor(ReportPeriodType.Monthly, month.Item1, month.Item2, IncomeStatement.ComparisonTypeName))
        Dim savedJson As String = FinancialService.ToJson(saved)
        Check("Generate saves it, with its type and totals", Scalar(Of String)($"SELECT CONCAT(report_type, '|', total_revenue, '|', cost_of_services + operating_expenses, '|', net_income) FROM report_history WHERE id = {saved.HistoryId}") =
              FormattableString.Invariant($"Revenue vs Expenses|{saved.TotalRevenue:0.00}|{saved.TotalExpenses:0.00}|{saved.NetIncome:0.00}"))
        Check("the history lists it by type", FinancialService.ListHistory("Revenue vs").Any(Function(h) h.Id = saved.HistoryId AndAlso h.ReportType = "Revenue vs Expenses"))
        Dim later As Integer = ExpenseRepository.AddOperating(Expense("P11.6 later", 1000D, cat, cash.Id)).Item1
        ExpenseRepository.Approve({later})
        Dim opened As IncomeStatement = FinancialService.OpenHistory(saved.HistoryId)
        Check("after the data changed it still opens exactly as saved: lines, transactions and chart", opened.IsComparison AndAlso opened.FromHistory AndAlso
              FinancialService.ToJson(opened) = savedJson AndAlso Chart(opened) = Chart(saved))
        Dim again As IncomeStatement = FinancialService.Generate(FinancialService.OptionsFor(opened.PeriodType, opened.StartDate, opened.EndDate, opened.ReportType), opened.HistoryId)
        Check("regenerated: a new Revenue vs Expenses with today's data", again.IsComparison AndAlso again.TotalExpenses = saved.TotalExpenses + 1000D AndAlso again.RegeneratedFromNo = saved.ReportNo)

        Section("11.6 The screen")
        Dim screen As New ucFinancialReports(Nothing, "T")
        WithScreen(screen, Function() Not screen.SettingsLoaded,
            Sub()
                Dim type As RoundedDropDown = CType(Member(screen, "cboType"), RoundedDropDown)
                Check("the picker has both reports and starts on the Income Statement", type.Items.SequenceEqual({"Income Statement", "Revenue vs Expenses"}) AndAlso type.SelectedIndex = 0)
                type.SelectedIndex = 1
                screen.SetFilters(ReportPeriodType.Annual, today)
                screen.GenerateNow()
                PumpUntil(Function() screen.Statement IsNot Nothing)
                Dim st As IncomeStatement = screen.Statement
                Dim g As DataGridView = screen.FactsGrid
                Dim sum = Function(kind As String) g.Rows.Cast(Of DataGridViewRow)().Where(Function(r) CStr(r.Cells("colType").Value) = kind).Sum(Function(r) CDec(r.Cells("colAmount").Value))
                Check("Generate shows and saves it", st.IsComparison AndAlso st.ReportNo.StartsWith("RPT-") AndAlso g.Visible AndAlso CType(Member(screen, "chartReport"), Control).Visible)
                Check("the list has date, number, description, category, type and amount", g.Columns.Cast(Of DataGridViewColumn)().Select(Function(c) c.HeaderText).
                      SequenceEqual({"Date", "Number", "Description", "Category", "Type", "Amount"}))
                Check($"its {g.Rows.Count} rows add up to both totals", g.Rows.Count = st.Facts.Count AndAlso sum("Revenue") = st.TotalRevenue AndAlso sum("Expense") = st.TotalExpenses)
                Check("every row has a category of the report", g.Rows.Cast(Of DataGridViewRow)().All(Function(r) st.Lines.Any(Function(l) l.Label = CStr(r.Cells("colCategory").Value))))
                For Each kind In {Tuple.Create(ReportRules.SourceIncome, GetType(frmRevenueDetails)), Tuple.Create(ReportRules.SourceExpense, GetType(frmExpenseDetails)),
                                  Tuple.Create(ReportRules.SourceJournal, GetType(frmReportLineDetails))}
                    Dim row As DataGridViewRow = g.Rows.Cast(Of DataGridViewRow)().First(Function(r) CType(r.Tag, ReportFact).Source = kind.Item1)
                    Dim title As String = OpenAndClose(screen, row.Index, kind.Item2)
                    Check($"double-click {row.Cells("colNo").Value}: opens {kind.Item2.Name}", title IsNot Nothing AndAlso title.Contains(CStr(row.Cells("colNo").Value)), title)
                Next
                type.SelectedIndex = 0
                screen.GenerateNow()
                PumpUntil(Function() Not screen.Statement.IsComparison)
                Check("back to the Income Statement: its own columns, no transaction list or chart", screen.Grid.Columns("colPct").HeaderText = "% of Revenue" AndAlso Not g.Visible AndAlso
                      Not CType(Member(screen, "chartReport"), Control).Visible AndAlso screen.Grid.Rows.Count = screen.Statement.Lines.Count)
                screen.OpenSaved(saved.HistoryId)
                PumpUntil(Function() screen.Statement.HistoryId = saved.HistoryId)
                Check("a saved one opened from history sets the picker too", screen.ReportType = "Revenue vs Expenses" AndAlso screen.FactsGrid.Rows.Count = saved.Facts.Count)
            End Sub)

        Section("11.6 Opened with dates (for the dashboard)")
        Dim ctx As String = NavContexts.RevenueVsExpensesFor(today.AddDays(-6), today)
        Dim parsed As Tuple(Of Date, Date) = NavContexts.ReportDatesOf(ctx)
        Check($"""{ctx}"" keeps both dates; other contexts have none", parsed.Item1 = today.AddDays(-6) AndAlso parsed.Item2 = today AndAlso
              {Nothing, "", NavContexts.ReceivablesTile, NavContexts.RevenueVsExpenses, NavContexts.RevenueVsExpenses & " · x..y"}.All(Function(c) NavContexts.ReportDatesOf(c) Is Nothing))
        Dim reports As Integer = Scalar(Of Integer)("SELECT COUNT(*) FROM report_history")
        Using main As New frmMain() With {.StartPosition = FormStartPosition.Manual, .WindowState = FormWindowState.Normal, .Location = New Point(-6000, -6000), .ShowInTaskbar = False}
            main.Show()
            main.Navigate(AppScreen.Reports, ctx)
            Dim rep As ucFinancialReports = CType(main.CurrentView, ucFinancialReports)
            PumpUntil(Function() rep.Statement IsNot Nothing)
            Dim want As IncomeStatement = Comparison(today.AddDays(-6), today)
            Check("frmMain.Navigate shows that report for those dates, as Custom", rep.Statement IsNot Nothing AndAlso rep.Statement.IsComparison AndAlso rep.PeriodType = ReportPeriodType.Custom AndAlso
                  rep.StartDate = today.AddDays(-6) AndAlso rep.EndDate = today AndAlso rep.Statement.TotalRevenue = want.TotalRevenue AndAlso rep.Statement.TotalExpenses = want.TotalExpenses)
            Check("…and saves nothing", rep.Statement.ReportNo = "" AndAlso Scalar(Of Integer)("SELECT COUNT(*) FROM report_history") = reports)
            rep.GenerateNow()
            PumpUntil(Function() rep.Statement.ReportNo <> "")
            Check("Generate then saves it", Scalar(Of Integer)("SELECT COUNT(*) FROM report_history") = reports + 1)
        End Using

        Section("11.6 Excel, PDF and print")
        Dim folder As String = If(Environment.GetEnvironmentVariable("LENSYNC_SAMPLES"), IO.Path.GetTempPath())
        Dim report As IncomeStatement = FinancialService.Generate(FinancialService.OptionsFor(ReportPeriodType.Quarterly, ranges(2).Item2, ranges(2).Item3, IncomeStatement.ComparisonTypeName))
        Dim table As ExportTable = ucFinancialReports.BuildExportTable(report)
        Dim header As ExportHeader = ExportHeader.Load()
        Dim name As String = IO.Path.Combine(folder, "Revenue_vs_Expenses")
        Check("file name", ucFinancialReports.ExportFileName(report) = FormattableString.Invariant($"Revenue_vs_Expenses_{report.StartDate:yyyy-MM-dd}_to_{report.EndDate:yyyy-MM-dd}_{report.ReportNo}"))
        ExportService.Export(table, header, ExportFormat.Excel, name & ".xlsx")
        Using wb As New ClosedXML.Excel.XLWorkbook(name & ".xlsx")
            Dim s1 = wb.Worksheet(1), s2 = wb.Worksheet(2)
            Dim valueOf = Function(label As String) s1.RowsUsed().Where(Function(r) r.Cell(1).GetString() = label).Select(Function(r) CDec(r.Cell(2).GetDouble())).FirstOrDefault()
            Dim rows = s2.RowsUsed().Where(Function(r) {"Revenue", "Expense"}.Contains(r.Cell(5).GetString())).ToList()
            Dim sumOf = Function(type As String) rows.Where(Function(r) r.Cell(5).GetString() = type).Sum(Function(r) CDec(r.Cell(6).GetDouble()))
            Check("Excel sheet 1: both totals, and the chart", valueOf("Total Revenue") = report.TotalRevenue AndAlso valueOf("Total Expenses") = report.TotalExpenses AndAlso s1.Pictures.Count >= 1)
            Check($"Excel sheet 2: {rows.Count} transactions, adding up to the totals", wb.Worksheets.Count = 2 AndAlso s2.Name = "Transactions" AndAlso rows.Count = report.Facts.Count AndAlso
                  sumOf("Revenue") = report.TotalRevenue AndAlso sumOf("Expense") = report.TotalExpenses)
        End Using
        ExportService.Export(table, header, ExportFormat.Pdf, name & ".pdf")
        Using pdf = PdfSharp.Pdf.IO.PdfReader.Open(name & ".pdf", PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import)
            Check($"PDF: {pdf.PageCount} pages (the transactions start a new one)", pdf.PageCount >= 2)
        End Using
        Using doc As New ExportPrintDocument(table, header)
            Dim preview As New Drawing.Printing.PreviewPrintController()
            doc.PrintController = preview
            doc.Print()
            Dim pages = preview.GetPreviewPageInfo()
            Check($"print: {pages.Length} pages", pages.Length >= 2 AndAlso pages.Length = doc.PageCount)
            For i As Integer = 0 To Math.Min(1, pages.Length - 1)
                Using bmp As New Bitmap(CInt(pages(i).PhysicalSize.Width), CInt(pages(i).PhysicalSize.Height))
                    Using g As Graphics = Graphics.FromImage(bmp)
                        g.Clear(Color.White)
                        g.DrawImage(pages(i).Image, 0, 0, bmp.Width, bmp.Height)
                    End Using
                    bmp.Save(name & $"_print_{i + 1}.png", Drawing.Imaging.ImageFormat.Png)
                End Using
            Next
        End Using

        Section("11.6 Staff are refused")
        LogIn(staff1)
        Dim o As New FinancialService.StatementOptions With {.ReportType = IncomeStatement.ComparisonTypeName, .StartDate = today, .EndDate = today}
        Check("building, saving, opening and exporting it", ExpectRefused(Sub() FinancialService.BuildReport(o)) IsNot Nothing AndAlso ExpectRefused(Sub() FinancialService.Generate(o)) IsNot Nothing AndAlso
              ExpectRefused(Sub() FinancialService.OpenHistory(saved.HistoryId)) IsNot Nothing AndAlso ExpectRefused(Sub() ExportService.CheckAllowed(table)) IsNot Nothing AndAlso
              ExpectRefused(Sub() ExportService.CheckAllowed(table.Detail)) IsNot Nothing)
        Dim refusedScreen As New ucFinancialReports(ctx, "T")
        WithScreen(refusedScreen, Function() False,
            Sub()
                PumpUntil(Function() False, 0.5)
                Check("the screen opened with dates shows nothing", Not refusedScreen.IsAllowed AndAlso refusedScreen.Statement Is Nothing)
            End Sub)
    End Sub

    Private Function Comparison(first As Date, last As Date) As IncomeStatement
        Return FinancialService.BuildReport(FinancialService.OptionsFor(ReportPeriodType.Custom, first, last, IncomeStatement.ComparisonTypeName))
    End Function

    Private Function Chart(st As IncomeStatement) As String
        Return String.Join(";", st.ChartBuckets().Select(Function(b) FormattableString.Invariant($"{b.First:yyyyMMdd}-{b.ToExclusive:yyyyMMdd} {b.Revenue} {b.Expenses}")))
    End Function

    ''' <summary>Revenue vs Expenses = Income Statement = dashboard totals = SQL written here from REPORT_RULES.md §2.</summary>
    Private Sub CompareReports(name As String, first As Date, last As Date)
        Dim c As IncomeStatement = Comparison(first, last)
        Dim s As IncomeStatement = FinancialService.BuildIncomeStatement(FinancialService.OptionsFor(ReportPeriodType.Custom, first, last))
        Dim t As PeriodTotals = FinancialService.GetTotals(_method, first, last.AddDays(1))
        Dim dates = Function(column As String) FormattableString.Invariant($"{column} >= '{first:yyyy-MM-dd}' AND {column} < '{last.AddDays(1):yyyy-MM-dd}'")
        Dim journal = Function(types As String, amount As String) $"(SELECT COALESCE(SUM({amount}), 0) FROM journal_entries j JOIN journal_entry_lines l ON l.journal_entry_id = j.id " &
                      $"JOIN ledger_accounts a ON a.id = l.account_id WHERE j.status = 'Posted' AND a.account_type IN ({types}) AND {dates("j.entry_date")})"
        Dim revenue As Decimal = Scalar(Of Decimal)("SELECT (SELECT COALESCE(SUM(amount_paid), 0) FROM revenue_transactions WHERE is_verified = 1 AND is_deleted = 0 AND is_duplicate = 0 AND " &
                                                    dates("payment_date") & ") + " & journal("'Revenue'", "l.credit - l.debit"))
        Dim expenses As Decimal = Scalar(Of Decimal)("SELECT (SELECT COALESCE(SUM(p.amount), 0) FROM expense_payments p JOIN expense_transactions e ON e.id = p.expense_transaction_id " &
            "JOIN expense_categories ec ON ec.id = e.expense_category_id JOIN ledger_accounts a ON a.id = ec.account_id " &
            "WHERE p.is_verified = 1 AND p.is_voided = 0 AND e.is_verified = 1 AND e.is_deleted = 0 AND e.is_duplicate = 0 AND a.account_type IN ('Cost of Services', 'Operating Expense') " &
            "AND e.id NOT IN (SELECT expense_transaction_id FROM fixed_assets WHERE expense_transaction_id IS NOT NULL) AND " & dates("p.payment_date") & ") + " &
            journal("'Cost of Services', 'Operating Expense'", "l.debit - l.credit"))
        Check($"{name}: revenue {c.TotalRevenue:#,##0.00} and expenses {c.TotalExpenses:#,##0.00} = Income Statement = dashboard = SQL",
              c.TotalRevenue = s.TotalRevenue AndAlso c.TotalExpenses = s.CostOfServices + s.OperatingExpenses AndAlso c.NetIncome = s.NetIncome AndAlso
              c.TotalRevenue = t.Revenue AndAlso c.TotalExpenses = t.Expenses AndAlso c.TotalRevenue = revenue AndAlso c.TotalExpenses = expenses,
              $"IS {s.TotalRevenue}/{s.CostOfServices + s.OperatingExpenses} dashboard {t.Revenue}/{t.Expenses} SQL {revenue}/{expenses}")
        Dim own = Function(x As IncomeStatement) String.Join(";", x.Lines.Where(Function(l) l.Kind = StatementLineKind.Detail).OrderBy(Function(l) l.Key).Select(Function(l) l.Key & "=" & l.Label & "=" & l.Amount))
        Dim line = Function(key As String) c.FindLine(key).Amount.Value
        Dim buckets As List(Of ReportBucket) = c.ChartBuckets()
        Dim whole As Boolean = buckets.First().First = first AndAlso buckets.Last().ToExclusive = last.AddDays(1) AndAlso
                               Enumerable.Range(1, buckets.Count - 1).All(Function(i) buckets(i).First = buckets(i - 1).ToExclusive)
        Check($"…the same categories; total lines, {c.Facts.Count} transactions and {buckets.Count} chart columns ({c.BucketUnit}) add up", own(c) = own(s) AndAlso
              line(FinancialService.KeyTotalRevenue) = c.TotalRevenue AndAlso line(FinancialService.KeyTotalExpenses) = c.TotalExpenses AndAlso line(FinancialService.KeyNetIncome) = c.NetIncome AndAlso
              c.Facts.Where(Function(f) f.Kind = "Revenue").Sum(Function(f) f.Amount) = c.TotalRevenue AndAlso c.Facts.Where(Function(f) f.Kind <> "Revenue").Sum(Function(f) f.Amount) = c.TotalExpenses AndAlso
              whole AndAlso buckets.Sum(Function(b) b.Revenue) = c.TotalRevenue AndAlso buckets.Sum(Function(b) b.Expenses) = c.TotalExpenses)
    End Sub

    ''' <summary>Opens a transaction of the report; returns all the text of the dialog of that type once it has loaded, then closes it.</summary>
    Private Function OpenAndClose(screen As ucFinancialReports, row As Integer, type As Type) As String
        Dim text As String = Nothing
        Dim seen As Integer = 0
        Using t As New Timer With {.Interval = 100}
            AddHandler t.Tick,
                Sub()
                    Dim dlg As Form = Application.OpenForms.Cast(Of Form)().LastOrDefault(Function(f) f.Modal AndAlso f.Visible)
                    If dlg Is Nothing Then Return
                    seen += 1
                    If seen < 8 Then Return
                    If dlg.GetType() Is type Then
                        text = dlg.Text & " " & String.Join(" ", AllControls(dlg).Select(Function(c) c.Text))
                        Dim grid As DataGridView = AllControls(dlg).OfType(Of DataGridView)().FirstOrDefault()
                        If grid IsNot Nothing AndAlso grid.SelectedRows.Count > 0 Then text &= " " & String.Join(" ", grid.SelectedRows(0).Cells.Cast(Of DataGridViewCell)().Select(Function(c) Convert.ToString(c.Value)))
                    End If
                    dlg.Close()
                End Sub
            t.Start()
            GetType(ucFinancialReports).GetMethod("OpenFact", BindingFlags.Instance Or BindingFlags.NonPublic).Invoke(screen, New Object() {row})
        End Using
        Return text
    End Function

    ''' <summary>Phase 11.7.</summary>
    Private Sub DashboardRoles(admin As User, staff1 As User, staff2 As User)
        Dim today As Date = Date.Today
        Dim folder As String = If(Environment.GetEnvironmentVariable("LENSYNC_SAMPLES"), IO.Path.GetTempPath())

        Section("11.7 Admin dashboard")
        LogIn(admin)
        Dim services As Integer = Scalar(Of Integer)("SELECT COUNT(DISTINCT service_name) FROM revenue_transactions WHERE is_verified = 1 AND is_deleted = 0 AND is_duplicate = 0 AND amount_paid > 0")
        Check($"top services: 3 of {services}, the biggest ones", services > 3 AndAlso Dash().TopServices.Count = 3 AndAlso Dash().TopServices.Select(Function(s) s.Amount).SequenceEqual(
              Column("SELECT SUM(amount_paid) FROM revenue_transactions WHERE is_verified = 1 AND is_deleted = 0 AND is_duplicate = 0 AND amount_paid > 0 GROUP BY service_name ORDER BY 1 DESC LIMIT 3").Select(Function(x) CDec(x))))
        Dim links As New List(Of Tuple(Of AppScreen, String))
        Dim d As New ucDashboard()
        AddHandler d.NavigateRequested, Sub(s, c) links.Add(Tuple.Create(s, c))
        WithScreen(d, Function() d.Data Is Nothing OrElse d.IsLoading,
            Sub()
                Dim titles As List(Of String) = AllControls(d).OfType(Of DashboardTile)().Select(Function(t) t.Title).ToList()
                Check("tiles: no Quick actions; Top 3 services; the period switch is there", titles.Contains("Top 3 services") AndAlso titles.Contains("Needs attention") AndAlso
                      Not titles.Contains("Quick actions") AndAlso CType(Member(d, "swPeriod"), Control).Visible, String.Join(", ", titles))
                Check("no ""Open items"" label after loading", Not AllControls(d).OfType(Of DashboardTile)().Any(Function(t) t.Note = "Open items"))
                Dim a As AttentionCounts = d.Data.Attention
                Dim row As ActionRow = CType(Member(d, "rowVerify"), ActionRow)
                Check($"Waiting for approval: {a.WaitingForApproval}", row.Visible AndAlso CStr(Member(row, "_badge")) = a.WaitingForApproval.ToString() AndAlso a.WaitingForApproval =
                      Scalar(Of Integer)("SELECT (SELECT COUNT(*) FROM revenue_transactions WHERE is_verified + is_rejected + is_deleted + is_duplicate = 0) + " &
                                         "(SELECT COUNT(*) FROM expense_transactions WHERE is_verified + is_rejected + is_deleted + is_duplicate = 0) + " &
                                         "(SELECT COUNT(*) FROM expense_payments p JOIN expense_transactions e ON e.id = p.expense_transaction_id WHERE p.is_verified + p.is_rejected + p.is_voided = 0 " &
                                         "AND e.is_deleted + e.is_duplicate + e.is_rejected = 0 AND (e.is_verified = 1 OR p.is_initial = 0))"))
                row.PerformClick()
                Dim menu As ContextMenuStrip = CType(Member(d, "menuPending"), ContextMenuStrip)
                Check("…several kinds: it asks which list", links.Count = 0 AndAlso menu.Items.Count = ucDashboard.PendingLists(a).Count AndAlso menu.Items.Count > 1)
                Check("…and the menu uses the screen names Receivables and Payables", menu.Items.Cast(Of ToolStripItem)().All(Function(i) i.Text.StartsWith("Receivables") OrElse i.Text.StartsWith("Payables")))
                menu.Items(1).PerformClick()
                Check("…and opens that one, filtered", links.Last().Item1 = AppScreen.Expenses AndAlso links.Last().Item2 = NavContexts.ImportsToVerify)
                menu.Close()
                For Each p As DashboardPeriod In [Enum].GetValues(GetType(DashboardPeriod))
                    d.SelectedPeriod = p
                    PumpUntil(Function() Not d.IsLoading AndAlso d.Data.Range.Period = p)
                    GetType(Control).GetMethod("OnClick", BindingFlags.Instance Or BindingFlags.NonPublic).Invoke(Member(d, "chartTrend"), New Object() {EventArgs.Empty})
                    Dim dates As Tuple(Of Date, Date) = NavContexts.ReportDatesOf(links.Last().Item2)
                    Check($"chart click, {p}: Revenue vs Expenses for {dates.Item1:MMM d} – {dates.Item2:MMM d}", links.Last().Item1 = AppScreen.Reports AndAlso dates.Item1 = d.Data.Range.Start AndAlso dates.Item2 = today)
                Next
                Dim s As StudioSettings = AuthService.GetSettingsOrDefaults()
                s.NotifyCustomerBalances = False : s.NotifySupplierPayables = False : s.NotifyUnverified = False : s.NotifyDuplicates = False
                d.ApplyNotifications(s)
                Check("all alerts off: the tile still says so", CType(Member(d, "tileAttention"), DashboardTile).Note.StartsWith("Alerts are off"))
            End Sub)
        Dim one As New AttentionCounts With {.UnverifiedPayments = 2}
        Check("only payments waiting: straight to the bills with a Pending payment", ucDashboard.PendingLists(one).Single().Item3 = NavContexts.PaymentsToVerify)

        Section("11.7 Staff: a day with nothing")
        LogIn(staff1)
        Dim empty As StaffDashboardData = DashboardRepository.LoadStaff(_method, New Date(2001, 1, 1), staff1.Id)
        Using g As New StaffDashboardGrid(New DashboardTile())
            g.ShowData(empty)
            Dim chartText As EmptyState = CType(Member(g, "emptyChart"), EmptyState)
            Check("no ₱0 bars: a friendly message instead", empty.Revenue = 0D AndAlso empty.TopServices.Count = 0 AndAlso chartText.Text = "Nothing recorded yet today" AndAlso
                  CType(Member(g, "emptyTop"), EmptyState).Text = "No services yet today")
            empty.PendingRevenue = 3500D
            g.ShowData(empty)
            Check("only pending: says how much waits", chartText.Text = "Nothing approved yet today" AndAlso chartText.Message.Contains("₱3,500.00 revenue"), chartText.Message)
        End Using

        Section("11.7 Staff: today's overview")
        Dim cat As Integer = ExpenseRepository.LoadFormOptions().Categories.First(Function(x) x.Name = "Other Operating Expenses").Id
        Dim cash As LookupOption = ExpenseRepository.LoadFormOptions().Methods.First(Function(x) Not x.RequiresReference)
        Dim before As StaffDashboardData = DashboardRepository.LoadStaff(_method, today, staff1.Id)
        Dim waits As Integer = ExpenseRepository.AddOperating(Expense("P11.7 waits", 700D, cat, cash.Id)).Item1
        Dim ok As Integer = ExpenseRepository.AddOperating(Expense("P11.7 approved", 250D, cat, cash.Id)).Item1
        Dim bad As Integer = ExpenseRepository.AddOperating(Expense("P11.7 rejected", 90D, cat, cash.Id)).Item1
        Bill("P117-A", "INV-P117A", 0, Nothing, 600D)
        Bill("P117-B", "INV-P117B", 0, Nothing, 400D)
        IntegrationService.RefreshFromBilling()
        LogIn(staff2)
        Dim others As Integer = ExpenseRepository.AddOperating(Expense("P11.7 of staff2", 55D, cat, cash.Id)).Item1
        LogIn(admin)
        ExpenseRepository.Approve({ok})
        ExpenseRepository.Reject({bad}, "Wrong amount, receipt says 80")
        RevenueRepository.Approve({Scalar(Of Integer)("SELECT id FROM revenue_transactions WHERE source_ref = 'P117-A'")})
        LogIn(staff1)
        Dim sd As StaffDashboardData = DashboardRepository.LoadStaff(_method, today, staff1.Id)
        Check($"Revenue Today: approved {sd.Revenue:#,##0.00}, pending {sd.PendingRevenue:#,##0.00} beside it", sd.Revenue = before.Revenue + 600D AndAlso sd.PendingRevenue >= before.PendingRevenue + 400D)
        Check($"Expenses Today: approved {sd.Expenses:#,##0.00}, pending {sd.PendingExpenses:#,##0.00}; rejected in neither", sd.Expenses = before.Expenses + 250D AndAlso sd.PendingExpenses = before.PendingExpenses + 700D + 55D)
        Dim totals As PeriodTotals = FinancialService.GetTotals(_method, today, today.AddDays(1))
        Check("the same totals as the administrator's dashboard and the report", sd.Revenue = totals.Revenue AndAlso sd.Expenses = totals.Expenses)
        Check("My expenses waiting: mine only", sd.MyPendingExpenses = before.MyPendingExpenses + 1 AndAlso sd.MyPendingAmount = before.MyPendingAmount + 700D)
        Check("Pending transactions: everyone's, the same count as the administrator's", sd.Waiting.WaitingForApproval = Dash().Attention.WaitingForApproval AndAlso
              sd.Waiting.UnverifiedExpenses = before.Waiting.UnverifiedExpenses + 2)
        Check("net income is not part of the staff data", Not GetType(StaffDashboardData).GetProperties().Any(Function(p) p.Name.Contains("Net") OrElse p.PropertyType Is GetType(PeriodTotals)))

        Section("11.7 Staff: my recent transactions and notifications")
        Dim mine = Function(id As Integer) sd.MyRecent.FirstOrDefault(Function(r) r.Id = id AndAlso Not r.IsBillPayment)
        Check("Pending, Approved and Rejected, newest first; nothing of staff2's", mine(waits).StatusText = "Pending" AndAlso mine(ok).StatusText = "Approved" AndAlso mine(bad).StatusText = "Rejected" AndAlso
              sd.MyRecent(0).Id = bad AndAlso mine(others) Is Nothing)
        Check("no automatic imports", sd.MyRecent.All(Function(r) Scalar(Of String)($"SELECT source FROM expense_transactions WHERE id = {r.Id}") = "Operating" OrElse r.IsBillPayment))
        Check("hovering the rejected one says why", TransactionList.TipText(mine(bad)).Contains("Rejected: Wrong amount, receipt says 80"))
        Check("notifications: the approval and the rejection with its reason", sd.Notices.Any(Function(n) n.ExpenseId = ok AndAlso Not n.IsRejected) AndAlso
              sd.Notices.Any(Function(n) n.ExpenseId = bad AndAlso n.IsRejected AndAlso n.Reason.Contains("receipt says 80")) AndAlso Not sd.Notices.Any(Function(n) n.ExpenseId = waits OrElse n.ExpenseId = others))
        Check("staff2 sees none of them", Not DashboardRepository.LoadStaff(_method, today, staff2.Id).Notices.Any(Function(n) n.ExpenseId = ok OrElse n.ExpenseId = bad))

        Section("11.7 Staff: the screen")
        For Each size In {New Size(1278, 661), New Size(1832, 965)}
            Dim sz As Size = size
            links.Clear()
            Dim v As New ucDashboard()
            AddHandler v.NavigateRequested, Sub(s, c) links.Add(Tuple.Create(s, c))
            WithScreen(v, Function() v.StaffData Is Nothing OrElse v.IsLoading,
                Sub()
                    v.Dock = DockStyle.None      ' a window can't be larger than this PC's screen; a control can
                    v.Size = sz
                    PumpUntil(Function() False, 0.3)
                    Dim page As Control = CType(Member(v, "pnlPage"), Control)
                    Check($"{sz.Width}×{sz.Height}: fits without scrolling", page.Height <= v.ClientSize.Height AndAlso page.Width <= v.ClientSize.Width, page.Size.ToString())
                    Dim grid As Control = CType(Member(v, "gridStaff"), Control)
                    Check("no Net Income, period switch, Receivables or Payables tiles", Not AllControls(v).OfType(Of NetIncomeTile)().Any() AndAlso Not CType(Member(v, "swPeriod"), Control).Visible AndAlso
                          grid.Controls.OfType(Of KpiTile)().Select(Function(k) k.AccessibleName).SequenceEqual({"Revenue Today", "Expenses Today", "Pending transactions", "My expenses waiting for approval"}))
                    Dim chart As ReportChart = CType(Member(grid, "chartToday"), ReportChart)
                    Check("today's chart shows the two approved totals", chart.Visible AndAlso CDec(chart.Series("Revenue").Points(0).YValues(0)) = sd.Revenue AndAlso CDec(chart.Series("Expenses").Points(0).YValues(0)) = sd.Expenses)
                    GetType(Control).GetMethod("OnClick", BindingFlags.Instance Or BindingFlags.NonPublic).Invoke(chart, New Object() {EventArgs.Empty})
                    Check("…each with its name and amount, no legend to cut off", Not chart.Legends(0).Enabled AndAlso chart.ChartAreas(0).AxisX.CustomLabels.Select(Function(l) l.Text).SequenceEqual({"Revenue", "Expenses"}))
                    Check("it isn't a link (reports are for the administrator)", links.Count = 0 AndAlso Not chart.Cursor = Cursors.Hand)
                    Dim rows As List(Of ActionRow) = AllControls(grid).OfType(Of ActionRow)().ToList()
                    rows.First(Function(r) r.Text.Contains("was rejected")).PerformClick()
                    Check("a rejected notification opens the rejected list in Payables", links.Last().Item1 = AppScreen.Expenses AndAlso links.Last().Item2 = NavContexts.MyRejectedExpenses)
                    GetType(Control).GetMethod("OnClick", BindingFlags.Instance Or BindingFlags.NonPublic).Invoke(Member(grid, "kpiMine"), New Object() {EventArgs.Empty})
                    Check("My expenses waiting opens Pending operating expenses", links.Last().Item2 = NavContexts.MyPendingExpenses)
                    Using bmp As New Bitmap(sz.Width, sz.Height)
                        v.DrawToBitmap(bmp, New Rectangle(Point.Empty, sz))
                        bmp.Save(IO.Path.Combine(folder, $"staff_dashboard_{sz.Width}.png"), Drawing.Imaging.ImageFormat.Png)
                    End Using
                End Sub)
        Next
        Using list As New ucExpenses(NavContexts.MyPendingExpenses, "T")
            Check("…with the filters set: Operating, Pending, all dates", list.View = ucExpenses.ListView.AllTransactions AndAlso list.SourceTab = ExpenseSource.Operating AndAlso
                  CType(Member(list, "cboReview"), RoundedDropDown).SelectedIndex = CInt(ExpenseReview.Pending))
        End Using
        Dim gone As String() = {"GenerateReport", "AddOperatingExpense", "RefreshFromBilling", "RefreshFromInventory"}
        Check("the quick action constants are gone", Not GetType(NavContexts).GetFields().Any(Function(f) gone.Contains(f.Name)))
    End Sub

    ''' <summary>S3: Edit, opened as Payables opens it, for staff.</summary>
    Private Sub StaffEdit(staff1 As User, staff2 As User)
        Section("S3 Staff open Edit on their own expense only")
        LogIn(staff1)
        Dim cat As Integer = ExpenseRepository.LoadFormOptions().Categories.First(Function(c) c.Name = "Other Operating Expenses").Id
        Dim id As Integer = ExpenseRepository.AddOperating(Expense("P11 staff edit", 120D, cat, Nothing)).Item1
        Dim opened As Tuple(Of Boolean, Boolean, String) = OpenEdit(id, "P11 staff edited")
        Check("their own Pending expense: the form opens, with no refusal, and saves", opened.Item1 AndAlso opened.Item2 AndAlso
              ExpenseRepository.GetDetail(id).ExpenseName = "P11 staff edited", opened.Item3)
        LogIn(staff2)
        opened = OpenEdit(id, "P11 not allowed")
        Check("someone else's: can't be saved, and the form says why", Not opened.Item1 AndAlso opened.Item3 = ExpenseRules.NotYourExpense AndAlso
              ExpenseRepository.GetDetail(id).ExpenseName = "P11 staff edited", opened.Item3)
    End Sub

    ''' <summary>ShowEdit with a new name typed, then Save when it is enabled. Returns (save enabled, saved, message shown).</summary>
    Private Function OpenEdit(id As Integer, newName As String) As Tuple(Of Boolean, Boolean, String)
        Dim enabled As Boolean = False, message As String = "", done As Boolean = False
        Dim started As DateTime = DateTime.Now
        Using t As New Timer With {.Interval = 50}
            AddHandler t.Tick,
                Sub()
                    Dim box As frmMessage = Application.OpenForms.OfType(Of frmMessage)().FirstOrDefault(Function(f) f.Visible)
                    If box IsNot Nothing Then
                        message = AllControls(box).OfType(Of Label)().First(Function(l) l.Name = "lblMessage").Text
                        box.AcceptButton.PerformClick()
                        Return
                    End If
                    Dim dlg As frmAddOperatingExpense = Application.OpenForms.OfType(Of frmAddOperatingExpense)().FirstOrDefault(Function(f) f.Visible)
                    If dlg Is Nothing OrElse done Then Return
                    Dim save As Button = CType(Member(dlg, "btnSave"), Button)
                    Dim notice As NoticeBar = CType(Member(dlg, "ntcNotice"), NoticeBar)
                    If save.Enabled Then
                        done = True
                        enabled = True
                        CType(Member(dlg, "txtName"), RoundedTextBox).Text = newName
                        save.PerformClick()
                    ElseIf notice.Visible OrElse (DateTime.Now - started).TotalSeconds > 15 Then
                        done = True
                        message = CStr(Member(dlg, "_loadError"))
                        dlg.CloseWithoutAsking()
                    End If
                End Sub
            t.Start()
            Dim saved As Boolean = frmAddOperatingExpense.ShowEdit(Nothing, id)
            t.Stop()
            Return Tuple.Create(enabled, saved, message)
        End Using
    End Function

    ''' <summary>Changes a field as a user would; returns the undo.</summary>
    Private Function Change(field As Object) As Action
        If TypeOf field Is RoundedDropDown Then
            Dim c As RoundedDropDown = CType(field, RoundedDropDown)
            Dim old As Integer = c.SelectedIndex
            c.SelectedIndex = If(old + 1 < c.Items.Length, old + 1, old - 1)
            Return Sub() c.SelectedIndex = old
        End If
        If TypeOf field Is RoundedDatePicker Then
            Dim d As RoundedDatePicker = CType(field, RoundedDatePicker)
            Dim old As Date = d.Value
            Dim wasEmpty As Boolean = d.IsEmpty
            d.SetDate(old.AddDays(1))
            Return Sub() d.SetDate(old, wasEmpty)
        End If
        If TypeOf field Is CheckBox Then
            Dim k As CheckBox = CType(field, CheckBox)
            k.Checked = Not k.Checked
            Return Sub() k.Checked = Not k.Checked
        End If
        Dim t As RoundedTextBox = CType(field, RoundedTextBox)
        Dim text As String = t.Text
        t.Text = text & "7"
        Return Sub() t.Text = text
    End Function

    Private Sub CloseBy(dlg As frmBaseDialog, how As String)
        Select Case how
            Case "X" : PostMessage(dlg.Handle, WM_SYSCOMMAND, New IntPtr(SC_CLOSE), IntPtr.Zero)
            Case "Esc" : PostMessage(AllControls(dlg).OfType(Of Button)().First(Function(b) b.Visible).Handle, WM_KEYDOWN, New IntPtr(CInt(Keys.Escape)), New IntPtr(&H10001))
            Case Else
                Dim f As FieldInfo = If(dlg.GetType().GetField("btnCancel", BindingFlags.Instance Or BindingFlags.NonPublic), GetType(frmCardDialog).GetField("btnSecondary", BindingFlags.Instance Or BindingFlags.NonPublic))
                CType(f.GetValue(dlg), Button).PerformClick()
        End Select
    End Sub

    Private Class ModalRun
        Public Result As DialogResult
        Public TimedOut As Boolean
        Public ReadOnly Questions As New List(Of String)
        Public Overrides Function ToString() As String
            Return $"result={Result} questions=[{String.Join(" | ", Questions)}]{If(TimedOut, " TIMED OUT", "")}"
        End Function
    End Class

    ''' <summary>
    ''' Shows a dialog with ShowDialog and runs one step per timer tick once it has loaded. A question is answered No the
    ''' first time when noFirst, and Yes after that.
    ''' </summary>
    Private Function RunModal(dlg As frmBaseDialog, noFirst As Boolean, step1 As Action(Of frmBaseDialog), Optional step2 As Action(Of frmBaseDialog) = Nothing,
                              Optional step3 As Action(Of frmBaseDialog) = Nothing, Optional endSessionDuringQuestion As Boolean = False) As ModalRun
        Dim run As New ModalRun()
        Dim steps As New Queue(Of Action(Of frmBaseDialog))({step1, step2, step3}.Where(Function(s) s IsNot Nothing))
        Dim loadedEvent As EventInfo = dlg.GetType().GetEvent("DataLoaded")
        Dim ready As Boolean = loadedEvent Is Nothing
        Dim onLoaded As EventHandler = Sub() ready = True
        If loadedEvent IsNot Nothing Then loadedEvent.AddEventHandler(dlg, onLoaded)
        Dim started As DateTime = DateTime.Now
        dlg.StartPosition = FormStartPosition.Manual
        dlg.Location = New Point(-6000, -6000)
        dlg.ShowInTaskbar = False
        Using t As New Timer With {.Interval = 30}
            AddHandler t.Tick,
                Sub()
                    Dim box As frmMessage = Application.OpenForms.OfType(Of frmMessage)().FirstOrDefault(Function(f) f.Visible)
                    If box IsNot Nothing Then
                        Dim yes As Button = CType(box.AcceptButton, Button), no As Button = CType(box.CancelButton, Button)
                        run.Questions.Add(AllControls(box).OfType(Of Label)().First(Function(l) l.Name = "lblMessage").Text & " " & yes.Text & "/" & no.Text)
                        If endSessionDuringQuestion Then
                            dlg.CloseWithoutAsking()
                            no.PerformClick()
                        Else
                            Call If(noFirst AndAlso run.Questions.Count = 1, no, yes).PerformClick()
                        End If
                    ElseIf (DateTime.Now - started).TotalSeconds > 15 Then
                        run.TimedOut = True
                        dlg.CloseWithoutAsking()
                    ElseIf ready AndAlso dlg.Visible AndAlso steps.Count > 0 Then
                        steps.Dequeue()(dlg)
                    End If
                End Sub
            t.Start()
            run.Result = dlg.ShowDialog()
            t.Stop()
        End Using
        dlg.Dispose()
        Return run
    End Function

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
        Check("staff1's dashboard lists it with the reason", Notices(staff1).Any(Function(n) n.IsRejected AndAlso n.RefNo = sd.TransactionNo AndAlso n.Reason.Contains("No receipt")))
        Check("staff2's dashboard doesn't", Not Notices(staff2).Any(Function(n) n.RefNo = sd.TransactionNo))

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
        Check("staff1's dashboard shows the rejected payment and why", Notices(staff1).Any(Function(n) n.IsRejected AndAlso n.IsBillPayment AndAlso n.RefNo = payNo AndAlso n.Reason.Contains("800")))
        Check("approving a rejected payment is refused", ExpenseRepository.ApprovePayments({payId}).Refused.Count = 1)
        Check("…by the database too", DbRefuses($"UPDATE expense_payments SET is_rejected = 0, is_verified = 1, verified_at = NOW() WHERE id = {payId}"))
        LogIn(staff1)
        Dim pay2 As String = ExpenseRepository.RecordPayment(New ExpensePaymentInput With {.ExpenseId = bill, .PaymentDate = Date.Today, .Amount = 800D, .MethodId = cash})
        Check("the right payment, recorded again, shows as Pending in staff1's list", DashboardRepository.LoadStaff(_method, Date.Today, staff1.Id).MyRecent.
              Any(Function(r) r.TransactionNo = pay2 AndAlso r.IsBillPayment AndAlso r.StatusText = "Pending"))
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

    Private Function Notices(u As User) As List(Of DecisionNotice)
        Return DashboardRepository.LoadStaff(_method, Date.Today, u.Id).Notices
    End Function

    Private Function Dash() As DashboardData
        Return DashboardRepository.Load(New DashboardRepository.Options With {
            .Period = DashboardPeriod.Year, .Today = Date.Today, .Method = _method, .FiscalStartMonth = _settings.FiscalYearStartMonth,
            .FiscalStartDay = _settings.FiscalYearStartDay, .IncludeAdminItems = Session.IsAdmin})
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

    ''' <summary>
    ''' Phase 11.8: the .lensync file, the round trip, an old .zip (tools/tests/fixtures/backup_before_migration_005.zip, made by the
    ''' LenSync of 2026-12-08 from the sample data, with two receipts), and files that must be refused or rolled back.
    ''' </summary>
    Private Sub BackupFile(admin As User)
        Dim work As String = IO.Path.Combine(IO.Path.GetTempPath(), "lensync-phase11-" & Guid.NewGuid().ToString("N").Substring(0, 8))
        Dim oldRoot As String = AttachmentService.Root
        Dim repo As String = IO.Path.GetFullPath(IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..\..\.."))
        Try
            AttachmentService.Root = IO.Path.Combine(work, "attachments")
            RoundTrip(admin, work, repo)
        Finally
            AttachmentService.Root = oldRoot
            IO.Directory.Delete(work, True)
        End Try
    End Sub

    Private Sub RoundTrip(admin As User, work As String, repo As String)
        Dim folder As String = IO.Path.Combine(work, "backups")
        Dim receipts As String = IO.Path.Combine(AttachmentService.Root, "receipts", "2026-12")
        IO.Directory.CreateDirectory(receipts)
        IO.File.WriteAllBytes(IO.Path.Combine(receipts, "a.png"), {1, 2, 3, 4})
        IO.File.WriteAllBytes(IO.Path.Combine(receipts, "b ñ.pdf"), {5, 6, 7})

        Section("11.8 A backup is one .lensync file (16)")
        LogIn(admin)
        Dim s As StudioSettings = SettingsRepository.GetAll()
        s.BackupFolder = folder
        s.MysqlBinPath = If(Environment.GetEnvironmentVariable("MYSQL_BIN"), "C:\xampp\mysql\bin")
        s.BackupSchedule = "Daily"
        s.BackupTime = TimeSpan.Zero
        SettingsRepository.SaveBackupSettings(s)
        Dim schemaNow As String = SchemaText()
        Dim data As String = DataText(), totals As String = TotalsText(), files As String = FilesText(AttachmentService.Root)
        Dim b As BackupResult = BackupService.Backup()
        Check("Back up now makes exactly one file, and it ends in .lensync",
              b.Ok AndAlso b.FilePath.EndsWith(".lensync") AndAlso IO.Directory.GetFileSystemEntries(folder).Single() = b.FilePath, b.Message)
        Dim info As Dictionary(Of String, String) = BackupService.ReadBackupInfo(b.FilePath)
        Check($"it records the schema version ({info("schema_version")}) and both attachments", info("schema_version") = "7" AndAlso SchemaMigrations.Latest = 7 AndAlso info("attachments") = "2")
        Dim filters As String() = BackupService.DialogFilter.Split("|"c)
        Check("file picker: .lensync only; ""All LenSync backups"" is the second choice and adds .zip",
              filters.Length = 4 AndAlso filters(1) = "*.lensync" AndAlso filters(2).StartsWith("All LenSync backups") AndAlso filters(3) = "*.lensync;*.zip")
        Using panel As New ucSettingsBackup()
            Check("Settings > Backup & Restore doesn't say ""zip""", Not AllText(panel).ToLowerInvariant().Contains("zip"), AllText(panel))
        End Using

        Section("11.8 Round trip: back up, change, restore")
        Dim cat As Integer = ExpenseRepository.LoadFormOptions().Categories.First(Function(c) c.Name = "Other Operating Expenses").Id
        Dim method As Integer = Scalar(Of Integer)("SELECT MIN(id) FROM payment_methods WHERE is_active = 1")
        Dim added As Integer = ExpenseRepository.AddOperating(Expense("P11 after the backup", 4321D, cat, method, "R-118")).Item1
        ExpenseRepository.Approve({added})
        IO.File.WriteAllBytes(IO.Path.Combine(receipts, "a.png"), {9, 9})
        IO.File.Delete(IO.Path.Combine(receipts, "b ñ.pdf"))
        IO.File.WriteAllBytes(IO.Path.Combine(receipts, "later.png"), {8})
        Check("after the changes the totals, the data and the attachments differ", TotalsText() <> totals AndAlso DataText() <> data AndAlso FilesText(AttachmentService.Root) <> files)
        Dim r As BackupResult = BackupService.Restore(b.FilePath, BackupService.ConfirmWord)
        Check("restore: ok, and no migration was needed", r.Ok AndAlso Not r.Message.Contains("migration"), r.Message)
        Check("report totals match the backup, month by month", TotalsText() = totals, TotalsText() & " <> " & totals)
        Check("every row of every table matches (history and audit log get the restore's own rows)", DataText() = data, Differences(data, DataText()))
        Check("the attachments match, byte for byte", FilesText(AttachmentService.Root) = files, FilesText(AttachmentService.Root))
        Dim safety As BackupRow = BackupService.ListHistory().First(Function(h) h.FilePath.Contains("_before-restore"))
        Check("the safety backup is a .lensync file too, and the history has the backup, the safety backup and the restore",
              safety.FilePath.EndsWith("_before-restore.lensync") AndAlso safety.FileExists AndAlso BackupService.ListHistory().Any(Function(h) h.FilePath = b.FilePath AndAlso h.Operation = "Backup") AndAlso
              BackupService.ListHistory().Any(Function(h) h.Operation = "Restore" AndAlso h.Status = "Success"))
        Dim sched As BackupResult = BackupService.RunScheduledIfDue(Date.Today.AddDays(1).AddMinutes(30))
        Check("a scheduled backup is a .lensync file", sched IsNot Nothing AndAlso sched.Ok AndAlso sched.FilePath.EndsWith(".lensync"), sched?.Message)
        BackupService.Restore(safety.FilePath, BackupService.ConfirmWord)
        Check("restoring the safety backup brings the later expense back", Scalar(Of Integer)("SELECT COUNT(*) FROM expense_transactions WHERE expense_name = 'P11 after the backup'") = 1)

        Section("11.8 An old .zip backup (before migrations 005-007)")
        Dim oldZip As String = IO.Path.Combine(folder, "old.zip")
        IO.File.Copy(IO.Path.Combine(repo, "tools\tests\fixtures\backup_before_migration_005.zip"), oldZip)
        Dim oldInfo As Dictionary(Of String, String) = BackupService.ReadBackupInfo(oldZip)
        Using newDlg As New frmRestoreBackup("new.lensync", info), oldDlg As New frmRestoreBackup("old.zip", oldInfo)
            Check("the confirmation says when a backup is older", AllText(oldDlg).Contains("older backup") AndAlso Not AllText(newDlg).Contains("older backup"))
        End Using
        Dim historyBefore As Integer = BackupService.ListHistory().Count
        r = BackupService.Restore(oldZip, BackupService.ConfirmWord)
        Check("it restores, and says migrations 005, 006, 007 ran", r.Ok AndAlso r.Message.Contains("005, 006, 007"), r.Message)
        Check("the schema is the same as a new install's (columns, keys, checks, views, triggers)", SchemaText() = schemaNow, Differences(schemaNow, SchemaText()))
        ' Printed by the old LenSync when it made the backup (Revenue | Expenses, cash basis).
        Dim expected As Decimal()() = {New Decimal() {76650D, 60304D}, New Decimal() {165510D, 71590.67D}, New Decimal() {73500D, 38823.66D}, New Decimal() {9630D, 4690D}}
        Dim wrong As New List(Of String)
        For i As Integer = 0 To 3
            Dim first As New Date(2026, 9 + i, 1)
            Dim t As PeriodTotals = FinancialService.GetTotals(AccountingMethod.Cash, first, first.AddMonths(1))
            If t.Revenue <> expected(i)(0) OrElse t.Expenses <> expected(i)(1) Then wrong.Add($"{first:MMMM}: {t.Revenue} | {t.Expenses}")
        Next
        Check("report totals September to December 2026 are those the old LenSync showed", wrong.Count = 0, String.Join("; ", wrong))
        wrong.Clear()
        For Each kv In oldInfo.Where(Function(x) x.Key.StartsWith("rows.") AndAlso x.Key <> "rows.audit_log" AndAlso x.Key <> "rows.backup_history")
            Dim n As Long = Scalar(Of Long)($"SELECT COUNT(*) FROM `{kv.Key.Substring(5)}`")
            If n <> CLng(kv.Value) Then wrong.Add($"{kv.Key} {n} <> {kv.Value}")
        Next
        Check("every table has the backup's row count", wrong.Count = 0, String.Join("; ", wrong))
        Dim unpacked As String = IO.Path.Combine(work, "old")
        IO.Compression.ZipFile.ExtractToDirectory(oldZip, unpacked)
        Check("both receipts are back, byte for byte, where their expenses look for them",
              FilesText(AttachmentService.Root) = FilesText(IO.Path.Combine(unpacked, "attachments")) AndAlso
              Column("SELECT attachment_path FROM expense_transactions WHERE attachment_path IS NOT NULL").Count = 2 AndAlso
              Column("SELECT attachment_path FROM expense_transactions WHERE attachment_path IS NOT NULL").All(Function(p) IO.File.Exists(IO.Path.Combine(AttachmentService.Root, p.Replace("/"c, "\"c)))))
        Check("closed September kept no terms; open months got n/30",
              Scalar(Of Integer)("SELECT COUNT(*) FROM expense_transactions WHERE expense_date < '2026-10-01' AND credit_terms_days IS NOT NULL") = 0 AndAlso
              Scalar(Of Integer)("SELECT COUNT(*) FROM expense_transactions WHERE expense_date < '2026-10-01'") > 0 AndAlso
              Scalar(Of Integer)("SELECT COUNT(*) FROM expense_transactions WHERE expense_date >= '2026-10-01' AND credit_terms_days IS NULL") = 0)
        Check("account 6040 is Salaries", Scalar(Of String)("SELECT name FROM ledger_accounts WHERE code = '6040'") = "Salaries")
        Dim entered As LoginResult = AuthService.Login("admin", "Admin@123")
        Check("log in works, and a trigger still refuses a change to the audit log", entered.Status = LoginStatus.Success AndAlso TriggerRefuses("UPDATE audit_log SET description = 'x' LIMIT 1"), entered.Message)
        LogIn(admin)
        Check("the Payables and dashboard data load, and an expense can be added and approved", WorksOnCurrentSchema())
        Dim history As List(Of BackupRow) = BackupService.ListHistory()
        Check("the newer history rows were kept, plus the safety backup and the restore with its migrations",
              history.Count = historyBefore + 2 AndAlso history.Any(Function(h) h.Operation = "Restore" AndAlso h.Message.Contains("005, 006, 007")), $"{historyBefore} -> {history.Count}")
        s = SettingsRepository.GetAll()      ' the old backup has no backup folder: don't use this PC's real one
        s.BackupFolder = folder
        SettingsRepository.SaveBackupSettings(s)
        b = BackupService.Backup()
        Check("a new backup of it is a current .lensync file", b.Ok AndAlso BackupService.ReadBackupInfo(b.FilePath)("schema_version") = "7", b.Message)

        Section("11.8 Files that must not be restored")
        data = DataText()
        files = FilesText(AttachmentService.Root)
        Dim count As Integer = IO.Directory.GetFiles(folder).Length
        Dim text As String = IO.Path.Combine(folder, "notes.lensync")
        IO.File.WriteAllText(text, "not a backup")
        Dim other As String = IO.Path.Combine(folder, "other.zip")
        Using z = IO.Compression.ZipFile.Open(other, IO.Compression.ZipArchiveMode.Create)
            z.CreateEntry("photo.txt")
        End Using
        Dim newer As String = Altered(b.FilePath, IO.Path.Combine(folder, "newer.lensync"), "manifest.txt", Function(x) x.Replace("schema_version=7", "schema_version=8"))
        Dim damaged As String = IO.Path.Combine(folder, "damaged.lensync")
        IO.File.Copy(b.FilePath, damaged)
        Using z = IO.Compression.ZipFile.Open(damaged, IO.Compression.ZipArchiveMode.Update)
            z.Entries.First(Function(e) e.FullName.StartsWith("attachments/")).Delete()
        End Using
        For Each c In {Tuple.Create("a text file named .lensync", text, "not a LenSync backup"), Tuple.Create("some other .zip", other, "not a LenSync backup"),
                       Tuple.Create("a backup from a newer LenSync", newer, "newer LenSync"), Tuple.Create("a backup with a missing attachment", damaged, "damaged")}
            Dim file As String = c.Item2
            Dim said As String = ExpectRefused(Sub() BackupService.Restore(file, BackupService.ConfirmWord))
            Check($"{c.Item1} is refused", said IsNot Nothing AndAlso said.Contains(c.Item3) AndAlso Not said.ToLowerInvariant().Contains("zip"), said)
        Next
        Check("nothing changed, and no safety backup was needed", DataText() = data AndAlso FilesText(AttachmentService.Root) = files AndAlso IO.Directory.GetFiles(folder).Length = count + 4)

        ' Migration 005 stops half way: the column it adds to the third table is already there.
        Dim broken As String = Altered(oldZip, IO.Path.Combine(folder, "broken.zip"), "database.sql", Function(x) x & vbLf & "ALTER TABLE expense_payments ADD COLUMN is_rejected INT NULL;" & vbLf)
        Dim failed As String = ExpectRefused(Sub() BackupService.Restore(broken, BackupService.ConfirmWord))
        Check("a migration that fails: the restore stops and the old data, schema and attachments are put back",
              failed IsNot Nothing AndAlso failed.Contains("put back") AndAlso DataText() = data AndAlso SchemaText() = schemaNow AndAlso FilesText(AttachmentService.Root) = files,
              failed & " / " & Differences(data, DataText()) & " / " & Differences(schemaNow, SchemaText()))
        Check("…and the message has MySQL's own reason", failed IsNot Nothing AndAlso failed.Contains("Duplicate column name 'is_rejected'"), failed)
        Check("…and the history says it failed", BackupService.ListHistory().Any(Function(h) h.Operation = "Restore" AndAlso h.Status = "Failed"))

        Section("11.8 The migrations in the exe")
        Dim onDisk As List(Of String) = IO.Directory.GetFiles(IO.Path.Combine(repo, "database\migrations"), "*.sql", IO.SearchOption.AllDirectories).
            Where(Function(p) CInt(IO.Path.GetFileName(p).Substring(0, 3)) >= 5).OrderBy(Function(p) IO.Path.GetFileName(p)).ToList()
        Check("every migration from 005 on is listed, in order", onDisk.Select(Function(p) IO.Path.GetFileName(p)).SequenceEqual(SchemaMigrations.All.Select(Function(m) m.FileName)))
        Check("each embedded script is the file without its USE line, so only the restored database can change",
              SchemaMigrations.All.All(Function(m)
                                           Dim lines = IO.File.ReadAllLines(onDisk.First(Function(p) p.EndsWith(m.FileName))).Where(Function(l) Not l.StartsWith("USE ")).Where(Function(l) l.Trim().Length > 0)
                                           Dim script = SchemaMigrations.Script(m).Replace(vbCr, "").Split({vbLf}, StringSplitOptions.None).Where(Function(l) l.Trim().Length > 0)
                                           Return lines.SequenceEqual(script) AndAlso Not script.Any(Function(l) l.TrimStart().StartsWith("USE ", StringComparison.OrdinalIgnoreCase))
                                       End Function))
    End Sub

    ''' <summary>Copies a backup, with one of its text files changed.</summary>
    Private Function Altered(source As String, target As String, entry As String, change As Func(Of String, String)) As String
        IO.File.Copy(source, target)
        Using z = IO.Compression.ZipFile.Open(target, IO.Compression.ZipArchiveMode.Update)
            Dim text As String
            Using r As New IO.StreamReader(z.GetEntry(entry).Open())
                text = r.ReadToEnd()
            End Using
            z.GetEntry(entry).Delete()
            Using w As New IO.StreamWriter(z.CreateEntry(entry).Open(), New System.Text.UTF8Encoding(False))
                w.Write(change(text))
            End Using
        End Using
        Return target
    End Function

    Private Function WorksOnCurrentSchema() As Boolean
        ExpenseRepository.LoadRows(New ExpenseFilter With {.FromDate = RevenueRepository.AllDatesFrom, .ToExclusive = RevenueRepository.AllDatesTo})
        Scalar(Of Decimal)("SELECT SUM(overdue_balance) FROM v_invoice_balances")
        Dim cat As Integer = ExpenseRepository.LoadFormOptions().Categories.First(Function(c) c.Name = "Other Operating Expenses").Id
        Dim id As Integer = ExpenseRepository.AddOperating(Expense("P11 on the old backup", 10D, cat, Nothing)).Item1
        ExpenseRepository.Approve({id})
        Return Scalar(Of Integer)($"SELECT is_verified FROM expense_transactions WHERE id = {id}") = 1
    End Function

    Private Function TriggerRefuses(sql As String) As Boolean
        Try
            Exec(sql)
            Return False
        Catch ex As MySqlException When ex.Number = 1644
            Return True
        End Try
    End Function

    ''' <summary>Cash-basis revenue and expenses of this month and the five before it, and what is owed.</summary>
    Private Function TotalsText() As String
        Dim month As New Date(Date.Today.Year, Date.Today.Month, 1)
        Dim parts As New List(Of String)
        For i As Integer = -5 To 0
            Dim t As PeriodTotals = FinancialService.GetTotals(AccountingMethod.Cash, month.AddMonths(i), month.AddMonths(i + 1))
            parts.Add($"{month.AddMonths(i):yyyy-MM} {t.Revenue:0.00} {t.Expenses:0.00} {t.NetIncome:0.00}")
        Next
        parts.Add("receivable " & Scalar(Of Decimal)("SELECT SUM(balance) FROM v_invoice_balances").ToString("0.00"))
        parts.Add("payable " & Scalar(Of Decimal)("SELECT SUM(balance) FROM v_expense_balances").ToString("0.00"))
        Return String.Join("; ", parts)
    End Function

    ''' <summary>
    ''' Every row of every table except the two a restore writes to, one line per table (row count and SHA-256 of all values).
    ''' Not CHECKSUM TABLE: it isn't reliable for ledger_accounts, which has a virtual column.
    ''' </summary>
    Private Function DataText() As String
        Dim lines As New List(Of String)
        For Each t In Column("SELECT table_name FROM information_schema.tables WHERE table_schema = DATABASE() AND table_type = 'BASE TABLE' ORDER BY table_name")
            If t = "audit_log" OrElse t = "backup_history" Then Continue For
            Dim sb As New System.Text.StringBuilder()
            Dim count As Integer = 0
            Using conn = Db.GetConnection()
                Using cmd As New MySqlCommand($"SELECT * FROM `{t}` ORDER BY 1, 2", conn)
                    Using r = cmd.ExecuteReader()
                        While r.Read()
                            count += 1
                            For i As Integer = 0 To r.FieldCount - 1
                                Dim v As Object = r.GetValue(i)
                                sb.Append(r.GetName(i)).Append("="c)
                                If IsDBNull(v) Then
                                    sb.Append("NULL")
                                ElseIf TypeOf v Is Byte() Then
                                    sb.Append(Convert.ToBase64String(DirectCast(v, Byte())))
                                ElseIf TypeOf v Is Date Then
                                    sb.Append(CDate(v).ToString("o"))
                                Else
                                    sb.Append("'").Append(Convert.ToString(v, Globalization.CultureInfo.InvariantCulture)).Append("'")
                                End If
                                sb.Append(vbTab)
                            Next
                            sb.Append(vbLf)
                        End While
                    End Using
                End Using
            End Using
            Using sha = System.Security.Cryptography.SHA256.Create()
                lines.Add($"{t} {count} {Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(sb.ToString())))}")
            End Using
        Next
        Return String.Join(vbLf, lines)
    End Function

    ''' <summary>Columns (with order, type and default), keys, checks, views, triggers and routines.</summary>
    Private Function SchemaText() As String
        Dim lines As New List(Of String)
        For Each sql In {"SELECT CONCAT_WS(' ', 'column', table_name, ordinal_position, column_name, column_type, is_nullable, COALESCE(column_default, '-'), extra) FROM information_schema.columns WHERE table_schema = DATABASE() ORDER BY table_name, ordinal_position",
                         "SELECT CONCAT_WS(' ', 'key', table_name, index_name, seq_in_index, column_name, non_unique) FROM information_schema.statistics WHERE table_schema = DATABASE() ORDER BY table_name, index_name, seq_in_index",
                         "SELECT CONCAT_WS(' ', 'constraint', table_name, constraint_name, constraint_type) FROM information_schema.table_constraints WHERE table_schema = DATABASE() ORDER BY table_name, constraint_name",
                         "SELECT CONCAT_WS(' ', 'check', table_name, constraint_name, check_clause) FROM information_schema.check_constraints WHERE constraint_schema = DATABASE() ORDER BY table_name, constraint_name",
                         "SELECT CONCAT_WS(' ', 'view', table_name, MD5(view_definition)) FROM information_schema.views WHERE table_schema = DATABASE() ORDER BY table_name",
                         "SELECT CONCAT_WS(' ', 'trigger', trigger_name, action_timing, event_manipulation, MD5(REPLACE(action_statement, CHAR(13), ''))) FROM information_schema.triggers WHERE trigger_schema = DATABASE() ORDER BY trigger_name",
                         "SELECT CONCAT_WS(' ', 'routine', routine_name, MD5(REPLACE(routine_definition, CHAR(13), ''))) FROM information_schema.routines WHERE routine_schema = DATABASE() ORDER BY routine_name"}
            lines.AddRange(Column(sql))
        Next
        Return String.Join(vbLf, lines)
    End Function

    Private Function Differences(a As String, b As String) As String
        Dim x = a.Split({vbLf}, StringSplitOptions.None), y = b.Split({vbLf}, StringSplitOptions.None)
        Return String.Join(" / ", x.Except(y).Select(Function(l) "-" & l).Concat(y.Except(x).Select(Function(l) "+" & l)).Take(12))
    End Function

    ''' <summary>Every file under a folder with its contents.</summary>
    Private Function FilesText(root As String) As String
        Return String.Join("; ", IO.Directory.GetFiles(root, "*", IO.SearchOption.AllDirectories).OrderBy(Function(f) f, StringComparer.Ordinal).
                                 Select(Function(f) f.Substring(root.TrimEnd("\"c).Length) & "=" & Convert.ToBase64String(IO.File.ReadAllBytes(f))))
    End Function

    Private Function AllText(c As Control) As String
        Return c.Text & " " & String.Join(" ", c.Controls.Cast(Of Control)().Select(AddressOf AllText))
    End Function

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
