# Phase 10 tests: testing and finishing

One new suite (`tools/tests/Phase10Tests.vb`), a pinned sample-data date for it, new screenshot jobs (login,
staff refusals at 1920, the database down, a freshly installed studio), every suite re-run, and the user
manual (`docs/USER_MANUAL.md`). Everything runs on the **test** database `lensync_accounting_test` (rebuilt
from `schema.sql` + `seed.sql` before each suite); the suites refuse to run against the dev database
`lensync_accounting_db`.

## How to run

| What | Command (from the repo root, in PowerShell) |
|---|---|
| All automated tests | `powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1` |
| Phase 10 only | `... tools\tests\run.ps1 -Only Phase10Tests` (add `-NoBuild` to skip the build) |
| Screenshots | `powershell -ExecutionPolicy Bypass -File tools\render\run.ps1` (all), or `-Only` with the job names below |

Let a run finish: piping it into `Select-Object -First N` stops it part way (exit 255) and can leave the test
database half rebuilt. For a full run, redirect the output to a file.

**The sample data is pinned for Phase 10.** `seed.sql` dates everything relative to the day it is loaded
(`CURDATE()`), so its totals move from day to day. For `Phase10Tests` only, run.ps1 starts the seed with
`SET timestamp = UNIX_TIMESTAMP('2026-12-08 09:00:00')` (`$PinnedSeed`), so MySQL's clock reads that moment while
the seed runs and the sample data is identical on every run. The other suites still load the seed as of today.
Two things still follow the real clock and are checked against SQL rather than a fixed number: overdue payables
(`v_supplier_payables` compares due dates with `CURDATE()`), and anything the app works out from `Date.Today`.

**Last run (2026-12-08):** see [Last run](#last-run) at the end.

## Database changes

None. No migration in this phase; `schema.sql` is unchanged.

## 1. Role matrix

The CLAUDE.md Roles table, checked three ways for every screen in `AppScreen`:

| Screen | Administrator | Staff | Nobody logged in |
|---|:-:|:-:|:-:|
| Dashboard | ✓ | ✓ | ✗ |
| Income | ✓ | ✓ | ✗ |
| Expenses | ✓ | ✓ (edit / delete / adjust / void need admin) | ✗ |
| Journal Entries | ✓ | ✗ | ✗ |
| Fixed Assets | ✓ | ✗ | ✗ |
| Financial Reports | ✓ | ✗ | ✗ |
| User Management | ✓ | ✗ | ✗ |
| Settings | ✓ | ✗ | ✗ |
| My Account | ✓ (inside Settings) | ✓ | ✗ |

1. **The rule** (`AppScreens.IsAdminOnly` / `CanOpen`) gives exactly this table.
2. **The sidebar** (`frmMain` built for each role, its buttons read back): admin = Dashboard, Income, Expenses,
   Reports, Users, Settings; staff = Dashboard, Income, Expenses, My Account.
3. **Navigate re-checks**: as staff, `frmMain.Navigate` to each of the 5 admin screens shows the themed
   "Administrators only" message and stays on the dashboard; the 4 staff screens open.
4. **Each admin screen re-checks when it opens** (Reports, Users, Settings: `IsAllowed`; Journal Entries,
   Fixed Assets: their `_allowed` field): refused for staff, allowed for the admin.
5. **Every admin-only repository / service call refuses staff** (46 calls): Financial Reports (statement,
   generate, drill-down, excluded items, history), Journal (load, post, reverse, void), Fixed Assets (8 calls),
   User Management (14 calls), Settings / Periods / Categories / Backup / Email, expense edit / delete / adjust /
   void payment, resolving a duplicate payment, and exporting the Income Statement. The database fingerprint
   (users, transactions, payments, journal, assets, periods, reports, settings, audit_log) is unchanged afterwards.

## 2. Report totals against the hand calculation

Data: the pinned seed (2026-12-08). Rows that count (docs/REPORT_RULES.md §2): verified, not deleted, not a likely
duplicate, amount paid > 0, cash basis (payment date); expense **payments** on their payment date (the camera,
capitalised as a fixed asset, is left out); Posted journal lines on Revenue / Cost of Services / Operating
Expense accounts. Every row below was listed from the database and added up by hand.

### 2.1 Income Statement, November 2026

**4000 Photography Services Revenue** (payment date, service, amount)
REV-000084 11-01 Prenup 5,000 · REV-000087 11-04 Prenup 2,500 · REV-000090 11-06 Event 3,000 ·
REV-000091 11-06 Event 3,500 · REV-000097 11-08 Product 3,500 · REV-000098 11-09 Portrait 1,500 ·
REV-000099 11-11 Portrait 1,500 · REV-000100 11-11 Event 4,500 · REV-000103 11-13 Event 2,500 ·
REV-000105 11-16 Product 4,500
→ 5,000 + 2,500 + 3,000 + 3,500 + 3,500 + 1,500 + 1,500 + 4,500 + 2,500 + 4,500 = **32,000.00**

**4010 Photo Package Revenue**
REV-000085 11-02 Family Portrait 3,500 · REV-000086 11-03 Family Portrait 3,500 · REV-000088 11-04 Debut 6,000 ·
REV-000089 11-05 Graduation 2,500 · REV-000093 11-06 Wedding Premium 10,000 · REV-000094 11-07 Graduation 2,500 ·
REV-000104 11-14 Christening 3,000 · REV-000106 11-16 Wedding Premium 10,000
→ 3,500 + 3,500 + 6,000 + 2,500 + 10,000 + 2,500 + 3,000 + 10,000 = **41,000.00**

**4020 Prints and Photo Products**
REV-000092 11-06 200 · REV-000096 11-08 150 · REV-000101 11-11 150 → **500.00**

**5000 Photography Supplies** (Cost of Services)
EXP-000032 11-03 Photo printer ink set 4,300 + JE-000001 11-08 line 1 Dr 1,250 (reclassified photo paper)
→ **5,550.00**

**Operating Expenses**

| Account | Rows | Working | Amount |
|---|---|---|---:|
| 6000 Rent | EXP-000031 11-01 Studio rent | 10,000 | 10,000.00 |
| 6020 Water | EXP-000037 11-12 Water bill | 438 | 438.00 |
| 6030 Internet | EXP-000034 11-08 Internet subscription | 1,699 | 1,699.00 |
| 6040 Salaries and Wages | EXP-000039 11-15 Staff salaries, 1st half | 12,500 | 12,500.00 |
| 6080 Office Supplies | EXP-000038 11-14 Receipt booklets 720; JE-000001 line 2 Cr 1,250 | 720 − 1,250 | −530.00 |
| 6090 Equipment | EXP-000033 11-07 Backdrop stand 3,600; EXP-000021 11-26 LED light, later payment 3,900 | 3,600 + 3,900 | 7,500.00 |
| 6095 Depreciation Expense | JE-000004 11-30 camera FA-000001, November | 1,666.66 | 1,666.66 |
| **Total** | | 10,000 + 438 + 1,699 + 12,500 − 530 + 7,500 + 1,666.66 | **33,273.66** |

| | By hand | Report (Phase10Tests §2) | Match |
|---|---:|---:|:-:|
| Total Revenue | 32,000 + 41,000 + 500 = **73,500.00** | 73,500.00 | ✓ |
| Cost of Services | **5,550.00** | 5,550.00 | ✓ |
| Gross Profit | 73,500 − 5,550 = **67,950.00** | 67,950.00 | ✓ |
| Operating Expenses | **33,273.66** | 33,273.66 | ✓ |
| Net Income | 67,950 − 33,273.66 = **34,676.34** | 34,676.34 | ✓ |

All 11 account lines are also compared one by one (no line missing, none extra).

### 2.2 Receivables and payables

Receivables: each invoice's total once, minus every payment, per customer (deleted and likely-duplicate rows left out).

| Customer | Billed | Paid | Balance |
|---|---:|---:|---:|
| Carlo Ramos | 19,000.00 | 6,500.00 | 12,500.00 |
| Hazel Ventura | 22,500.00 | 11,500.00 | 11,000.00 |
| Rogelio Castillo | 9,500.00 | 2,500.00 | 7,000.00 |
| Mark Anthony Garcia | 17,350.00 | 11,350.00 | 6,000.00 |
| Edwin Talosig | 44,200.00 | 41,700.00 | 2,500.00 |
| Vincent Soriano | 22,130.00 | 20,130.00 | 2,000.00 |
| **Total** | | | 12,500 + 11,000 + 7,000 + 6,000 + 2,500 + 2,000 = **41,000.00** |

Payables: verified bills, owed − verified payments.

| Supplier / payee | Bill | Owed | Paid | Balance | Due | Overdue on 2026-12-08 |
|---|---|---:|---:|---:|---|---:|
| Cagayan Paper and Print Trading | EXP-000035 photo frames (Inventory) | 3,450.00 | 0.00 | 3,450.00 | 2026-12-11 | 0.00 |
| Electric cooperative | EXP-000036 electricity bill (operating) | 4,350.00 | 2,000.00 | 2,350.00 | 2026-11-26 | 2,350.00 |
| **Total** | | | | **5,800.00** | | **2,350.00** |

The overdue figure follows the real date (Cagayan's bill becomes overdue after 11 Dec), so the test compares it
with `v_supplier_payables` and with 2,350.00 only when run on 2026-12-08.

### 2.3 Dashboard tiles, "This month" on 2026-12-08

| Tile | Rows (verified only) | By hand | Dashboard |
|---|---|---:|---:|
| Total Revenue | REV-000136 3,500 · 137 480 · 138 4,000 · 139 1,500 · 140 150 (REV-000135 7,000 is unverified) | **9,630.00** | 9,630.00 |
| Cost of Services | EXP-000050 12-02 ink set 2,150 | **2,150.00** | 2,150.00 |
| Operating Expenses | EXP-000036 12-03 electricity, later payment 2,000 · EXP-000051 12-04 paper 540 (rent and internet unverified; JE-000002 is a Draft) | **2,540.00** | 2,540.00 |
| Net Income | 9,630 − (2,150 + 2,540) | **4,940.00** | 4,940.00 |
| Same days last month (1–8 Nov) | revenue 45,850 · cost 5,550 · operating 10,000 + 1,699 − 1,250 + 3,600 = 14,049 | net **26,251.00** | 26,251.00 |
| Receivables / Payables | §2.2 | **41,000.00 / 5,800.00** | 41,000.00 / 5,800.00 |
| Needs attention | unverified income 28, expenses 10; likely duplicates 1 + 1; Draft journal entries 1 | | 28 / 10 / 1 / 1 / 1 |

These run before anything opens the Income or Expenses screen: opening them syncs with Billing / Inventory and
imports the 4 + 1 rows the seed leaves waiting, which raises the "to verify" counts.

## 3. Fresh install with the example data

The user's decision (2026-12-08): a new studio starts **with** the example data, there is no empty seed. Every
suite already begins from a freshly created database (`schema.sql` + `seed.sql`), so this is what a fresh install
gets.

### 3.1 What the seed contains (checked by Phase10Tests §3a)

| Logins | Password | Role / status | Notes |
|---|---|---|---|
| `admin` | `Admin@123` | Administrator, Active | asked to change the password at first login |
| `staff1` | `Staff@123` | Staff, Active | Liza Ramirez |
| `staff2` | `Staff@123` | Staff, Active | Paolo Agustin, 1 failed login try |
| `staff3` | `Staff@123` | Staff, **Pending** | Andrea Cruz, waiting for approval; cannot log in |

| Sample data | Count |
|---|---|
| Billing payments (staging table `billing_payments`) | 144, of which 4 not imported yet |
| Inventory purchases (staging table `inventory_purchases`) | 25, of which 1 not imported yet |
| Income records (`revenue_transactions`) | 140 |
| Expense records (`expense_transactions`) | 53 (52 before Phase 11.1 added a Rejected sample) |
| Journal entries | 4 (3 Posted, 1 Draft) |
| Fixed assets | 1 (mirrorless camera, depreciated Oct and Nov) |
| Accounting periods | 4 (September 2026 Closed; October to December Open) |
| Revenue / expense categories, services, packages, chart of accounts | seeded defaults, editable in Settings |

The same tables are in the user manual (`docs/USER_MANUAL.md` §1), with the advice to change the admin password
and the studio details before real use.

### 3.2 A new studio name and logo everywhere (Phase10Tests §3b)

Settings › General is saved with the name **"Aparri Lens & Light Studio"** (an `&` on purpose), a new address and a
new logo, then each place is read back:

| Place | Checked |
|---|---|
| Login screen | brand card name + logo, footer text (and the footer label keeps the `&`) |
| Main window | title bar, header caption, studio badge in the sidebar |
| Financial Reports | the screen's header caption |
| Export header | `ExportHeader.Load` gives the new name, address and logo |
| Income Statement → Excel | cell A1 = the new name, the sheet has the logo picture |
| Income Statement → PDF | the page text contains the new name, the page has an image |
| Income Statement → Print | the print document's header lines carry the new name (printed to a preview controller) |

The old name and logo are put back afterwards. The `fresh_1366_*` screenshots show the same thing on screen.

## 4. Database offline

The app is pointed at a dead port (`127.0.0.1:3399`, connect timeout 3 s) at run time; MySQL itself keeps
running for the other tools. Phase10Tests §4 runs inside a real message loop and records every themed message,
every notice bar, any native Windows message box and any unhandled exception.

| What | Expected and seen |
|---|---|
| `Db.TestConnection`, `AuthService.Login` | fail with the friendly text "Cannot reach the MySQL server. Open the XAMPP Control Panel and click Start next to MySQL, then try again." |
| Login screen | the early warning notice on open; pressing Log in shows the same notice; no crash |
| Each screen opened offline, as admin: Dashboard, Income, Expenses, Journal Entries, Fixed Assets, Financial Reports (Generate pressed), User Management, every Settings section (System Info shows the red status row), My Account | a notice bar / themed message with the database text, the screen stays usable |
| The same for staff: Dashboard, Income, Expenses, My Account | same |
| `frmMain` navigating every screen while offline | no crash, no unhandled exception |
| Saves after the database goes away: every Settings section's Save, My Account Save changes and Change password (admin and staff), Add Operating Expense → Save Expense | the themed database message; nothing half-saved |
| Unhandled exceptions / native message boxes | **none** |

## Changes to the test tools

- `tools/tests/run.ps1`: `Phase10Tests` added to the default list; `$PinnedSeed` loads the seed at
  2026-12-08 09:00 for that suite only (see "How to run").
- `tools/render/Render.vb`:
  - a `login` target, which renders the login form at the stage size;
  - an `:offline` flag (dead-port connection string);
  - the Income view captures instead of failing when offline;
  - `:scroll` now scrolls the screens' ContentScroller. The screens no longer use AutoScroll, so the old
    `AutoScrollPosition` call had left every `*_scroll` shot unscrolled.
- `tools/render/run.ps1`:
  - the new jobs below;
  - "fresh" jobs that save a new studio name, address and logo (`tools/render/fresh_logo.png`) for the run and put
    the old ones back afterwards;
  - `System.Configuration.dll` referenced.
- The earlier suites are unchanged.

## Screenshots

`tools/render/run.ps1`: 142 jobs, all exit 0. Every 1366×697 shot was looked at (1366×768 minus the taskbar), plus the new
1920 ones.

| New job | Shows |
|---|---|
| `login_1366`, `login_1920` | the login screen at both sizes |
| `staff_1920_reports_refused`, `staff_1920_journal_refused`, `staff_1920_settings_refused` | staff sent to an admin screen: "Administrators only", back on the dashboard |
| `offline_1366_login`, `offline_1366_dashboard`, `offline_1366_income`, `offline_1366_account` | the database down |
| `fresh_1366_login`, `fresh_1366_dashboard`, `fresh_1366_reports`, `fresh_1366_settings_general`, `fresh_1366_staff_income` | a studio renamed to "Aparri Lens & Light Studio" with a new logo |

The user manual's pictures are copies of these renders in `docs/manual/images/`.

### Found and fixed

| Found | Fix |
|---|---|
| Login at 1366: the studio card at the bottom was cut off | Harness only: frmLogin sizes itself to this PC's screen on Load, so the render now sets the stage size again after `Show` (and through Win32 for 1920, which is wider than this screen). The app itself is right. |
| Fresh install: the login footer showed "Aparri Lens  Light Studio" (the `&` read as a keyboard shortcut) | `lblFooter.UseMnemonic = False`; Phase10Tests now checks it |
| Settings › Audit Trail at 1366: the Description column cut off mid-word, search hint cut | Activity grid minimum widths 620 → 494 px; hint shortened to "Search description or record" |
| Offline: the Income / Expenses tiles and the dashboard's "Needs attention" rows kept saying "Loading…" under the error | they say "Not loaded" once the load has failed |
| Offline: My Account inside Settings showed its load error only in a header that Settings hides | the error also shows in the profile card |
| `*_scroll` shots not scrolled | Harness fix (above) |
| Two build warnings (BC42305, orphan XML comment) in ucRevenue / ucExpenses | comment removed; the build is clean |

### Looked at and left as they are

- Grid cells and long subtitles end in "…" when the text is longer than the column (e.g. Expenses at 1366:
  "Updated 11:…" next to five header buttons). The whole text is in the details panel or appears at 1920.
- Login at 1366×768 with the DEV MODE banner **and** an error notice: the right-hand pane gets a slim scroll bar
  to reach the footer. Without the DEV MODE banner (email set up) it fits.
- No horizontal scroll bar on any screen at 1366 (the harness prints `hbar False` for each).

## Last run

2026-12-08, `tools\tests\run.ps1` (all suites, each on a freshly rebuilt test database), exit 0:

| Suite | Checks | Failures |
|---|---:|---:|
| Phase4Tests | 50 | 0 |
| Phase5Tests | 76 | 0 |
| Phase6Tests | 44 | 0 |
| Phase7Tests | 105 | 0 |
| Phase75Tests | 96 | 0 |
| Phase8Tests | 85 | 0 |
| Phase9Tests | 77 | 0 |
| GoalsTests | 31 | 0 |
| **Phase10Tests** | **43** | **0** |
| **Total** | **607** (564 earlier + 43) | **0** |

MSBuild rebuild of the solution: 0 warnings, 0 errors. Screenshots: 142 render jobs, all exit 0.
