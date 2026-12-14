# LenSync — Photo Studio Accounting Management System

**LenSync** is the system name. It is a desktop accounting system for photo studios in Aparri,
**generic, not built for one studio**. The client's note says that any photo studio in Aparri
should be able to adopt it.

**"Skylar" is a typo.** Wherever the spec or mockups say "Skylar Studio" / "Skylar Photography",
read it as **LenSync**. Never put "Skylar" anywhere in code, UI, database or seed data.

## Branding
- The app title, login screen, window header and About screen show **LenSync**
  (e.g. "LenSync — Accounting Management System").
- The *studio's* own name, logo, address and contact details are separate and come from Settings
  (they appear on reports, printouts and the header subtitle).

## Rules that come from the "any studio" note
- Never hard-code a studio name, logo, address, or contact details. Read them from the
  `studio_settings` table (Settings > General Settings) and show them on the login screen,
  main window header, reports and printouts.
- Services, packages, revenue categories and expense categories are data, managed in
  Settings, not fixed enums in code (seed sensible defaults only).
- One install = one studio = one database. No multi-tenant logic.

## Tech stack
- VB.NET, Windows Forms, .NET Framework 4.8, Visual Studio 2022
  (4.8 is chosen because the built-in WinForms `Chart` control exists there; it does not in .NET 6+).
- XAMPP MySQL/MariaDB, database name `lensync_accounting_db`, default `root` / no password on dev.
- NuGet: `MySql.Data` (DB), `BCrypt.Net-Next` (password hashing), `ClosedXML` (Excel export),
  `PDFsharp-MigraDoc` (PDF export). Add others only when a phase needs them.
- Currency is Philippine Peso (₱), format `₱#,##0.00`.

## Folder layout
```
LenSyncAccounting/
├─ CLAUDE.md                 this file
├─ docs/
│  ├─ SPEC.md                full client spec (converted from the Word file)
│  ├─ PHASES.md              build plan and checklist; tick items as they're done
│  └─ mockups/               UI mockups referenced by SPEC.md
├─ database/
│  ├─ README.md              which files to import; latest version; keep it up to date
│  ├─ full_install/yyyy-mm-dd/   one folder only, dated by the latest change (new laptops)
│  │  ├─ schema.sql          full CREATE script (re-runnable: DROP IF EXISTS, erases data)
│  │  └─ seed.sql            default admin, categories, sample data
│  ├─ update_to_latest.sql   all migrations in one re-runnable file (existing databases); add every new migration to it
│  └─ migrations/yyyy-mm-dd/ NNN_description.sql for changes after Phase 1 (embedded for restores)
├─ LenSyncAccounting.sln
└─ LenSyncAccounting/    the VB.NET project
   ├─ Forms/
   │  ├─ Auth/               frmLogin, frmSignUp, frmForgotPassword
   │  ├─ Main/               frmMain (shell + sidebar), ucDashboard
   │  ├─ Revenue/            ucRevenue, frmRevenueDetails
   │  ├─ Expenses/           ucExpenses, frmAddOperatingExpense, frmExpenseDetails
   │  ├─ Reports/            ucFinancialReports
   │  ├─ Users/              ucUserManagement, frmUserEditor, ucMyAccount
   │  ├─ Settings/           ucSettings + one panel per settings section
   │  └─ Shared/             frmBaseWindow, frmBaseDialog, frmMessage (themed MessageBox)
   ├─ Controls/              RoundedPanel, RoundedButton, RoundedTextBox
   ├─ Models/                plain classes: User, RevenueTransaction, Expense, ...
   ├─ Data/                  Db.vb (connection) + one repository per table group
   ├─ Services/              AuthService, EmailService, AuditService, ExportService,
   │                         BackupService, IntegrationService, NotificationService
   ├─ Helpers/               Session.vb (current user/role), Formatters, Validators, UiTheme
   └─ Resources/
```

## Theme and layout (navy blue, white, gold)
- Navy `#0B1F3A`: sidebar, header bars, primary buttons, main chart series
- Borders/dividers on navy `#1E3558`; secondary blue `#3B5B8C`
- Gold `#C9A227`: active menu item, highlights, accent lines, second chart series, icons on navy
- Dark gold `#8A6A12`: any gold **text** on white (plain gold text on white is unreadable)
- Light gold `#FBF3DC`: warning / highlighted tiles
- White `#FFFFFF` cards and inputs; page background `#F2F4F8`
- Text `#1B2A41`, muted text `#5B6B82`, card borders `#E3E8F0`
- Success `#1F7A4D`, danger `#B4442E` (paid/unpaid, income/expense amounts)
- Font Segoe UI (headings Semibold/Bold). Amounts `₱#,##0.00`.
- Rounded corners: tiles 16–20 px, inputs/buttons 10–12 px. Reusable `RoundedPanel` and
  `RoundedButton` controls (GraphicsPath, double-buffered).
- All colors and fonts live in `Helpers/UiTheme.vb` as named constants. No hard-coded colors in forms.

**Windows:** every main window opens `WindowState = Maximized` and resizes cleanly
(Dock/Anchor/TableLayoutPanel, works at 1366×768 and 1920×1080). Login is maximized too: full navy
background with the login card centered. Pop-up dialogs (Add Operating Expense, details, user editor,
confirmations) stay normal-size `FixedDialog` modals centered on the parent.

**Login look:** must match the login form of the user's other LenSync project (path given by the
user). Read that project only, never modify it. Copy its layout, control order, sizes and wording;
keep this theme's colors if they differ, and report the differences.

**Dashboard: Option B, "Bento Grid"** (chosen design; full spec in docs/PHASES.md Phase 3).
Slim 88 px navy icon sidebar + a 4-column grid of rounded tiles with a big navy Net Income tile.
Since Phase 11.7 there are two layouts in `ucDashboard`: the administrator's (above, with the period switch, Top 3 services
and Needs attention; no Quick actions) and the staff one (`StaffDashboardGrid`: today's approved totals with pending under
them, today's charts, My recent transactions, Notifications; net income is neither shown nor loaded).

## Roles (from the spec note — this overrides mockup image9)
| Screen | Administrator (Owner) | Staff |
|---|---|---|
| Dashboard | ✓ | ✓ |
| Receivables (called Income before Phase 11.4; `AppScreen.Income`, `ucRevenue`) | ✓ | ✓ |
| Payables (called Expenses before Phase 11.4; `AppScreen.Expenses`, `ucExpenses`) | ✓ | ✓ (add; edit only their own Pending/Rejected expense; delete/adjust need admin) |
| Approve / Reject (income, expenses, bill payments) | ✓ | ✗ |
| Financial Reports | ✓ | ✗ |
| User Management | ✓ | ✗ |
| Settings | ✓ | ✗ |
| My Account | (in Settings) | ✓ |

Mockup image9 shows Financial Reports and Activity Logs as "Limited" for Staff; the written note
says Staff cannot open Financial Reports. Follow the note. Enforce roles in two places:
hide the sidebar button **and** re-check `Session.IsAdmin` when the screen opens.

## Data sources
- Revenue comes from the **Billing System**, purchase expenses from the **Inventory System**
  (both are separate systems). Operating expenses (rent, utilities, salaries…) are entered
  manually here via Add Operating Expense.
- All reads from those systems go through `Services/IntegrationService.vb` only. Until the real
  systems are connected, it reads the local staging tables `billing_payments` and
  `inventory_purchases` (filled by seed.sql). Swapping to the real source must touch only that file.
- "Refresh" imports new rows into `revenue_transactions` / `expense_transactions`, skipping
  ones already imported (match on source reference) and flagging likely duplicates.
- Reports and dashboard totals are computed from the database, never typed in by users.
  Only Approved transactions (`is_verified = 1`) and posted journal entries count in Financial Reports.
- Statuses: Pending / Approved / Rejected (`is_rejected = 1`, with a reason); Posted is for journal entries only.

## Coding conventions
- **Always parameterized SQL** (`@param`). No string-concatenated queries.
- Connection string lives in `App.config`, not in code. Open connections with `Using`.
- Passwords: BCrypt hash only. OTP codes: 6 digits, expire in 10 min, single use, stored hashed.
- SMTP credentials go in `studio_settings`/App.config, never in source.
- Every add/edit/delete of a financial record or user writes a row to `audit_log`
  (user, action, table, record id, old → new values, timestamp).
- Prefer soft delete (`is_deleted`) for financial records; deletes require admin.
- Closed accounting periods are read-only.
- Naming: forms `frmXxx`, user controls `ucXxx`, controls prefixed (`btn`, `txt`, `cbo`, `dgv`, `lbl`).
  DB tables snake_case plural; columns snake_case.
- Main window is one shell form (`frmMain`) with a sidebar; screens are UserControls swapped
  into a content panel, not separate pop-up windows.
- UI style follows docs/mockups: light, rounded inputs, card-style KPI tiles, ₱ amounts.

## How to work in this repo
- Read `docs/PHASES.md` first and work on the current phase only. Tick checklist items when done.
- Check `docs/SPEC.md` for field lists and buttons of the screen you're building.
- Any schema change after Phase 1: add `database/migrations/<date>/NNN_description.sql`, update
  schema.sql (and seed.sql if needed), rename their `full_install` folder to the same date, and update `database/README.md`.
  Also embed it in the .vbproj and list it in `Services/SchemaMigrations.vb` (restoring an older backup runs it).
- After changing code, build with MSBuild if available and fix errors before finishing.
