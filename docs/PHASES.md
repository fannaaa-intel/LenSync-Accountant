# LenSync Accounting — Build Phases

Work one phase at a time. Each phase ends with something you can run and demo.
Tick `[x]` as items finish. Field lists and buttons for each screen are in `SPEC.md`.
Theme, window and layout rules are in `CLAUDE.md` › Theme and layout.

**Chosen design:** navy blue / white / gold theme, all main windows maximized,
login matching the other LenSync project, dashboard = **Option B, Bento Grid**.

---

## Phase 0 — Project setup
Goal: empty app opens and connects to MySQL.
- [ ] Install XAMPP, start Apache + MySQL, open phpMyAdmin
      _(XAMPP is installed and MySQL (MariaDB 10.4.32) answers on 3306; Apache/phpMyAdmin was
      not responding at http://localhost/phpmyadmin, so start Apache in XAMPP and tick this)_
- [x] Visual Studio 2022: new **Windows Forms App (.NET Framework)**, VB, framework 4.8,
      name `LenSyncAccounting`, location = this folder
      _(made from VS 2022's own VB "Windows Forms App (.NET Framework)" template; Option Strict On)_
- [x] Create folders: Forms/(Auth, Main, Revenue, Expenses, Reports, Users, Settings), Models, Data, Services, Helpers
      _(plus `Controls/` for the rounded controls and `Forms/Shared/` for base forms + frmMessage)_
- [x] NuGet: MySql.Data, BCrypt.Net-Next _(8.4.0 and 4.2.0, PackageReference)_
- [x] Connection string in App.config; `Data/Db.vb` with `GetConnection()` + `TestConnection()`
- [x] `Helpers/UiTheme.vb`: navy/white/gold color constants and fonts from CLAUDE.md
- [x] Reusable controls: `RoundedPanel`, `RoundedButton`, rounded TextBox wrapper (double-buffered)
- [x] Base form setup: main windows open Maximized and resize cleanly; dialogs FixedDialog, centered
      _(`frmBaseWindow`, `frmBaseDialog`, themed `frmMessage` instead of MessageBox)_
- [x] Init git, add .gitignore for VS (bin/, obj/, .vs/) _(branch `main`, nothing committed yet)_

## Phase 1 — Database
Goal: `database/schema.sql` + `seed.sql` create the whole DB in one run.
- [x] Users & security: `users`, `login_history`, `password_resets` (OTP), `user_sessions`
- [x] Settings: `studio_settings` (name, logo, address, currency, date/time format, SMTP,
      accounting method, fiscal year, auto-logout minutes, notification toggles), `accounting_periods`
- [x] Lookups: `services`, `packages`, `revenue_categories`, `expense_categories`, `payment_methods`, `suppliers`, `customers`
- [x] Staging (stand-ins for the other systems): `billing_payments`, `inventory_purchases`
- [x] Core: `revenue_transactions`, `expense_transactions` (source = Inventory / Operating,
      verified flag, duplicate flag, attachment path, soft delete)
- [x] `journal_entries` + `journal_entry_lines` (date, ref, description, account/category,
      debit, credit, status Draft/Posted, created_by, approved_by): adjustments and corrections
      go through these so the books always balance
      _(lines point at `ledger_accounts`, a small chart of accounts; every revenue/expense category
      maps to one account. Triggers: entries start as Draft, only balanced entries can be Posted,
      Posted entries are frozen (reverse them instead))_
- [x] `expense_adjustments`, `report_history`, `backup_history`, `audit_log`, `notifications`
      _(plus `document_sequences` for REV-/EXP-/JE- numbers, views `v_invoice_balances` (receivables)
      and `v_supplier_payables` (payables); triggers keep closed periods read-only, block hard
      deletes of financial records and make `audit_log` append-only)_
- [x] Seed: 1 admin (admin / change on first login), 2 staff, all categories from SPEC,
      ~3 months of sample billing + inventory data so charts have something to show
      _(dates are relative to the day it runs; rows older than 2 days are already imported,
      the last 2 days wait in staging for Refresh; imports and operating expenses older than
      21 days or 3–6 days old are verified, the ones in between wait for Verify (so "This month"
      has verified totals even early in the month); oldest month is a Closed period;
      JE-000001 Posted, JE-000002 Draft; one flagged duplicate payment and purchase)_
- [x] Run both scripts in phpMyAdmin with no errors
      _(run with XAMPP's `mysql.exe` (same server), twice, no errors; rule-breaking tests all
      rejected. phpMyAdmin itself not tried: Apache wasn't running)_

## Phase 2 — Authentication
Goal: log in, sign up, reset password.
- [x] Open the other LenSync project's login form (path from the user, read only) and match its
      layout, control order, sizes and wording; navy/white/gold colors; report differences
      _(reference: `LenSync\src\LenSync\Forms\LoginForm.vb`, the billing app. Kept: 44% brand panel
      (lens rings, viewfinder, motto + date, lens mark, LENSYNC wordmark, studio name/address),
      360 px form, "LOG IN / Welcome back", Username, Password + Caps Lock hint, 42 px fields,
      notice, 44 px Log in, Forgot password?, Enter-moves-to-password, shake on error.
      Differences: right side is navy with a white rounded card (CLAUDE.md), extra Show password /
      Remember me / Clear / Sign up (spec), accounting motto + tagline, studio logo, lock lasts until
      unlocked (not 5 min), forgot password takes username OR email)_
      _(2026-12-04: redesigned at the user's request for a more modern look, so it no longer
      mirrors the reference form. Split screen: 46% navy gradient brand panel (glows, dot grid,
      lens rings, logo lockup + date, "Every peso, in sharp focus." headline, three feature rows,
      frosted studio card, staggered fade-in) and a white right pane with the form: 380 px column,
      fields with icons + focus halo + soft fill, eye button for show/hide (Alt+F8) instead of the
      checkbox, Remember me `ToggleSwitch`, Forgot password link, Log in + Clear side by side,
      "New to LenSync? Create an account")_
- [x] Login window maximized: split screen (navy brand panel + white form pane), form stays centered on resize
- [x] frmLogin: username, password, show/hide, remember me (saves username only), clear,
      error message, blocks Inactive/Pending/Suspended, locks after 5 failed tries
      _(limit from `studio_settings.max_failed_logins`; a locked account stays locked until an admin
      unlocks it (Phase 8) or the user resets the password by emailed code, which also unlocks it.
      "N tries left" shows on the last 2 tries. Accounts with `must_change_password` (seeded admin)
      must set a new password (frmChangePassword) before the main window opens; backing out logs out)_
- [x] frmSignUp: full name, username (unique), email, password + confirm, strength meter,
      terms checkbox → account saved as **Pending** until admin approves
      _(role Staff; audit_log "Sign Up" row and an admin notification "New account waiting for approval")_
- [x] frmForgotPassword: 3 steps (Account → Verify → Reset), 6-digit OTP by email, resend, 10-min expiry
      _(code BCrypt-hashed in `password_resets`, newest code only, 5 wrong tries, resend after 60 s,
      single use, countdown on screen; expiry from `studio_settings.otp_expiry_minutes`)_
- [x] EmailService (SMTP, Gmail app password from settings)
      _(Phase 2: from `smtp.secret.config` (git-ignored; App.config `<appSettings file=...>`;
      `smtp.secret.config.example` committed), TLS on 587. Empty SmtpPassword = DEV MODE: code shown in
      a message box + logged, and a warning banner on the login screen)_
- [x] `Session` holds current user + role; record login/logout in `login_history`
      _(plus `user_sessions` rows: Logout / App Closed; failed, locked and blocked attempts logged too)_
- [x] Studio name/logo on login screen read from `studio_settings`

## Phase 3 — Main shell + Dashboard (Option B: Bento Grid)
Goal: role-based navigation and the home screen.
- [x] frmMain maximized: slim **88 px navy icon sidebar** (icon + small label under each;
      active item = gold rounded background, navy text) + content panel that loads UserControls
      _(frmMain built in code, no Designer file. Screens not built yet open `ucPlaceholder`, which
      names the phase that builds them and where they were opened from)_
- [x] Sidebar by role. Admin: Dashboard, Income, Expenses, Reports, Users, Settings, Logout.
      Staff: Dashboard, Income, Expenses, My Account, Logout
      _(rules in `Forms/Main/AppScreens.vb`. `frmMain.Navigate` and `ucPlaceholder` re-check
      `Session.IsAdmin`; a refused screen shows a warning, is logged, and the Dashboard stays.
      Logout runs off the UI thread, writes `login_history` / `user_sessions`, returns to login)_
- [x] Top of dashboard: dark-gold label "LENSYNC · <studio name>", greeting
      "Good morning/afternoon/evening, <first name>", **period switch Today / Week / Month / Year**
      (active = navy) that reloads every tile, search box
      _(periods are calendar-to-date: weeks start Monday, Year = fiscal year from settings. The
      comparison period has the same number of days, starting at the previous period's start.
      Loads run on a worker thread; a newer load discards older results. F5 reloads,
      Ctrl+F focuses search, Enter searches (no. / customer / supplier), Esc clears)_
- [x] 4-column TableLayoutPanel of rounded white tiles, 16 px gaps:
  - [x] Rows 1–2: big **navy Net Income tile** (2 cols × 2 rows): gold label, large white amount,
        % change vs previous period, gold area sparkline, Revenue / Expenses / Profit margin,
        gold margin progress bar
        _(sparkline: Today = last 14 days, Week = 12 weeks, Month = 12 months, Year = 5 fiscal years)_
  - [x] Beside it 4 small tiles: Total Revenue, Total Expenses, Receivables (light gold tile),
        Payables, each with % change or count
        _(Receivables / Payables from `v_invoice_balances` / `v_supplier_payables`, all open items)_
  - [x] Row 3: **Income vs Expenses trend** (3 cols, Chart control SplineArea, navy revenue,
        gold expenses, last 6 months) + **Top services** ranking bars
  - [x] Row 4: **Recent transactions** (2 cols: icon, name, ref · customer · date, signed amount
        green/red), **Needs attention** (balances due, unpaid supplier bills, imports to verify,
        journal entries awaiting posting; each opens the right screen), **Quick actions**
        (Add operating expense, Refresh from Billing, Generate report = admin only)
        _(Recent transactions follow the selected period. Needs attention shows ALL open items, not
        only the selected period, and adds "Likely duplicates". Journal entries row is admin only)_
- [x] Every number comes from the database for the selected period
      _(`Data/ReportRules.vb` is the one definition shared with Financial Reports (Phase 7 must reuse it):
      verified, non-deleted, non-duplicate transactions + POSTED journal entry lines. Cash basis:
      revenue = amount_paid on payment_date, expenses = amount_paid on expense_date (expenses have no
      separate payment date). Accrual: invoice_total on invoice_date, total_amount on expense_date.
      Unverified items appear only as counts in Needs attention. Totals checked against independent SQL)_
- [x] Auto-logout after inactivity
      _(`Helpers/IdleWatcher.vb`, minutes from `studio_settings.auto_logout_minutes`; the login screen
      then says why the user was logged out)_
- [x] Layout checked as Admin and Staff at 1366×768 and 1920×1080
      _(below ~740 px of grid height the page scrolls vertically instead of squashing tiles, so
      at 1366×768 the bottom row is reached by scrolling)_

## Phase 4 — Income (Revenue) Monitoring
- [x] IntegrationService: import from Billing (staging table) on Refresh, skip already-imported
      _(match on source_system + source_ref, backed by a unique key; rows in a closed period are
      skipped; missing customers are created. Same invoice + amount + payment date as an earlier row
      with another ref = flagged "likely duplicate". New rows start unverified. One Import audit row
      per record + one summary row per Refresh. Runs on a worker thread; a 2nd Refresh imports 0)_
- [x] Grid: Transaction ID, Invoice No., Customer, Service/Package, Payment Date, Method, Total, Paid, Balance, Status
      _(plus a Review column: Unverified / Verified / Likely duplicate / Resolved; unverified rows
      gold, duplicates red-tinted. `Controls/ThemedGrid.vb`; column minimums fit 1366 × 768 without
      a horizontal scroll bar, extra width at 1920 goes to Customer and Service. Newest 2,000 rows)_
- [x] Summary cards: Total Revenue, Payments Received, Outstanding, Transactions, Average per Transaction
      _(Total Revenue uses `ReportRules` (same number as the dashboard: verified + posted journal
      lines, cash/accrual from settings). Outstanding = all open invoices, any date (= dashboard
      Receivables). Each card says what it counts, e.g. "Verified only · 27 not verified yet")_
- [x] Daily / Weekly / Monthly / Annual totals
      _(`Controls/PeriodTotalsStrip.vb`: today, this week, this month, this fiscal year, always to
      date and independent of the filters; the one matching the date filter is underlined)_
- [x] Search (customer, invoice) + filters (date, service, status, method)
      _(search also covers transaction no. and reference no.; % and _ are literal. Dates: Today /
      This week / This month / This year (fiscal) / Last 30 days / All dates / Custom with
      `RoundedDatePicker`. Plus a Review filter. Clear resets all. F5 reload, Ctrl+F search, Enter)_
- [x] View details, view invoice, verify, flag duplicates, history
      _(`frmRevenueDetails` with Details | Invoice | History tabs; Invoice lists every row of the
      invoice with its source ref. Verify (multi-select), Flag / Unflag (Admin + Staff, audited).
      **Resolve** a duplicate = soft delete with a reason, admin only (button hidden for Staff and
      re-checked in `RevenueRepository`). Closed-period rows are refused with a friendly message
      before the database trigger (error 1644) would refuse them)_
- [x] Revenue by service / package / method / customer
      _(Breakdowns view: 4 ranking tiles, verified income for the date filter, "Top N of M" when a
      tile can't show every bar; service totals add up to the transaction revenue)_
- [x] Opened from the dashboard with context (Revenue tile period, Imports to verify, Likely
      duplicates, Balances due / Receivables, Refresh from Billing quick action): `NavContexts`
- [x] Tests: `tools/tests/run.ps1`, 50 checks, all passing. Screenshots: `tools/render/run.ps1`.
      Checklist and manual UI checks in `docs/TESTS_PHASE4.md`
- Export / Print buttons are present and say Phase 6 builds them.
- _2026-12-04: Income and Expense screens redesigned at the user's request (less crowded). Header:
  one primary action, Export menu (Export, Print), Close as an ✕ icon. Summary: one `StatBand` card
  with every spec figure (Expenses: Transactions + Average share a segment) and the period totals as
  a compact list beside it (`PeriodTotalsStrip`, now titled per screen). Records card: tabs (Income:
  payment status; Expenses: source) with Details / Verify / More; one `FilterBar` (search, dates,
  filters; From / To only while Custom; filters in use drawn bold navy); 38 px grid rows. Less used
  row actions moved to the More menu, also on right-click / Shift+F10 (`ThemedMenu`). Tests now
  check `mnuResolve` instead of `btnResolve`. `tools/render` gained an `expenses` target._

## Phase 5 — Expense Monitoring
- [x] Import from Inventory (staging table) on Refresh
      _(`IntegrationService.RefreshFromInventory`: match on source + source_ref, closed-period rows
      skipped, unknown suppliers created, unknown category names go to a fallback category. Same
      supplier + amount + date as an earlier purchase = flagged "likely duplicate". New rows start
      unverified; one Import audit row per record + one summary row. A 2nd Refresh imports 0)_
- [x] Grid + tabs: All / Inventory / Operating
      _(Transaction ID, Source, Reference, Supplier / Payee, Description, Category, Date, Total,
      Method, Status, Review; unverified rows gold, duplicates red-tinted; newest 2,000 rows)_
- [x] frmAddOperatingExpense (all fields in SPEC, receipt attachment copied to an app folder)
      _(EXP- number from `document_sequences`, shown as a preview. Receipt: JPG / PNG / PDF up to
      10 MB, file signature checked, COPIED to `%ProgramData%\LenSync\Attachments\receipts\yyyy-MM\`
      (or appSettings `AttachmentsFolder`); only the relative path is stored. Same dialog edits.
      New operating expenses start unverified, like imports)_
- [x] View, Edit, Delete (admin only, soft delete), Verify
      _(`frmExpenseDetails`: Details | Purchase record (imported) or Receipt (operating) | Adjustments | History. Edit = admin,
      unverified operating expenses only (imported or verified rows go through Adjust); "Nothing was
      changed" when nothing changed; old → new values in audit_log; an edit with a new receipt keeps
      the old file. Delete = admin, soft delete with a reason, only rows not in the books and never
      adjusted. Verify / Flag / Unflag = Admin + Staff. Closed-period rows refused with a friendly
      message before the trigger)_
- [x] Expense Adjustment creates a **journal entry** (Draft → admin Posts it); only Posted entries
      affect reports; audit trail on every step
      _(`frmExpenseAdjustment`, admin only, verified rows only: Category / Amount / Category and
      amount, entry date, reason, live preview of the balanced lines. Creates a Draft JE + an
      `expense_adjustments` row; the expense row never changes. One draft at a time per expense.
      Audit: Adjust, Add (JE), Post, Reverse, Void, on both the expense and the entry)_
- [x] Journal Entries list (admin): view, post, reverse a posted entry (no editing posted entries)
      _(`ucJournalEntries`, no sidebar item: opened from Expenses (Journal Entries button, admin)
      or the dashboard's "journal entries to post"; Expenses stays lit. Tabs All / Draft / Posted /
      Void, search, dates, lines of the selected entry with debit / credit totals. Post (balanced
      drafts), Reverse (new posted Reversal entry dated today, debits and credits swapped; once only;
      a reversal can't be reversed), **Void** for drafts that shouldn't count (kept with the reason).
      Posted entries are frozen by the trigger (error 1644); closed periods refused with a friendly
      message)_
- [x] Summary cards + period totals + highest category
      _(`StatBand`: Total Expenses (same `ReportRules` number as the dashboard, incl. posted
      adjustments), Paid, Partially Paid, Payables (all open bills = dashboard Payables, click to
      list them), Transactions + average, Top Category; Daily / Weekly / Monthly / Annual list beside it)_
- [x] Search + filters
      _(supplier, transaction ID, reference, item; dates as on Income; category, method, payment
      status, review. % and _ are literal)_
- [x] Tests: `tools/tests/run.ps1` runs Phase 4 (50 checks) and Phase 5 (76 checks), each on a
      freshly reset test database, all passing. Screenshots: `tools/render/run.ps1` (Expenses tabs,
      Journal Entries, the three dialogs, admin and staff, 1366 × 697 and 1920 × 1001).
      Checklist in `docs/TESTS_PHASE5.md`
- _2026-12-07: Filters on Income and Expenses redesigned at the user's request. The bar is now
  search | dates | **Filters** (`Controls/FacetFilters.vb`): one button with a gold count badge that
  opens a panel of chip choices (Income: service, payment method, review; Expenses: category,
  payment method, payment status, review), with Reset all / Done. Filters in use show as removable
  chips under the bar ("Category: Rent ✕", Clear filters). The panel fits the screen and scrolls when
  it must. Dashboard links still set the same filters (shown as chips)._

## Phase 6 — Exports & printing (shared)
- [x] NuGet: ClosedXML, PDFsharp-MigraDoc
      _(ClosedXML 0.105.1, PDFsharp-MigraDoc 6.2.4, both their netstandard2.0 build on .NET 4.8;
      `SegoeFontResolver` in `Services/PdfExport.vb` loads Segoe UI from the Windows Fonts folder so ₱ renders)_
- [x] ExportService: any DataGridView → Excel / PDF with studio header
      _(`Services/ExportService.vb`: `FromGrid` or `FromDataTable` + column list → `ExportTable`
      (`Models/ExportModels.vb`) → Excel / PDF. Every file has the studio header from `studio_settings`,
      title, period / tab / filters / search / sort, "Generated by … on …", totals row, footer
      "LenSync — Accounting Management System" and "Page X of Y". Excel: real numbers in ₱#,##0.00,
      real dates, bold frozen header, autofit, sheet = screen name. PDF: landscape when wide, header row
      repeated, wrapping, unverified / flagged rows marked as on screen. Written to a temp file, then
      copied over the target; friendly errors for a file open in Excel or a folder that can't be written.
      One `audit_log` row per export / print. Phase 7 reports and the Phase 9 audit trail reuse it)_
- [x] Print via PrintDocument
      _(`Services/ExportPrintDocument.vb` → PrintPreviewDialog, landscape, header row repeated; the
      preview's Print button opens PrintDialog, and only a real print run is audited)_
- [x] Wire Export/Print buttons on Revenue + Expense screens
      _(Export menu: Export to Excel…, Export to PDF…, Print… on Income (records or Breakdowns),
      Expenses (All / Operating / Inventory tab) and Journal Entries (admin only: button hidden for
      Staff and the table is `RequiresAdmin`, refused again in `ExportService`). Save dialog with a
      default name like `Income_2026-12-01_to_2026-12-07.xlsx`, busy card while exporting off the UI
      thread, then Open file / Open folder / Close)_
- [x] Tests: `tools/tests/run.ps1` runs Phase 4 (50), Phase 5 (76) and Phase 6 (44 checks), all
      passing; sample files go to `tools/samples/` (not committed). Screenshots of the Export menu on
      each screen: `tools/render/run.ps1`. Checklist in `docs/TESTS_PHASE6.md`

## Phase 7 — Financial Reports (Admin only)
Rules first: `docs/REPORT_RULES.md` (what counts, cash basis, classification, layout, periods,
history, audit). If code and that file disagree, the code is wrong.
- [x] Filters: report type (Income Statement), period (daily/monthly/quarterly/annual), start/end date
      _(`Forms/Reports/ucFinancialReports.vb`: Report Type, Period (Daily / Monthly / Quarterly /
      Annual / Custom), Start / End, Basis. Quarters and years follow the studio's fiscal year
      (`Helpers/ReportPeriods.vb`); changing End switches to Custom; End before Start is refused.
      **Cash basis only**: Accrual is greyed out with `FinancialService.AccrualUnavailableNote`
      (REPORT_RULES §3); `SegmentedSwitch.SetItemEnabled` / `DisabledClicked` added for it)_
- [x] Generate: Revenue → Cost of Services → Gross Profit → Operating Expenses → Total → Net Income/Loss
      _(`Services/FinancialService.vb` over the facts in `Data/ReportRules.vb`, the one calculation the
      dashboard also uses. Generate runs off the UI thread (Ctrl+G); F5 does nothing because each
      Generate saves a report. Sections come from each category's ledger account type, never names.
      Revenue categories have service sub-lines; % of revenue on every line; Net Loss and any negative
      line or % in red parentheses. Every line double-clicks to `frmReportLineDetails`: the
      transactions and journal lines behind it, adding up to the line, Open record → the Income /
      Expense details, journal rows list their entry's lines. The report card grows to show every
      line and the page scrolls)_
- [x] Only verified, non-deleted transactions and **posted** journal entries count
      _(unverified, likely duplicates, soft-deleted, Draft and Void are left out. What is left out but
      dated in the period is counted in a warning bar ("3 items in this period are not included
      (…)") with **Show items** listing them. A closed-period badge names any Closed accounting
      period in the range)_
- [x] Preview, Print, Export PDF/Excel, Clear, Back
      _(Phase 6 export pipeline with new statement features: section / subtotal / grand-total rows,
      indents, Percent columns (Excel `0.0%`), `NegativeInParens` (Excel
      `₱#,##0.00;[Red](₱#,##0.00)` and `0.0%;[Red](0.0%)`), portrait. Print goes straight to the
      printer dialog; Preview opens the print preview. Export / Print are audited on the report's
      `report_history` id)_
- [x] Save each generated report to `report_history`; View Report History
      _(migration `database/migrations/2026-12-07/001_report_history_snapshot.sql` (also in schema.sql; the RPT
      sequence is in seed.sql), applied to `lensync_accounting_db`. Each Generate saves RPT-000001…
      with the totals, excluded counts, closed periods and a JSON snapshot of every line and fact;
      triggers refuse UPDATE / DELETE. `frmReportHistory`: search by number, period, user, month or
      date; Open shows the report **exactly as saved** (drill-downs from the snapshot) with a banner
      and **Regenerate with current data**, which saves a new report linked by `regenerated_from_id`)_
- [x] Admin only, checked twice: Reports button hidden for Staff, `frmMain` refuses the screen,
      `ucFinancialReports` re-checks `Session.IsAdmin`, and `FinancialService` refuses statement,
      drill-down and history calls for non-admins. Dashboard quick action "Generate report" opens it
      (`NavContexts.GenerateReport`)
- [x] Tests: `tools/tests/Phase7Tests.vb` (105 checks: independent SQL totals, arithmetic to the
      centavo, dashboard = report, drill-downs add up, snapshot + audit, drafts / void / unverified /
      deleted have no effect, post and reverse an adjustment, saved reports unchanged, cash only,
      closed badge, screen, Excel / PDF, Staff refused); Phase 4–6 still pass. Screenshots:
      `tools/render/run.ps1` `reports…` jobs. Checklist in `docs/TESTS_PHASE7.md`.
      Known gaps for the Accounting goals check: expenses have no payment date (REPORT_RULES §3);
      Equipment is expensed, not depreciated (§4)

## Phase 7.5 — Bill payments + depreciation
The two ADD NOW gaps from the Accounting goals check (`docs/ACCOUNTING_GAPS.md`). Schema changes go in
`database/migrations/` **and** schema.sql + seed.sql. Rules in `docs/REPORT_RULES.md`.

**A. Payments against bills**
- [x] `expense_payments` table: expense, payment date, amount, method, reference, recorded_by,
      verified flag / by / at, voided flag / by / at / reason. Several partial payments per bill
- [x] Payment status (Unpaid / Partially Paid / Paid) and balance computed from payments, not typed;
      `v_supplier_payables` uses them
- [x] Payment info from `inventory_purchases` imported through IntegrationService (same skip / flag
      rules) if the feed carries it; otherwise payments are recorded in LenSync (say which)
      → Inventory's `amount_paid` is imported as the bill's first payment (dated the purchase date, same
      `source_ref`); every later payment is recorded in LenSync
- [x] Expenses screen: **Record payment** on a bill (date, amount ≤ balance, method, reference),
      **Payments** tab in expense details, **Void payment** (admin, reason, never deleted). Staff can
      record; only verified, non-voided payments count; closed periods refused; audit on every step
- [x] Rules: cash basis counts expenses by verified payment date and amount; accrual by incurred date.
      REPORT_RULES.md + FinancialService updated; dashboard and report still agree
- [x] Seed: a partial payment on the Electric cooperative bill and one fully paid bill

**B. Equipment as a depreciated asset**
- [x] Fixed assets register: name, category, purchase date, cost, salvage value, useful life (months),
      depreciation start, linked expense, status (Active / Disposed), accumulated depreciation, book value
- [x] Capitalisation threshold in `studio_settings` (default ₱10,000). Equipment expenses at or above it
      are capitalised with **Capitalise** on the expense (creates the asset). A capitalised expense is
      out of the P&L (asset ledger account) but its payments still reduce payables
- [x] Straight-line monthly depreciation: admin **Post depreciation for &lt;month&gt;** creates one Draft JE
      (Dr Depreciation Expense, Cr Accumulated Depreciation) posted through the normal journal flow.
      One run per month (DB-enforced), catch-up for missed months, closed periods refused, never past
      cost − salvage. Dispose stops future depreciation (no gain / loss yet: LATER gap)
- [x] Depreciation Expense under Operating Expenses, on both bases (REPORT_RULES.md)
- [x] Fixed Assets screen (admin only, opened from Expenses like Journal Entries): list, details,
      depreciation schedule, export / print via ExportService
- [x] Seed: one camera capitalised a few months ago, depreciation posted up to last month

**C. Small items**
- [x] An adjustment's default date = the expense's date if that period is open, otherwise today
      (the admin can change it)
- [x] Dashboard Needs attention: "Depreciation not posted for &lt;last month&gt;" (admin); the unpaid-bills
      row uses real payment balances

**Finish**
- [x] Tests: `tools/tests/Phase75Tests.vb`; ALL suites re-run (GoalsTests included), changed expected
      values explained in `docs/TESTS_PHASE75.md`
- [x] ACCOUNTING_GAPS.md (both gaps done) and ACCOUNTING_GOALS.md updated
- [x] New screens and dialogs rendered as Admin and Staff at 1366×768 and 1920×1080; build clean
      (`tools/render/run.ps1`: assets, payment, capitalise, depreciation, asset, dispose, expdetails:Payments jobs)

## Phase 8 — User Management (Admin only) + My Account (Staff)
- [x] User list + counts (Total / Active / Pending), search, filter by role/status
      _(`Forms/Users/ucUserManagement.vb`, tab "Registered users": KPI tiles Total / Active / Pending approval /
      Locked (Pending and Locked are clickable filters); search by name, username, email or USR-id; role filter;
      status filter Active / Pending / Inactive / Suspended / Locked / Deleted. Data from
      `Data/UserManagementRepository.vb`, which re-checks `Session.IsAdmin` on every call AND that the acting
      account is still an active administrator in the database)_
- [x] Add / Edit / View / Delete user
      **Note:** "Delete user" = deactivate / soft delete (`status = 'Inactive'` and/or `is_deleted = 1`
      with `deleted_by` / `deleted_at`), **never** a hard `DELETE`: `audit_log`, `login_history`,
      `user_sessions`, `password_resets` and every transaction reference `users.id`.
      _(`frmUserEditor` (card dialog, mockup fields) for Add / Edit / View; Add sets a generated temporary
      password (can be replaced) with `must_change_password = 1`, shown once and copied to the clipboard.
      Delete = `is_deleted = 1`, `deleted_by`, `deleted_at`, status Inactive, open sessions ended; username and
      email stay taken. Migration 003: `trg_users_bd` refuses a hard DELETE, `trg_users_bu` refuses un-deleting)_
- [x] Approve, Activate, Deactivate, Suspend, Unlock, Reset Password
      _(Approve = Pending accounts from Sign up; Phase 2 already adds a notification for each one.
      Unlock clears `is_locked`, `locked_at`, `failed_login_attempts`. An admin reset should set a
      temporary password with `must_change_password = 1`; the login already enforces it)_
      _(Done: Approve also marks the sign-up notification read. Deactivate / Suspend (reason required) / Reset
      password end the user's open sessions. Reset (`frmResetUserPassword`) also unlocks. **Last administrator:**
      the admin can't deactivate, suspend, demote, delete or reset their own account, and nothing may leave the
      studio without an active administrator: app check + `trg_users_bu` (migration 003))_
- [x] Login & security: last login, history, failed attempts, locked accounts, active sessions, end session
      _(tab "Login & security": open sessions with End session; login history by text, event and dates;
      emailed reset-code requests (never the code). Last login, failed tries and locks are columns in the Users
      list. **End session works across PCs:** frmMain checks its session every 30 s
      (`SecurityRepository.CheckSession`, also stamps last activity) and logs out with a message when the session
      was ended or the account was deactivated / suspended / deleted / given another role)_
- [x] Activity log viewer (search by user, activity, date)
      _(tab "Activity log": user, activity, date range and text over audit_log, newest 2,000; the selected row's
      old → new values field by field. Export to Excel / PDF and Print (also users list and login history)
      through ExportService + ExportUi with `RequiresAdmin` and `SourceTable` set; each export is audited)_
- [x] My Account: staff edits own profile and changes own password
      _(`ucMyAccount` via `Services/AccountService.vb`: full name, email, contact (username / role read-only);
      change password needs the current one, the sign-up password rules, confirmation, differs from the current;
      BCrypt. Staff: sidebar; Admin: Settings › My Account (Phase 9). Tests: `tools/tests/Phase8Tests.vb`,
      evidence in `docs/TESTS_PHASE8.md`)_

## Phase 9 — Settings (Admin only)
Built 2026-12-08: `Forms/Settings/ucSettings` (left section list + one panel per section, created on first use),
`SettingsRepository` / `PeriodRepository` / `CategoryRepository` / `BackupService`, migration
`004_settings_periods_backup.sql`. Every repository call re-checks `Session.IsAdmin` and the user's role in the
database; every save is one transaction with one `audit_log` row holding only the changed fields.
Tests: `tools/tests/Phase9Tests.vb` (77 checks), evidence in `docs/TESTS_PHASE9.md`.
- [x] General: studio name, address, contact, logo, date/time format
      _(also owner, description, TIN; logo PNG/JPG ≤ 1 MB checked by its bytes; the date/time format is applied
      at once by frmMain (Formatters.ApplyStudioFormats) and used by reports and exports; studio logo badge in
      the sidebar)_
- [x] Accounting: cash/accrual, fiscal year, revenue & expense categories, tax, close period
      (plus the capitalisation threshold and which expense categories can be capitalised, Phase 7.5)
      **Decided (2026-12-08): re-opening a closed period** = administrator only, with a required reason
      and an `audit_log` row. The database refuses a reopen without `reopened_by` / `reopened_at` /
      `reopen_reason`, and refuses reopening a period while any later period is still Closed
      (reopen the latest first).
      _(new categories get their own ledger account (next free code in 4xxx/5xxx/6xxx); at least one active
      revenue category and expense categories covering Operating and Inventory are kept; Accrual is stored as
      the requested method, reports still compute on Cash (REPORT_RULES))_
- [x] User & Access: password rules, auto-logout minutes
- [x] Notifications: toggles for each alert type
      **Decided (2026-12-08): no low-cash toggle.** `notify_low_cash` / `low_cash_threshold` are dropped
      from the screen: LenSync has no cash balance (gap marked LATER in ACCOUNTING_GAPS.md: needs cash
      accounts + opening balances)
- [x] Email (SMTP): **move the SMTP settings here** (host, port, TLS, user, from name/email, app
      password stored encrypted in `studio_settings.smtp_password_protected` via DPAPI) with a
      "Send test email" button. `EmailService` then reads `studio_settings` first and keeps
      `smtp.secret.config` only as a fallback; DEV MODE stays when no password is set anywhere.
- [x] Backup & Restore: mysqldump/mysql from XAMPP path, schedule, history, last backup
      **Note:** back up with `mysqldump --routines --triggers` (plus `--single-transaction`) or the
      schema's triggers (closed periods, posted journals, append-only audit log) are lost.
      Restore must be **tested**: restore a backup into a fresh database and check row counts,
      triggers and a login before ticking this.
      Backups must also include the attachments folder (`%ProgramData%\LenSync\Attachments` or the
      `AttachmentsFolder` setting), and restore must put it back.
      _(done: one zip = database.sql + attachments/ + manifest.txt; restore takes a safety backup first, checks
      row counts and triggers against the manifest, rolls back on failure, then logs everyone out. Tested:
      Phase 9 §9 loads the dump into a fresh database (`lensync_accounting_restore_test`) and restores over
      the test database: row counts, 33 triggers (and one firing), a login and the attachments all checked.
      Scheduled backups run from frmMain every minute when due (Daily / Weekly / Monthly at a time))_
- [x] Audit Trail viewer + export
      _(`ucUserManagement` in audit mode inside Settings: Activity log + Login history tabs, admin-only export)_
- [x] System Information: LenSync version, DB status, last backup, About, Help

## Accounting goals check (run after Phase 7, again in Phase 10)
Purpose: prove the system actually does the accounting job, not just shows screens.
Reference: the accounting module of the user's **POS Paint Store** project (path from the user;
read only). Compare it with LenSync and list anything it does that LenSync is missing.
- [x] Every peso of income is traceable: Billing payment → revenue transaction → report line
      _(first pass 2026-12-07: evidence in `docs/ACCOUNTING_GOALS.md`; checks in `tools/tests/GoalsTests.vb`,
      28 checks, run by `tools/tests/run.ps1` with the Phase 4–7 suites)_
- [x] Every peso of expense is traceable: Inventory purchase or operating expense → report line
- [x] Receivables = billed − paid per customer; Payables = owed − paid per supplier; both match the dashboard
- [x] Income Statement is correct: Revenue − Cost of Services = Gross Profit;
      Gross Profit − Operating Expenses = Net Income/Loss (check by hand with seed data)
- [x] Corrections never overwrite history: adjustments are journal entries, posted entries are
      reversed instead of edited, deletes are soft, everything is in the audit log
- [x] Only verified / posted records reach reports; unverified imports are flagged on the dashboard
- [x] Closed accounting periods cannot be changed by anyone
      _(Phase 9: re-opening is admin-only, with a reason, latest first, audited; the database refuses anything
      else (trg_periods_bu / _bd / _bi, Phase 9 §7))_
- [x] No duplicate imports; duplicates are flagged
- [x] Staff can record but cannot see Financial Reports, Users or Settings
      _(first pass: recording and the refusal PASS (Reports: Phase 7 §14; Users / Settings / Journal: GoalsTests §5).
      Phase 8: re-checked with the real User Management screen and its repository (GoalsTests §5, Phase 8 §1).
      Phase 9: the real Settings screen and all 23 of its calls refuse staff (GoalsTests §5, Phase 9 §1))_
- [x] Data can be backed up, restored and exported (Excel/PDF)
      _(first pass: export PASS (Phase 6, Phase 7 §13). Phase 9 §9: backup and a tested restore)_
- [x] Gap list from the POS Paint Store comparison written to `docs/ACCOUNTING_GAPS.md`,
      each gap marked: add now / later / not needed for a photo studio
      _(ADD NOW: payments against bills (supplier payment with its own date) and equipment as a
      depreciated asset. Plan them as a phase before Phase 10)_

## Phase 10 — Testing & finishing
Evidence: `docs/TESTS_PHASE10.md`; checks in `tools/tests/Phase10Tests.vb` (run by `tools/tests/run.ps1`).
- [x] Test every screen as Admin and as Staff (staff must not reach admin screens)
      _(Phase10Tests §1: role matrix over every AppScreen for admin / staff / nobody; the sidebar per role;
      frmMain.Navigate refuses the 5 admin screens for staff with the themed message; each admin screen re-checks;
      46 admin-only repository / service calls refuse staff with nothing changed. Staff screens rendered at 1366
      and 1920, including the refusals)_
- [x] Check report totals against hand-computed sample data
      _(seed loaded with the clock pinned to 2026-12-08 for this suite; hand calculation in TESTS_PHASE10.md §2:
      Income Statement November 2026 line by line, receivables / payables per customer / supplier, dashboard tiles;
      Phase10Tests §2 asserts the same numbers)_
- [x] Input validation + friendly error messages everywhere; no crashes on DB offline
      _(Phase10Tests §4 points the connection at a dead port: login, 17 screens as admin and 4 as staff, the shell's
      navigation, and 11 saves made after the database went away all show "Cannot reach the MySQL server…" in a
      themed notice / frmMessage; no unhandled exception, no MessageBox. Fixed: My Account inside Settings showed
      no load error (no header there); it now shows it in the profile card. Offline screenshots: offline_*)_
- [x] Fresh-install test: new studio name/logo, everything still works
      _(user's decision 2026-12-08: a new install keeps the sample data from seed.sql to try the system on; no empty
      seed. Phase10Tests §3: logins, categories, periods, staging rows and ~3 months of data present; a new name and
      logo saved in Settings > General reach the login screen, the main window, the screens' headers, the Income
      Statement, its Excel / PDF exports and the printout. fresh_* screenshots. Seeded logins and sample data are
      documented in TESTS_PHASE10.md and USER_MANUAL.md)_
- [x] Remove every "Skylar" (search whole solution)
      _(whole repo searched case-insensitively (code, SQL, docs, resources, designer files, file names) and every
      text column of the dev database: none left except CLAUDE.md's rule and SPEC.md's note about the typo)_
- [x] Re-run the Accounting goals check above; every item ticked
      _(Phase 10 re-run 2026-12-08, docs/ACCOUNTING_GOALS.md; all 11 goals PASS)_
- [x] All main windows maximized and usable at 1366×768
      _(all 142 render jobs run; each 1366 screenshot looked at for clipping, overlaps, horizontal scroll bars and cut
      text. Fixed: Settings › Audit Trail's Description column cut off (grid minimum widths); the login footer
      dropping the "&" of a studio name; "Loading…" left on tiles after a failed load; harness fixes for the
      login size and the :scroll shots. Details in TESTS_PHASE10.md › Screenshots)_
- [ ] Installer (Setup project or Inno Setup): **on hold (user's decision 2026-12-08)**
- [x] User manual: `docs/USER_MANUAL.md` (studio owners and staff), screenshots in `docs/manual/images/`;
      Word edition `docs/LenSync_User_Manual.docx` (24 pages, cover, contents, figures), built from the Markdown by
      `node tools\manual\build_docx.js` then `tools\manual\finish.ps1` (Word fills in the contents)

## Phase 11 — Client revision 4
**Done 2026-12-14.** Open: only the staff dashboard mockup (11.7), which depends on the client.

Decisions: `docs/REVISION_4_DECISIONS.md` (final). Affected files and risks: `docs/REVISION_4_AUDIT.md`.
Numbers in brackets are the client's items. Work in this order: 11.4 needs the due dates from 11.3, and 11.7 needs
the statuses from 11.1 and the report from 11.6.
Each migration also goes in schema.sql and seed.sql, and is tested on a copy that has a **closed month** (the
closed-period triggers refuse updates to those rows).

### 11.1 Approval workflow and permissions
- [x] Back up the live database before the first migration
      _(dump in Documents; then 005 applied to `lensync_accounting_db`)_
- [x] Update REPORT_RULES.md, SPEC.md and the CLAUDE.md roles table first: only the admin verifies (S2)
- [x] Migration 005 (`database/migrations/2026-12-14/005_approval_workflow.sql`): rejected flag, by, at and reason on revenue, expenses and bill payments (S2)
- [x] Approve is admin-only for revenue, expenses and bill payments, in the repositories **and** the screens (S2)
- [x] Reject with a required reason, admin only, written to `audit_log`; staff can see the reason (S2)
- [x] Status words Pending / Approved / Rejected on screens, filters, exports and messages; Posted only for journal entries (S2)
- [x] Rejected records stay out of totals, balances, "waiting" counts and the period close check. Includes
      `v_invoice_balances`, which counts every payment today, and `v_expense_balances` (S2)
- [x] Staff edit only their own Pending or Rejected operating expense; editing a Rejected one returns it to Pending (S3)
- [x] Delete stays admin-only; staff can't flag an Approved record as a duplicate (S3)
- [x] Change the Phase 4, 5 and 7.5 tests that expect staff to verify; extend the Phase 10 role matrix
      _(new suite `tools/tests/Phase11Tests.vb`, 56 checks; evidence and manual steps in `docs/TESTS_PHASE11_1.md`. In code and
      database Approved is still `is_verified`. A rejected payment is final; a rejected income record isn't part of receivables.
      Staff see the reason on the record, in Edit, and in the dashboard row "Rejected: please correct")_

### 11.2 Settings and small removals
- [x] Migration 006: rename account 6040 and its category to "Salaries"; set auto-logout to 0 (3, 13)
      _(`database/migrations/2026-12-14/006_salaries_and_auto_logout.sql`; transactions store the category id, so no
      closed-month row is touched. run on the live `lensync_accounting_db` on 2026-12-14)_
- [x] "Salaries" shown on every screen, new report and journal entry line (3)
- [x] New Settings sections **Categories** and **Accounting periods**; then remove Accounting (7)
- [x] Fiscal year moved to General, equipment threshold to Fixed Assets; Cash/Accrual and tax hidden (7)
      _(Fixed Assets > **Threshold…**)_
- [x] Messages that point to Settings > Accounting name the new sections (7)
- [x] System information: fixed details removed, refreshes when opened and every minute, no Refresh button (8, 15)
- [x] Auto-logout removed: setting, idle watcher and login message; old history rows still readable (13)
- [x] Camera icon removed from the sidebar, login and logo preview; different icon for Fixed Assets (9)
- [x] Security column removed from the users list and its export (6)
- [x] "Remember me" and the saved username removed from login (17)
- [x] Activity log filter Add / Edit / Delete / Other, also in Settings > Audit Trail (14)
      _(tests and manual steps for 11.2: `docs/TESTS_PHASE11_2.md`; the user manual is updated in 11.9)_

### 11.3 Credit terms
- [x] Migration 007: terms on expenses; terms and due date on revenue; terms on the Billing staging table; default terms (30)
      in `studio_settings`; due date and overdue in `v_invoice_balances` (1)
      _(`database/migrations/2026-12-14/007_credit_terms.sql`. User's change for 11.3: older records get the default terms and
      an empty due date is filled in; closed months are left alone. The live `lensync_accounting_db` was reinstalled
      from `full_install/2026-12-14` on 2026-12-14, which includes 007)_
- [x] Default credit terms can be edited in Settings (1) _(Settings > General > Credit terms)_
- [x] Import from Billing: use its terms, otherwise the default; due date = invoice date + terms (1)
      _(expected field: `credit_terms_days`, see `IntegrationService.BillingTermsField`)_
- [x] Add / edit operating expense: type the days, LenSync fills in the due date (1)
- [x] "n/30" and the due date in the details, grids and exports (1)
- [x] Overdue receivables on the dashboard, like overdue payables (1)
- [x] Test: report totals are the same before and after the migration (1)
      _(evidence and manual steps: `docs/TESTS_PHASE11_3.md`)_

### 11.4 Receivables and Payables screens
- [x] Income renamed Receivables and Expenses renamed Payables: sidebar, titles, captions, Back buttons, export names (2)
      _(class and file names stay: `ucRevenue`, `ucExpenses`)_
- [x] Receivables opens on **Outstanding**: one row per unpaid invoice, with due date and overdue (2)
- [x] Payables opens on **Outstanding**: unpaid bills, with due date and overdue (2)
      _(unpaid Pending bills are listed in gold and left out of the total until they are approved)_
- [x] **All transactions** tab beside it on both, with everything the screens do today (2)
- [x] Test: each Outstanding total equals the dashboard tile of the same name (2)
      _(evidence and manual steps: `docs/TESTS_PHASE11_4.md`)_
- [x] Financial reports still say Revenue and Expenses (2)
- [x] Update the screen names in the CLAUDE.md roles table (2)

### 11.5 Cancel confirmation
- [x] Clear / Reset removed from Add Operating Expense; search and filter Clear buttons stay (4)
- [x] Shared "Are you sure you want to cancel?" check, only when something was typed or changed (4)
      _(`frmBaseDialog`: a new input dialog only calls `TrackInputs`, and `MarkClean` after loading)_
- [x] Asked on Cancel **and** on X, in every input dialog listed in the audit, for both adding and editing (4)
      _(Esc too)_
- [x] Add Operating Expense checks every field (today it misses category, dates, payment details and payee) (4)
- [x] Not asked after a save, or in boxes that are already a question, such as Log out (4)
      _(nor when an administrator ends the session. Evidence, list of dialogs and manual steps: `docs/TESTS_PHASE11_5.md`)_

### 11.6 Revenue vs Expenses report
- [x] Rules and layout added to REPORT_RULES.md first (5) _(§5a)_
- [x] Report built from the same facts as the Income Statement (`FinancialService.GetFacts`), admin only (5)
- [x] Report Type drop-down, preview, print, Excel and PDF (5)
- [x] Generate saves it to the report history; opening a saved one shows it exactly as saved (5)
- [x] Test: its totals equal the Income Statement and the dashboard for the same dates (5)
      _(evidence and manual steps: `docs/TESTS_PHASE11_6.md`. The dashboard opens it with
      `NavContexts.RevenueVsExpensesFor(first, last)`, shown and not saved. The user manual is updated in 11.9)_

### 11.7 Dashboard
- [ ] New staff dashboard mockup added to `docs/mockups/` (S1)
      _(none was provided; the layout was built from decision S1 and the theme. Open only if the client sends one)_
- [x] Staff layout: Today's Overview, My Recent Transactions with status, Notifications, two Today charts (S1)
- [x] Revenue Today = approved total, with the pending amount under it (S1)
- [x] "My expenses waiting for approval" in place of "My Journal Entries" (S1)
- [x] Net Income neither shown to staff nor loaded for them (S1)
- [x] Admin: clicking the revenue and expenses chart opens the Revenue vs Expenses report without saving it;
      Week opens as Custom dates; not a link for staff (5)
- [x] "Open items" label removed, also after loading; the "Alerts are off" message stays (10)
- [x] Top 3 services (11)
- [x] Quick actions removed; Needs attention takes the space (12)
- [x] Update "Dashboard: Option B" in CLAUDE.md (S1)
      _(evidence and manual steps: `docs/TESTS_PHASE11_7.md`; the user manual is updated in 11.9)_

### 11.8 Backup and restore
- [x] A backup is one `.lensync` file with the database, the attachments and the manifest (16)
- [x] The restore picker and messages say LenSync backup file; old `.zip` backups still restore (16)
- [x] Restore checks the schema version and never leaves the new app on old tables (audit finding 4)
      _(missing migrations run after the restore, `Services/SchemaMigrations.vb`; a backup from a newer LenSync is refused)_
- [x] Test: back up, restore, then check row counts, triggers, a login and a receipt (16)
      _(evidence and manual steps: `docs/TESTS_PHASE11_8.md`; the user manual is updated in 11.9)_

### 11.9 Final testing and manual
- [x] `tools/tests/Phase11Tests.vb`; every suite re-run and passing; evidence in `docs/TESTS_PHASE11.md`
      _(953 checks; one Esc key check timed out once and passed in three re-runs)_
- [x] Accounting goals check re-run; `docs/ACCOUNTING_GOALS.md` updated
- [x] Every changed screen checked as Admin and Staff at 1366×768 and 1920×1080
- [x] USER_MANUAL.md updated, with new screenshots; `LenSync_User_Manual.docx` rebuilt
- [x] Every item in REVISION_4_DECISIONS.md checked against the running app
      _(all done except E, the mockup the client hasn't sent; the Cash / Accrual switch was still on Financial Reports and is removed)_
- [x] New install and old schema + migrations 005-007 give the same structure
