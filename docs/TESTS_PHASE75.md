# Phase 7.5 tests: payments against bills, fixed assets and depreciation

One new suite, the earlier suites re-run (some rewritten), and screenshots. Everything runs on the **test**
database `lensync_accounting_test` (rebuilt from `schema.sql` + `seed.sql` before each suite) and refuses
the dev database `lensync_accounting_db`. The rules being tested are in `docs/REPORT_RULES.md` (§2 "Payments
against bills", §3, §4a).

## How to run

| What | Command (from the repo root, in PowerShell) |
|---|---|
| All automated tests | `powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1` |
| Phase 7.5 only | `... tools\tests\run.ps1 -Only Phase75Tests` (add `-NoBuild` to skip the build) |
| Screenshots | `powershell -ExecutionPolicy Bypass -File tools\render\run.ps1` (all), or `-Only` with the job names below |

`Phase75Tests` was added to run.ps1's default list.

**Last run (2026-12-08):** Phase 4 50, Phase 5 76, Phase 6 44, Phase 7 105, **Phase 7.5 96**, Goals 28:
**399 checks, 0 failures**. Before Phase 7.5: 303 checks, 0 failures.

## Automated cases (`tools/tests/Phase75Tests.vb`, 96 checks)

| # | Area | What is checked |
|---|---|---|
| 1 | Rules without the database | `StatusFor`; `ExpenseRules.DefaultAdjustmentDate` (expense date when its period is open; today when closed; today when the expense is dated after today); straight-line arithmetic (60,000 over 36 months: 1,666.67 / 3,333.33 to date, 60,000.00 at month 36 and 40, 0 before the start); a 36-month schedule adds to 60,000.00 and ends at the salvage value; catch-up of 3 months in one line; a line never passes cost − salvage |
| 2 | Seed | the Electric cooperative bill is Partially Paid, paid = its verified payments; a bill fully paid by two payments (Inventory's first + one recorded here); the camera FA-000001 has 3,333.33 accumulated, book value 64,666.67, last posted = last month; nothing due; the camera's expense is a fact on neither basis; payables = independent SQL |
| 3 | Record / verify / void a payment | refused: more than left to pay, dated before the bill, in the future, no method, GCash without reference, zero; staff records 1,000.00 → paid and balance unchanged, 1,000.00 "to verify", payables and this month's expenses unchanged, dashboard counts it; staff verifies → paid +1,000, balance −1,000, payables −1,000, this month's Operating Expenses +1,000 (by payment date), dashboard = report; verifying twice refused; staff can't void; void needs a reason; void restores everything and keeps the row; the database refuses deleting a payment, changing its amount and an overpayment inserted directly; audit rows Record Payment / Verify / Void, shown in the bill's history; with last month closed: a payment dated there is refused, a payment there can't be voided, a payment dated today on last month's bill is fine |
| 4 | Cash vs accrual | for the last two months: `ExpenseFactsSql(Cash)` = verified payments dated in the month, `ExpenseFactsSql(Accrual)` = verified bills dated in the month (independent SQL); the bases differ last month; `FactsSql(Accrual)` throws, `AccrualAvailable = False`, `Basis("Accrual") = Cash`; last month's statement has Depreciation Expense 1,666.66 under Operating Expenses; dashboard = report |
| 5 | Inventory import | a new staging purchase (15,000, 5,000 paid) is imported with one initial payment (5,000.00, source Inventory, same ref and date, unverified); refreshing again skips it; verifying the bill verifies that payment (Partially Paid, balance 10,000.00) |
| 6 | Operating expenses | the amount paid becomes one initial payment; editing it voids the old one ("Replaced by edit…") and records the new one; with a later payment, Edit can't change the payment fields or bring the amount below the payments, but other fields still save |
| 7 | Capitalise | refused below the threshold, for a category that can't be capitalised, for an unverified expense, for staff (also Fixed Assets and Post depreciation refused for staff); salvage ≥ cost and a start not on the 1st are refused; capitalised: this month's expenses drop by its 5,000.00 payment, payables unchanged; a later 4,000.00 payment lowers payables but adds no expense; capitalising twice, Adjust and Flag duplicate are refused; Capitalise audit row |
| 8 | Depreciation runs | this month (not over), last month (already run) and a closed month are refused; the database refuses a second active run for a month and a line past cost − salvage; reversing the two seeded entries makes 3,333.33 due again and the dashboard says "Depreciation not posted for <last month>" (admin only); the plan catches both months up in one line (2 months); the Draft entry: type Depreciation, last day of the month, `DEP-yyyy-MM`, Dr 6095 / Cr 1510 3,333.33; a second run is refused while it is active; drafts don't change book value; posting it restores 64,666.67 and adds 3,333.33 to last month's Depreciation Expense; two months ago has nothing left; Depreciate audit rows |
| 9 | Dispose | staff refused; reason required; the camera can't be disposed before a month already depreciated; the new asset is Disposed with date and reason, the database refuses changing or deleting it, and no later run includes it; Dispose audit row |
| 10 | Dashboard | "Unpaid supplier bills" count and amount = verified bills with a balance by independent SQL; payments to verify = independent SQL |

## Changes to the earlier suites, and every changed expected value

`amount_paid`, `balance`, `payment_status` and `payment_method_id` were removed from
`expense_transactions` (they are computed from `expense_payments`, view `v_expense_balances`). Every query
in the old suites that read them was rewritten to compute from `expense_payments` with independent SQL.

### GoalsTests (28 checks, same count)

| Check | Before | After | Why |
|---|---|---|---|
| §2 Inventory traceability | inventory_purchases → expense_transactions (`amount_paid` compared) → report line → drill-down by expense id | inventory_purchases → expense_transactions → **expense_payments** (the first payment: amount = Inventory's `amount_paid`, same date, `source = 'Inventory'`, same `source_ref`) → report line → drill-down by **payment id** (`line_id`) | Cash-basis expense facts are now one row per payment. |
| §2 operating traceability | EXP-000030 "Studio rent" ₱10,000.00 | EXP-000031 "Studio rent" ₱10,000.00, through its payment PAY-000031 | Same rent; transaction numbers moved up by one because the seed now imports the camera purchase (IP-05000) first. |
| §2 "every Inventory row links to its staging row" | compared `p.amount_paid = e.amount_paid` | compares Inventory's `amount_paid` (capped at the total) with the bill's initial payment(s) from Inventory with the same ref and date | Column moved to `expense_payments`. |
| §3 payables, independent SQL | owed − paid over every non-deleted, non-duplicate bill, per supplier | the same per **verified** bill, paid = verified, non-voided payments; only bills with a balance | Only verified things count (REPORT_RULES §2); payables now match that rule. |
| §3 payables per supplier | Electric cooperative 4,350.00 (overdue); Lensworks Equipment Trading 3,900.00 (overdue); North Luzon Camera Center 3,800.00; Cagayan Paper and Print Trading 3,450.00; **total 15,500.00, overdue 8,250.00** | Electric cooperative **2,350.00** (overdue); Cagayan Paper and Print Trading 3,450.00; **total 5,800.00, overdue 2,350.00** | Electric: the seed's ₱2,000.00 payment (PAY, dated 5 days ago). Lensworks (LED light IP-05008, 7,900.00): the seed's second payment of ₱3,900.00 pays it off. North Luzon 3,800.00 was the unverified speedlight bill IP-05021 (6,800.00 − 3,000.00): unverified bills are no longer payables. |
| §3 "Inventory's own rows + operating" | 11,150.00 + 4,350.00 | 3,450.00 + 2,350.00 | Inventory side = staging total − staging paid − later payments recorded here, verified bills only. |
| §4 November statement, Equipment line | 3,600.00 (1 row) | **7,500.00 (2 rows)** | The LED light's ₱3,900.00 second payment is dated in November; cash basis counts it then. |
| §4 November statement, new line | — | **Depreciation Expense 1,666.66** (Operating Expense) | The seeded camera's November depreciation (JE-000004, posted). The camera itself (₱68,000.00 in September) is not an expense. |
| §4 November totals | Operating Expenses 27,707.00, Net 40,243.00 | Operating Expenses **33,273.66**, Net **34,676.34** | 27,707.00 + 3,900.00 + 1,666.66 = 33,273.66. Revenue and Cost of Services unchanged. |
| §4 raw rows SQL | `e.amount_paid` on `expense_date` | verified, non-voided payments of verified, not capitalised bills, on `payment_date` | REPORT_RULES §2. |

### Phase7Tests (105 checks, same count, same results)

| Check | Before | After | Why |
|---|---|---|---|
| §2 "warning counts what was left out" (independent SQL) | expense rows unverified or duplicate with `amount_paid > 0`, by `expense_date` | non-voided **payments** whose payment or bill is unverified, or whose bill is a duplicate, bill not deleted or capitalised, by `payment_date` | The excluded item for an expense is now the payment. The count happened to stay 4 for the checked month. |
| §8 picking a fully paid operating expense | `e.payment_status = 'Paid'` | the bill's computed status from `v_expense_balances` is Paid | Column removed. |
| `ExpenseSum` (independent statement totals) | `SUM(e.amount_paid)` on `expense_date` | `SUM(p.amount)` of verified, non-voided payments of verified, not capitalised bills on `payment_date` | REPORT_RULES §2. Totals still equal the report to the centavo. |

### Phase5Tests (76 checks, same count)

| Check | Before | After | Why |
|---|---|---|---|
| §1 picking a verified, fully paid operating expense | `e.payment_status = 'Paid'` | status from `v_expense_balances` | Column removed. |
| §9 history of the edited expense | `Add/staff1, Edit/admin, Verify/admin` | `Add/staff1, Record Payment/staff1, Void/admin, Edit/admin, Record Payment/admin, Verify/admin, Verify/admin` | The bill's History now also lists its payments. The expense was added as Paid (its payment is recorded with it); the edit changed the amount of a Paid bill, so the payment was replaced (old one voided, new one recorded); Verify verified the bill and the payment that came with it. |

### Phase4Tests, Phase6Tests

No change (50 and 44 checks). They don't read the removed columns.

## Screenshots (`tools/render/run.ps1`, written to `tools/render/out/`)

| Job | Who / size | Shows |
|---|---|---|
| `admin_1366_assets`, `admin_1920_assets` | Admin 1366×768 / 1920×1080 | Fixed Assets: KPI tiles, register, the camera's schedule (Oct and Nov posted, then planned) |
| `admin_1366_assets_export` | Admin 1366 | Export menu (register and schedule: Excel, PDF, Print) |
| `staff_1366_assets_refused`, `staff_1920_assets_refused` | Staff 1366 / 1920 | Fixed Assets refused ("Administrators only"), dashboard stays |
| `admin_1366_dashboard_scroll`, `staff_1366_dashboard_scroll`, `*_dashboard` | Admin / Staff 1366 and 1920 | Needs attention: Depreciation row (admin only), unpaid bills from payment balances |
| `admin_1366_expenses`, `staff_1366_expenses_year` | Admin / Staff | Fixed Assets header button (admin only), status from payments |
| `admin_1366_expenses_payverify` | Admin 1366 | Expenses opened with the "Payment to verify" filter |
| `admin_dlg_payment`, `admin_1920_dlg_payment`, `staff_dlg_payment`, `staff_1920_dlg_payment` | Admin / Staff | Record payment on EXP-000036 (2,350.00 left) |
| `admin_dlg_expdetails_payments`, `admin_1920_…`, `staff_dlg_expdetails_payments`, `staff_1920_…` | Admin / Staff | Payments tab (Void payment only for admin) |
| `admin_dlg_capitalise`, `admin_1920_dlg_capitalise` | Admin | Capitalise (threshold lowered to ₱5,000 for the screenshot only, then restored) |
| `admin_dlg_capitalise_refused` | Admin | Capitalise refused: below the ₱10,000 threshold |
| `admin_dlg_depreciation`, `admin_1920_dlg_depreciation` | Admin | Post depreciation with a plan (as if a month later) |
| `admin_dlg_depreciation_done` | Admin | Post depreciation for last month: already run |
| `admin_dlg_asset`, `admin_dlg_asset_schedule`, `admin_dlg_dispose` | Admin | Asset details, schedule tab, Dispose dialog |

Dialogs are fixed-size modals, so they look the same at both screen sizes. Staff never reach the
Capitalise, Post depreciation, asset or Dispose dialogs (the menu items and screen are admin only and
the repository refuses them, as the suite checks).

## Manual pass

1. As **staff1**, Expenses → right-click the Electric cooperative bill → **Record payment** → 1,000.00 Cash.
   The row stays Partially Paid; Payments tab shows the payment "To verify". Verify it: balance drops by 1,000.00;
   the dashboard's Payables tile and Expenses (this month) change by the same amount.
2. As **admin**, Payments tab → **Void payment** with a reason: everything returns; the row stays (Void).
3. Admin → Expenses → **Fixed Assets** → **Post depreciation…** → the month list starts at last month
   ("already run" for the seed). Journal Entries → reverse the latest depreciation entry → Fixed Assets shows
   it due again and the dashboard shows "Depreciation not posted for …"; Post depreciation creates the Draft;
   post it in Journal Entries.
4. Import a staging purchase of Equipment ≥ ₱10,000 (Refresh from Inventory), verify it, right-click →
   **Capitalise as fixed asset…**: the month's expenses drop; Payables don't.
