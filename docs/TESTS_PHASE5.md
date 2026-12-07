# Phase 5 tests: Expense Monitoring and Journal Entries

Two scripts plus a manual pass. Both scripts work on the **test** database
`lensync_accounting_test` and refuse the dev database `lensync_accounting_db`.

## How to run

Prerequisites: XAMPP MySQL running, Visual Studio 2022 (MSBuild + Roslyn `vbc`).
Paths can be overridden with the `MSBUILD` and `MYSQL` environment variables.

| What | Command (from the repo root, in PowerShell) |
|---|---|
| All automated tests (Phase 4 + 5) | `powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1` |
| Phase 5 only | `... tools\tests\run.ps1 -Only Phase5Tests` |
| Keep the changed test DB afterwards | `... tools\tests\run.ps1 -Keep` |
| Without rebuilding the app | `... tools\tests\run.ps1 -NoBuild` |
| All screenshots | `powershell -ExecutionPolicy Bypass -File tools\render\run.ps1` |
| Some screenshots | `... tools\render\run.ps1 -Only admin_1366_journal,admin_dlg_adjust` |

- `tools/tests/run.ps1` builds the solution, compiles each suite (`Phase4Tests.vb`, `Phase5Tests.vb`)
  against the built exe, and runs each one on a **freshly rebuilt** test database (`schema.sql` +
  `seed.sql`, database name swapped). At the end it rebuilds the test database again so it is left in
  the seeded state (`-Keep` skips that). Exit code / thrown error = number of failures.
- `-Only` takes a comma-separated list and now works through `-File` too.
- Phase 5 tests point `AttachmentService.Root` at a temporary folder and delete it afterwards, so the
  real attachments folder is never touched.
- Neither script copies `smtp.secret.config`. `bin/` and `out/` are git-ignored.

Seeded starting state (seed run on 2026-12-07; numbers move with the date): 50 expense rows
(EXP-000001..050), IP-05024 (last 2 days) waiting in staging, EXP-000044 flagged as a duplicate of
EXP-000043, JE-000001 Posted (reclassifies EXP-000027), JE-000002 Draft (EXP-000045), September 2026
closed. Imports and operating expenses older than 21 days or 3–6 days old are verified; the ones in
between are unverified. The tests read rows, numbers and dates from the database, so they hold
whatever day the seed is run.

## Automated cases (`tools/tests/Phase5Tests.vb`, 76 checks)

| # | Area | Checks |
|---|---|---|
| 1 | Refresh from Inventory | 1st imports the waiting row(s), 2nd imports 0; a staging copy of the newest purchase as IP-99999 imports 1 and flags 1, as a duplicate of the original |
| 2 | Staff | staff1 refused (`Only the administrator…`) for UpdateOperating, SoftDelete, CreateAdjustment and journal Post. staff1 adds an operating expense with a PNG receipt: unverified, created_by = staff1, number = `document_sequences.next_no` (and the sequence moves on), `attachment_path` relative (`receipts/yyyy-MM/EXP-…`), file copied under the attachments root. staff1 verifies the imported row; verifying twice and verifying a flagged duplicate are refused |
| 3 | Edit / delete rules (admin) | Edit refused on an Inventory row and on a verified row; same values → "Nothing was changed."; a real edit with a new PDF receipt saves, **keeps the old receipt file**, and the Edit audit row lists only changed fields. Flag + soft delete (reason required; who / why stored); a verified row can't be deleted; once verified, the new expense can't be edited |
| 4 | Adjust | Amount correction (+₱150 against 2000 Accounts Payable) on a verified, paid operating expense → Draft JE linked to the expense + `expense_adjustments` row; 2 balanced lines; expense row unchanged; dashboard Expenses / Net income unchanged; a second adjustment is refused while the draft waits; Journal Entries (Draft) lists it as postable; dashboard "draft journal entries" count matches the table |
| 5 | Post | status Posted; for Today / Week / Month / Year: expense page Total Expenses = period strip = dashboard Expenses; Month: Expenses +150, Net income −150; journal adjustments show on the page; Payables = dashboard Payables; the expense's book amount includes the adjustment |
| 6 | Posted is frozen | direct `UPDATE journal_entries` → MySQL error 1644 (trigger); Void and a second Post refused |
| 7 | Reverse | reason required; creates a posted Reversal entry linked to the original; original + reversal lines net to zero per account; totals back to before; a 2nd reverse and reversing the reversal are refused |
| 8 | Closed periods | September 2026: Verify, UpdateOperating and AddOperating (dated in September) refused with the friendly message naming the period; no audit row. A new draft, then the current month closed by SQL: Post refused with "… December 2026, a closed accounting period … can't be posted"; still Draft; month reopened; the draft is then voided; posting a void entry is refused |
| 9 | Audit trail | expense_transactions has Add, Edit, Delete, Verify, Flag Duplicate, Adjust, Post, Reverse and Void rows from this run; journal_entries has Add / Post / Reverse / Void; history of the new expense = Add/staff1, Edit/admin, Verify/admin |
| 10 | Tabs and search | Operating tab only operating rows, Inventory tab only inventory rows; search by receipt no. finds the new expense; `%` is literal |

Phase 4 (`Phase4Tests.vb`, 50 checks) still passes. Its UI section now ignores the Refresh summary
audit row, because the Income screen imports from Billing when it opens.

## Screenshots (`tools/render/run.ps1`)

New jobs: `admin_1366_expenses_inventory`, `admin_1920_expenses_operating`, `staff_1920_expenses_year`,
`admin_1366_journal`, `admin_1920_journal`, `staff_1366_journal_refused`, `admin_dlg_addexpense`,
`staff_dlg_addexpense`, `admin_dlg_expdetails` (+ `_source`, `_adj`), `staff_dlg_expdetails`,
`admin_dlg_adjust`. Dialog sizes: Add / Edit 826 × 668, Details 926 × 649, Adjust 826 × 680
(all under 700 px, so they fit a 768 px screen).

Fixed after looking at them:
- Expenses summary band at 1366: titles "Unpaid (Payables)" → "Payables", "Highest Category" →
  "Top Category"; Partially Paid and Payables show the amount owed / overdue first; `StatBand` drops
  the secondary note when detail + note don't fit (no amount cut in half; the tooltip has both).
- Journal Entries: KPI tiles were cut off at the bottom (100 → 124 px); minimum card height lowered so
  1366 × 697 needs no scroll bar; shorter search placeholder.

## Manual UI checks

Run the app against the dev database (or a copy). Tick each one.

**Layout**
- [ ] Expenses opens from the sidebar inside the main window; 1366 × 768: no horizontal scroll bar,
      all seven summary figures readable, long names end in "…" with a tooltip.
- [ ] 1920 × 1080: the band, list and grid stretch.
- [ ] Journal Entries (Expenses › Journal Entries): no sidebar item of its own, **Expenses stays lit**;
      Back to Expenses and Close work.

**Filters**
- [ ] Filters button: Category, Payment method, Payment status and Review as chips; the count badge
      and the removable chips under the bar match; Reset all / Clear filters do one reload.
- [ ] At 1366 × 768 the panel fits on screen (it scrolls instead of running off the bottom).

**Refresh from Inventory**
- [ ] Press Refresh: responsive, then a notice with imported / skipped / flagged. Press again: 0 imported.
- [ ] New rows are gold (Unverified) and not in Total Expenses until verified.

**Add / Edit Operating Expense**
- [ ] Every field from SPEC; the EXP- number preview; required fields marked.
- [ ] Paid / Partially Paid / Unpaid: Amount Paid and Payment Method enable as expected.
- [ ] Attach a JPG / PNG / PDF; a .txt is refused; a text file renamed to .png is refused ("doesn't look like a real PNG"); > 10 MB refused.
- [ ] Save: the receipt is copied to `%ProgramData%\LenSync\Attachments\receipts\yyyy-MM\` (or the
      `AttachmentsFolder` appSetting); Details › Receipt › Open receipt opens it.
- [ ] Edit (admin, unverified operating only) with a new receipt: the new one shows; the old file
      stays in the folder.
- [ ] A date in September 2026: refused with the closed-period message.

**Actions**
- [ ] Details tabs: Details, Purchase record (imported) or Receipt (operating), Adjustments, History.
- [ ] Verify several rows; Flag / Unflag; Delete (admin, reason, only unverified/flagged rows).
- [ ] Adjust (admin, verified rows): Category / Amount / Category and amount; preview lines balance;
      Create Draft Entry → Journal Entries shows it as Draft; totals unchanged.
- [ ] Journal Entries: Post the draft → totals change; Reverse it (reason) → new Reversal entry,
      totals back; Void a draft (reason) → status Void, never counts.
- [ ] Posted entries: no edit anywhere; Void disabled; Post disabled.

**Staff (log in as staff1)**
- [ ] Expenses: Add, Verify, Flag, Unflag work; no Edit / Delete / Adjust / Journal Entries.
- [ ] Opening Journal Entries any other way (dashboard) is refused.

**From the dashboard**
- [ ] Total Expenses tile → Expenses with the dashboard's period; Payables tile and "unpaid supplier
      bills" → bills with a balance, all dates; "journal entries to post" (admin) → Journal Entries.
- [ ] Quick actions: Refresh from Inventory → Expenses opens and refreshes once; Add operating
      expense → Expenses with the Add dialog open.

## Backups

Receipts live outside the database, in the attachments folder. A backup of the database alone does
not include them: back up `%ProgramData%\LenSync\Attachments` (or the `AttachmentsFolder` setting)
with it. Edits that replace a receipt keep the old file, so the folder only grows.
