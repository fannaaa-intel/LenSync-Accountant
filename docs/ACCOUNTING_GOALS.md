# Accounting goals check: evidence

First pass, after Phase 7 (2026-12-07). The checklist is in docs/PHASES.md › Accounting goals check.
Second pass: Phase 10 (2026-12-08), see the box below.

> **Phase 10 re-run (2026-12-08): all 11 goals PASS.** Full run of every suite: Phase 4 50, Phase 5 76,
> Phase 6 44, Phase 7 105, Phase 7.5 96, Phase 8 85, Phase 9 77, Goals 31, **Phase 10 43**: **607 checks,
> 0 failures**. What Phase 10 adds to the evidence:
> - **Goal 4 (Income Statement by hand), now with fixed numbers.** Phase10Tests loads the seed with the clock
>   pinned to 2026-12-08, so the hand calculation in docs/TESTS_PHASE10.md §2 is the same on every run:
>   November 2026 Revenue 73,500.00 − Cost of Services 5,550.00 = Gross Profit 67,950.00 − Operating Expenses
>   33,273.66 = **Net Income 34,676.34**, each of the 11 account lines asserted. (The figures in §4 below are from
>   the first pass's seed day and have since moved; GoalsTests still recomputes them on every run.)
> - **Goal 3.** Receivables 41,000.00 (6 customers) and payables 5,800.00 (2 suppliers) asserted per customer /
>   supplier and against the dashboard tiles.
> - **Goal 9 (staff).** A role matrix over every screen (rule, sidebar, Navigate, each screen's own re-check) and
>   46 admin-only repository / service calls refused for staff with nothing changed (Phase10Tests §1).
> - **Goal 10.** The Income Statement's Excel / PDF exports and its printout carry a newly saved studio name and
>   logo (Phase10Tests §3).
> - No accounting rule changed in Phase 10; its code fixes are display only (error and "Not loaded" texts, the
>   login footer's `&`, the Audit Trail grid's column widths).

> **Phase 11.9 re-run (2026-12-14, client revision 4): all 11 goals still PASS** (GoalsTests 31 of 31; every suite in
> docs/TESTS_PHASE11.md). Since revision 4 "verified" is called **Approved**, only the administrator approves, rejected
> records count nowhere, and the Income and Expenses screens are called Receivables and Payables. The text below keeps the
> words used at the time.

**Data:** the test database `lensync_accounting_test`, rebuilt from `schema.sql` + `seed.sql` on 2026-12-07.
Seed dates are relative to the day it is loaded, so on another day the IDs and amounts below shift.
`tools/tests/GoalsTests.vb` works them out again and prints them on every run.

**How to re-run:** `powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1`
(Phase 4: 50, Phase 5: 76, Phase 6: 44, Phase 7: 105, Phase 7.5: 96, Phase 8: 85, Phase 9: 77, Goals: 31,
Phase 10: 43 checks).
`-Only GoalsTests` runs only this check.

> **Phase 7.5 update (2026-12-08).** The two ADD NOW gaps are done (payments against bills, equipment as a
> depreciated asset; docs/ACCOUNTING_GAPS.md). GoalsTests now traces expenses through their **payments**
> (cash basis = verified payments on their payment date) and computes payables from `expense_payments`.
> All goals still PASS. The figures in §2–§4 below are from the first pass (2026-12-07); the values that
> changed, and why, are listed in **docs/TESTS_PHASE75.md** ("Changes to the earlier suites"). In short:
> Payables ₱15,500.00 → **₱5,800.00** (overdue ₱8,250.00 → ₱2,350.00): the seed's payments settle part of the
> Electric cooperative bill and all of the LED light, and unverified bills are no longer payables;
> November Operating Expenses gain the LED light's ₱3,900.00 second payment and ₱1,666.66 of camera
> depreciation (27,707.00 → 33,273.66 on the current seed); transaction numbers moved up by one (the camera
> purchase is imported first).

| # | Goal | Result | Evidence |
|---|---|---|---|
| 1 | Every peso of income is traceable | **PASS** | GoalsTests §1, below |
| 2 | Every peso of expense is traceable | **PASS** | GoalsTests §2, below |
| 3 | Receivables / Payables per customer / supplier, match the dashboard | **PASS** | GoalsTests §3, below |
| 4 | Income Statement correct (checked by hand) | **PASS** | GoalsTests §4 + the working below; Phase10Tests §2 (fixed numbers, TESTS_PHASE10.md §2) |
| 5 | Corrections never overwrite history | **PASS** | Phase 5 §4–7, §9; Phase 4 §5–6; triggers |
| 6 | Only verified / posted reach reports; unverified flagged on the dashboard | **PASS** | Phase 7 §2, §7; GoalsTests §6 (new) |
| 7 | Closed periods can't be changed by anyone | **PASS** (re-opening controlled since Phase 9) | Phase 4 §3; Phase 5 §8; Phase 9 §7; triggers |
| 8 | No duplicate imports; duplicates flagged | **PASS** | Phase 4 §1–2, §6; Phase 5 §1 |
| 9 | Staff can record but can't see Reports, Users, Settings | **PASS** (real Users screen in Phase 8, real Settings screen in Phase 9) | Phase 7 §14; Phase 8 §1; Phase 9 §1; GoalsTests §5; Phase 4 §5, Phase 5 §2 |
| 10 | Backup, restore and export | **PASS** (backup + tested restore in Phase 9) | Phase 6 (44 checks); Phase 7 export checks; Phase 9 §9 |
| 11 | POS gap list written | **PASS** (both ADD NOW gaps done in Phase 7.5) | docs/ACCOUNTING_GAPS.md |

**FAIL: none.**

---

## 1. Income traceability

Path: `billing_payments` (Billing staging, read only through `IntegrationService`) → `revenue_transactions`
(linked by `billing_payment_id`, same `source_ref`) → Income Statement account line → service sub-line →
drill-down row (`ReportFact` source *Income*, source_id = revenue id). Report: November 2026, Monthly.

| Billing row | Revenue transaction | Report line (Nov) | Service sub-line | Drill-down |
|---|---|---|---|---|
| billing_payments #87, BP-10087, INV-02056, ₱2,500.00, 2026-11-03 | #87 REV-000087, ₱2,500.00 | Photography Services ₱27,000.00 | Prenup Photoshoot ₱2,500.00 | REV-000087 ₱2,500.00 |
| billing_payments #85, BP-10085, INV-02068, ₱3,500.00, 2026-11-01 | #85 REV-000085, ₱3,500.00 | Photo Packages ₱41,000.00 | Family Portrait ₱7,000.00 | REV-000085 ₱3,500.00 |
| billing_payments #92, BP-10092, INV-02074, ₱200.00, 2026-11-05 | #92 REV-000092, ₱200.00 | Prints and Photo Products ₱500.00 | ID and Passport Photos ₱500.00 | REV-000092 ₱200.00 |

All pesos, not just the samples:

```sql
-- 0 rows: every revenue row points to its Billing row with the same ref, amount, date and invoice total
SELECT COUNT(*) FROM revenue_transactions r LEFT JOIN billing_payments b ON b.id = r.billing_payment_id
WHERE r.is_deleted = 0 AND (b.id IS NULL OR b.source_ref <> r.source_ref OR b.amount_paid <> r.amount_paid
      OR NOT (b.payment_date <=> r.payment_date) OR b.invoice_total <> r.invoice_total);
```

November income facts in the report = ₱68,500.00 = the Billing payments behind them (₱68,500.00).
On screen: Financial Reports → Generate (November) → double-click the line → `frmReportLineDetails` →
**Open record** → `frmRevenueDetails`, which shows the source reference.

## 2. Expense traceability

| Kind | Source | Transaction | Report line (Nov) | Drill-down |
|---|---|---|---|---|
| Inventory purchase | inventory_purchases #13, IP-05013, PO-3113, ₱4,300.00 paid, 2026-11-02 | #13 EXP-000031 "Photo printer ink set" (Photography Supplies) | Photography Supplies ₱5,550.00 (Cost of Services) | EXP-000031 ₱4,300.00 |
| Operating expense | entered by **admin**, receipt AR-RENT-3 | #34 EXP-000030 "Studio rent", ₱10,000.00, 2026-11-01 | Rent ₱10,000.00 | EXP-000030 ₱10,000.00 |
| Posted adjustment | expense_adjustments #1 (Reclassification) on #11 EXP-000027 (photo paper, ₱1,250.00, 2026-10-24, filed under Office Supplies) | journal_entries #1 **JE-000001**, Posted, 2026-11-07 | line #1 5000 Dr 1,250.00 → Photography Supplies ₱5,550.00; line #2 6080 Cr 1,250.00 → Office Supplies −₱530.00 | JE-000001 +₱1,250.00 and −₱1,250.00 (nets to 0) |

All pesos: 0 Inventory rows whose staging link, ref, total, paid or date differ, and 0 operating rows without
`created_by` (GoalsTests §2 SQL). Each add / edit / verify / adjust also writes an `audit_log` row (Phase 5 §9).

## 3. Receivables and payables (independent SQL)

Receivables **without** `v_invoice_balances`: each invoice's total counted once, minus every payment,
per customer (deleted and likely-duplicate rows left out):

```sql
SELECT c.customer_name, c.billed, p.paid, c.billed - p.paid AS balance
FROM (SELECT customer_name, SUM(invoice_total) AS billed
      FROM (SELECT DISTINCT invoice_no, customer_name, invoice_total FROM revenue_transactions
            WHERE is_deleted = 0 AND is_duplicate = 0) i GROUP BY customer_name) c
JOIN (SELECT customer_name, SUM(amount_paid) AS paid FROM revenue_transactions
      WHERE is_deleted = 0 AND is_duplicate = 0 GROUP BY customer_name) p ON p.customer_name = c.customer_name
WHERE c.billed - p.paid <> 0;
```

| Customer | Billed | Paid | Balance |
|---|---:|---:|---:|
| Carlo Ramos | 19,000.00 | 6,500.00 | 12,500.00 |
| Hazel Ventura | 22,500.00 | 11,500.00 | 11,000.00 |
| Rogelio Castillo | 9,500.00 | 2,500.00 | 7,000.00 |
| Mark Anthony Garcia | 17,350.00 | 11,350.00 | 6,000.00 |
| Edwin Talosig | 44,200.00 | 41,700.00 | 2,500.00 |
| Vincent Soriano | 22,130.00 | 20,130.00 | 2,000.00 |
| **Total** | | | **41,000.00** |

Each customer = `v_invoice_balances`; none overpaid. Billing's own staging rows for the imported
payments also give ₱41,000.00. **Dashboard Receivables tile = ₱41,000.00.**

Payables per supplier / payee (owed − paid, without `v_supplier_payables`):

| Supplier / payee | Owed | Paid | Balance | Overdue |
|---|---:|---:|---:|---:|
| Electric cooperative (operating) | 12,950.00 | 8,600.00 | 4,350.00 | 4,350.00 |
| Lensworks Equipment Trading | 11,500.00 | 7,600.00 | 3,900.00 | 3,900.00 |
| North Luzon Camera Center | 21,150.00 | 17,350.00 | 3,800.00 | 0.00 |
| Cagayan Paper and Print Trading | 11,970.00 | 8,520.00 | 3,450.00 | 0.00 |
| **Total** | | | **15,500.00** | **8,250.00** |

Each supplier = `v_supplier_payables`. Inventory's own staging rows ₱11,150.00 + operating ₱4,350.00 = ₱15,500.00.
**Dashboard Payables tile = ₱15,500.00, overdue ₱8,250.00.** (The Income / Expenses screen totals = the
dashboard: Phase 4 §7, Phase 5 §5.)

After Phase 7.5 (paid = verified payments; verified bills only):

| Supplier / payee | Owed | Paid | Balance | Overdue |
|---|---:|---:|---:|---:|
| Cagayan Paper and Print Trading | 3,450.00 | 0.00 | 3,450.00 | 0.00 |
| Electric cooperative (operating) | 4,350.00 | 2,000.00 | 2,350.00 | 2,350.00 |
| **Total** | | | **5,800.00** | **2,350.00** |

Inventory's own rows (total − paid there − later payments recorded here) ₱3,450.00 + operating ₱2,350.00
= ₱5,800.00 = `v_supplier_payables` = **dashboard Payables tile**.

## 4. Income Statement for November 2026, by hand

Raw rows that count (REPORT_RULES §2): verified, not deleted, not a likely duplicate, amount paid > 0,
dated in November; plus Posted journal lines on P&L accounts.

**Revenue: 4000 Photography Services Revenue** (payment date, service, amount)
REV-000087 11-03 Prenup 2,500 · REV-000090 11-05 Event 3,000 · REV-000091 11-05 Event 3,500 ·
REV-000097 11-07 Product 3,500 · REV-000098 11-08 Portrait 1,500 · REV-000099 11-10 Portrait 1,500 ·
REV-000100 11-10 Event 4,500 · REV-000103 11-12 Event 2,500 · REV-000105 11-15 Product 4,500
→ 2,500 + 3,000 + 3,500 + 3,500 + 1,500 + 1,500 + 4,500 + 2,500 + 4,500 = **27,000.00**

**Revenue: 4010 Photo Package Revenue**
REV-000085 11-01 Family Portrait 3,500 · REV-000086 11-02 Family Portrait 3,500 · REV-000088 11-03 Debut 6,000 ·
REV-000089 11-04 Graduation 2,500 · REV-000093 11-05 Wedding 10,000 · REV-000094 11-06 Graduation 2,500 ·
REV-000104 11-13 Christening 3,000 · REV-000106 11-15 Wedding 10,000
→ 3,500 + 3,500 + 6,000 + 2,500 + 10,000 + 2,500 + 3,000 + 10,000 = **41,000.00**

**Revenue: 4020 Prints and Photo Products**
REV-000092 11-05 200 · REV-000096 11-07 150 · REV-000101 11-10 150 → 200 + 150 + 150 = **500.00**

**Cost of Services: 5000 Photography Supplies**
EXP-000031 11-02 Photo printer ink set (Inventory) 4,300 + JE-000001 line 1 Dr 1,250 → **5,550.00**

**Operating Expenses**

| Account | Rows | Working | Amount |
|---|---|---|---:|
| 6000 Rent | EXP-000030 11-01 Studio rent | 10,000 | 10,000.00 |
| 6020 Water | EXP-000036 11-12 Water bill | 438 | 438.00 |
| 6030 Internet | EXP-000033 11-08 Internet subscription | 1,699 | 1,699.00 |
| 6040 Salaries and Wages | EXP-000038 11-15 Staff salaries, 1st half | 12,500 | 12,500.00 |
| 6080 Office Supplies | EXP-000037 11-13 Receipt booklets 720; JE-000001 line 2 Cr 1,250 | 720 − 1,250 | −530.00 |
| 6090 Equipment | EXP-000032 11-06 Backdrop stand | 3,600 | 3,600.00 |
| **Total** | | 10,000 + 438 + 1,699 + 12,500 − 530 + 3,600 | **27,707.00** |

| | By hand | Generated report | Match |
|---|---:|---:|---|
| Total Revenue | 27,000 + 41,000 + 500 = **68,500.00** | 68,500.00 | ✓ |
| Cost of Services | **5,550.00** | 5,550.00 | ✓ |
| Gross Profit | 68,500 − 5,550 = **62,950.00** | 62,950.00 | ✓ |
| Operating Expenses | **27,707.00** | 27,707.00 | ✓ |
| Net Income | 62,950 − 27,707 = **35,243.00** | 35,243.00 | ✓ |

Every account line in the report also equals its hand total (GoalsTests §4, added up row by row in VB,
not with SQL `SUM`). Left out of November and counted in the report's warning: 27 unverified + 1
likely-duplicate payments, 8 unverified + 1 likely-duplicate expenses (the seed leaves the second half
of November unverified on purpose).

**Phase 7.5:** November also has a **Depreciation Expense** line (₱1,666.66, the camera, JE-000004) and the
Equipment line includes the LED light's second payment (₱3,900.00, paid 26 Nov). See docs/TESTS_PHASE75.md.

**Observation (not a fail):** Office Supplies is **negative** in November. The photo paper was bought on
24 Oct and counted in October. Its reclassification JE-000001 is dated 7 Nov, so November gives the ₱1,250
back. That is the rule in REPORT_RULES §2 ("the correction appears in the period it was made"). It is
correct, but it looks odd on a one-month statement. When the original's period is still open, the
adjustment form could default the entry date to the expense's own date. **Done in Phase 7.5:** the
adjustment's default date is the expense's date when its period is open, otherwise today
(`ExpenseRules.DefaultAdjustmentDate`, tested in Phase75Tests §1).

## 5. Corrections never overwrite history

| Rule | Evidence |
|---|---|
| Adjustments are journal entries | Phase 5 §4 "Adjust creates a Draft journal entry; totals don't move"; "its lines balance and credit Accounts Payable" |
| Posted entries reversed, not edited | Phase 5 §6 "a direct UPDATE is refused by the trigger (error 1644)", "Void is refused", "Post is refused"; §7 "original + reversal lines net to zero per account", "a second reverse is refused"; trigger `trg_journal_bu`, `trg_jel_*`; Phase 7 "post and reverse an adjustment" |
| Deletes are soft | Phase 4 §6 "row is soft-deleted with who / when / why"; Phase 5 "both are soft-deleted (row kept, is_deleted = 1, who / why)", "a verified expense can't be deleted"; triggers `trg_revenue_bd` / `trg_expense_bd` refuse `DELETE` |
| Everything is in the audit log | Phase 5 §9 "audit_log has Add / Edit / Delete / Verify / Flag Duplicate / Adjust / Post / Reverse / Void rows", "journal_entries has Add / Post / Reverse / Void audit rows"; Phase 4 "each imported row has an Import audit row", Verify / Flag / Unflag history; audit log append-only (`trg_audit_bu` / `trg_audit_bd`). User changes are audited in Phase 8. |

## 6. Only verified / posted records reach reports; unverified flagged

- Phase 7 §2: report totals = independent SQL (verified, not deleted, not duplicate; Posted journals only).
- Phase 7 §7: an unverified expense, a soft-deleted one, a Draft and a Void journal entry don't change the
  report and are counted in its warning; verifying / posting does change it.
- GoalsTests §6 (**new**): the dashboard's *Needs attention* shows 28 income · 8 expense to verify and
  1 · 1 likely duplicates = SQL. After Refresh (4 income + 1 expense imported) the counts rise by exactly
  that much, and this month's report totals don't move (the 4 are counted in the warning: 0 → 4).

## 7. Closed periods

- Phase 4 §3 (as **admin**): Flag / Verify / Unflag on a September (Closed) row refused with the
  closed-period message; the row is unchanged; no audit row; "the database trigger also refuses a direct
  update (error 1644)". Phase 4 §9: the same message on the Income screen.
- Phase 5 §8 (as **admin**): Verify, UpdateOperating and AddOperating dated in the closed month refused;
  posting a draft while its month is closed refused.
- Database: `fn_period_is_closed` + `trg_revenue_*`, `trg_expense_*`, `trg_journal_*` refuse insert / update
  for everyone, including direct SQL.
- **Re-opening (Phase 9, 2026-12-08): controlled.** Only the administrator closes and re-opens periods
  (Settings > Accounting Periods, `PeriodRepository`). Periods close in order and only after their last day;
  re-opening needs a reason (at least 5 characters), goes latest-closed first, records `reopened_by`,
  `reopened_at` and `reopen_reason` on the row and writes a "Reopen Period" audit row. The database enforces
  the same rules for direct SQL: `trg_periods_bu` refuses Closed → Open without who / when / why, or while a
  later period is closed, and refuses changing a closed period's dates; `trg_periods_bd` refuses deleting a
  closed period; `trg_periods_bi` refuses overlaps (Phase 9 §7, all error 1644). The older suites' clean-up
  statements now fill in those columns.

## 8. Duplicates

- Phase 4 §1: "second refresh imports 0 and skips all"; §2: a staging copy with a new source ref is
  imported **and flagged** as a likely duplicate; §6: admin resolves it (soft delete).
- Phase 5 §1: the same for Inventory ("second refresh imports 0", copy flagged).
- Schema: `UNIQUE (source_system, source_ref)` / `UNIQUE (source, source_ref)`.
- Flagged rows never reach reports (Phase 7 §2) and show on the dashboard (GoalsTests §6).

## 9. Staff restrictions

- Can record: Phase 4 §5 (staff verifies, flags, unflags), Phase 5 §2 (staff adds an operating expense
  and verifies; refused Edit / Delete / Adjust / Post).
- Financial Reports: Phase 7 §14: statement, drill-down, history and export refused; the sidebar hides it;
  the screen re-checks the role; no report saved by staff. **PASS**.
- Users, Settings (and Journal Entries): GoalsTests §5 (**new**): `AppScreens.CanOpen` is false for staff
  (it is the first thing `frmMain.Navigate` checks), the sidebar adds those buttons only for admins
  (`frmMain`, `If Session.IsAdmin`), and the screen itself (`ucPlaceholder` until Phase 8 / 9) re-checks
  and shows "Administrators only". **Refusal PASS.**
- **User Management: PASS (Phase 8, 2026-12-08).** The real screen replaced the placeholder. GoalsTests §5:
  `ucUserManagement.IsAllowed` is false for staff, `UserManagementRepository.LoadPage` refuses them, and staff
  reach My Account (their own row only). Phase 8 §1: all 15 repository calls refuse staff with nothing changed,
  and the screen's exports are admin-only (`RequiresAdmin`, `SourceTable`).
- **Settings: PASS (Phase 9, 2026-12-08).** GoalsTests §5 uses the real `ucSettings` (`IsAllowed` false, no
  section shown) and `SettingsRepository.GetAll` refuses staff. Phase 9 §1: all 23 Settings calls
  (settings, periods, categories, backup / restore, test email) refuse staff with nothing changed; the Audit
  Trail and its export are admin-only.

## 10. Backup, restore, export

- **Export: PASS.** Phase 6 (44 checks): Income, Expenses and Journal Entries to Excel and PDF, reopened
  with ClosedXML / PDFsharp (studio header from settings, ₱ formats, totals, header row repeated, friendly
  errors on locked files, audit row per export, Staff refused Journal export). Phase 7: the Income Statement
  to Excel / PDF, audited on its `report_history` id. Sample files: `tools/samples/` (not committed).
- **Backup / restore: PASS (Phase 9, 2026-12-08).** Phase 9 §9: Back up now writes one file (`.lensync` since Phase 11.8; database.sql from
  mysqldump with triggers and routines, the attachments folder, manifest.txt with every table's row count).
  The dump is loaded with mysql.exe into a **fresh database** (`lensync_accounting_restore_test`): all 30
  tables' row counts match the manifest and the 33 triggers exist. Then data is changed and the backup is
  restored over the test database: row counts match again, the later changes are gone, the triggers exist
  and still fire (UPDATE audit_log refused), `AuthService.Login` works, the attachments folder is the
  backup's, and the history shows the safety backup and the Restore row. Scheduled backups: IsDue / NextDue
  cases in Phase 9 §8.

## Bugs found and fixed in this pass

None. Nothing failed; no code under `LenSyncAccounting/` was changed. Added `tools/tests/GoalsTests.vb`
(28 checks) and registered it in `tools/tests/run.ps1`.

Phase 7.5 re-run: GoalsTests §2–§4 rewritten to compute from `expense_payments` (the old payment columns
were removed); 28 checks, 0 failures.

Phase 9 re-run (2026-12-08): GoalsTests §5 now opens the real Settings screen; goals 9 and 10 PASS. Phase 5 and
Phase 7.5 clean-up statements that re-open a period now set `reopened_by` / `reopened_at` / `reopen_reason`
(the new trigger refuses a bare `status = 'Open'`). 31 checks, 0 failures.

Phase 10 re-run (2026-12-08): GoalsTests unchanged, 31 checks, 0 failures; Phase10Tests (43 checks) adds the
fixed-number hand check, the role matrix and the fresh-install branding checks (box at the top).
