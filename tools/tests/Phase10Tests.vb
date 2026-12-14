Imports System.Collections.Generic
Imports System.Configuration
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Linq
Imports System.Reflection
Imports System.Runtime.InteropServices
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

' Phase 10 checks (testing and finishing) against the TEST database. run.ps1 rebuilds it from schema.sql + seed.sql
' with the session clock pinned to 2026-12-08 09:00 (SET timestamp), so the sample data is the same on every run
' and the totals worked out by hand in docs/TESTS_PHASE10.md can be asserted as fixed numbers.
'   1. Role matrix: every AppScreen for admin / staff / nobody; the sidebar; Navigate refuses; each admin screen
'      re-checks; every admin-only repository / service refuses staff and nothing changes
'   2. Hand-computed totals: Income Statement November 2026, receivables / payables, dashboard tiles
'   3. Fresh install: seed completeness (logins, categories, periods, staging, months of data); rename the studio
'      and change its logo in Settings > General: login, main window, reports, exports and printouts show it
'   4. Database offline (connection string pointed at a dead port): login, every screen as admin and staff, the
'      shell's navigation and the saves show a friendly themed message; no unhandled exception, no MessageBox
' Exit code = failures.
Module Phase10Tests
    Private _passed As Integer
    Private _failed As Integer
    Private _out As String
    Private ReadOnly SeedMoment As New DateTime(2026, 12, 8, 9, 0, 0)
    Private ReadOnly SeedToday As New Date(2026, 12, 8)
    Private Const DbDownText As String = "Cannot reach the MySQL server"

    ' Everything the UI showed while a section ran: themed dialogs, native MessageBoxes, unhandled exceptions.
    Private ReadOnly _dialogs As New List(Of String)
    Private ReadOnly _native As New List(Of String)
    Private ReadOnly _unhandled As New List(Of String)
    Private _closer As System.Windows.Forms.Timer
    Private _onlineCs As String

    <STAThread>
    Sub Main()
        Console.OutputEncoding = Encoding.UTF8
        ' Before any control exists: UI-thread exceptions come to ThreadException instead of a crash dialog.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException)
        AddHandler Application.ThreadException, Sub(s, e) _unhandled.Add(e.Exception.GetType().Name & ": " & e.Exception.Message)
        AddHandler AppDomain.CurrentDomain.UnhandledException, Sub(s, e) _unhandled.Add("AppDomain: " & e.ExceptionObject.ToString())
        Application.EnableVisualStyles()
        Console.WriteLine("database: " & Db.DatabaseName)
        If Not Db.DatabaseName.EndsWith("_test", StringComparison.OrdinalIgnoreCase) Then
            Console.Error.WriteLine("Refusing to run: these tests change data. Point the config at a *_test database.")
            Environment.Exit(99)
        End If
        Dim watchdog As New Thread(Sub()
                                       Thread.Sleep(TimeSpan.FromMinutes(8))
                                       Console.WriteLine("FAILED: Phase 10 tests timed out after 8 minutes")
                                       Console.Out.Flush()
                                       Environment.Exit(98)
                                   End Sub) With {.IsBackground = True}
        watchdog.Start()
        _out = If(Environment.GetEnvironmentVariable("LENSYNC_SAMPLES"), Path.Combine(Path.GetTempPath(), "lensync-samples"))
        Directory.CreateDirectory(_out)
        _onlineCs = Db.ConnectionString
        _closer = New System.Windows.Forms.Timer With {.Interval = 120}
        AddHandler _closer.Tick, AddressOf CloseDialogs
        _closer.Start()
        ' Run inside a real message loop, as the app does: without one, the end of a modal dialog's loop (frmMessage)
        ' tears down the thread's WinForms context, and later Awaits resume on thread-pool threads.
        Dim starter As New Form With {.StartPosition = FormStartPosition.Manual, .Location = New Point(-7000, -7000), .Size = New Size(10, 10),
                                      .ShowInTaskbar = False, .FormBorderStyle = FormBorderStyle.None}
        AddHandler starter.Shown,
            Sub()
                Try
                    RunAll()
                Catch ex As Exception
                    Fail("unexpected exception", ex.ToString())
                Finally
                    SetConnectionString(_onlineCs)
                    starter.Close()
                End Try
            End Sub
        Application.Run(starter)
        Console.WriteLine()
        Console.WriteLine($"{_passed} passed, {_failed} failed")
        Environment.Exit(_failed)
    End Sub

    Private Sub RunAll()
        Dim admin As User = UserRepository.GetByUsername("admin")
        Dim staff As User = UserRepository.GetByUsername("staff1")
        Dim seeded As DateTime = Scalar(Of DateTime)("SELECT MAX(created_at) FROM audit_log")
        If seeded <> SeedMoment Then
            Fail("the seed is dated 2026-12-08 09:00 (run.ps1 pins it)", $"audit_log says {seeded:yyyy-MM-dd HH:mm}; run through tools\tests\run.ps1")
            Return
        End If

        ' Seed and totals first: opening Income / Expenses later auto-syncs the 4 + 1 rows still waiting in Billing / Inventory.
        SeedCompleteness()
        HandTotals(admin)
        RoleMatrix(admin, staff)
        FreshInstall(admin, staff)
        Offline(admin, staff)
    End Sub

#Region "1. Role matrix"

    Private Sub RoleMatrix(admin As User, staff As User)
        Section("1. Role matrix: every screen for Administrator, Staff and nobody (CLAUDE.md Roles table)")
        ' The table: Dashboard, Income, Expenses and My Account for both; the rest administrator only.
        Dim staffScreens As AppScreen() = {AppScreen.Dashboard, AppScreen.Income, AppScreen.Expenses, AppScreen.MyAccount}
        Dim all As AppScreen() = [Enum].GetValues(GetType(AppScreen)).Cast(Of AppScreen)().ToArray()
        Dim adminOnly As AppScreen() = all.Except(staffScreens).ToArray()
        EndSession()
        Check("nobody logged in: no screen opens", all.All(Function(s) Not AppScreens.CanOpen(s)))
        LogIn(staff)
        Dim wrongStaff As String = String.Join(", ", all.Where(Function(s) AppScreens.CanOpen(s) <> staffScreens.Contains(s)))
        Check($"staff: {String.Join(", ", staffScreens)} open; {String.Join(", ", adminOnly)} refused (AppScreens.IsAdminOnly / CanOpen)",
              wrongStaff.Length = 0 AndAlso adminOnly.All(Function(s) AppScreens.IsAdminOnly(s)), wrongStaff)
        LogIn(admin)
        Check("administrator: every screen opens", all.All(Function(s) AppScreens.CanOpen(s)))
        Check("every screen is built (AppScreens.Phase = 0, no placeholder left)", all.All(Function(s) AppScreens.Phase(s) = 0))

        ' The sidebar (frmMain.BuildSidebar) and the second check in Navigate.
        Dim adminNav As AppScreen() = SidebarOf(admin)
        Check("admin sidebar: Dashboard, Income, Expenses, Reports, Users, Settings (My Account is inside Settings)",
              adminNav.SequenceEqual({AppScreen.Dashboard, AppScreen.Income, AppScreen.Expenses, AppScreen.Reports, AppScreen.Users, AppScreen.Settings}),
              String.Join(", ", adminNav))
        Dim staffNav As AppScreen() = SidebarOf(staff)
        Check("staff sidebar: Dashboard, Income, Expenses, My Account only (Reports, Users, Settings hidden)",
              staffNav.SequenceEqual({AppScreen.Dashboard, AppScreen.Income, AppScreen.Expenses, AppScreen.MyAccount}), String.Join(", ", staffNav))

        LogIn(staff)
        Using host As Form = NewHost()
            Dim main As New frmMain() With {.TopLevel = False, .FormBorderStyle = FormBorderStyle.None, .Dock = DockStyle.Fill}
            host.Controls.Add(main)
            main.Show()
            Pump(1.5)
            Dim stillDashboard As New List(Of String)
            For Each s In adminOnly
                _dialogs.Clear()
                main.Navigate(s)
                Pump(0.4)
                Dim refused As Boolean = main.CurrentScreen = AppScreen.Dashboard AndAlso
                                         _dialogs.Any(Function(d) d.Contains("Administrators only"))
                If Not refused Then stillDashboard.Add($"{s}: now {main.CurrentScreen}, dialogs [{String.Join(" | ", _dialogs)}]")
            Next
            Check($"staff: frmMain.Navigate refuses all {adminOnly.Length} admin screens with the themed ""Administrators only"" message and stays on the dashboard",
                  stillDashboard.Count = 0, String.Join("; ", stillDashboard))
            Dim opened As New List(Of String)
            For Each s In staffScreens
                main.Navigate(s)
                Pump(0.4)
                If main.CurrentScreen <> s Then opened.Add($"{s} → {main.CurrentScreen}")
            Next
            Check("staff: Navigate opens Dashboard, Income, Expenses and My Account", opened.Count = 0, String.Join(", ", opened))
            main.Dispose()
        End Using

        ' Each admin screen checks the role again when it opens (in case something navigates there anyway).
        Dim screens As New List(Of Tuple(Of String, Func(Of Control), Func(Of Control, Boolean))) From {
            Tuple.Create(Of String, Func(Of Control), Func(Of Control, Boolean))("Financial Reports", Function() New ucFinancialReports(Nothing, "T"), Function(c) CType(c, ucFinancialReports).IsAllowed),
            Tuple.Create(Of String, Func(Of Control), Func(Of Control, Boolean))("User Management", Function() New ucUserManagement(Nothing, "T"), Function(c) CType(c, ucUserManagement).IsAllowed),
            Tuple.Create(Of String, Func(Of Control), Func(Of Control, Boolean))("Settings", Function() New ucSettings(Nothing, "T"), Function(c) CType(c, ucSettings).IsAllowed),
            Tuple.Create(Of String, Func(Of Control), Func(Of Control, Boolean))("Journal Entries", Function() New ucJournalEntries(Nothing, "T"), Function(c) CBool(PrivateField(c, "_allowed"))),
            Tuple.Create(Of String, Func(Of Control), Func(Of Control, Boolean))("Fixed Assets", Function() New ucFixedAssets(Nothing, "T"), Function(c) CBool(PrivateField(c, "_allowed")))}
        Dim recheck As New List(Of String)
        For Each sc In screens
            LogIn(staff)
            Using c As Control = sc.Item2.Invoke()
                If sc.Item3(c) Then recheck.Add(sc.Item1 & " allowed staff")
            End Using
            LogIn(admin)
            Using c As Control = sc.Item2.Invoke()
                If Not sc.Item3(c) Then recheck.Add(sc.Item1 & " refused the admin")
            End Using
        Next
        Pump(1.5)   ' let the admin screens' loads finish before they are gone
        Check("each admin screen re-checks Session.IsAdmin when it opens: refused for staff, allowed for the admin (Reports, Users, Settings, Journal, Fixed Assets)",
              recheck.Count = 0, String.Join(", ", recheck))

        ' Every admin-only repository / service call, as staff.
        LogIn(admin)
        Dim nov As FinancialService.StatementOptions = FinancialService.OptionsFor(ReportPeriodType.Monthly, New Date(2026, 11, 1), New Date(2026, 11, 30))
        Dim st As IncomeStatement = FinancialService.BuildIncomeStatement(nov)
        Dim reportTable As ExportTable = ucFinancialReports.BuildExportTable(st)
        Dim expId As Integer = Scalar(Of Integer)("SELECT id FROM expense_transactions WHERE source = 'Operating' AND is_verified = 0 AND is_deleted = 0 AND created_by <> " & staff.Id & " ORDER BY id DESC LIMIT 1")
        Dim payId As Integer = Scalar(Of Integer)("SELECT id FROM expense_payments WHERE is_voided = 0 ORDER BY id DESC LIMIT 1")
        Dim dupId As Integer = Scalar(Of Integer)("SELECT id FROM revenue_transactions WHERE is_duplicate = 1 LIMIT 1")
        Dim staff2Id As Integer = Scalar(Of Integer)("SELECT id FROM users WHERE username = 'staff2'")
        LogIn(staff)
        Dim before As String = Fingerprint()
        Dim today As Date = Date.Today
        Dim calls As New Dictionary(Of String, Action) From {
            {"FinancialService.BuildIncomeStatement", Sub() FinancialService.BuildIncomeStatement(nov)},
            {"FinancialService.Generate", Sub() FinancialService.Generate(nov)},
            {"FinancialService.GetDrillDown", Sub() FinancialService.GetDrillDown(st, FinancialService.KeyNetIncome)},
            {"FinancialService.GetExcludedItems", Sub() FinancialService.GetExcludedItems(st)},
            {"FinancialService.ListHistory", Sub() FinancialService.ListHistory("")},
            {"FinancialService.OpenHistory", Sub() FinancialService.OpenHistory(1)},
            {"JournalRepository.LoadEntries", Sub() JournalRepository.LoadEntries(New JournalFilter())},
            {"JournalRepository.Post", Sub() JournalRepository.Post(2)},
            {"JournalRepository.Reverse", Sub() JournalRepository.Reverse(1, "staff wants it reversed")},
            {"JournalRepository.Void", Sub() JournalRepository.Void(2, "staff wants it void")},
            {"FixedAssetRepository.LoadPage", Sub() FixedAssetRepository.LoadPage(today)},
            {"FixedAssetRepository.GetAsset", Sub() FixedAssetRepository.GetAsset(1)},
            {"FixedAssetRepository.GetSchedule", Sub() FixedAssetRepository.GetSchedule(1)},
            {"FixedAssetRepository.GetCandidate", Sub() FixedAssetRepository.GetCandidate(expId)},
            {"FixedAssetRepository.Capitalise", Sub() FixedAssetRepository.Capitalise(New CapitaliseInput())},
            {"FixedAssetRepository.Dispose", Sub() FixedAssetRepository.Dispose(1, today, "staff disposes it")},
            {"FixedAssetRepository.PlanDepreciation", Sub() FixedAssetRepository.PlanDepreciation(New Date(today.Year, today.Month, 1), today)},
            {"FixedAssetRepository.PostDepreciation", Sub() FixedAssetRepository.PostDepreciation(New Date(today.Year, today.Month, 1), today)},
            {"UserManagementRepository.LoadPage", Sub() UserManagementRepository.LoadPage()},
            {"UserManagementRepository.GetUser", Sub() UserManagementRepository.GetUser(1)},
            {"UserManagementRepository.GetActiveSessions", Sub() UserManagementRepository.GetActiveSessions()},
            {"UserManagementRepository.GetLoginHistory", Sub() UserManagementRepository.GetLoginHistory(New LoginHistoryFilter())},
            {"UserManagementRepository.GetPasswordResets", Sub() UserManagementRepository.GetPasswordResets()},
            {"UserManagementRepository.SearchAudit", Sub() UserManagementRepository.SearchAudit(New AuditFilter())},
            {"UserManagementRepository.GetAuditOptions", Sub() UserManagementRepository.GetAuditOptions()},
            {"UserManagementRepository.AddUser", Sub() UserManagementRepository.AddUser(New UserInput(), "Temp@12345")},
            {"UserManagementRepository.UpdateUser", Sub() UserManagementRepository.UpdateUser(staff2Id, New UserInput())},
            {"UserManagementRepository.ChangeStatus", Sub() UserManagementRepository.ChangeStatus(staff2Id, "Suspend", "staff suspends staff")},
            {"UserManagementRepository.Unlock", Sub() UserManagementRepository.Unlock(staff2Id)},
            {"UserManagementRepository.ResetPassword", Sub() UserManagementRepository.ResetPassword(staff2Id, "Temp@12345")},
            {"UserManagementRepository.DeleteUser", Sub() UserManagementRepository.DeleteUser(staff2Id, "staff deletes staff")},
            {"UserManagementRepository.EndSession", Sub() UserManagementRepository.EndSession(1)},
            {"SettingsRepository.GetAll", Sub() SettingsRepository.GetAll()},
            {"SettingsRepository.SaveGeneral", Sub() SettingsRepository.SaveGeneral(StudioSettings.Defaults(), False)},
            {"PeriodRepository.List", Sub() PeriodRepository.List()},
            {"PeriodRepository.Close", Sub() PeriodRepository.Close(2, "")},
            {"CategoryRepository.List", Sub() CategoryRepository.List(CategoryKind.Expense)},
            {"BackupService.Backup", Sub() BackupService.Backup()},
            {"BackupService.ListHistory", Sub() BackupService.ListHistory()},
            {"EmailService.SendTestEmail", Sub() EmailService.SendTestEmail("someone@example.com")},
            {"ExpenseRepository.SoftDelete", Sub() ExpenseRepository.SoftDelete(expId, "staff deletes it")},
            {"ExpenseRepository.UpdateOperating", Sub() ExpenseRepository.UpdateOperating(expId, New OperatingExpenseInput())},
            {"ExpenseRepository.Approve", Sub() ExpenseRepository.Approve({expId})},
            {"ExpenseRepository.Reject", Sub() ExpenseRepository.Reject({expId}, "staff rejects it")},
            {"ExpenseRepository.ApprovePayments", Sub() ExpenseRepository.ApprovePayments({payId})},
            {"ExpenseRepository.RejectPayments", Sub() ExpenseRepository.RejectPayments({payId}, "staff rejects it")},
            {"RevenueRepository.Approve", Sub() RevenueRepository.Approve({dupId})},
            {"RevenueRepository.Reject", Sub() RevenueRepository.Reject({dupId}, "staff rejects it")},
            {"ExpenseRepository.VoidPayment", Sub() ExpenseRepository.VoidPayment(payId, "staff voids it")},
            {"ExpenseRepository.CreateAdjustment", Sub() ExpenseRepository.CreateAdjustment(New ExpenseAdjustmentInput With {.ExpenseId = expId})},
            {"RevenueRepository.ResolveDuplicate", Sub() RevenueRepository.ResolveDuplicate(dupId, "staff resolves it")},
            {"ExportService.CheckAllowed (Income Statement)", Sub() ExportService.CheckAllowed(reportTable)}}
        Dim notRefused As New List(Of String)
        For Each kv In calls
            Dim msg As String = Refusal(kv.Value)
            If msg Is Nothing OrElse Not (msg.IndexOf("administrator", StringComparison.OrdinalIgnoreCase) >= 0 OrElse msg.IndexOf("owner", StringComparison.OrdinalIgnoreCase) >= 0) Then
                notRefused.Add(kv.Key & ": " & If(msg, "not refused"))
            End If
        Next
        Check($"staff: all {calls.Count} admin-only repository / service calls refuse (Reports, Journal, Fixed Assets, Users, Settings, Periods, Categories, Backup, Email, approve / reject, expense edit / delete / adjust / void, duplicate resolve, report export)",
              notRefused.Count = 0, String.Join("; ", notRefused))
        Check("…and nothing changed (users, transactions, payments, journal, assets, periods, reports, settings, audit_log)", Fingerprint() = before)
        Check("staff still reach their own account (AccountService.GetMyAccount)", AccountService.GetMyAccount().Id = staff.Id)
    End Sub

    ''' <summary>The screens of frmMain's sidebar for a user, in order (the private navButtons dictionary).</summary>
    Private Function SidebarOf(u As User) As AppScreen()
        LogIn(u)
        Using main As New frmMain()
            Dim nav As Dictionary(Of AppScreen, SidebarButton) = CType(PrivateField(main, "navButtons"), Dictionary(Of AppScreen, SidebarButton))
            Dim order As List(Of SidebarButton) = CType(PrivateField(main, "navOrder"), List(Of SidebarButton))
            Dim result As AppScreen() = order.Select(Function(b) nav.First(Function(kv) kv.Value Is b).Key).ToArray()
            Pump(1.0)
            Return result
        End Using
    End Function

    Private Function Fingerprint() As String
        Return Scalar(Of String)(
            "SELECT CONCAT_WS('|', (SELECT COUNT(*) FROM users), (SELECT COALESCE(SUM(CRC32(CONCAT_WS(',', status, is_deleted, is_locked, password_hash))), 0) FROM users), " &
            "(SELECT COUNT(*) FROM revenue_transactions WHERE is_deleted = 1 OR is_duplicate = 1), (SELECT COUNT(*) FROM expense_transactions WHERE is_deleted = 0), " &
            "(SELECT COALESCE(SUM(total_amount), 0) FROM expense_transactions WHERE is_deleted = 0), (SELECT COUNT(*) FROM expense_payments WHERE is_voided = 0), " &
            "(SELECT SUM(is_verified * 2 + is_rejected) FROM revenue_transactions), (SELECT SUM(is_verified * 2 + is_rejected) FROM expense_transactions), " &
            "(SELECT SUM(is_verified * 2 + is_rejected) FROM expense_payments), " &
            "(SELECT GROUP_CONCAT(status ORDER BY id) FROM journal_entries), (SELECT COUNT(*) FROM journal_entries), (SELECT COUNT(*) FROM fixed_assets WHERE status = 'Active'), " &
            "(SELECT COUNT(*) FROM depreciation_runs), (SELECT GROUP_CONCAT(status ORDER BY id) FROM accounting_periods), (SELECT COUNT(*) FROM report_history), " &
            "(SELECT COUNT(*) FROM backup_history), (SELECT studio_name FROM studio_settings WHERE id = 1), (SELECT COUNT(*) FROM user_sessions WHERE ended_at IS NULL), " &
            "(SELECT COUNT(*) FROM audit_log WHERE action NOT IN ('Refused', 'Access Denied')))")
    End Function

#End Region

#Region "2. Hand-computed totals"

    Private Sub HandTotals(admin As User)
        Section("2. Totals against the hand calculation (docs/TESTS_PHASE10.md, seed dated 2026-12-08)")
        LogIn(admin)
        Dim st As IncomeStatement = FinancialService.BuildIncomeStatement(FinancialService.OptionsFor(ReportPeriodType.Monthly, New Date(2026, 11, 1), New Date(2026, 11, 30)))
        ' By hand: every verified row of November, account by account (TESTS_PHASE10.md §2.1).
        Dim expected As New Dictionary(Of String, Decimal) From {
            {"4000", 32000D}, {"4010", 41000D}, {"4020", 500D}, {"5000", 5550D},
            {"6000", 10000D}, {"6020", 438D}, {"6030", 1699D}, {"6040", 12500D}, {"6080", -530D}, {"6090", 7500D}, {"6095", 1666.66D}}
        Dim actual As New Dictionary(Of String, Decimal)
        For Each l In st.Lines.Where(Function(x) x.Kind = StatementLineKind.Detail)
            Dim code As String = Scalar(Of String)($"SELECT code FROM ledger_accounts WHERE id = {l.AccountId.Value}")
            actual(code) = l.Amount.Value
            Console.WriteLine($"      {code} {l.Label,-34} {l.Amount.Value,12:#,##0.00}")
        Next
        Dim lineDiff As String = String.Join(", ", expected.Keys.Union(actual.Keys).Where(
            Function(k) Not expected.ContainsKey(k) OrElse Not actual.ContainsKey(k) OrElse expected(k) <> actual(k)).
            Select(Function(k) $"{k}: hand {If(expected.ContainsKey(k), expected(k).ToString("#,##0.00"), "-")} report {If(actual.ContainsKey(k), actual(k).ToString("#,##0.00"), "-")}"))
        Check("Income Statement, November 2026: all 11 account lines = the hand totals (4000 32,000.00 … 6095 Depreciation 1,666.66)", lineDiff.Length = 0, lineDiff)
        Check($"Total Revenue 73,500.00, Cost of Services 5,550.00, Gross Profit 67,950.00, Operating Expenses 33,273.66, Net Income 34,676.34 " &
              $"(report: {st.TotalRevenue:#,##0.00} / {st.CostOfServices:#,##0.00} / {st.GrossProfit:#,##0.00} / {st.OperatingExpenses:#,##0.00} / {st.NetIncome:#,##0.00})",
              st.TotalRevenue = 73500D AndAlso st.CostOfServices = 5550D AndAlso st.GrossProfit = 67950D AndAlso st.OperatingExpenses = 33273.66D AndAlso
              st.NetIncome = 34676.34D AndAlso Not st.IsLoss)

        ' Receivables per customer and payables per supplier (TESTS_PHASE10.md §2.2).
        Dim ar As Dictionary(Of String, Decimal) = Rows("SELECT customer_name, SUM(balance) AS b FROM v_invoice_balances WHERE balance > 0 GROUP BY customer_name").
            ToDictionary(Function(x) CStr(x("customer_name")), Function(x) CDec(x("b")))
        Dim arHand As New Dictionary(Of String, Decimal) From {
            {"Carlo Ramos", 12500D}, {"Hazel Ventura", 11000D}, {"Rogelio Castillo", 7000D}, {"Mark Anthony Garcia", 6000D}, {"Edwin Talosig", 2500D}, {"Vincent Soriano", 2000D}}
        Check("receivables: 6 customers owe the hand amounts (Carlo Ramos 12,500 … Vincent Soriano 2,000)",
              ar.Count = arHand.Count AndAlso arHand.All(Function(kv) ar.ContainsKey(kv.Key) AndAlso ar(kv.Key) = kv.Value),
              String.Join(", ", ar.Select(Function(kv) $"{kv.Key} {kv.Value:#,##0.00}")))
        Dim ap As Dictionary(Of String, Decimal) = Rows("SELECT supplier_name, balance FROM v_supplier_payables").ToDictionary(Function(x) CStr(x("supplier_name")), Function(x) CDec(x("balance")))
        Check("payables: Cagayan Paper and Print Trading 3,450.00 and Electric cooperative 2,350.00 (4,350 − 2,000 paid)",
              ap.Count = 2 AndAlso ap.ContainsKey("Cagayan Paper and Print Trading") AndAlso ap("Cagayan Paper and Print Trading") = 3450D AndAlso
              ap.ContainsKey("Electric cooperative") AndAlso ap("Electric cooperative") = 2350D, String.Join(", ", ap.Select(Function(kv) $"{kv.Key} {kv.Value:#,##0.00}")))

        ' Dashboard tiles for "This month" on 2026-12-08 (TESTS_PHASE10.md §2.3).
        Dim d As DashboardData = DashboardRepository.Load(New DashboardRepository.Options With {
            .Period = DashboardPeriod.Month, .Today = SeedToday, .Method = AccountingMethod.Cash, .IncludeAdminItems = True})
        Console.WriteLine($"      dashboard: revenue {d.Current.Revenue:#,##0.00}, cost {d.Current.CostOfServices:#,##0.00}, opex {d.Current.OperatingExpenses:#,##0.00}, " &
                          $"net {d.Current.NetIncome:#,##0.00}; previous {d.Range.PreviousStart:MM-dd}..{d.Range.PreviousEndExclusive.AddDays(-1):MM-dd} revenue {d.Previous.Revenue:#,##0.00} " &
                          $"expenses {d.Previous.Expenses:#,##0.00}; AR {d.Attention.ReceivableBalance:#,##0.00}, AP {d.Attention.PayableBalance:#,##0.00} (overdue {d.Attention.OverduePayables:#,##0.00})")
        Check("dashboard This month (1–8 Dec): Revenue 9,630.00, Expenses 4,690.00 (2,150.00 cost + 2,540.00 operating), Net Income 4,940.00",
              d.Current.Revenue = 9630D AndAlso d.Current.CostOfServices = 2150D AndAlso d.Current.OperatingExpenses = 2540D AndAlso d.Current.NetIncome = 4940D)
        Check("…compared with 1–8 Nov: Revenue 45,850.00, Expenses 19,599.00 (5,550.00 + 14,049.00), Net 26,251.00",
              d.Range.PreviousStart = New Date(2026, 11, 1) AndAlso d.Range.PreviousEndExclusive = New Date(2026, 11, 9) AndAlso
              d.Previous.Revenue = 45850D AndAlso d.Previous.CostOfServices = 5550D AndAlso d.Previous.OperatingExpenses = 14049D AndAlso d.Previous.NetIncome = 26251D)
        Dim overdueSql As Decimal = Scalar(Of Decimal)("SELECT COALESCE(SUM(overdue_balance), 0) FROM v_supplier_payables")
        Check($"dashboard tiles: Receivables 41,000.00 and Payables 5,800.00 = the hand totals; overdue ₱{d.Attention.OverduePayables:#,##0.00} = the view " &
              "(2,350.00 on 2026-12-08; it grows once Cagayan's bill passes its 11 Dec due date)",
              d.Attention.ReceivableBalance = 41000D AndAlso d.Attention.PayableBalance = 5800D AndAlso d.Attention.OverduePayables = overdueSql AndAlso
              (Date.Today <> SeedToday OrElse overdueSql = 2350D))
        Check($"Needs attention: 28 income and 10 expenses to verify, 1 and 1 likely duplicates, 1 draft journal entry " &
              $"(dashboard {d.Attention.UnverifiedRevenue} / {d.Attention.UnverifiedExpenses} / {d.Attention.DuplicateRevenue} / {d.Attention.DuplicateExpenses} / {d.Attention.DraftJournalEntries})",
              d.Attention.UnverifiedRevenue = 28 AndAlso d.Attention.UnverifiedExpenses = 10 AndAlso d.Attention.DuplicateRevenue = 1 AndAlso
              d.Attention.DuplicateExpenses = 1 AndAlso d.Attention.DraftJournalEntries = 1)
    End Sub

#End Region

#Region "3. Fresh install"

    Private Sub SeedCompleteness()
        Section("3a. Fresh install: the database made from schema.sql + seed.sql only has what a studio needs to try LenSync")
        Dim users As List(Of Dictionary(Of String, Object)) = Rows("SELECT username, role, status, must_change_password FROM users ORDER BY id")
        Dim summary As String = String.Join(", ", users.Select(Function(u) $"{u("username")} {u("role")} {u("status")}"))
        Check("seeded logins: admin (Administrator, must change password), staff1 and staff2 (Staff, Active), staff3 (Staff, Pending)",
              users.Count = 4 AndAlso users.Any(Function(u) CStr(u("username")) = "admin" AndAlso CStr(u("role")) = "Administrator" AndAlso CInt(u("must_change_password")) = 1) AndAlso
              Enumerable.Count(users, Function(u) CStr(u("role")) = "Staff" AndAlso CStr(u("status")) = "Active") = 2 AndAlso
              users.Any(Function(u) CStr(u("username")) = "staff3" AndAlso CStr(u("status")) = "Pending"), summary)
        EndSession()
        Dim la As LoginResult = AuthService.Login("admin", "Admin@123")
        Dim needsChange As Boolean = la.User IsNot Nothing AndAlso la.User.MustChangePassword
        AuthService.Logout(LogoutKind.UserLogout)
        Dim ls As LoginResult = AuthService.Login("staff1", "Staff@123")
        AuthService.Logout(LogoutKind.UserLogout)
        Dim lp As LoginResult = AuthService.Login("staff3", "Staff@123")
        Dim lw As LoginResult = AuthService.Login("staff2", "wrong-password")
        Check($"the documented passwords work: admin / Admin@123 (asked to change it), staff1 / Staff@123; staff3 is Pending; a wrong password is refused",
              la.Status = LoginStatus.Success AndAlso needsChange AndAlso ls.Status = LoginStatus.Success AndAlso lp.Status = LoginStatus.Pending AndAlso
              lw.Status = LoginStatus.InvalidCredentials, $"{la.Status} {needsChange} {ls.Status} {lp.Status} {lw.Status}")
        Exec("UPDATE users SET failed_login_attempts = 0 WHERE username = 'staff2'")
        Dim counts As Dictionary(Of String, Object) = Row1(
            "SELECT (SELECT COUNT(*) FROM revenue_categories WHERE is_active = 1) rc, (SELECT COUNT(*) FROM expense_categories WHERE is_active = 1) ec, " &
            "(SELECT COUNT(*) FROM services) sv, (SELECT COUNT(*) FROM packages) pk, (SELECT COUNT(*) FROM payment_methods) pm, (SELECT COUNT(*) FROM suppliers) su, " &
            "(SELECT COUNT(*) FROM ledger_accounts) la, (SELECT COUNT(*) FROM accounting_periods) ap, (SELECT COUNT(*) FROM accounting_periods WHERE status = 'Closed') apc, " &
            "(SELECT COUNT(*) FROM billing_payments) bp, (SELECT COUNT(*) FROM inventory_purchases) ip, " &
            "(SELECT COUNT(*) FROM revenue_transactions) rt, (SELECT COUNT(*) FROM expense_transactions) et, " &
            "(SELECT COUNT(*) FROM billing_payments b WHERE NOT EXISTS (SELECT 1 FROM revenue_transactions r WHERE r.source_ref = b.source_ref)) bnew, " &
            "(SELECT COUNT(*) FROM inventory_purchases i WHERE NOT EXISTS (SELECT 1 FROM expense_transactions e WHERE e.source_ref = i.source_ref)) inew, " &
            "(SELECT TIMESTAMPDIFF(MONTH, MIN(payment_date), MAX(payment_date)) FROM revenue_transactions) months")
        Console.WriteLine("      " & String.Join(", ", counts.Select(Function(kv) $"{kv.Key}={kv.Value}")))
        Check("sample data: revenue / expense categories, services, packages, payment methods, suppliers, chart of accounts",
              CInt(counts("rc")) >= 3 AndAlso CInt(counts("ec")) >= 10 AndAlso CInt(counts("sv")) > 0 AndAlso CInt(counts("pk")) > 0 AndAlso
              CInt(counts("pm")) > 0 AndAlso CInt(counts("su")) > 0 AndAlso CInt(counts("la")) >= 15)
        Check("4 monthly accounting periods (September 2026 Closed); Billing 144 and Inventory 25 staging rows, 4 + 1 still waiting for Refresh",
              CInt(counts("ap")) = 4 AndAlso CInt(counts("apc")) = 1 AndAlso CInt(counts("bp")) = 144 AndAlso CInt(counts("ip")) = 25 AndAlso
              CInt(counts("bnew")) = 4 AndAlso CInt(counts("inew")) = 1)
        Check("about 3 months of transactions (140 income, 53 expense rows, one of them Rejected), journal entries and a fixed asset",
              CInt(counts("rt")) = 140 AndAlso CInt(counts("et")) = 53 AndAlso CInt(counts("months")) >= 2 AndAlso
              Scalar(Of Integer)("SELECT COUNT(*) FROM journal_entries") = 4 AndAlso Scalar(Of Integer)("SELECT COUNT(*) FROM fixed_assets") = 1)
    End Sub

    Private Sub FreshInstall(admin As User, staff As User)
        Section("3b. Fresh install: a new studio name and logo in Settings > General reach every screen, report, export and printout")
        LogIn(admin)
        Dim newName As String = "Aparri Lens & Light Studio"
        Dim s As StudioSettings = SettingsRepository.GetAll()
        Dim oldName As String = s.StudioName
        s.StudioName = newName
        s.Address = "Rizal St., Centro, Aparri, Cagayan"
        s.LogoBytes = LogoPng()
        s.LogoFileName = "aparri-lens.png"
        SettingsRepository.SaveGeneral(s, True)
        Dim back As StudioSettings = SettingsRepository.GetStudioSettings()
        Check($"Settings > General saved the new name (was ""{oldName}"") and logo", back.StudioName = newName AndAlso back.Logo IsNot Nothing)
        back.Logo?.Dispose()

        ' Login screen: brand card and footer.
        EndSession()
        Using login As New frmLogin()
            ShowOffscreen(login)
            Pump(6, Function() CStr(CType(PrivateField(login, "lblFooter"), Label).Text).Contains(newName))
            Dim footerLabel As Label = CType(PrivateField(login, "lblFooter"), Label)
            Dim footer As String = footerLabel.Text
            Dim brand As Object = PrivateField(login, "pnlBrand")
            Dim brandName As String = CStr(PrivateField(brand, "_studio"))
            Dim brandLogo As Object = PrivateField(brand, "_logo")
            ' The name has an "&": a Label with UseMnemonic draws "Lens  Light" (found in the fresh_1366_login render).
            Check("login screen: the brand card shows the new name and logo, the footer the new name (with its &)",
                  brandName = newName AndAlso brandLogo IsNot Nothing AndAlso footer.Contains(newName) AndAlso Not footerLabel.UseMnemonic,
                  $"{footer} (UseMnemonic {footerLabel.UseMnemonic})")
            login.Close()
        End Using

        ' Main window: title bar and the studio badge; a screen's header caption gets the name too.
        LogIn(admin)
        Using host As Form = NewHost()
            Dim main As New frmMain() With {.TopLevel = False, .FormBorderStyle = FormBorderStyle.None, .Dock = DockStyle.Fill}
            host.Controls.Add(main)
            main.Show()
            Pump(6, Function() main.Text.Contains(newName))
            Dim badge As Object = PrivateField(main, "badgeStudio")
            Dim studioField As String = CStr(PrivateField(main, "_studioName"))
            Check("main window: title """ & main.Text & """ and the sidebar's studio badge use the new name",
                  main.Text.Contains(AppInfo.ProductName) AndAlso main.Text.Contains(newName) AndAlso studioField = newName AndAlso badge IsNot Nothing)
            main.Navigate(AppScreen.Reports)
            Pump(1.5)
            Check("a screen opened from the shell gets the studio name for its header (Reports: IStudioNameScreen)",
                  TypeOf main.CurrentView Is ucFinancialReports AndAlso CStr(PrivateField(main.CurrentView, "_studioName")) = newName)
            main.Dispose()
        End Using

        ' Reports, exports and printouts: ExportHeader is what all of them print.
        Dim header As ExportHeader = ExportHeader.Load()
        Check("export / print header: new name, address and logo", header.StudioName = newName AndAlso header.Address.Contains("Aparri") AndAlso header.LogoPng IsNot Nothing)
        Dim st As IncomeStatement = FinancialService.Generate(FinancialService.OptionsFor(ReportPeriodType.Monthly, New Date(2026, 11, 1), New Date(2026, 11, 30)))
        Dim table As ExportTable = ucFinancialReports.BuildExportTable(st)
        Dim xlsx As String = Path.Combine(_out, "fresh_install_income_statement.xlsx")
        Dim pdf As String = Path.Combine(_out, "fresh_install_income_statement.pdf")
        ExportService.Export(table, header, ExportFormat.Excel, xlsx)
        ExportService.Export(table, header, ExportFormat.Pdf, pdf)
        Using wb As New XLWorkbook(xlsx)
            Dim ws As IXLWorksheet = wb.Worksheet(1)
            Check("Income Statement to Excel: the new name in the header and the logo picture", ws.Cell(1, 1).GetString() = newName AndAlso ws.Pictures.Count >= 1,
                  ws.Cell(1, 1).GetString() & ", pictures " & ws.Pictures.Count)
        End Using
        Dim page1 As String = PdfPages(pdf)(0)
        Check("Income Statement to PDF: the new name on page 1 (and no old name), plus an image (the logo)",
              page1.Contains(newName) AndAlso (oldName.Length = 0 OrElse Not page1.Contains(oldName)) AndAlso PdfHasImage(pdf), page1.Substring(0, Math.Min(160, page1.Length)))
        Using doc As New ExportPrintDocument(table, header)
            Dim lines As Object = doc.GetType().GetMethod("HeaderLines", BindingFlags.Instance Or BindingFlags.NonPublic).Invoke(doc, Nothing)
            Dim texts As List(Of String) = CType(lines, IEnumerable(Of Tuple(Of String, Font))).Select(Function(t) t.Item1).ToList()
            Check("printout (ExportPrintDocument): the header lines start with the new name", texts.Count > 0 AndAlso texts(0) = newName, String.Join(" | ", texts))
        End Using
        Using bmp As New Bitmap(850, 1100)
            Using doc As New ExportPrintDocument(table, header)
                doc.PrintController = New Printing.PreviewPrintController()
                Dim ok As Boolean = True
                Try
                    doc.Print()
                Catch ex As Exception
                    ok = False
                    Console.WriteLine("      print preview: " & ex.Message)
                End Try
                Check("…and the printout renders (print preview, no error)", ok)
            End Using
        End Using
        Exec("UPDATE studio_settings SET studio_name = @v WHERE id = 1", oldName)
    End Sub

    ''' <summary>A 160×120 PNG: navy with a gold ring (stands in for a studio's logo file).</summary>
    Private Function LogoPng() As Byte()
        Using bmp As New Bitmap(160, 120)
            Using g As Graphics = Graphics.FromImage(bmp)
                g.Clear(UiTheme.Navy)
                Using p As New Pen(UiTheme.Gold, 10)
                    g.DrawEllipse(p, 45, 15, 70, 70)
                End Using
            End Using
            Using ms As New MemoryStream()
                bmp.Save(ms, ImageFormat.Png)
                Return ms.ToArray()
            End Using
        End Using
    End Function

#End Region

#Region "4. Database offline"

    Private Sub Offline(admin As User, staff As User)
        Section("4. Database offline (dead port): friendly themed messages, no unhandled exception, no MessageBox")
        Dim dead As New MySqlConnectionStringBuilder(_onlineCs) With {.Server = "127.0.0.1", .Port = 3399, .ConnectionTimeout = 3}
        Dim deadCs As String = dead.ConnectionString

        ' Plain service level.
        SetConnectionString(deadCs)
        Dim t As DbTestResult = Db.TestConnection()
        Check("Db.TestConnection: not connected, """ & t.Message & """", Not t.Success AndAlso t.Message.StartsWith(DbDownText))
        Dim loginMsg As String = Nothing
        Try
            Dim r As LoginResult = AuthService.Login("admin", "Admin@123")
            loginMsg = "returned " & r.Status.ToString() & ": " & r.Message
        Catch ex As MySqlException
            loginMsg = Db.FriendlyMessage(ex)
        Catch ex As Exception
            loginMsg = "unexpected " & ex.GetType().Name & ": " & ex.Message
        End Try
        Check("AuthService.Login throws a MySqlException that Db.FriendlyMessage words for the user", loginMsg.StartsWith(DbDownText), loginMsg)

        ' Login screen: the early warning, then pressing Log in.
        EndSession()
        ResetCapture()
        Using login As New frmLogin()
            ShowOffscreen(login)
            Dim ntc As NoticeBar = CType(PrivateField(login, "ntcMessage"), NoticeBar)
            Pump(8, Function() ntc.Visible)
            Dim early As String = ntc.Text
            CType(PrivateField(login, "txtUsername"), RoundedTextBox).Text = "admin"
            CType(PrivateField(login, "txtPassword"), RoundedTextBox).Text = "Admin@123"
            ntc.HideMessage()
            InvokePrivate(login, "DoLogin")
            Pump(8, Function() ntc.Visible)
            Dim afterLogin As String = ntc.Text
            Dim mainOpen As Boolean = Application.OpenForms.OfType(Of frmMain)().Any()
            Check($"login screen: warns at once (""{early}"") and Log in says the same; no main window",
                  early.StartsWith(DbDownText) AndAlso afterLogin.StartsWith(DbDownText) AndAlso Not mainOpen AndAlso CaptureClean(), afterLogin & CaptureDetail())
            login.Close()
        End Using

        ' Every screen, as admin and as staff, opened while the database is down.
        Dim factories As New List(Of Tuple(Of String, Boolean, Func(Of Control))) From {
            Tuple.Create(Of String, Boolean, Func(Of Control))("Dashboard", False, Function() New ucDashboard()),
            Tuple.Create(Of String, Boolean, Func(Of Control))("Income", False, Function() New ucRevenue(Nothing, "Offline Studio")),
            Tuple.Create(Of String, Boolean, Func(Of Control))("Expenses", False, Function() New ucExpenses(Nothing, "Offline Studio")),
            Tuple.Create(Of String, Boolean, Func(Of Control))("My Account", False, Function() New ucMyAccount("Offline Studio")),
            Tuple.Create(Of String, Boolean, Func(Of Control))("Journal Entries", True, Function() New ucJournalEntries(Nothing, "Offline Studio")),
            Tuple.Create(Of String, Boolean, Func(Of Control))("Fixed Assets", True, Function() New ucFixedAssets(Nothing, "Offline Studio")),
            Tuple.Create(Of String, Boolean, Func(Of Control))("Financial Reports", True, Function() New ucFinancialReports(Nothing, "Offline Studio")),
            Tuple.Create(Of String, Boolean, Func(Of Control))("User Management", True, Function() New ucUserManagement(Nothing, "Offline Studio"))}
        For Each sec As SettingsSection In [Enum].GetValues(GetType(SettingsSection))
            Dim local As SettingsSection = sec
            factories.Add(Tuple.Create(Of String, Boolean, Func(Of Control))("Settings > " & SettingsRules.SectionTitle(local), True,
                Function()
                    Dim v As New ucSettings(Nothing, "Offline Studio")
                    v.ShowSection(local)
                    Return v
                End Function))
        Next
        For Each u In {admin, staff}
            Dim results As New List(Of String)
            Dim bad As New List(Of String)
            For Each f In factories
                If f.Item2 AndAlso u.Role <> "Administrator" Then Continue For
                LogIn(u, quiet:=True)
                Dim r As String = OpenOffline(f.Item1, f.Item3)
                If r IsNot Nothing Then bad.Add(r)
                results.Add(f.Item1)
            Next
            Check($"{u.Role}: {results.Count} screens opened with the database down each show ""{DbDownText}…"" (inline or themed dialog), nothing unhandled",
                  bad.Count = 0, String.Join("; ", bad))
        Next

        ' The shell: built, shown and navigated while down.
        For Each u In {admin, staff}
            LogIn(u, quiet:=True)
            ResetCapture()
            Using host As Form = NewHost()
                Dim main As New frmMain() With {.TopLevel = False, .FormBorderStyle = FormBorderStyle.None, .Dock = DockStyle.Fill}
                host.Controls.Add(main)
                main.Show()
                Pump(3)
                For Each s As AppScreen In [Enum].GetValues(GetType(AppScreen))
                    If AppScreens.CanOpen(s) Then
                        main.Navigate(s)
                        Pump(1.5)
                    End If
                Next
                Check($"{u.Role}: frmMain shown and every allowed screen navigated with the database down: no crash, no MessageBox", CaptureClean(), CaptureDetail())
                main.Dispose()
            End Using
        Next

        ' Saves: the screen loads while the database is up, then the database goes down and the user presses Save.
        SetConnectionString(_onlineCs)
        LogIn(admin, quiet:=True)
        Dim saves As New List(Of String)
        Dim saveBad As New List(Of String)
        Dim sections As New Dictionary(Of SettingsSection, String) From {
            {SettingsSection.General, "Save"}, {SettingsSection.UserAccess, "Save"}, {SettingsSection.Accounting, "SaveSettings"},
            {SettingsSection.Notifications, "Save"}, {SettingsSection.Email, "Save"}, {SettingsSection.Backup, "SaveSettings"}}
        For Each kv In sections
            Dim r As String = SaveOffline($"Settings > {SettingsRules.SectionTitle(kv.Key)}",
                                          Function()
                                              Dim v As New ucSettings(Nothing, "Studio")
                                              v.ShowSection(kv.Key)
                                              Return v
                                          End Function,
                                          Function(c) CType(c, ucSettings).CurrentPanel, kv.Value, Nothing)
            saves.Add(SettingsRules.SectionTitle(kv.Key))
            If r IsNot Nothing Then saveBad.Add(r)
        Next
        For Each u In {admin, staff}
            LogIn(u, quiet:=True)
            Dim r1 As String = SaveOffline($"My Account ({u.Role}): Save profile", Function() New ucMyAccount("Studio"), Function(c) c, "SaveProfile", Nothing)
            Dim r2 As String = SaveOffline($"My Account ({u.Role}): Change password", Function() New ucMyAccount("Studio"), Function(c) c, "ChangePassword",
                                           Sub(c)
                                               CType(PrivateField(c, "txtCurrent"), RoundedTextBox).Text = If(u.Role = "Administrator", "Admin@123", "Staff@123")
                                               CType(PrivateField(c, "txtNew"), RoundedTextBox).Text = "Brand-New@2026x"
                                               CType(PrivateField(c, "txtConfirm"), RoundedTextBox).Text = "Brand-New@2026x"
                                           End Sub)
            saves.Add($"My Account ×2 ({u.Role})")
            If r1 IsNot Nothing Then saveBad.Add(r1)
            If r2 IsNot Nothing Then saveBad.Add(r2)
        Next
        LogIn(staff, quiet:=True)
        Dim r3 As String = SaveOffline("Add Operating Expense (staff)", Function() New frmAddOperatingExpense(), Function(c) c, "Save",
                                       Sub(c) FillOperatingExpense(CType(c, Form)))
        saves.Add("Add Operating Expense")
        If r3 IsNot Nothing Then saveBad.Add(r3)
        Check($"saves with the database gone after the screen loaded ({String.Join(", ", saves)}): each shows ""{DbDownText}…"", nothing unhandled",
              saveBad.Count = 0, String.Join("; ", saveBad))
        SetConnectionString(_onlineCs)
        Check("back online: the database answers again", Db.TestConnection().Success)
    End Sub

    ''' <summary>Opens a screen while the database is down; Nothing when it showed the friendly message and nothing escaped.</summary>
    Private Function OpenOffline(name As String, make As Func(Of Control)) As String
        Dim dead As New MySqlConnectionStringBuilder(_onlineCs) With {.Server = "127.0.0.1", .Port = 3399, .ConnectionTimeout = 3}
        SetConnectionString(dead.ConnectionString)
        ResetCapture()
        Using host As Form = NewHost()
            Dim c As Control = make()
            c.Dock = DockStyle.Fill
            host.Controls.Add(c)
            Pump(8, Function() Messages(host).Any(Function(m) m.Contains(DbDownText)))
            ' Financial Reports reads nothing on open (settings fall back to defaults): the database is first needed
            ' when Generate is pressed.
            If TypeOf c Is ucFinancialReports Then
                Dim gen As MethodInfo = GetType(ucFinancialReports).GetMethod("GenerateReport", BindingFlags.Instance Or BindingFlags.NonPublic)
                gen.Invoke(c, New Object() {Nothing})
                Pump(8, Function() Messages(host).Any(Function(m) m.Contains(DbDownText)))
            End If
            Pump(0.5)
            Dim shown As List(Of String) = Messages(host)
            ' System Information shows the connection check as its Database > Status row (red), not as a notice.
            Dim sv As ucSettings = TryCast(c, ucSettings)
            If sv IsNot Nothing AndAlso TypeOf sv.CurrentPanel Is ucSettingsSystem Then
                Dim check As DbTestResult = TryCast(PrivateField(sv.CurrentPanel, "_db"), DbTestResult)
                If check IsNot Nothing AndAlso Not check.Success Then shown.Add("Database status: " & check.Message)
            End If
            Console.WriteLine($"      {name,-34} {If(shown.FirstOrDefault(Function(m) m.Contains(DbDownText)), "(no database message) " & String.Join(" | ", shown))}  [USER {GuiCount(1)}, GDI {GuiCount(0)}]")
            Dim leak As String = shown.FirstOrDefault(Function(m) LooksTechnical(m))
            If Not CaptureClean() Then Return name & ": " & CaptureDetail()
            If Not shown.Any(Function(m) m.Contains(DbDownText)) Then Return name & ": no friendly database message [" & String.Join(" | ", shown) & "]"
            If leak IsNot Nothing Then Return name & ": technical text shown: " & leak
        End Using
        Return Nothing
    End Function

    ''' <summary>Loads a screen online, takes the database down, runs its private save method; Nothing when the friendly message showed.</summary>
    Private Function SaveOffline(name As String, make As Func(Of Control), target As Func(Of Control, Control), method As String, fill As Action(Of Control)) As String
        SetConnectionString(_onlineCs)
        ResetCapture()
        Dim c As Control = make()
        Dim host As Form = Nothing
        Try
            If TypeOf c Is Form Then
                ShowOffscreen(CType(c, Form))
            Else
                host = NewHost()
                c.Dock = DockStyle.Fill
                host.Controls.Add(c)
            End If
            Pump(4)
            Dim t As Control = target(c)
            If t Is Nothing Then Return name & ": the screen did not open"
            If fill IsNot Nothing Then fill(c)
            Pump(0.3)
            Dim dead As New MySqlConnectionStringBuilder(_onlineCs) With {.Server = "127.0.0.1", .Port = 3399, .ConnectionTimeout = 3}
            SetConnectionString(dead.ConnectionString)
            ResetCapture()
            Dim root As Control = If(host, CType(c, Control))
            Dim before As List(Of String) = Messages(root)
            InvokePrivate(t, method)
            Pump(8, Function() Messages(root).Except(before).Any(Function(m) m.Contains(DbDownText)) OrElse _dialogs.Any(Function(m) m.Contains(DbDownText)))
            Pump(0.3)
            Dim shown As List(Of String) = Messages(root).Except(before).ToList()
            Console.WriteLine($"      {name,-46} {If(shown.FirstOrDefault(Function(m) m.Contains(DbDownText)), "(no database message) " & String.Join(" | ", shown))}  [USER {GuiCount(1)}, GDI {GuiCount(0)}]")
            If Not CaptureClean() Then Return name & ": " & CaptureDetail()
            If Not shown.Any(Function(m) m.Contains(DbDownText)) Then Return name & ": no friendly database message [" & String.Join(" | ", shown) & "]"
            Dim leak As String = shown.FirstOrDefault(Function(m) LooksTechnical(m))
            If leak IsNot Nothing Then Return name & ": technical text shown: " & leak
            Return Nothing
        Finally
            SetConnectionString(_onlineCs)
            If TypeOf c Is Form Then CType(c, Form).Close()
            c.Dispose()
            host?.Dispose()
        End Try
    End Function

    ''' <summary>Fills the Add Operating Expense form with a valid entry (first category, method, an amount).</summary>
    Private Sub FillOperatingExpense(f As Form)
        CType(PrivateField(f, "txtName"), RoundedTextBox).Text = "Offline test: light bulbs"
        CType(PrivateField(f, "txtAmount"), RoundedTextBox).Text = "1,250.00"
        CType(PrivateField(f, "txtPayee"), RoundedTextBox).Text = "Aparri Hardware"
        Pick(CType(PrivateField(f, "cboCategory"), RoundedDropDown), "Electricity")
        Pick(CType(PrivateField(f, "cboStatus"), RoundedDropDown), "Paid")
        Pick(CType(PrivateField(f, "cboMethod"), RoundedDropDown), "Cash")
        Dim paid As RoundedTextBox = CType(PrivateField(f, "txtPaid"), RoundedTextBox)
        If paid.Enabled AndAlso paid.Text.Trim().Length = 0 Then paid.Text = "1,250.00"
    End Sub

    ''' <summary>Selects the item equal to text (or else the first item that isn't a "Choose…" prompt).</summary>
    Private Sub Pick(dd As RoundedDropDown, text As String)
        Dim items As String() = If(dd.Items, New String() {})
        Dim i As Integer = Array.FindIndex(items, Function(x) String.Equals(x, text, StringComparison.OrdinalIgnoreCase))
        If i < 0 Then i = Array.FindIndex(items, Function(x) Not x.StartsWith("Choose", StringComparison.OrdinalIgnoreCase) AndAlso Not x.StartsWith("(") AndAlso Not x.StartsWith("—"))
        If i >= 0 Then dd.SelectedIndex = i
    End Sub

    ''' <summary>Text that should never reach a studio user: driver wording, exception names, stack traces.</summary>
    Private Function LooksTechnical(m As String) As Boolean
        Return m.Contains("Unable to connect to any of the specified MySQL hosts") OrElse m.Contains("Exception") OrElse
               m.Contains("   at ") OrElse m.Contains("System.") OrElse m.Contains("MySql.Data")
    End Function

    ''' <summary>Every message on show inside root (NoticeBar texts) plus the themed dialogs captured since ResetCapture.</summary>
    Private Function Messages(root As Control) As List(Of String)
        Dim list As New List(Of String)
        For Each n In AllControls(root).OfType(Of NoticeBar)()
            If n.Visible AndAlso Not String.IsNullOrWhiteSpace(n.Text) Then list.Add(n.Text)
        Next
        list.AddRange(_dialogs)
        Return list
    End Function

    Private Iterator Function AllControls(root As Control) As IEnumerable(Of Control)
        For Each c As Control In root.Controls
            Yield c
            For Each d In AllControls(c)
                Yield d
            Next
        Next
    End Function

    ''' <summary>Points Db at another connection string (ConfigurationManager's element is read-only: unlock it).</summary>
    Private Sub SetConnectionString(cs As String)
        Dim e As ConnectionStringSettings = ConfigurationManager.ConnectionStrings(Db.ConnectionName)
        GetType(ConfigurationElement).GetField("_bReadOnly", BindingFlags.Instance Or BindingFlags.NonPublic).SetValue(e, False)
        e.ConnectionString = cs
    End Sub

#End Region

#Region "UI plumbing: hosts, pumping, dialog capture"

    Private Function NewHost() As Form
        Dim f As New Form With {.StartPosition = FormStartPosition.Manual, .Location = New Point(-7000, -7000), .Size = New Size(1366, 768),
                                .ShowInTaskbar = False, .FormBorderStyle = FormBorderStyle.None}
        f.Show()
        Return f
    End Function

    Private Sub ShowOffscreen(f As Form)
        f.StartPosition = FormStartPosition.Manual
        f.WindowState = FormWindowState.Normal
        f.Location = New Point(-7000, -7000)
        f.Size = New Size(1366, 768)
        f.ShowInTaskbar = False
        f.Show()
    End Sub

    ''' <summary>Runs the message loop for up to seconds, or until done() is true.</summary>
    Private Sub Pump(seconds As Double, Optional done As Func(Of Boolean) = Nothing)
        Dim until As DateTime = DateTime.Now.AddSeconds(seconds)
        While DateTime.Now < until
            Application.DoEvents()
            If done IsNot Nothing AndAlso done() Then Exit While
            Thread.Sleep(15)
        End While
        Application.DoEvents()
    End Sub

    Private Sub ResetCapture()
        _dialogs.Clear()
        _native.Clear()
        _unhandled.Clear()
    End Sub

    Private Function CaptureClean() As Boolean
        Return _unhandled.Count = 0 AndAlso _native.Count = 0
    End Function

    Private Function CaptureDetail() As String
        Return If(_unhandled.Count > 0, " unhandled: " & String.Join(" | ", _unhandled), "") &
               If(_native.Count > 0, " MessageBox: " & String.Join(" | ", _native), "")
    End Function

    ''' <summary>Timer tick (runs inside modal loops too): records and closes themed dialogs and any native MessageBox.</summary>
    Private Sub CloseDialogs(sender As Object, e As EventArgs)
        For Each f In Application.OpenForms.OfType(Of frmMessage)().ToList()
            If Not f.Visible Then Continue For
            Dim texts As String = String.Join(" — ", AllControls(f).OfType(Of Label)().Select(Function(l) l.Text).Where(Function(x) Not String.IsNullOrWhiteSpace(x)))
            _dialogs.Add(texts)
            f.DialogResult = DialogResult.Cancel
            f.Close()
        Next
        Dim tid As Integer = GetCurrentThreadId()
        EnumThreadWindows(tid, Function(hwnd, lp)
                                   Dim cls As New StringBuilder(64)
                                   GetClassName(hwnd, cls, 64)
                                   If cls.ToString() = "#32770" AndAlso IsWindowVisible(hwnd) Then
                                       Dim title As New StringBuilder(256)
                                       GetWindowText(hwnd, title, 256)
                                       _native.Add("native dialog: " & title.ToString())
                                       PostMessage(hwnd, &H10, IntPtr.Zero, IntPtr.Zero)   ' WM_CLOSE
                                   End If
                                   Return True
                               End Function, IntPtr.Zero)
    End Sub

    Private Delegate Function EnumThreadProc(hwnd As IntPtr, lParam As IntPtr) As Boolean
    <DllImport("user32.dll")> Private Function EnumThreadWindows(threadId As Integer, callback As EnumThreadProc, lParam As IntPtr) As Boolean
    End Function
    <DllImport("user32.dll", CharSet:=CharSet.Unicode)> Private Function GetClassName(hwnd As IntPtr, sb As StringBuilder, max As Integer) As Integer
    End Function
    <DllImport("user32.dll", CharSet:=CharSet.Unicode)> Private Function GetWindowText(hwnd As IntPtr, sb As StringBuilder, max As Integer) As Integer
    End Function
    <DllImport("user32.dll")> Private Function IsWindowVisible(hwnd As IntPtr) As Boolean
    End Function
    <DllImport("user32.dll")> Private Function PostMessage(hwnd As IntPtr, msg As Integer, wp As IntPtr, lp As IntPtr) As Boolean
    End Function
    <DllImport("kernel32.dll")> Private Function GetCurrentThreadId() As Integer
    End Function
    <DllImport("user32.dll")> Private Function GetGuiResources(process As IntPtr, flags As Integer) As Integer
    End Function

    ''' <summary>The process's GDI (0) or USER (1) object count (a Windows process may have 10,000 of each).</summary>
    Private Function GuiCount(flags As Integer) As Integer
        Return GetGuiResources(Diagnostics.Process.GetCurrentProcess().Handle, flags)
    End Function

    Private Function PrivateField(o As Object, name As String) As Object
        Dim t As Type = o.GetType()
        While t IsNot Nothing
            Dim f As FieldInfo = t.GetField(name, BindingFlags.Instance Or BindingFlags.NonPublic Or BindingFlags.Public)
            If f IsNot Nothing Then Return f.GetValue(o)
            t = t.BaseType
        End While
        Throw New MissingFieldException(o.GetType().Name, name)
    End Function

    Private Sub InvokePrivate(o As Object, name As String)
        Dim t As Type = o.GetType()
        While t IsNot Nothing
            Dim m As MethodInfo = t.GetMethod(name, BindingFlags.Instance Or BindingFlags.NonPublic Or BindingFlags.Public, Nothing, Type.EmptyTypes, Nothing)
            If m IsNot Nothing Then
                m.Invoke(o, Nothing)
                Return
            End If
            t = t.BaseType
        End While
        Throw New MissingMethodException(o.GetType().Name, name)
    End Sub

#End Region

#Region "PDF text (as Phase 6 / 7)"

    Private Function PdfHasImage(file As String) As Boolean
        Using doc As PdfDocument = PdfReader.Open(file, PdfDocumentOpenMode.Import)
            Dim xo As PdfDictionary = doc.Pages(0).Resources.Elements.GetDictionary("/XObject")
            If xo Is Nothing Then Return False
            Return xo.Elements.Keys.Any(Function(k) xo.Elements.GetDictionary(k)?.Elements.GetName("/Subtype") = "/Image")
        End Using
    End Function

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

    Private Sub LogIn(u As User, Optional quiet As Boolean = False)
        GetType(Session).GetMethod("Start", BindingFlags.Static Or BindingFlags.NonPublic).Invoke(Nothing, New Object() {u, 0})
        If Not quiet Then Console.WriteLine($"   (acting as {u.Username}, {u.Role})")
    End Sub

    Private Sub EndSession()
        GetType(Session).GetMethod("Clear", BindingFlags.Static Or BindingFlags.NonPublic).Invoke(Nothing, Nothing)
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

    ''' <summary>The refusal message, or Nothing when the call went through. Database errors are not refusals.</summary>
    Private Function Refusal(work As Action) As String
        Try
            work()
            Return Nothing
        Catch ex As MySqlException
            Return Nothing
        Catch ex As TargetInvocationException
            Return ex.InnerException?.Message
        Catch ex As Exception
            Return ex.Message
        End Try
    End Function

    Private Function Scalar(Of T)(sql As String) As T
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                Dim v As Object = cmd.ExecuteScalar()
                If v Is Nothing OrElse IsDBNull(v) Then Return Nothing
                If GetType(T) Is GetType(Object) Then Return CType(v, T)
                Return CType(Convert.ChangeType(v, GetType(T)), T)
            End Using
        End Using
    End Function

    Private Sub Exec(sql As String, Optional v As Object = Nothing)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@v", v)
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
                            Dim v As Object = r.GetValue(i)
                            If TypeOf v Is Boolean Then v = If(CBool(v), 1, 0)
                            d(r.GetName(i)) = v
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

#End Region

End Module
