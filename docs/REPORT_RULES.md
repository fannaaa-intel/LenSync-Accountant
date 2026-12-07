# LenSync — Report rules (Income Statement, dashboard and summary cards)

These rules decide what counts in **every** money total LenSync shows: the Financial Reports Income
Statement, the dashboard tiles and charts, and the Income / Expense summary cards. They are written
here first and the code is built to them. If code and this file disagree, the code is wrong.

## 1. One calculation, used everywhere

- `Services/FinancialService.vb` is the only place that computes Revenue, Cost of Services,
  Operating Expenses, Gross Profit and Net Income for a date range.
- It reads one set of "facts" (one row per amount that counts) from `Data/ReportRules.vb`.
  The dashboard, the Income Statement, the drill-downs and the history snapshot all start from
  those same facts, so **the same dates always give the same numbers**.
- Date ranges are inclusive in the UI (Start … End) and half-open in SQL (`>= start AND < end + 1 day`).
- Amounts are `DECIMAL` from the database to the screen; nothing is rounded in between. All totals
  are sums of centavo amounts, so they match to the centavo.

## 2. What counts

| Source | Counts when | Amount | Date |
|---|---|---|---|
| Revenue transaction (from Billing) | `is_verified = 1`, `is_deleted = 0`, `is_duplicate = 0`, `amount_paid > 0` | `amount_paid` | `payment_date` |
| Expense transaction (Inventory purchase or operating expense) | `is_verified = 1`, `is_deleted = 0`, `is_duplicate = 0`, `amount_paid > 0`, category's account is Cost of Services or Operating Expense | `amount_paid` | `expense_date` |
| Journal entry line | entry `status = 'Posted'`, line's account is Revenue, Cost of Services or Operating Expense | Revenue: credit − debit; expenses: debit − credit | `entry_date` |

Never counted:

- **Unverified** transactions (imported or typed in but not checked yet).
- **Likely duplicates** (`is_duplicate = 1`) until someone unflags them.
- **Soft-deleted** rows (`is_deleted = 1`).
- **Draft** and **Void** journal entries.
- Lines on Asset / Liability / Equity accounts (they are the balancing side of an adjustment, not
  income or expense).

Not counted but **shown**: the report's warning bar counts the unverified transactions, likely
duplicates and draft journal entries dated inside the period, with a link that lists them.

### Reversals

A posted entry is never edited; it is cancelled by a **Reversal** entry (debits and credits swapped,
posted, dated the day it is made). Both are Posted, so both count, each on its own date:

- a report whose range holds both the original and the reversal shows them netting to **zero**,
  exactly as if the original had never been posted;
- a report for only the original's period still shows the original. That period may already be
  closed and reported; history is not rewritten. The correction appears in the period it was made.

## 3. Basis: cash only (accrual is not available yet)

`studio_settings.accounting_method` says Cash or Accrual. The report prints the basis it used.

**Cash basis** (supported): revenue = payments received in the period (`amount_paid` on
`payment_date`); expenses = amounts paid, dated `expense_date`.

**Accrual basis is not supported**, because it cannot be done correctly from the data LenSync has:

1. **Billing sends payments, not invoices.** Each `revenue_transactions` row is one payment that
   carries the invoice number, date and total. An invoice billed in the period with no payment yet
   reaches LenSync only if Billing happens to send a zero-payment row. Nothing guarantees it, so
   "billed in the period" would be understated by an unknown amount.
2. **Verification is per payment, revenue would be per invoice.** If one payment of an invoice is
   verified and another is not, there is no correct answer to "does this invoice count?".
3. **No cancellations or credit notes.** A cancelled or reduced invoice cannot be recorded, so
   accrual revenue would keep amounts the studio will never earn.
4. **One invoice total, several possible services.** `invoice_total` is per invoice, so billed
   revenue cannot be split by service when an invoice covers more than one.

What the app does about it:

- `FinancialService.Basis(settings)` always returns **Cash**. If the setting says Accrual, every
  screen (dashboard, Income, Expenses, Financial Reports) still uses cash and says so, so the
  numbers never disagree between screens.
- On Financial Reports the **Accrual** option is greyed out with the note *"Accrual basis isn't
  available yet: Billing sends payments, not a complete list of invoices."*
- The old accrual SQL in `ReportRules` was removed (no half-built path). Asking it for accrual
  throws `NotSupportedException`.
- To add accrual later: an `invoices` feed from Billing (one row per invoice with status and
  total, plus credit notes), verification per invoice, and supplier payments with their own dates
  (see the gap below). Then add the accrual facts to `ReportRules` and drop the restriction in
  `FinancialService.Basis`.

### Known gap in the cash basis (for the Accounting goals check)

Expenses have **no separate payment date**: `amount_paid` is what was paid when the purchase or
expense was recorded, and it is dated `expense_date`. A bill recorded as Unpaid and paid later is
never counted on the cash basis, because LenSync has no supplier-payment record yet. It stays in
Payables. Fixing it needs supplier payments (date, amount, method) from Inventory or entered here.

## 4. Classification: Cost of Services vs Operating Expenses

Never from names in code. Each expense category points to one ledger account
(`expense_categories.account_id`), and the account's `account_type` decides the report section:

- `Cost of Services` → Cost of Services lines (deducted before Gross Profit);
- `Operating Expense` → Operating Expense lines;
- any other type is not an expense and never reaches the Income Statement.

Revenue categories likewise point to `Revenue` accounts. Journal entry lines use their own account.
The schema already had this classification (Phase 1: `ledger_accounts.account_type` with a CHECK
constraint), so no migration was needed for it.

Defaults (seed data, changed in Settings later):

| Category | Account | Section |
|---|---|---|
| Photography Supplies (Inventory purchases of paper, ink, prints, frames) | 5000 Photography Supplies | Cost of Services |
| Rent, Electricity, Water, Internet, Salaries and Wages, Transportation, Equipment Maintenance, Marketing and Advertising, Office Supplies, Other Operating Expenses | 6000–6990 | Operating Expenses |
| Equipment | 6090 Equipment | Operating Expenses (for now) |

"Inventory purchases = Cost of Services" is applied through the categories Inventory uses for
consumables (Photography Supplies). Inventory purchases of equipment or office supplies keep their
own categories. An Inventory category LenSync doesn't know is filed under *Other Operating
Expenses* (Phase 5) and shows in the import summary so the admin can fix the mapping.

**Gap for the Accounting goals check:** equipment (cameras, lenses, lighting) should be a
**depreciated asset**, not an expense in the month it is bought. LenSync has no fixed-asset
register or depreciation yet, so Equipment is expensed when bought. A large camera purchase makes
that month look like a loss.

## 5. The Income Statement

```
Revenue
    <revenue category>                       amount   % of revenue
        <service>                            amount   (sub-lines, add up to the category)
        Journal adjustments                  amount   (only when there are some)
Total Revenue                                amount   100.0%
Cost of Services
    <category on a Cost of Services account> amount   %
Total Cost of Services                       amount   %
Gross Profit                                 = Total Revenue − Total Cost of Services
Operating Expenses
    <category on an Operating Expense account> amount %
Total Operating Expenses                     amount   %
Net Income (or Net Loss)                     = Gross Profit − Total Operating Expenses
```

- % of revenue = line ÷ Total Revenue, one decimal. With no revenue the column shows "—".
- A **net loss** is shown in red with parentheses, e.g. `(₱12,345.00)`, on screen and in PDF,
  Excel (number format with red negatives) and print. Any other negative line (e.g. a category made
  negative by a reclassification) uses the same style. A negative % of revenue is shown the same
  way, e.g. `(31.8%)` in red.
- Lines with no facts are left out; an empty section shows "None in this period".
- Every line, sub-line and total drills down to the facts behind it: the transactions (opens the
  Income or Expense record) and journal lines (entry no., account, description). The drill-down
  rows add up to the line amount. For Gross Profit and Net Income, revenue rows are positive and
  expense rows negative.

## 6. Periods

Period chooser: **Daily, Monthly, Quarterly, Annual, Custom**. It fills Start / End:

- Daily: the chosen day. Monthly: the calendar month of the start date.
- Quarterly and Annual follow the **fiscal year** in `studio_settings` (`fiscal_year_start_month`,
  `fiscal_year_start_day`): Annual = the fiscal year containing the start date; Quarterly = the
  three-month quarter of that fiscal year containing it (Q1 starts on the fiscal year start).
- Custom: any Start ≤ End. Changing the End date switches the period to Custom.
- A **closed period** badge shows when the range touches any Closed accounting period (its numbers
  are final there).

## 7. Report history (saved reports)

- Every Generate saves a row in `report_history` (number `RPT-000001`…): report type, period type,
  start / end, basis used and the basis setting at the time, the five totals, excluded-item counts,
  closed periods touched, who generated it and when, and `report_data` = a JSON **snapshot of every
  line** (label, level, amount, %) **and every fact behind it** (so its drill-downs also show what
  was there then).
- `report_history` rows are never changed or deleted (database triggers, like the audit log).
- View Report History lists, searches (number, period, user) and opens a saved report **exactly as
  saved**; it is not recomputed. "Regenerate with current data" runs the same parameters again and
  saves a new report that refers back to the old one (`regenerated_from_id`).

## 8. Who and audit

- Administrator only. The sidebar button is hidden for Staff; `frmMain` refuses the screen;
  `ucFinancialReports` re-checks `Session.IsAdmin` when it opens; `FinancialService` refuses
  statement, drill-down and history calls for non-admins (`ActionRefusedException`). The dashboard
  totals call is not restricted: Staff see the dashboard.
- `audit_log` rows: **Generate** (report no., parameters, totals), **View** (a saved report opened
  from history), **Export** (Excel / PDF, file name) and **Print** (printer, pages), all on
  `report_history` with the report's id.
