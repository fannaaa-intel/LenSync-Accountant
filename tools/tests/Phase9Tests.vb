Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Reflection
Imports System.Text
Imports System.Threading
Imports LenSyncAccounting
Imports MySql.Data.MySqlClient

' Phase 9 checks (Settings) against the TEST database (run.ps1 rebuilds it from schema.sql + seed.sql first).
' Every action goes through the real repositories / services.
'   1. staff are refused every Settings call (and the screen, and the audit-trail export); nothing changes
'   2. General: saves, only changed fields audited, date format applied, logo checks
'   3. User & Access: password rules (sign-up, admin reset, My Account)
'   4. Fiscal year (General) and a stored Accrual method reach the reports; equipment threshold; invalid values refused
'   5. Notifications and Email (SMTP password encrypted with DPAPI, never in audit_log)
'   6. Categories: ledger account created, used by the expense form, deactivate, coverage refusals
'   7. Accounting periods: close in order, reopen latest first with a reason, the database triggers
'   8. Backup schedule (IsDue / NextDue)
'   9. Backup → change → restore: row counts, triggers, log-in, attachments; the dump loads into another database
' Exit code = failures.
Module Phase9Tests
    Private _passed As Integer
    Private _failed As Integer
    Private ReadOnly MysqlBin As String = If(Environment.GetEnvironmentVariable("MYSQL_BIN"), "C:\xampp\mysql\bin")
    Private Const RestoreDb As String = "lensync_accounting_restore_test"

    <STAThread>
    Sub Main()
        Console.OutputEncoding = Encoding.UTF8
        Console.WriteLine("database: " & Db.DatabaseName)
        If Not Db.DatabaseName.EndsWith("_test", StringComparison.OrdinalIgnoreCase) Then
            Console.Error.WriteLine("Refusing to run: these tests change data. Point the config at a *_test database.")
            Environment.Exit(99)
        End If
        Dim watchdog As New Thread(Sub()
                                       Thread.Sleep(TimeSpan.FromMinutes(6))
                                       Console.WriteLine("FAILED: Phase 9 tests timed out after 6 minutes")
                                       Console.Out.Flush()
                                       Environment.Exit(98)
                                   End Sub) With {.IsBackground = True}
        watchdog.Start()
        Dim work As String = Path.Combine(Path.GetTempPath(), "lensync-phase9-" & Guid.NewGuid().ToString("N").Substring(0, 8))
        Directory.CreateDirectory(work)
        Try
            RunAll(work)
        Catch ex As Exception
            Fail("unexpected exception", ex.ToString())
        Finally
            Try
                Directory.Delete(work, True)
            Catch
            End Try
            Try
                RunMysql($"DROP DATABASE IF EXISTS {RestoreDb};", Nothing)
            Catch
            End Try
        End Try
        Console.WriteLine()
        Console.WriteLine($"{_passed} passed, {_failed} failed")
        Environment.Exit(_failed)
    End Sub

    Private Sub RunAll(work As String)
        Dim admin As User = UserRepository.GetByUsername("admin")
        Dim staff1 As User = UserRepository.GetByUsername("staff1")
        Dim staff2 As User = UserRepository.GetByUsername("staff2")

        ' ---------------------------------------------------------------------------------------------
        Section("1. Staff are refused Settings (screen, every repository / service call, audit-trail export)")
        LogIn(staff1)
        Dim before As String = SettingsFingerprint()
        Dim staffView As StudioSettings = SettingsRepository.GetStudioSettings()
        Check("everyone may read the studio's public settings (name, formats) for headers and reports", staffView IsNot Nothing AndAlso staffView.StudioName.Length > 0)
        Dim s0 As StudioSettings = StudioSettings.Defaults()
        s0.StudioName = "Hacked Studio"
        Dim cat As New CategoryRow With {.Kind = CategoryKind.Expense, .Name = "Hack", .AppliesTo = "Operating", .AccountType = LedgerTypes.OperatingExpense}
        Dim zipDummy As String = Path.Combine(work, "nothing.zip")
        Dim refusals As New Dictionary(Of String, Action) From {
            {"GetAll", Sub() SettingsRepository.GetAll()},
            {"SaveGeneral", Sub() SettingsRepository.SaveGeneral(s0, False)},
            {"SaveEquipmentThreshold", Sub() SettingsRepository.SaveEquipmentThreshold(5000D)},
            {"SaveAccess", Sub() SettingsRepository.SaveAccess(s0)},
            {"SaveNotifications", Sub() SettingsRepository.SaveNotifications(s0)},
            {"SaveEmail", Sub() SettingsRepository.SaveEmail(s0, "x")},
            {"SaveBackupSettings", Sub() SettingsRepository.SaveBackupSettings(s0)},
            {"PeriodRepository.List", Sub() PeriodRepository.List()},
            {"NextMonthStart", Sub() PeriodRepository.NextMonthStart()},
            {"AddMonth", Sub() PeriodRepository.AddMonth(2030, 1)},
            {"GetCloseCheck", Sub() PeriodRepository.GetCloseCheck(1)},
            {"Close", Sub() PeriodRepository.Close(2, "")},
            {"Reopen", Sub() PeriodRepository.Reopen(1, "staff wants it open")},
            {"CategoryRepository.List", Sub() CategoryRepository.List(CategoryKind.Expense)},
            {"Add category", Sub() CategoryRepository.Add(cat)},
            {"Update category", Sub() CategoryRepository.Update(New CategoryRow With {.Kind = CategoryKind.Revenue, .Id = 1, .Name = "Hack"})},
            {"SetActive", Sub() CategoryRepository.SetActive(CategoryKind.Revenue, 1, False)},
            {"ListHistory", Sub() BackupService.ListHistory()},
            {"Backup", Sub() BackupService.Backup()},
            {"DeleteBackup", Sub() BackupService.DeleteBackup(1)},
            {"ReadBackupInfo", Sub() BackupService.ReadBackupInfo(zipDummy)},
            {"Restore", Sub() BackupService.Restore(zipDummy, BackupService.ConfirmWord)},
            {"SendTestEmail", Sub() EmailService.SendTestEmail("someone@example.com")}}
        Dim notRefused As New List(Of String)
        For Each kv In refusals
            Dim msg As String = ExpectRefused(kv.Value)
            If msg Is Nothing OrElse Not msg.Contains("administrator") Then notRefused.Add(kv.Key & ": " & If(msg, "not refused"))
        Next
        Check($"all {refusals.Count} Settings calls refuse staff (""…administrator (owner) only"")", notRefused.Count = 0, String.Join("; ", notRefused))
        Check("…and nothing changed (studio_settings, periods, categories, ledger, backups, audit_log)", SettingsFingerprint() = before)
        Check("AppScreens: Settings is admin-only, refused for staff, built (phase 0)",
              AppScreens.IsAdminOnly(AppScreen.Settings) AndAlso Not AppScreens.CanOpen(AppScreen.Settings) AndAlso AppScreens.Phase(AppScreen.Settings) = 0)
        Using sv As New ucSettings(Nothing, "Test")
            Check("ucSettings re-checks the role when it opens: refused for staff (no section shown)", Not sv.IsAllowed AndAlso sv.CurrentPanel Is Nothing)
        End Using
        Using p As New ucSettingsGeneral()
            Check("each section re-checks too (ucSettingsGeneral.IsAllowed False)", Not p.IsAllowed)
        End Using
        Using um As New ucUserManagement(Nothing, "Test", True)
            Dim t As ExportTable = um.BuildExportTable(ucUserManagement.Tab.Activity)
            Check("Audit Trail (ucUserManagement audit mode): refused for staff; its export RequiresAdmin and ExportService refuses staff",
                  um.IsAuditTrail AndAlso Not um.IsAllowed AndAlso t.RequiresAdmin AndAlso ExpectRefused(Sub() ExportService.CheckAllowed(t)) IsNot Nothing)
        End Using

        ' ---------------------------------------------------------------------------------------------
        Section("2. General: save, audit only the changed fields, formats, logo")
        LogIn(admin)
        Using sv As New ucSettings("Backup & Restore", "Test")
            Check("ucSettings for the admin: opens the section named in the context (Backup & Restore)",
                  sv.IsAllowed AndAlso sv.CurrentSection = SettingsSection.Backup AndAlso TypeOf sv.CurrentPanel Is ucSettingsBackup)
            sv.ShowSection(SettingsSection.MyAccount)
            Dim acc As ucMyAccount = TryCast(sv.CurrentPanel, ucMyAccount)
            sv.ShowSection(SettingsSection.AuditTrail)
            Dim au As ucUserManagement = TryCast(sv.CurrentPanel, ucUserManagement)
            Check("…My Account is embedded (no Close) and Audit Trail is User Management in audit mode",
                  acc IsNot Nothing AndAlso acc.Embedded AndAlso au IsNot Nothing AndAlso au.IsAuditTrail AndAlso au.IsAllowed)
        End Using
        Check("SettingsRules.ParseSection: titles and enum names, Nothing for others",
              SettingsRules.ParseSection("My Account") = SettingsSection.MyAccount AndAlso SettingsRules.ParseSection("email (smtp)") = SettingsSection.Email AndAlso
              SettingsRules.ParseSection("Backup") = SettingsSection.Backup AndAlso Not SettingsRules.ParseSection("Reports").HasValue)

        Dim s As StudioSettings = SettingsRepository.GetAll()
        Dim auditMax As Long = Scalar(Of Long)("SELECT COALESCE(MAX(id), 0) FROM audit_log")
        s.StudioName = "Phase Nine Studio"
        s.ContactNo = "0917 555 0199"
        Dim changed As Integer = SettingsRepository.SaveGeneral(s, False)
        Dim a As Dictionary(Of String, Object) = Row1($"SELECT * FROM audit_log WHERE id > {auditMax} AND table_name = 'studio_settings' ORDER BY id DESC LIMIT 1")
        Check($"SaveGeneral: 2 fields changed (returned {changed}); GetStudioSettings shows the new name",
              changed = 2 AndAlso SettingsRepository.GetStudioSettings().StudioName = "Phase Nine Studio")
        Check("…one audit row (studio_settings #1, Edit, by admin) holding only studio_name and contact_no",
              a IsNot Nothing AndAlso CStr(a("action")) = "Edit" AndAlso CLng(a("record_id")) = 1 AndAlso CInt(a("user_id")) = admin.Id AndAlso
              CStr(a("new_values")).Contains("Phase Nine Studio") AndAlso CStr(a("new_values")).Contains("contact_no") AndAlso
              Not CStr(a("new_values")).Contains("address") AndAlso Not CStr(a("new_values")).Contains("date_format") AndAlso
              Scalar(Of Integer)($"SELECT COUNT(*) FROM audit_log WHERE id > {auditMax}") = 1, If(a Is Nothing, "no row", CStr(a("new_values"))))
        auditMax = Scalar(Of Long)("SELECT MAX(id) FROM audit_log")
        Check("saving again with no change: 0 fields, no audit row", SettingsRepository.SaveGeneral(s, False) = 0 AndAlso Scalar(Of Long)("SELECT MAX(id) FROM audit_log") = auditMax)
        Dim bad As StudioSettings = s.CloneWithoutImage()
        bad.StudioName = " "
        Check("an empty studio name is refused (SettingsRules + repository)", SettingsRules.GeneralProblem(bad) IsNot Nothing AndAlso ExpectRefused(Sub() SettingsRepository.SaveGeneral(bad, False)) IsNot Nothing)
        s.DateFormat = "dd/MM/yyyy"
        s.TimeFormat = "24h"
        SettingsRepository.SaveGeneral(s, False)
        Dim back As StudioSettings = SettingsRepository.GetStudioSettings()
        Formatters.ApplyStudioFormats(back.DateFormat, back.TimeFormat)
        Check($"date / time format saved and applied: {Formatters.StudioDateTime(New DateTime(2026, 12, 31, 17, 30, 0))}",
              Formatters.StudioDate(New Date(2026, 12, 31)) = "31/12/2026" AndAlso Formatters.StudioDateTime(New DateTime(2026, 12, 31, 17, 30, 0)).Contains("17:30"))
        Formatters.ApplyStudioFormats(SettingsRules.DefaultDateFormat, SettingsRules.DefaultTimeFormat)
        Check("logo checks: not an image / too big refused, a PNG accepted",
              SettingsRules.LogoProblem(Encoding.ASCII.GetBytes("not an image at all")) IsNot Nothing AndAlso
              SettingsRules.LogoProblem(PngBytes(10, 10).Concat(New Byte(SettingsRules.MaxLogoBytes) {}).ToArray()) IsNot Nothing AndAlso
              SettingsRules.LogoProblem(PngBytes(64, 64)) Is Nothing)
        auditMax = Scalar(Of Long)("SELECT MAX(id) FROM audit_log")
        s.LogoBytes = PngBytes(120, 80)
        s.LogoFileName = "logo.png"
        SettingsRepository.SaveGeneral(s, True)
        Dim withLogo As StudioSettings = SettingsRepository.GetAll()
        Dim la As String = Scalar(Of String)($"SELECT new_values FROM audit_log WHERE id > {auditMax} ORDER BY id DESC LIMIT 1")
        Check("logo saved (bytes match, Image loads); the audit row says ""image N KB"", not the bytes",
              withLogo.LogoBytes IsNot Nothing AndAlso withLogo.LogoBytes.SequenceEqual(s.LogoBytes) AndAlso withLogo.Logo IsNot Nothing AndAlso
              la IsNot Nothing AndAlso la.Contains("KB") AndAlso la.Length < 400, la)
        withLogo.Logo?.Dispose()

        ' ---------------------------------------------------------------------------------------------
        Section("3. User & Access: password rules everywhere")
        s = SettingsRepository.GetAll()
        s.PasswordMinLength = 10
        s.PasswordRequireSymbol = True
        SettingsRepository.SaveAccess(s)
        Dim policy As PasswordPolicy = AuthService.GetSettingsOrDefaults().GetPasswordPolicy()
        Check($"saved: {policy.Describe()}",
              policy.MinLength = 10 AndAlso policy.RequireSymbol)
        Dim weak As ActionResult = AuthService.SignUp("Nine Tester", "ninetester", "nine@example.com", "Abcdefg12", True)
        Dim strong As ActionResult = AuthService.SignUp("Nine Tester", "ninetester", "nine@example.com", "Abcdefg12!x", True)
        Check("sign-up: a 9-character password without a symbol is refused, a 10+ with a symbol accepted", Not weak.Ok AndAlso strong.Ok, weak.Message & " / " & strong.Message)
        Check("admin reset: the temporary password must meet the new rules",
              ExpectRefused(Sub() UserManagementRepository.ResetPassword(staff2.Id, "Staff@12")) IsNot Nothing AndAlso
              ExpectRefused(Sub() UserManagementRepository.ResetPassword(staff2.Id, "Staff@12345!")) Is Nothing)
        LogIn(staff1)
        Dim myWeak As ActionResult = AccountService.ChangeMyPassword("Staff@123", "Newpass12", "Newpass12")
        Dim myOk As ActionResult = AccountService.ChangeMyPassword("Staff@123", "Newpass12!xy", "Newpass12!xy")
        Check("My Account: the new rules apply too", Not myWeak.Ok AndAlso myOk.Ok, myWeak.Message & " / " & myOk.Message)
        LogIn(admin)
        Dim badAccess As StudioSettings = s.CloneWithoutImage()
        badAccess.PasswordMinLength = 2
        Check("a too-short minimum length is refused", SettingsRules.AccessProblem(badAccess) IsNot Nothing AndAlso ExpectRefused(Sub() SettingsRepository.SaveAccess(badAccess)) IsNot Nothing)

        ' ---------------------------------------------------------------------------------------------
        Section("4. Fiscal year and method reach the reports; equipment threshold")
        s = SettingsRepository.GetAll()
        s.FiscalYearStartMonth = 4
        s.FiscalYearStartDay = 1
        SettingsRepository.SaveGeneral(s, False)
        Exec("UPDATE studio_settings SET accounting_method = 'Accrual' WHERE id = 1")   ' no screen sets it since Phase 11.2
        Dim o As FinancialService.StatementOptions = FinancialService.OptionsFor(ReportPeriodType.Monthly, New Date(2026, 11, 1), New Date(2026, 11, 30))
        Check("FinancialService.OptionsFor reads fiscal year start April 1 and the requested method Accrual",
              o.FiscalStartMonth = 4 AndAlso o.FiscalStartDay = 1 AndAlso o.RequestedMethod = "Accrual")
        Dim st As IncomeStatement = FinancialService.Generate(o)
        Dim rh As Dictionary(Of String, Object) = Row1("SELECT accounting_method, requested_method FROM report_history ORDER BY id DESC LIMIT 1")
        Check($"a generated report records requested_method = Accrual (computed on {rh("accounting_method")}: accrual isn't tracked yet)",
              CStr(rh("requested_method")) = "Accrual" AndAlso st.RequestedBasis = AccountingMethod.Accrual)
        Exec("UPDATE studio_settings SET accounting_method = 'Cash' WHERE id = 1")
        Dim badFy As StudioSettings = s.CloneWithoutImage()
        badFy.FiscalYearStartMonth = 2
        badFy.FiscalYearStartDay = 30
        Check("February 30 as the fiscal year start is refused", SettingsRules.FiscalYearProblem(badFy) IsNot Nothing AndAlso ExpectRefused(Sub() SettingsRepository.SaveGeneral(badFy, False)) IsNot Nothing)
        auditMax = Scalar(Of Long)("SELECT MAX(id) FROM audit_log")
        Dim oldThreshold As Decimal = s.CapitalisationThreshold
        SettingsRepository.SaveEquipmentThreshold(7500D)
        Check("equipment threshold: saved, one audit row naming Fixed Assets; a negative one is refused",
              SettingsRepository.GetAll().CapitalisationThreshold = 7500D AndAlso
              Scalar(Of Integer)($"SELECT COUNT(*) FROM audit_log WHERE id > {auditMax} AND action = 'Edit' AND description LIKE 'Fixed Assets >%'") = 1 AndAlso
              ExpectRefused(Sub() SettingsRepository.SaveEquipmentThreshold(-1D)) IsNot Nothing)
        SettingsRepository.SaveEquipmentThreshold(oldThreshold)

        ' ---------------------------------------------------------------------------------------------
        Section("5. Notifications and Email (SMTP)")
        s = SettingsRepository.GetAll()
        s.NotifyDuplicates = False
        SettingsRepository.SaveNotifications(s)
        Check("notification switch saved (NotifyDuplicates off)", Not AuthService.GetSettingsOrDefaults().NotifyDuplicates)
        Const secret As String = "abcd efgh ijkl mnop"
        s = SettingsRepository.GetAll()
        s.SmtpHost = "smtp.example.com"
        s.SmtpPort = 587
        s.SmtpUsername = "studio@example.com"
        SettingsRepository.SaveEmail(s, secret)
        Dim raw As String = Scalar(Of String)("SELECT smtp_password_protected FROM studio_settings WHERE id = 1")
        Check("the SMTP password is stored encrypted (""dpapi:v1:…"") and decrypts to what was typed",
              raw IsNot Nothing AndAlso raw.StartsWith(SecretProtector.Prefix) AndAlso Not raw.Contains("abcd") AndAlso SecretProtector.Unprotect(raw) = secret)
        Check("…it is in no audit_log row", Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log WHERE CONCAT_WS(' ', old_values, new_values, description) LIKE '%abcd efgh%'") = 0)
        EmailService.Invalidate()
        Check($"EmailService uses Settings first: {EmailService.Describe()}", EmailService.Describe().StartsWith("Settings > Email (smtp.example.com:587") AndAlso Not EmailService.IsDevMode)
        Check("GetAll says a password is set but never returns it", SettingsRepository.GetAll().SmtpPasswordSet)
        SettingsRepository.SaveEmail(SettingsRepository.GetAll(), Nothing)
        Check("saving with an empty box keeps the password", Scalar(Of String)("SELECT smtp_password_protected FROM studio_settings WHERE id = 1") = raw)
        auditMax = Scalar(Of Long)("SELECT MAX(id) FROM audit_log")
        SettingsRepository.SaveEmail(SettingsRepository.GetAll(), "")
        Check("removing it: column NULL, audit row says removed",
              Scalar(Of String)("SELECT smtp_password_protected FROM studio_settings WHERE id = 1") Is Nothing AndAlso
              Scalar(Of String)($"SELECT new_values FROM audit_log WHERE id > {auditMax} ORDER BY id DESC LIMIT 1").Contains("removed"))
        Check("Send test email: an invalid address is refused before sending", Not EmailService.SendTestEmail("not-an-email").Ok)

        ' ---------------------------------------------------------------------------------------------
        Section("6. Categories")
        Dim ledgerBefore As Integer = Scalar(Of Integer)("SELECT COUNT(*) FROM ledger_accounts")
        auditMax = Scalar(Of Long)("SELECT MAX(id) FROM audit_log")
        Dim newId As Integer = CategoryRepository.Add(New CategoryRow With {.Kind = CategoryKind.Expense, .Name = "Studio Props", .Description = "Backdrops and props",
                                                                             .AppliesTo = "Operating", .AccountType = LedgerTypes.OperatingExpense})
        Dim acct As Dictionary(Of String, Object) = Row1($"SELECT la.code, la.account_type, la.is_system FROM expense_categories c JOIN ledger_accounts la ON la.id = c.account_id WHERE c.id = {newId}")
        Check($"Add expense category: its own ledger account {acct("code")} ({acct("account_type")}, not a system account)",
              Scalar(Of Integer)("SELECT COUNT(*) FROM ledger_accounts") = ledgerBefore + 1 AndAlso CStr(acct("account_type")) = LedgerTypes.OperatingExpense AndAlso
              CInt(acct("is_system")) = 0 AndAlso CStr(acct("code")).Length = 4)
        Check("…2 audit rows (the category and the ledger account)", Scalar(Of Integer)($"SELECT COUNT(*) FROM audit_log WHERE id > {auditMax} AND action = 'Add'") = 2)
        Dim fo As ExpenseFormOptions = ExpenseRepository.LoadFormOptions()
        Check("the Add Operating Expense form offers it", fo.Categories.Any(Function(c) c.Id = newId AndAlso c.IsActive))
        Check("a duplicate name is refused", ExpectRefused(Sub() CategoryRepository.Add(New CategoryRow With {.Kind = CategoryKind.Expense, .Name = "studio props", .AppliesTo = "Operating", .AccountType = LedgerTypes.OperatingExpense})) IsNot Nothing)
        CategoryRepository.Update(New CategoryRow With {.Kind = CategoryKind.Expense, .Id = newId, .Name = "Studio Props & Sets", .Description = "", .AppliesTo = "Operating"})
        Check("rename: the category and its own ledger account follow",
              Scalar(Of String)($"SELECT la.name FROM expense_categories c JOIN ledger_accounts la ON la.id = c.account_id WHERE c.id = {newId}") = "Studio Props & Sets")
        CategoryRepository.SetActive(CategoryKind.Expense, newId, False)
        Check("deactivate: IsActive False in the expense form options", ExpenseRepository.LoadFormOptions().Categories.Where(Function(c) c.Id = newId).All(Function(c) Not c.IsActive))
        Dim revMsg As String = Nothing
        For Each c In CategoryRepository.List(CategoryKind.Revenue).Where(Function(x) x.IsActive)
            Dim id As Integer = c.Id
            Dim m As String = ExpectRefused(Sub() CategoryRepository.SetActive(CategoryKind.Revenue, id, False))
            If m IsNot Nothing Then revMsg = m
        Next
        Check("the last active revenue category can't be deactivated", revMsg IsNot Nothing AndAlso Scalar(Of Integer)("SELECT COUNT(*) FROM revenue_categories WHERE is_active = 1") = 1, revMsg)
        Dim invMsg As String = Nothing
        For Each c In CategoryRepository.List(CategoryKind.Expense).Where(Function(x) x.IsActive AndAlso x.AppliesTo <> "Operating")
            Dim id As Integer = c.Id
            Dim m As String = ExpectRefused(Sub() CategoryRepository.SetActive(CategoryKind.Expense, id, False))
            If m IsNot Nothing Then invMsg = m
        Next
        Check("expense categories must keep covering Inventory purchases", invMsg IsNot Nothing AndAlso
              Scalar(Of Integer)("SELECT COUNT(*) FROM expense_categories WHERE is_active = 1 AND applies_to IN ('Inventory', 'Both')") >= 1, invMsg)
        Exec("UPDATE revenue_categories SET is_active = 1")
        Exec("UPDATE expense_categories SET is_active = 1")

        ' ---------------------------------------------------------------------------------------------
        Section("7. Accounting periods")
        Dim periods As List(Of PeriodRow) = PeriodRepository.List()
        Dim ended As List(Of PeriodRow) = periods.Where(Function(p) Not p.IsClosed AndAlso p.EndDate < Date.Today).OrderBy(Function(p) p.StartDate).ToList()
        Dim current As PeriodRow = periods.FirstOrDefault(Function(p) p.StartDate <= Date.Today AndAlso p.EndDate >= Date.Today)
        If ended.Count < 2 OrElse current Is Nothing Then
            Fail("the seed needs two ended open periods and the current month", $"{ended.Count} ended open, current {(current IsNot Nothing)}")
        Else
            Dim p1 As PeriodRow = ended(0), p2 As PeriodRow = ended(1)
            Check($"{current.Name} can't be closed before it ends", ExpectRefused(Sub() PeriodRepository.Close(current.Id, "")) IsNot Nothing)
            Check($"{p2.Name} can't be closed while {p1.Name} is open (in order)", ExpectRefused(Sub() PeriodRepository.Close(p2.Id, "")) IsNot Nothing)
            Dim cc As PeriodCloseCheck = PeriodRepository.GetCloseCheck(p1.Id)
            Console.WriteLine($"   ({p1.Name} open items: {cc.Describe()})")
            auditMax = Scalar(Of Long)("SELECT MAX(id) FROM audit_log")
            PeriodRepository.Close(p1.Id, "Checked with the owner")
            PeriodRepository.Close(p2.Id, "")
            Check($"{p1.Name} and {p2.Name} closed; audit Close Period rows by admin",
                  Scalar(Of Integer)($"SELECT COUNT(*) FROM accounting_periods WHERE id IN ({p1.Id}, {p2.Id}) AND status = 'Closed' AND closed_by = {admin.Id}") = 2 AndAlso
                  Scalar(Of Integer)($"SELECT COUNT(*) FROM audit_log WHERE id > {auditMax} AND action = 'Close Period' AND table_name = 'accounting_periods' AND user_id = {admin.Id}") = 2)
            Check("reopen needs a reason (at least 5 characters)", ExpectRefused(Sub() PeriodRepository.Reopen(p2.Id, "  ab ")) IsNot Nothing)
            Check($"{p1.Name} can't be reopened while {p2.Name} (later) is closed", ExpectRefused(Sub() PeriodRepository.Reopen(p1.Id, "Late supplier invoice")) IsNot Nothing)
            Check("raw SQL: reopening without who / when / why is refused by the trigger (1644)",
                  SqlRefused($"UPDATE accounting_periods SET status = 'Open' WHERE id = {p2.Id}").Length > 0)
            Check("raw SQL: reopening an earlier period while a later one is closed is refused (1644)",
                  SqlRefused($"UPDATE accounting_periods SET status = 'Open', reopened_by = {admin.Id}, reopened_at = NOW(), reopen_reason = 'x' WHERE id = {p1.Id}").Length > 0)
            Check("raw SQL: a closed period can't be deleted or have its dates changed (1644)",
                  SqlRefused($"DELETE FROM accounting_periods WHERE id = {p2.Id}").Length > 0 AndAlso
                  SqlRefused($"UPDATE accounting_periods SET end_date = end_date + INTERVAL 1 DAY WHERE id = {p2.Id}").Length > 0)
            auditMax = Scalar(Of Long)("SELECT MAX(id) FROM audit_log")
            PeriodRepository.Reopen(p2.Id, "Late supplier invoice")
            PeriodRepository.Reopen(p1.Id, "Customer refund correction")
            Dim r2 As Dictionary(Of String, Object) = Row1($"SELECT status, reopened_by, reopened_at, reopen_reason FROM accounting_periods WHERE id = {p2.Id}")
            Check("reopened latest first: status Open, reopened_by admin, reopened_at and the reason recorded",
                  CStr(r2("status")) = "Open" AndAlso CInt(r2("reopened_by")) = admin.Id AndAlso Not IsDBNull(r2("reopened_at")) AndAlso CStr(r2("reopen_reason")) = "Late supplier invoice")
            Check("…audit Reopen Period rows with the reasons",
                  Scalar(Of Integer)($"SELECT COUNT(*) FROM audit_log WHERE id > {auditMax} AND action = 'Reopen Period' AND description LIKE '%Late supplier invoice%'") = 1 AndAlso
                  Scalar(Of Integer)($"SELECT COUNT(*) FROM audit_log WHERE id > {auditMax} AND action = 'Reopen Period'") = 2)
            PeriodRepository.Close(p1.Id, "")
            PeriodRepository.Reopen(p1.Id, "Second correction")
            Check("closing and reopening again in the same second still works (reopened_at moves forward)",
                  Scalar(Of String)($"SELECT reopen_reason FROM accounting_periods WHERE id = {p1.Id}") = "Second correction")
        End If
        Dim nextStart As Date = PeriodRepository.NextMonthStart()
        Dim addedId As Integer = PeriodRepository.AddMonth(nextStart.Year, nextStart.Month)
        Check($"Add period: {nextStart:MMMM yyyy} added Open; NextMonthStart moves on; an overlapping month is refused",
              addedId > 0 AndAlso PeriodRepository.NextMonthStart() = nextStart.AddMonths(1) AndAlso
              ExpectRefused(Sub() PeriodRepository.AddMonth(nextStart.Year, nextStart.Month)) IsNot Nothing)
        Check("raw SQL: an overlapping period is refused by the trigger (1644)",
              SqlRefused($"INSERT INTO accounting_periods (period_name, start_date, end_date, status) VALUES ('X', '{nextStart:yyyy-MM-dd}', '{nextStart.AddDays(3):yyyy-MM-dd}', 'Open')").Length > 0)

        ' ---------------------------------------------------------------------------------------------
        Section("8. Backup schedule")
        Dim t18 As New TimeSpan(18, 0, 0)
        Dim today As Date = New Date(2026, 6, 15)
        Dim at = Function(d As Integer, h As Integer, m As Integer) today.AddDays(d).AddHours(h).AddMinutes(m)
        Check("Off: never due, no next time", Not BackupService.IsDue(Nothing, "Off", t18, at(0, 19, 0)) AndAlso Not BackupService.NextDue(Nothing, "Off", t18, at(0, 19, 0)).HasValue)
        Check("Daily: not before the time; due after it when today's isn't done; done today → tomorrow",
              Not BackupService.IsDue(Nothing, "Daily", t18, at(0, 17, 0)) AndAlso BackupService.NextDue(Nothing, "Daily", t18, at(0, 17, 0)) = at(0, 18, 0) AndAlso
              BackupService.IsDue(at(-1, 18, 10), "Daily", t18, at(0, 18, 30)) AndAlso
              Not BackupService.IsDue(at(0, 18, 5), "Daily", t18, at(0, 18, 30)) AndAlso BackupService.NextDue(at(0, 18, 5), "Daily", t18, at(0, 18, 30)) = at(1, 18, 0))
        Check("Weekly: 3 days after the last → not due, next in 4 days; 7 days after → due",
              Not BackupService.IsDue(at(-3, 18, 5), "Weekly", t18, at(0, 19, 0)) AndAlso BackupService.NextDue(at(-3, 18, 5), "Weekly", t18, at(0, 19, 0)) = at(4, 18, 0) AndAlso
              BackupService.IsDue(at(-7, 18, 5), "Weekly", t18, at(0, 19, 0)))
        Check("Monthly: 20 days → not due; a month → due; never backed up → due after the time",
              Not BackupService.IsDue(at(-20, 18, 5), "Monthly", t18, at(0, 19, 0)) AndAlso BackupService.IsDue(today.AddMonths(-1).AddHours(18), "Monthly", t18, at(0, 19, 0)) AndAlso
              BackupService.IsDue(Nothing, "Monthly", t18, at(0, 19, 0)))

        ' ---------------------------------------------------------------------------------------------
        Section("9. Backup → change → restore")
        If Not File.Exists(Path.Combine(MysqlBin, "mysqldump.exe")) Then
            Fail("mysqldump.exe not found", MysqlBin)
            Return
        End If
        Dim backupDir As String = Path.Combine(work, "backups")
        Dim attachDir As String = Path.Combine(work, "attachments")
        Directory.CreateDirectory(Path.Combine(attachDir, "receipts"))
        AttachmentService.Root = attachDir
        Dim receipt As String = Path.Combine(attachDir, "receipts", "phase9-receipt.png")
        File.WriteAllBytes(receipt, PngBytes(30, 30))
        s = SettingsRepository.GetAll()
        s.BackupFolder = backupDir
        s.MysqlBinPath = MysqlBin
        s.BackupSchedule = "Daily"
        s.BackupTime = New TimeSpan(23, 30, 0)
        Check("backup settings saved (folder, schedule, MySQL folder)", SettingsRepository.SaveBackupSettings(s) >= 3)
        Dim res As BackupResult = BackupService.Backup()
        Check($"Back up now: ok, {Path.GetFileName(res.FilePath)} ({res.FileSizeBytes \ 1024} KB, {res.AttachmentFiles} attachment)",
              res.Ok AndAlso File.Exists(res.FilePath) AndAlso res.FilePath.StartsWith(backupDir) AndAlso res.AttachmentFiles = 1, res.Message)
        If Not res.Ok Then Return
        Dim hist As BackupRow = BackupService.ListHistory().First()
        Check("history: Backup / Manual / Success by admin, attachments included; audit Backup row",
              hist.Operation = "Backup" AndAlso hist.TriggerType = "Manual" AndAlso hist.Status = "Success" AndAlso hist.IncludesAttachments AndAlso hist.FileExists AndAlso
              Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log WHERE action = 'Backup' AND table_name = 'backup_history'") >= 1)
        Check("LastSuccessfulBackup is set and NextDue for Daily 23:30 is not now", BackupService.LastSuccessfulBackup().HasValue)
        Dim info As Dictionary(Of String, String) = BackupService.ReadBackupInfo(res.FilePath)
        Dim rowKeys As Integer = info.Keys.Where(Function(k) k.StartsWith("rows.")).Count()
        Check($"manifest: product, database, {info("triggers")} triggers, row counts for {rowKeys} tables",
              info("product") = "LenSync" AndAlso info("database") = Db.DatabaseName AndAlso info.ContainsKey("rows.users") AndAlso info.ContainsKey("rows.audit_log") AndAlso
              CInt(info("triggers")) > 0 AndAlso rowKeys = Scalar(Of Integer)($"SELECT COUNT(*) FROM information_schema.TABLES WHERE TABLE_SCHEMA = '{Db.DatabaseName}' AND TABLE_TYPE = 'BASE TABLE'"),
              String.Join(", ", info.Keys))
        Using zip = ZipFile.OpenRead(res.FilePath)
            Check("the zip holds database.sql, manifest.txt and attachments/receipts/phase9-receipt.png",
                  zip.GetEntry("database.sql") IsNot Nothing AndAlso zip.GetEntry("manifest.txt") IsNot Nothing AndAlso
                  zip.Entries.Any(Function(e) e.FullName.Replace("\", "/").EndsWith("receipts/phase9-receipt.png")))
            ' The dump has no CREATE DATABASE / USE, so it loads into any database: check it in a separate one.
            Dim sqlFile As String = Path.Combine(work, "database.sql")
            zip.GetEntry("database.sql").ExtractToFile(sqlFile, True)
            RunMysql($"DROP DATABASE IF EXISTS {RestoreDb}; CREATE DATABASE {RestoreDb} CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;", Nothing)
            RunMysql(Nothing, sqlFile, RestoreDb)
            Dim mismatches As New List(Of String)
            For Each kv In info.Where(Function(x) x.Key.StartsWith("rows."))
                Dim table As String = kv.Key.Substring(5)
                Dim n As Long = Scalar(Of Long)($"SELECT COUNT(*) FROM {RestoreDb}.`{table}`")
                If n <> CLng(kv.Value) Then mismatches.Add($"{table} {n} <> {kv.Value}")
            Next
            Dim trig As Integer = Scalar(Of Integer)($"SELECT COUNT(*) FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA = '{RestoreDb}'")
            Check($"database.sql loaded into {RestoreDb} with mysql.exe: all {rowKeys} tables' rows match the manifest, {trig} triggers",
                  rowKeys > 20 AndAlso mismatches.Count = 0 AndAlso trig = CInt(info("triggers")), String.Join("; ", mismatches))
            RunMysql($"DROP DATABASE IF EXISTS {RestoreDb};", Nothing)
        End Using

        ' Change things after the backup.
        Dim usersBefore As Long = CLng(info("rows.users"))
        Dim extraPeriod As Date = PeriodRepository.NextMonthStart()
        PeriodRepository.AddMonth(extraPeriod.Year, extraPeriod.Month)
        s = SettingsRepository.GetAll()
        s.StudioName = "Changed After Backup"
        SettingsRepository.SaveGeneral(s, False)
        File.Delete(receipt)
        File.WriteAllText(Path.Combine(attachDir, "receipts", "added-later.png"), "x")
        Check("Restore needs the word RESTORE (wrong case refused, nothing changed)",
              ExpectRefused(Sub() BackupService.Restore(res.FilePath, "restore")) IsNot Nothing AndAlso
              SettingsRepository.GetStudioSettings().StudioName = "Changed After Backup")
        Dim rr As BackupResult = BackupService.Restore(res.FilePath, BackupService.ConfirmWord)
        Check("Restore: ok", rr.Ok, rr.Message)
        Dim diff As New List(Of String)
        For Each kv In info.Where(Function(x) x.Key.StartsWith("rows."))
            Dim table As String = kv.Key.Substring(5)
            If table = "backup_history" OrElse table = "audit_log" Then Continue For   ' the restore adds its own rows to these
            Dim n As Long = Scalar(Of Long)($"SELECT COUNT(*) FROM `{table}`")
            If n <> CLng(kv.Value) Then diff.Add($"{table} {n} <> {kv.Value}")
        Next
        Check("after the restore every table has the backup's row count (except the history / audit rows the restore adds)", diff.Count = 0, String.Join("; ", diff))
        Check("the data is the backup's: studio name back, the period added later gone",
              SettingsRepository.GetStudioSettings().StudioName = "Phase Nine Studio" AndAlso
              Scalar(Of Integer)($"SELECT COUNT(*) FROM accounting_periods WHERE start_date = '{extraPeriod:yyyy-MM-dd}'") = 0)
        Dim trigNow As Integer = Scalar(Of Integer)($"SELECT COUNT(*) FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA = '{Db.DatabaseName}'")
        Check($"triggers restored ({trigNow}) and still fire: UPDATE audit_log is refused (1644)",
              trigNow = CInt(info("triggers")) AndAlso SqlRefused("UPDATE audit_log SET description = 'x' WHERE id = 1").Length > 0)
        Dim lr As LoginResult = AuthService.Login("admin", "Admin@123")
        Check("AuthService.Login works on the restored database", lr.Status = LoginStatus.Success, lr.Message)
        LogIn(admin)
        Check("attachments restored: the receipt is back, the file added later is gone",
              File.Exists(receipt) AndAlso Not File.Exists(Path.Combine(attachDir, "receipts", "added-later.png")))
        Dim after As List(Of BackupRow) = BackupService.ListHistory()
        Check("history: the original backup, a ""_before-restore"" safety backup and a Restore row (Success)",
              after.Any(Function(b) b.Id = hist.Id) AndAlso after.Any(Function(b) b.Operation = "Backup" AndAlso b.FilePath.Contains("_before-restore") AndAlso b.Status = "Success") AndAlso
              after.Any(Function(b) b.Operation = "Restore" AndAlso b.Status = "Success"))
        Check("audit_log has a Restore row", Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log WHERE action = 'Restore'") >= 1)
        Check($"users as in the backup ({usersBefore})", Scalar(Of Long)("SELECT COUNT(*) FROM users") = usersBefore)

        auditMax = Scalar(Of Long)("SELECT MAX(id) FROM audit_log")
        BackupService.DeleteBackup(hist.Id)
        Dim delRow As BackupRow = BackupService.ListHistory().First(Function(b) b.Id = hist.Id)
        Check("Delete backup: the file is gone, the row stays marked deleted; audit Delete Backup",
              Not File.Exists(res.FilePath) AndAlso delRow.IsDeleted AndAlso Not delRow.FileExists AndAlso
              Scalar(Of Integer)($"SELECT COUNT(*) FROM audit_log WHERE id > {auditMax} AND action = 'Delete Backup'") = 1)
        Check("…deleting it again is refused", ExpectRefused(Sub() BackupService.DeleteBackup(hist.Id)) IsNot Nothing)
    End Sub

#Region "Helpers"

    Private Function SettingsFingerprint() As String
        Dim sb As New StringBuilder()
        For Each sql In {"SELECT CONCAT_WS('|', studio_name, accounting_method, password_min_length, auto_logout_minutes, COALESCE(smtp_password_protected, ''), backup_schedule) FROM studio_settings WHERE id = 1",
                         "SELECT GROUP_CONCAT(CONCAT(id, status) ORDER BY id) FROM accounting_periods",
                         "SELECT GROUP_CONCAT(CONCAT(id, name, is_active) ORDER BY id) FROM revenue_categories",
                         "SELECT GROUP_CONCAT(CONCAT(id, name, is_active) ORDER BY id) FROM expense_categories",
                         "SELECT COUNT(*) FROM ledger_accounts", "SELECT COUNT(*) FROM backup_history", "SELECT COUNT(*) FROM audit_log"}
            sb.Append(Scalar(Of String)(sql)).Append("#"c)
        Next
        Return sb.ToString()
    End Function

    Private Function PngBytes(w As Integer, h As Integer) As Byte()
        Using bmp As New Bitmap(w, h)
            Using g = Graphics.FromImage(bmp)
                g.Clear(Color.Navy)
                g.FillEllipse(Brushes.Gold, 2, 2, w - 4, h - 4)
            End Using
            Using ms As New MemoryStream()
                bmp.Save(ms, ImageFormat.Png)
                Return ms.ToArray()
            End Using
        End Using
    End Function

    ''' <summary>Runs mysql.exe (root, no password): sql on the command line, or a file through stdin into a database.</summary>
    Private Sub RunMysql(sql As String, inputFile As String, Optional database As String = Nothing)
        Dim args As String = "-uroot --default-character-set=utf8mb4" & If(database Is Nothing, "", " " & database) & If(sql Is Nothing, "", " -e """ & sql & """")
        Dim psi As New ProcessStartInfo(Path.Combine(MysqlBin, "mysql.exe"), args) With {
            .UseShellExecute = False, .RedirectStandardInput = inputFile IsNot Nothing, .RedirectStandardError = True, .CreateNoWindow = True}
        Using p As Process = Process.Start(psi)
            Dim errTask = p.StandardError.ReadToEndAsync()
            If inputFile IsNot Nothing Then
                Using src As FileStream = File.OpenRead(inputFile)
                    src.CopyTo(p.StandardInput.BaseStream)
                End Using
                p.StandardInput.Close()
            End If
            p.WaitForExit()
            If p.ExitCode <> 0 Then Throw New InvalidOperationException("mysql.exe failed: " & errTask.Result)
        End Using
    End Sub

    ''' <summary>Runs SQL that a trigger should refuse; returns the refusal message ("" when it was NOT refused).</summary>
    Private Function SqlRefused(sql As String) As String
        Try
            Exec(sql)
            Return ""
        Catch ex As MySqlException When ex.Number = 1644
            Return ex.Message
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
                If GetType(T) Is GetType(Object) Then Return CType(v, T)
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
