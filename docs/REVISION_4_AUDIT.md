# Revision 4 audit (before any change)

Audited 2026-12-14 on branch `main`, commit `ce4aee6`. Read-only: no code, schema, seed data or existing document was
changed, no test was run, and no database was opened. Everything below comes from reading the repo. Where the
code could not settle something, it says **not confirmed**.

Paths are short: `Forms/`, `Data/`, `Services/`, `Models/`, `Helpers/` and `Controls/` are inside `LenSyncAccounting/`.
Numbers after a colon are line numbers.

**Sizes:** S = under half a day, M = about 1–2 days, L = 3 days or more (tests and manual included; rough).

---

## 1. Summary

| Item | What | Status | Size | Migration? | Risk |
|---|---|---|---|---|---|
| S1 | Staff dashboard layout, Today charts | PARTIAL | L | No (Yes with Rejected, see S2) | Medium: "today" will often show ₱0 |
| S2 | Admin verifies staff's operating expenses | PARTIAL | M | Yes, for Rejected | **High**: staff can verify everything today |
| S3 | Staff can't edit/delete without admin | PARTIAL | M | Shares S2's | **High**: staff can flag a verified record out of the totals |
| 1 | Credit terms (n/30) on income and expense | PARTIAL | L | **Yes** | Medium: depends on what Billing sends |
| 2 | Payables and Receivables forms | NOT DONE | M | No | **High** if it is only a rename: wrong accounting meaning |
| 3 | "Salaries" category | NOT DONE | S | **Yes** (data) | Low |
| 4 | No Clear; confirm on Cancel | PARTIAL | M | No | Low |
| 5 | Second report + dashboard click | PARTIAL | L | No | Medium: must reuse the same totals |
| 6 | Remove Security column (Users) | NOT DONE | S | No | Low |
| 7 | Remove Settings > Accounting | NOT DONE | M | No | **High**: holds categories and period closing |
| 8 | System information: delete if static | NOT DONE | S | No | Low; conflicts with 15 |
| 9 | Delete camera icon | NOT DONE | S | No | Low |
| 10 | "Open items" label | NOT DONE | S | No | Low |
| 11 | Top 1–3 services | PARTIAL | S | No | Low |
| 12 | Remove Quick actions | NOT DONE | S | No | Low |
| 13 | Remove auto-logout | NOT DONE | S | Yes (set to 0) | Medium: hiding the setting alone leaves it running |
| 14 | Activity categories under Users | PARTIAL | M | No | Low; wording unclear |
| 15 | System information: auto update | PARTIAL | S | No | Low; conflicts with 8 |
| 16 | Restore: file only, not zip | NOT DONE | S | No | **High** if attachments are dropped |
| 17 | Remove "Remember me" | NOT DONE | S | No | Low |

No item is fully done already.

**Four findings to know first**

1. **Staff can verify everything** (income, expenses, bill payments), in the screens and in the repositories. The
   current design and its tests allow this on purpose, so S2 reverses an earlier decision.
2. **Staff can change the books through "Flag as duplicate".** Flagging a verified record un-verifies it and removes
   it from every total, with no admin step.
3. **Migrations can't update rows dated in a closed month.** The triggers `trg_revenue_bu` and `trg_expense_bu`
   refuse it. New columns must be filled by `ALTER TABLE … DEFAULT`, be left NULL, or drop and recreate the trigger.
4. **Restoring an old backup brings back the old schema.** `BackupService` checks row counts against the backup's
   manifest but not the schema version. After any migration below, restoring an earlier backup would leave the new
   app on old tables. This isn't on the client's list, but it needs handling in this revision.

---

## 2. Item by item

### S1. Staff dashboard

**a) Current state**
- One screen for both roles: `Forms/Main/ucDashboard.vb`. `_isAdmin` (:70, :82) only adds `rowJournals` and
  `rowDepreciation` (:316) and `rowGenerateReport` (:318).
- Staff therefore see the same tiles as the admin: **Net Income**, Total Revenue, Total Expenses, Receivables,
  Payables, the 6-month chart, Top services, Recent transactions, Needs attention (4 rows) and Quick actions (2 rows).
- A **Today** period exists: `swPeriod` with `PeriodNames = {"Today", "Week", "Month", "Year"}` (:21, :138). The
  default is Month (:139).
- The Income vs Expenses chart is **fixed at 6 months** (`TrendMonths = 6`, `Data/DashboardRepository.vb:16, 34`)
  and ignores the period switch. Top services does follow the switch (:44).
- Journal entry states are **Draft / Posted / Void** (`ck_journal_status`, `database/schema.sql`;
  `Models/JournalModels.vb`, `JournalRules`). Approved and Rejected don't exist. Transactions have flags, shown as
  Unverified / Verified / Likely duplicate / Deleted (`ExpenseRules.ReviewText`, `Models/ExpenseModels.vb:205`).
- "Created by" is stored: `expense_transactions.created_by`, `expense_payments.recorded_by`,
  `journal_entries.created_by`, `revenue_transactions.imported_by`.
- The `notifications` table is **written but never shown**. The app only inserts (`Data/NotificationRepository.vb:13`,
  called from `Services/AuthService.vb:140, 256`) and marks as read (`Data/UserManagementRepository.vb:641`). Both
  kinds it writes today are for administrators.

**b) Gap: PARTIAL.** The Today totals, recent list, counts and "created by" data exist. Missing: the staff layout,
"my" filters, status wording, a Notifications tile, and Today charts. Four problems to settle:
- **"My Journal Entries" would always be empty.** Every way to create a journal entry is admin-only
  (`ExpenseRepository.CreateAdjustment:1429`, `FixedAssetRepository.PostDepreciation:537`,
  `JournalRepository.Reverse:221`), and so is the list (`LoadEntries:62`).
- **"My transactions" is misleading for imports.** LenSync imports by itself when someone opens Income or Expenses, so
  `imported_by` / `created_by` is whoever opened the screen. "Mine" should mean operating expenses I typed and
  payments I recorded.
- **A Today revenue vs. expenses chart has only two bars.** `payment_date` and `expense_date` are dates without a
  time, so an hourly chart isn't possible.
- **Today's totals will often be ₱0.** Only verified records count, and today's records are usually not verified yet.

**c) Blast radius:** `DashboardRepository.Load` (new "mine" queries), `Models/DashboardData.vb`, `ApplyNotifications`
(:639), Settings > Notifications (its toggles drive these rows), `NavContexts`, tests that build the dashboard as staff
(Phase7Tests :470, Phase10Tests §1 and §4), the `dashboard` render job, `docs/manual/images/dashboard.png`, USER_MANUAL §4
(one description for both roles), CLAUDE.md "Dashboard: Option B".

**d) Admin vs Staff:** both open the dashboard. The repository gives staff the same totals; only the draft journal
count and depreciation are held back (`IncludeAdminItems`). Net Income is visible to staff although Financial Reports
is not. The requested layout leaves it out, which fits the client's own rule better.

**e) Accounting impact:** none if the tiles keep using `FinancialService.GetDailyTotals`. Show pending amounts
separately and never add them to a total. No migration for the layout.

**f) Size: L.**

---

### S2. Staff add operating expenses, admin verifies

**a) Current state**
- Staff can add: `AddOperating` checks only that someone is logged in (`Data/ExpenseRepository.vb:929-930`). The
  expense starts with `is_verified = 0` (:949-953) and doesn't count until verified.
- **Staff can also verify, including their own expense.** `Verify` (:726) has no role check; its comment says "Admin and
  Staff". The same goes for `VerifyPayments` (:1375) and `RevenueRepository.Verify` (`Data/RevenueRepository.vb:392`).
- In the screens, `btnVerify` / `mnuVerify` (`ucExpenses.vb:89, 407`; `ucRevenue.vb:99, 387`) and `btnVerifyPay`
  (`frmExpenseDetails.vb:95`) are visible to everyone.

**b) Gap: PARTIAL.** Needs an admin check in the repository and hidden buttons for staff. "Rejected" doesn't exist: an
admin can only verify, flag or delete.

**c) Blast radius**
- Repositories, both screens, and the notices that say "once someone checks it and presses Verify" (`ucExpenses.vb:1407`).
- Tests that assert the **opposite**: Phase4Tests §5 (:133-151), Phase5Tests §2 (:100-143), Phase75Tests §3 (:145-146).
  Phase10Tests §1 needs the new refusals added.
- REPORT_RULES §2 ("counts only once verified (Admin and Staff)"), ACCOUNTING_GOALS goal 9, PHASES 4 / 5 / 7.5,
  USER_MANUAL 5.2, 6.1, 6.2, 6.3.
- SPEC.md says "Verify Imported Transactions – Allows **authorized staff** to review imported expense records". The
  client's new rule overrides it for operating expenses. Whether it also covers imports is question 1.
- Rejected, if wanted: `is_rejected`, `rejected_by`, `rejected_at`, `reject_reason`; then `ExcludedItemsSql`, the
  dashboard's unverified counts and `PeriodRepository.GetCloseCheck` must stop treating rejected rows as waiting.

**d) Admin vs Staff:** add: both. Verify: both, in the screens and the repositories.

**e) Accounting impact:** the rules don't change. More records will wait for the owner, so reports and the dashboard
understate until they are verified. Records staff already verified stay verified. Migration: only for Rejected.

**f) Size: M.**

---

### S3. Staff must not edit or delete without admin approval

**a) Current state** (full table in section 3)
- Already blocked for staff, in the screens and the repositories: edit, delete, adjust and capitalise an expense; void a
  payment; resolve a duplicate; everything on journal entries, fixed assets, categories, periods, users and settings.
  Phase10Tests §1 covers 46 such calls.
- **Gap 1:** staff can **flag** a record as a duplicate (`ExpenseRepository.FlagDuplicate:769`,
  `RevenueRepository.FlagDuplicate:423`). On a verified record this sets `is_verified = 0`, so it leaves every total.
- **Gap 2:** staff can **unflag** (:802, :448). Totals don't move, because the record stays unverified.
- There is no request and approve step. Staff can't ask for a change inside LenSync.
- Minor, reading only: `JournalRepository.GetEntry` / `GetLines` / `GetHistory`, `FixedAssetRepository.GetHistory`
  and `ExpenseRepository.GetBookState` have no role check. Staff have no screen that uses them, except that an
  expense's own Adjustments tab lists its journal entries.

**b) Gap: PARTIAL.** Blocking is nearly complete; the flag hole must close. If the client wants staff to make changes
**with** approval, that step is NOT DONE.

**c) Blast radius:** the two `FlagDuplicate` methods and their menus (`mnuFlag`), Phase4Tests §5, USER_MANUAL 5.4 and
6.3. An approval step also touches `EditBlockedReason`, `CanEdit`, the details dialog, notifications and `audit_log`.

**d) Admin vs Staff:** see section 3.

**e) Accounting impact:** closing the flag hole protects the totals. An approval step is safe if a staff change only ever
produces an unverified record. Migration: shares S2's columns. A separate requests table would make this L.

**f) Size: M** (S if it only means "blocked").

---

### 1. Credit terms

**a) Current state**
- **Expense:** `expense_transactions.due_date` (schema.sql:570), optional. Operating expenses: typed by hand in `dtpDue`
  (`frmAddOperatingExpense.vb:40, 91-94`), empty by default, never calculated. Inventory purchases: taken from
  `inventory_purchases.due_date` (`IntegrationService.vb:444, 505`). `ck_expense_due` requires due date ≥ expense date.
- **Income:** no due date anywhere: not in `billing_payments`, `revenue_transactions`, `v_invoice_balances` or the import.
- **Overdue:** `v_supplier_payables` has `earliest_due_date` and `overdue_balance`. `v_invoice_balances` has neither, so
  the dashboard shows overdue **payables** only.

**b) Gap: PARTIAL.** Expense has a due date but no terms. Income has neither.

**c) Blast radius**
- Columns: `credit_terms_days` on `expense_transactions`; `credit_terms_days` and `due_date` on `revenue_transactions`
  and `billing_payments`; probably a default in `studio_settings`.
- `v_invoice_balances` (due date, overdue), `IntegrationService` (reading and inserting), `Snapshot` / `LoadSnapshot`
  (audit old → new), both details dialogs, both grids and their exports, the dashboard Receivables tile, seed data.
- Tests that insert staging rows with column lists (Phase75Tests :232-234); USER_MANUAL 6.1 and the glossary.

**d) Admin vs Staff:** staff can enter a due date while adding an expense. Changing it later is admin-only and only
before verification.

**e) Accounting impact:** **no total changes.** Reports are cash basis, dated by payment. Only overdue figures are new.
Migration: **yes**; see finding 3 about closed months. New columns should allow NULL ("no terms recorded").

**Where do terms belong?** The credit is given when the invoice is made, so income terms belong in the **Billing System**.
LenSync should import them and calculate due date = invoice date + days. If Billing sends none, fall back to a studio
default. Whether the real Billing System has this field is **not confirmed**. Expense terms belong in LenSync.

**f) Size: L.**

---

### 2. "Payables and Receivables" forms

**a) Current state:** the two screens list **every** transaction, paid or not.
- Sidebar: "Income", "Expenses" (`frmMain.vb:95-96`). Titles: "Income Monitoring", "Expense Monitoring"
  (`AppScreens.vb:91-92`), which feed the headers, tooltips and export titles.
- Export names: `Income` / `Income_Breakdowns` (`ucRevenue.vb:1243, 1258, 1295`), `Expenses` (`ucExpenses.vb:1212, 1223`).
- "Back to Expenses" buttons (`ucJournalEntries.vb:90`, `ucFixedAssets.vb:84`) and dialog captions ("Income · REV-…",
  "Expenses · EXP-…").
- Unpaid balances already exist as figures and filters: the Receivables and Payables tiles, and the With balance filters
  (`RevenueStatusFilter.WithBalance`, `ExpenseStatusFilter.WithBalance`).

About 119 lines in 26 source files have a text containing Income, Expense or Revenue. That is an upper limit: many
belong to the Income Statement and must **not** be renamed.

**b) Gap: NOT DONE.** This is a change of meaning, not only a rename. Receivables and payables are **unpaid balances
only**. Calling a list of mostly paid transactions "Receivables" would be wrong, and the screen's amount wouldn't match the
dashboard tile of the same name. Receivables are also per **invoice**, while the Income grid has one row per **payment**.

**c) Blast radius:** the places above, dashboard tile links, Phase6Tests :116 (asserts the Excel sheet is named `Income`),
Phase10Tests :540-541, render jobs, 6+ manual images, USER_MANUAL §3, 5, 6, the Word manual, and the roles table in
CLAUDE.md.

**d) Admin vs Staff:** both roles open both screens. No change needed.

**e) Accounting impact:** none on totals if only names and views change. The Income Statement must keep the words Revenue
and Expenses. No migration. An outstanding list with due dates depends on item 1.

**f) Size: M** for the recommended version (question 3). S for a plain rename, which is not recommended.

---

### 3. "Salaries" instead of "Salaries and Wages"

**a) Current state:** the name is stored in two places:
- ledger account **6040** in `ledger_accounts` (`database/seed.sql:119`), with `is_system = 1`;
- the expense category (`seed.sql:151`).

The seed's 8 sample salary rows look the category up by name (:511-518). Transactions store `expense_category_id`, **not**
the name, so renaming breaks no existing row.

**b) Gap: NOT DONE.** The admin can already rename the category in Settings > Accounting, but that doesn't rename the
account: `CategoryRepository.Update` skips `is_system = 1` accounts (:165). Reports would say "Salaries" while journal
entry lines keep "6040 Salaries and Wages".

**c) Blast radius:** seed.sql (10 lines), REPORT_RULES :151, ACCOUNTING_GOALS :180, TESTS_PHASE10 :98, SPEC :351 and :479.
The tests use the code 6040, not the name (Phase10Tests :293), so none should break.

**d) Admin vs Staff:** only the admin edits categories (screen and repository).

**e) Accounting impact:** no amounts change. Reports already saved keep the old name, because their snapshots are
read-only; that is correct. Migration: **yes**, one small data update of both names by code 6040, only where the name
is still "Salaries and Wages". Neither table has a closed-period trigger.

**f) Size: S.**

---

### 4. Remove Clear, confirm on Cancel

**a) Current state**

*Clear / Reset buttons that empty an input form*

| Where | Button |
|---|---|
| `frmAddOperatingExpense.vb:138` | `btnClear`: "Clear" when adding, "Reset" when editing |

This is the only one. The login form's Clear button is already gone from the code, although PHASES.md still lists it.

*Clear buttons that empty search or filters*

| Where | Button |
|---|---|
| `ucRevenue.vb:352`, `ucExpenses.vb:377`, `ucJournalEntries.vb:139` | `btnClear` "Clear" |
| `ucFinancialReports.vb:123` | `btnClear` "Clear" (dates and the report shown) |
| `FacetFilters.vb:413, 522` | "Reset all", "Clear filters" |
| `ucDashboard.vb:202` | `btnClearSearch` "Clear search" |

*Dialogs with a Cancel button*

| Dialog | Asks before closing? |
|---|---|
| `frmAddOperatingExpense` (add) | **Yes**, if something was typed (:548-551) |
| `frmAddOperatingExpense` (edit) | **No**: changes are lost without asking (`If Not IsEdit AndAlso …`, :550) |
| `frmRecordPayment`, `frmCapitaliseExpense`, `frmExpenseAdjustment`, `frmPostDepreciation`, dispose dialog in `frmFixedAssetDetails.vb:266` | No |
| `frmUserEditor` (add / edit), `frmResetUserPassword` | No |
| `frmCategoryEditor`, `frmAddPeriod`, `frmRestoreBackup` | No |
| `frmTextPrompt` (one-line reason; used in 12 places) | No |
| `frmForgotPassword` (last step) | No |
| `frmSignUp` ("Back to login"), `frmChangePassword` ("Log out") | No |

- `frmMessage.Confirm` already supports a Yes/No question with custom button text (`frmMessage.vb:118`).
- The window's **X** button skips the question everywhere, even on Add Operating Expense: `OnFormClosing` only checks
  `_busy` (:685).
- The existing check is incomplete: `IsDirty` (:541) ignores category, dates, payment status, method, amount paid and payee.

**b) Gap: PARTIAL.** One form asks, in one mode, with different wording ("Discard this expense?").

**c) Blast radius:** best done once in `frmCardDialog.OnSecondaryClick` (:297) plus a shared helper for the five dialogs that
use `DialogResult.Cancel` directly. Confirmation boxes that have a Cancel button ("Verify", "Log out") must **not** ask
again. SPEC lists a Clear button for Add Operating Expense and Reports; the client's note overrides the first. USER_MANUAL
doesn't mention Clear. Automated UI tests that close a dialog with typed data may need to answer the question: **not confirmed**.

**d) Admin vs Staff:** the same for both roles.

**e) Accounting impact:** none. No migration.

**f) Size: M** (about 14 dialogs, each needing a "was something typed" check).

---

### 5. Two reports

**a) Current state**
- `ucFinancialReports` makes one report: `ReportTypes = {IncomeStatement.ReportTypeName}` (:23). The Report Type
  drop-down is already there.
- Each Generate saves to `report_history` (migration 001) with totals and a JSON snapshot. `report_type` is
  `VARCHAR(40)` with **no CHECK**, so it accepts a second type without a migration.
- `OpenHistory` always rebuilds an `IncomeStatement` from the snapshot (`FinancialService.vb:630`), so a second type needs
  its own handling there.
- The transactions needed are already loaded: `FinancialService.GetFacts` returns one row per income payment, expense
  payment and posted journal line, with date, number, party and amount.
- The dashboard tile is `tileTrend`, "Income vs Expenses" (`ucDashboard.vb:189`). It is **not clickable**: it is a plain
  `DashboardTile`, and the chart inside it would take the mouse click. The other tiles raise `NavigateRequested(screen,
  context)`, which `frmMain` passes to `Navigate` (:169).

**b) Gap: PARTIAL.** The Income Statement is done. The detailed comparison and the click are not.

**c) Blast radius:** a model for the new report, `FinancialService` (build, save, open), `ucFinancialReports`,
`frmReportHistory`, the Excel / PDF / print output, a new `NavContexts` value, REPORT_RULES §5 and §7, new tests, new
samples, USER_MANUAL §7. Two details:
- The dashboard has a **Week** period; reports don't. Week must open as Custom dates.
- Opening the report by a click should **show** it, not save it, or every click adds an RPT number.

**d) Admin vs Staff:** reports are admin-only in the sidebar, `frmMain`, the screen and `FinancialService.RequireAdmin`
(:145). For staff, the chart must not be a link, or they get "Administrators only".

**e) Accounting impact:** none if it uses the same facts. Its totals **must** equal the Income Statement and the dashboard
for the same dates, with a test that proves it. No migration.

**f) Size: L.**

---

### 6. Users: remove the Security column

**a) Current state:** `colSecurity` "Security" (`ucUserManagement.vb:296, 302`), filled from `UserRow.SecurityText`
(`Models/UserModels.vb`): "Locked (5 failed)", "2 failed tries" or "OK". Coloured at :1177-1183, filled at :1289.

**b) Gap: NOT DONE.** Nothing important is lost. The same information stays in: View user (Failed tries, Locked,
`frmUserEditor.vb:203-205`), the **Locked** count tile, the **Locked** filter, and the Login & security tab.

**c) Blast radius:** the row is added by position (:1289), so the value must go together with the column. The users export
also loses it. `SecurityText` becomes unused. No test refers to the column. Manual image `users.png`.

**d) Admin vs Staff:** admin-only screen.

**e) Accounting impact:** none. No migration.

**f) Size: S.**

Note: "Security" is also part of a **tab** name, "Login & security". The client wrote *column*, so the tab stays.

---

### 7. Settings: remove the Accounting section

**a) Current state:** everything in `Forms/Settings/ucSettingsAccounting.vb`:

| Card | Contents | Used by |
|---|---|---|
| Accounting method and fiscal year | Cash / Accrual (`swMethod`); fiscal year month and day | Accrual is stored, but reports always use Cash. The fiscal year drives the dashboard Year, report quarters and years |
| Tax and equipment | Tax on/off, type, rate; capitalisation threshold (₱) | Tax: saved only, I found no report code that reads it. Threshold: used by Capitalise |
| Revenue and expense categories | Add / Edit / Activate / Deactivate, each with a ledger account | Every transaction, import and report |
| Accounting periods | Add, Close, Reopen with a reason | The closed-month protection |

Ledger accounts have no editor of their own. Depreciation is in Expenses > Fixed Assets, not here.

**b) Gap: NOT DONE. CONFLICT:** CLAUDE.md says services, packages and categories "are data, managed in Settings". This is
the **only** screen for categories and the **only** one that closes or reopens a month. Deleting it would:
- freeze the categories, so another studio couldn't adapt them (against "any studio in Aparri");
- leave months that can't be closed. ACCOUNTING_GOALS goal 7 relies on this screen;
- leave the seed's one closed month impossible to reopen.

**c) Blast radius:** `SettingsSection.Accounting` (`Models/SettingsModels.vb:15`), `SectionTitle`, `ucSettings.vb:80, 94,
139`, the System Information help text (:32), closed-period messages that point to Settings, Phase9Tests (periods and
categories), Phase10Tests :596, the settings render jobs, USER_MANUAL 6.4, 9.2 and glossary, `settings_periods.png`.

**d) Admin vs Staff:** admin-only in the screen and in every repository call (`SettingsGuard`).

**e) Accounting impact:** removing the function is **high risk**. Moving it is safe: the repositories don't change. No
migration.

**f) Size: M** (moving the cards).

Found on the way: USER_MANUAL 9.2 and CLAUDE.md say **services and packages** can be edited in Settings. There is no such
screen, and no code writes to those tables. This is a gap from Phase 9.

---

### 8. System information: delete if it never changes

**a) Current state:** `Forms/Settings/ucSettingsSystem.vb`. Fields:

| Field | Static or live |
|---|---|
| Product, Version (0.1.0) | Static until a new release |
| .NET, Windows, Computer | Static on a given PC |
| Server, Database, Database version | Rarely change |
| **Database status** | **Live** |
| Studio name | Changes with Settings > General |
| **Date / time**, **Logged in** | **Live** |
| **Last backup**, Schedule, Backup folder | **Live** / follow Settings |
| Email, Attachments folder | Follow Settings |
| About, Help (text cards) | Static |

**b) Gap: NOT DONE**, and the client's condition is not met: several fields do change. It also conflicts with item 15.

**c) Blast radius:** if deleted: `SettingsSection.SystemInfo`, `ucSettings`, Phase10Tests :652, USER_MANUAL 9.8 and §11
(Troubleshooting sends people here). SPEC Settings §7 asks for this section.

**d) Admin vs Staff:** admin-only.

**e) Accounting impact:** none. No migration.

**f) Size: S.**

---

### 9. Delete the camera icon

**a) Current state:** every use of `Icons.Camera`:

| Where | When it shows |
|---|---|
| **`frmMain.vb:530`** sidebar badge above the user's initials | On **every screen** while no studio logo is uploaded |
| `frmLogin.vb:866` studio card | Login, no logo |
| `ucSettingsGeneral.vb:217` logo preview | Settings > General, no logo (hint text at :44) |
| `ucDashboard.vb:676, 699, 702` | Depreciation row, admin only |
| `ucExpenses.vb:238` | Fixed Assets button, admin only |
| `ucExpenses.vb:421` | "Capitalise as fixed asset…" menu item, admin only |

**b) Gap: NOT DONE.** Most likely the **sidebar badge**: it is on every screen, looks like a button and does nothing.
`docs/manual/images/dashboard.png` shows it.

**c) Blast radius:** `StudioBadge` and `LayoutSidebar` (:130) if the space should close up. Manual images show the badge.
With a logo uploaded the badge shows the logo, so only the empty state needs removing.

**d) Admin vs Staff:** the badge shows for both.

**e) Accounting impact:** none. No migration.

**f) Size: S.**

---

### 10. "Open items" label

**a) Current state:** the small note on the Needs attention tile, set in two places: `ucDashboard.vb:212` and :654.

**b) Gap: NOT DONE.** Both places must change, or the label returns after loading. The second line also shows "Alerts are
off (Settings > Notifications)" when every alert is off; keep that text.

**c) Blast radius:** `dashboard.png`. No test or manual text uses the label.

**d) Admin vs Staff:** both see it.

**e) Accounting impact:** none. No migration.

**f) Size: S.**

---

### 11. Top 1–3 services

**a) Current state:** `TopServicesLimit = 5` (`DashboardRepository.vb:15`). `RankingBars` draws as many as fit, and
`UpdateTopTitle` (`ucDashboard.vb:618`) writes "Top 4 of 5 services" when not all fit.

**b) Gap: PARTIAL.** Show at most 3. The "5" is **not** the number of services. It is the query limit; the seed has 11
services. "Top 3 of 5" would be wrong, so either use the title "Top 3 services" or count the services that earned income.

**c) Blast radius:** `RankingBars` is also used by the Income breakdowns, so limit the dashboard only. No test asserts the
number. `dashboard.png`; the render tool prints the list.

**d) Admin vs Staff:** both.

**e) Accounting impact:** none, display only. No migration.

**f) Size: S.**

---

### 12. Remove Quick actions

**a) Current state:** `tileActions` (`ucDashboard.vb:51, 218-222`) with `rowAddExpense`, `rowRefreshBilling` and
`rowGenerateReport` (admin). Contexts in `AppScreens.vb:29, 33, 34, 38`.

**b) Gap: NOT DONE.** Nothing is lost: adding an expense is on Expenses, importing is automatic, and Reports is in the sidebar.

**c) Blast radius**
- The tile fills column 4 of row 4. Widen Needs attention to 2 columns.
- `NavContexts.AddOperatingExpense` (`ucExpenses.vb:572`) and `RefreshFromBilling` (`ucRevenue.vb:524`) lose their only
  sender. `RefreshFromInventory` already has none. `GenerateReport` is still used by Phase7Tests :360 and `Render.vb:250`.
- TESTS_PHASE4 :105 and TESTS_PHASE5 :115 (manual checks); PHASES 3. USER_MANUAL doesn't mention the tile.

**d) Admin vs Staff:** both see the tile; Generate report is admin-only.

**e) Accounting impact:** none. No migration.

**f) Size: S.**

---

### 13. Remove auto-logout

**a) Current state**
- Setting: `studio_settings.auto_logout_minutes`, default **15**, `ck_settings_logout` 0–480 (schema.sql:236, 273);
  `StudioSettings.AutoLogoutMinutes` (:44); `cboLogout` in `ucSettingsAccess.vb:17, 45`.
- Feature: `Helpers/IdleWatcher.vb`, started by `frmMain.vb:265`, set at :298, acts at :360.
- History values: `end_reason` and `event_type` allow `'Auto Logout'` (:132, :152); the seed has one of each (:790, :798);
  the login-history filter lists it (`ucUserManagement.vb:32`).

**b) Gap: NOT DONE.** **Removing only the drop-down would keep logging people out after 15 minutes, with no way to turn it
off.** The feature must go too, or the value must be 0.

**c) Blast radius:** `frmMain`, `LogoutKind.AutoLogout` (`AuthService.vb:11, 163`), the login message (`frmLogin.vb:503`),
`SettingsRepository` :22, :71, :210, `SettingsRules.AccessProblem`, Phase9Tests :191-195 and :471, USER_MANUAL :146 and
:370, PHASES 3 and 9. Keep `'Auto Logout'` in the CHECK lists and the filter, because old history rows contain it. The
30-second session check (an admin ending a session) is separate and stays.

**d) Admin vs Staff:** the admin sets it; it applies to everyone.

**e) Accounting impact:** none on figures. Security: an unattended shared PC stays logged in, and records are saved under
that person's name. SPEC Settings §3 asks for this feature; the client overrides it. Migration: small, set the value and
default to 0.

**f) Size: S.**

---

### 14. "Categories activity under users"

**a) Current state:** Users > Activity log reads `audit_log` and filters by user, activity, dates and text
(`SearchAudit`, `UserManagementRepository.vb:144`). The Activity list is every action found in the log
(`GetAuditOptions:192`). The app defines 33 actions in `AuditService.Actions` plus Export and Print, so the list is long and
unsorted by kind. There is no filter by record type except the search box.

Changes to income and expense **categories** are recorded: Add (:105), Edit (:173), Activate / Deactivate (:207) in
`CategoryRepository`. They are never deleted, only deactivated, so there is no "Delete" for them.

**b) Gap: PARTIAL.** Everything needed is recorded. What is missing is grouping. The wording has two readings:
- **A (likely):** group the activity log into kinds: Add, Edit, Delete, and other actions.
- **B:** show which user added, edited or deleted *categories*. Already possible by searching "categories".

"Add" and "insert" mean the same thing here; LenSync records both as Add (or Import when it comes from another system).

**c) Blast radius (A):** `AuditFilter`, `SearchAudit`, the filter row in `ucUserManagement`. The same control is
Settings > Audit Trail, so both change together. Phase8Tests (activity log section), USER_MANUAL §8.

**d) Admin vs Staff:** admin-only, screen and repository.

**e) Accounting impact:** none; the log stays append-only. No migration, since groups can be worked out from the action.

**f) Size: M.**

---

### 15. System information: auto update

**a) Current state:** loads once when first opened (`SettingsLayout.vb:275-283`). Sections are kept after that, so the date
and time, database status and last backup go stale until **Refresh** is clicked.

**b) Gap: PARTIAL.** Needs a reload whenever the section is shown, plus a timer while it is visible.

If the client means the **app updating itself** to new versions, nothing exists, and it would be a separate L project (the
installer is on hold). See question 8.

**c) Blast radius:** `ucSettingsSystem` only. The check must stay off the UI thread and stop when hidden. USER_MANUAL 9.8.

**d) Admin vs Staff:** admin-only.

**e) Accounting impact:** none. No migration.

**f) Size: S.**

---

### 16. Restore: file only, not zip

**a) Current state:** a backup is **one zip** with `database.sql`, the `attachments/` folder and `manifest.txt` (row counts
per table). `Restore` (`BackupService.vb:368`) makes a safety backup, replaces the database, **checks every row count and
trigger against the manifest**, puts the attachments back, and rolls back if anything fails. The file picker shows `*.zip`
only (`ucSettingsBackup.vb:220`). The code opens the file by content, so the file name ending doesn't matter to it.

**b) Gap: NOT DONE.** With a plain `.sql` file:
- **Attachments would not be restored.** Expense records would point to receipt files that may be missing.
- There would be no manifest, so LenSync couldn't prove the restore was complete or that the file is a LenSync backup.

**Yes, there is a way to keep both:** keep the same contents but save them as a single file named `.lensync`. The user sees
one file, never a zip. Keep accepting old `.zip` backups.

**c) Blast radius:** file name (`RunBackup:238`), file picker, the texts that say "zip" (`ucSettingsBackup.vb:40`, error
messages :463, :467), Render :360, USER_MANUAL 9.6 and its image. Phase9Tests opens the backup by content (:397), so it
should still pass. **Not confirmed** until it is run.

**d) Admin vs Staff:** restore is admin-only. Scheduled backups run for whoever is logged in.

**e) Accounting impact:** a `.sql`-only restore risks losing receipts. The `.lensync` option has no impact. No migration.
Add the schema version check from finding 4 here.

**f) Size: S** for `.lensync`, M for a plain `.sql`.

---

### 17. Remove "Remember me"

**a) Current state:** `chkRememberMe` (`frmLogin.vb:31, 89`), loaded at :278, saved by `SaveRememberMe` (:460), used after
logout at :499. Stored in the user setting `RememberedUsername` (`My Project/Settings.settings:7`). Only the username is
stored, never the password.

**b) Gap: NOT DONE.** Remove both. If only the switch goes, a name saved earlier would keep appearing.

**c) Blast radius:** layout at :199-203 (Forgot password shares that row), tab order :122, `SetBusy` :473,
`Settings.Designer.vb`, SPEC :13, PHASES 2, USER_MANUAL :108, `login.png`. No test uses it.

**d) Admin vs Staff:** the login screen is the same for both.

**e) Accounting impact:** none. No migration.

**f) Size: S.**

---

### Branding

- The mockup `docs/mockups/image5.jpeg` says "SKYLAR STUDIO". Per CLAUDE.md this is a typo: show **LenSync** as the product,
  and the studio's own name from Settings.
- The dashboard header already does this (`ucDashboard.vb:455`). "Skylar" appears in no code, SQL or tool; it is only in
  CLAUDE.md, PHASES.md and SPEC.md, as the rule or a note, and in the mockup pictures.
- The **new** staff dashboard mockup for this revision is not in the repo, so its wording is **not confirmed**.

---

## 3. Who can do what

"Today" is what the **repository** allows. Where the screens hide a button as well, both agree.
**Bold** marks a difference from what the client asks.

| Action | Admin today | Staff today | Staff requested | Where |
|---|:-:|:-:|:-:|---|
| **Income** | | | | |
| View, search, export, print | ✓ | ✓ | ✓ | |
| Import from Billing (automatic) | ✓ | ✓ | ✓ | `IntegrationService:37` |
| Verify a payment | ✓ | **✓** | ✗ (question 1) | `RevenueRepository:392` |
| Flag an unverified record as duplicate | ✓ | ✓ | ✓ | `:423` |
| Flag a **verified** record (leaves the totals) | ✓ | **✓** | ✗ | `:423` |
| Remove a duplicate flag | ✓ | ✓ | ✓ (question 2) | `:448` |
| Resolve (soft delete) a duplicate | ✓ | ✗ | ✗ | `:468` |
| Edit income | ✗ | ✗ | ✗ | no such function |
| **Expenses** | | | | |
| View, search, export, print | ✓ | ✓ | ✓ | |
| Import from Inventory (automatic) | ✓ | ✓ | ✓ | `IntegrationService:377` |
| Add an operating expense | ✓ | ✓ | ✓ | `ExpenseRepository:929` |
| Verify an operating expense | ✓ | **✓** | ✗ | `:726` |
| Verify an Inventory purchase | ✓ | **✓** | ✗ (question 1) | `:726` |
| Flag a **verified** record | ✓ | **✓** | ✗ | `:769` |
| Remove a duplicate flag | ✓ | ✓ | ✓ (question 2) | `:802` |
| Edit an unverified operating expense | ✓ | ✗ | Own, with approval (question 2) | `:995` |
| Delete (soft) | ✓ | ✗ | ✗ | `:826` |
| Adjust (draft journal entry) | ✓ | ✗ | ✗ | `:1429` |
| Capitalise as fixed asset | ✓ | ✗ | ✗ | `FixedAssetRepository:320` |
| **Bill payments** | | | | |
| Record a payment | ✓ | ✓ | ✓ | `ExpenseRepository:1295` |
| Verify a payment | ✓ | **✓** | ✗ | `:1375` |
| Void a payment | ✓ | ✗ | ✗ | `:1408` |
| Edit / delete a payment | ✗ | ✗ | ✗ | refused by triggers |
| **Journal entries** | | | | |
| List, post, reverse, void | ✓ | ✗ | ✗ ("My Journal Entries": question 4) | `JournalRepository:62, 192, 221, 285` |
| **Fixed assets** (view, depreciate, dispose) | ✓ | ✗ | ✗ | `FixedAssetRepository:74, 395, 537` |
| **Reports** (generate, open, export) | ✓ | ✗ | ✗ | `FinancialService:145` |
| **Categories and periods** | ✓ | ✗ | ✗ | `SettingsGuard` |
| **Users, activity log** | ✓ | ✗ | ✗ | `UserManagementRepository` |
| **Settings, backup, restore** | ✓ | ✗ | ✗ | `SettingsGuard` |
| Own profile and password | ✓ | ✓ | ✓ | `AccountService` |
| See Net Income on the dashboard | ✓ | **✓** | ✗ (not in the new layout) | `DashboardRepository.Load` |

---

## 4. Questions for the client

Each one has the answer I recommend, so a plain "yes" is enough.

1. **Should only the admin verify, for everything or only for operating expenses?** Today staff can verify income,
   Inventory purchases and bill payments too.
   *Recommended: the admin verifies everything.* One simple rule, and nobody approves their own entry. The cost: the
   owner must check records regularly, or reports will look too low.

2. **"Staff can't edit or delete without approval": fully blocked, or may they make a change that the admin then approves?**
   *Recommended: staff may correct only their **own** operating expense while it is Pending or Rejected. It stays Pending
   until the admin approves it.* Nothing staff change counts without the admin, and no separate request form is needed.
   Deleting stays admin-only. Staff also can no longer flag an approved record as a duplicate.

3. **"Payables and Receivables" forms: new names only, or screens for unpaid balances?** In accounting these words mean
   money **not yet paid**. The current screens list everything, mostly paid.
   *Recommended: name the screens Receivables and Payables, and open each on an **Outstanding** tab (unpaid only, with due
   dates), with an **All transactions** tab beside it.* The client gets the names and the accounting stays right.

4. **What should "My Journal Entries" show for staff?** Staff can't create journal entries, so it would always be 0.
   *Recommended: leave it off the staff dashboard and show "My expenses waiting for approval" instead.* Letting staff write
   journal entries is a bigger change with more risk to the books.

5. **Are these status names right?** Pending = waiting for the admin. Approved = checked, now counts. Rejected = sent back
   with a reason. Posted = journal entries only.
   *Recommended: yes.* For income and expenses, Approved and Posted are the same moment in LenSync, so two names would confuse.

6. **Removing Settings > Accounting: where should categories and month closing go?** It is the only place for both.
   *Recommended: remove the section, and keep two small ones: **Categories** and **Accounting periods**.* Move the fiscal
   year to General. Hide Cash/Accrual (reports always use Cash) and tax (nothing uses it yet). Move the equipment threshold
   to Fixed Assets.

7. **Credit terms for income: does the Billing System record the number of days?**
   *Recommended: Billing sends the terms, and LenSync uses a default (for example 30 days) when it sends none.* The due date is
   counted from the invoice date. For expenses, staff type the days and LenSync fills in the due date. Older records stay
   without terms.

8. **System information: delete it, or update it automatically?** The list asks for both.
   *Recommended: keep it, and refresh it by itself every minute.* It does change (database status, last backup, time). Fixed
   details such as the .NET version can go. We assume this does **not** mean the app installing its own updates.

9. **Which camera icon?** There are six.
   *Recommended: remove the one in the left sidebar, above the user's initials, along with the one on the login screen and
   in the logo preview.* They only appear while no studio logo is uploaded. The small ones beside Fixed Assets can get a
   different icon.

10. **Restore from a "file, not zip": is one LenSync backup file all right?**
    *Recommended: yes, a single file ending in `.lensync` that still contains the receipts.* A plain database file would lose
    the attached receipts.

11. **"Revenue Today": approved amounts only, or also what is still waiting?**
    *Recommended: show the approved total, with the waiting amount under it, for example "₱0.00 · ₱3,500.00 pending".*
    Otherwise staff see ₱0.00 for most of the day. The Today chart will have two bars (revenue and expenses), because LenSync
    stores the date of a payment, not the hour.

12. **"Categories activity under users": do you mean grouping the activity log by type (Add, Edit, Delete, Other)?**
    *Recommended: yes, as a filter above the log.* Every change is already recorded.

13. **Remove automatic logout completely?** On a shared PC, someone could then save records under another person's name.
    *Recommended: yes, as requested, and ask staff to log out.* Removing only the setting would leave the 15-minute logout on.

14. **Does "remove Clear" also cover the Clear button on search filters?**
    *Recommended: no.* Remove it only from Add Operating Expense; on the lists it resets the search and loses no typed data.

15. **Ask "Are you sure you want to cancel?" every time, or only when something was typed?**
    *Recommended: only when something was typed or changed.* The same question should appear when the window is closed with X.

---

## 5. Proposed order

Draft only. **Not** added to PHASES.md.

### Phase 11: Client revision 4 (draft)

**11.0 Before coding**
- [ ] Client answers questions 1–15; add the new staff dashboard mockup to `docs/mockups/`
- [ ] Back up the live database
- [ ] Update REPORT_RULES.md, SPEC.md and the CLAUDE.md roles table **first** (the rules say code follows the documents)

**11.1 Database** (one migration, also in schema.sql and seed.sql)
- [ ] `005_client_revision_4.sql`: rejected columns (S2); credit terms and due dates, with the updated
      `v_invoice_balances` (1); rename account 6040 and its category (3); auto-logout set to 0 (13)
- [ ] Test it on a copy that has a **closed month**, and run it twice
- [ ] Restore: refuse or warn when the backup is from an older schema (finding 4)

**11.2 Permissions** (the dashboard and statuses depend on these)
- [ ] S2: verify is admin-only for income, expenses and payments, in the repositories **and** the screens
- [ ] S2: Reject with a reason
- [ ] S3: staff can't flag a verified record; staff correct their own Pending / Rejected expense
- [ ] Change Phase4, Phase5 and Phase75 tests that expect staff to verify; extend the Phase10 role matrix

**11.3 Small removals** (independent, quick to show the client)
- [ ] 3 (check the new name on every screen), 6, 9, 10, 11, 12, 13, 17

**11.4 Forms and Settings**
- [ ] 4: shared "Are you sure you want to cancel?" check in the base dialogs, including X and Edit
- [ ] 7: new Categories and Accounting periods sections, then remove Accounting
- [ ] 8 + 15: System information refreshes itself; fixed details removed
- [ ] 16: `.lensync` backup file; old `.zip` files still restore
- [ ] 14: activity groups

**11.5 Credit terms, then the two screens**
- [ ] 1: terms on Add Operating Expense; import from Billing and Inventory; overdue receivables
- [ ] 2: Receivables and Payables with an Outstanding tab (needs the due dates from 1)

**11.6 Reports**
- [ ] 5: Revenue vs. Expenses report (screen, history, Excel, PDF, print)
- [ ] 5: the dashboard chart opens it for admins
- [ ] Test: its totals equal the Income Statement and the dashboard for the same dates

**11.7 Staff dashboard** (last: needs 11.2 statuses, 11.5 names, 11.6 chart)
- [ ] S1: Today's Overview, My Recent Transactions with status, Notifications, two Today charts
- [ ] Net Income is neither shown to staff nor loaded for them

**11.8 Finish**
- [ ] `Phase11Tests.vb`; re-run all suites and the Accounting goals check
- [ ] Check every changed screen as Admin and Staff at 1366×768 and 1920×1080
- [ ] USER_MANUAL.md, new screenshots, rebuild `LenSync_User_Manual.docx`; tick PHASES.md

**Why this order:** 2 needs 1 (due dates), and S1 needs S2 (statuses). 11.3 can be done at any time.

### Other things found (not on the client's list)

- USER_MANUAL 9.2 and CLAUDE.md say services and packages are edited in Settings. No such screen exists.
- Renaming the category "Other Operating Expenses" or "Other Income" changes where unknown imports go: the import looks
  them up **by name** (`IntegrationService.vb:35, 366, 635`) and otherwise uses the first active category.
- Settings > Accounting says the tax type and rate "are printed on reports" (`ucSettingsAccounting.vb:52`). No report code
  reads them.
- PHASES.md is out of date in two places: the login Clear button is gone, and the dashboard chart is columns, not SplineArea.
- The notifications written for the admin (new sign-up, locked account) are never shown anywhere.
