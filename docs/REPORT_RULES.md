# LenSync — Report rules (Income Statement, Revenue vs Expenses, dashboard and summary cards)

These rules decide what counts in **every** money total LenSync shows: the two Financial Reports (Income
Statement and Revenue vs Expenses), the dashboard tiles and charts, and the Income / Expense summary cards. They are written
here first and the code is built to them. If code and this file disagree, the code is wrong.


> **Approval words (Phase 11.1).** Every income record, expense and bill payment is **Pending**, **Approved** or
> **Rejected**. Approved is stored as `is_verified = 1`, Rejected as `is_rejected = 1` (with `rejected_by`, `rejected_at`,
> `rejection_reason`), Pending is neither. Only the **administrator** approves and rejects. Only Approved records count.
> *Posted* is used for journal entries only.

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
| Expense payment (`expense_payments`, Phase 7.5) | payment `is_verified = 1`, `is_voided = 0`; its bill `is_verified = 1`, `is_deleted = 0`, `is_duplicate = 0`, **not capitalised**; bill's category account is Cost of Services or Operating Expense | the payment's `amount` | the payment's `payment_date` |
| Journal entry line | entry `status = 'Posted'`, line's account is Revenue, Cost of Services or Operating Expense | Revenue: credit − debit; expenses: debit − credit | `entry_date` |

Never counted:

- **Pending** transactions (imported or typed in but not approved yet).
- **Rejected** transactions and payments (sent back by the administrator). They are already decided, so the warning bar
  below doesn't list them; a rejected income record isn't part of receivables either, like a likely duplicate.
- **Likely duplicates** (`is_duplicate = 1`) until someone unflags them.
- **Soft-deleted** rows (`is_deleted = 1`).
- **Draft** and **Void** journal entries.
- Lines on Asset / Liability / Equity accounts (they are the balancing side of an adjustment, not
  income or expense).
- **Pending, rejected or voided payments**, and payments of a Pending, Rejected, deleted or duplicate bill.
- **Capitalised expenses** (turned into fixed assets, §4a): on neither basis. Their cost reaches the
  P&L only as posted Depreciation Expense.

Not counted but **shown**: the report's warning bar counts the Pending transactions and
payments, likely duplicates and draft journal entries dated inside the period, with a link that lists
them. For expenses the item is the payment (dated `payment_date`): a payment counts as excluded when it
or its bill is Pending, or the bill is flagged as a duplicate.

### Payments against bills (Phase 7.5)

Every bill (`expense_transactions`) can have several payments (`expense_payments`): partial payments are
normal. Paid, balance and payment status are **computed, never typed** (view `v_expense_balances`):

- **paid** = sum of the bill's approved, non-voided payments;
- **balance** = total − paid; **status** = Paid (nothing left), Partially Paid, or Unpaid;
- `pending_amount` = Pending payments, shown as "Pending" (rejected ones are left out); the grid shows the status as recorded
  (`recorded_status`, approved + pending) until the bill itself is approved;
- **Payables** (`v_supplier_payables`, the dashboard tile, Expenses "With balance") = approved bills, not
  deleted or duplicate, with balance > 0. Before Phase 7.5 Pending bills were included too; now only
  approved things count, like everywhere else.

**Credit terms and due dates (Phase 11.3).** Due date = invoice / expense date + `credit_terms_days` (n/30 = 30; 0 = due
on receipt). **Overdue** = the balance still owed once the due date has passed: `overdue_balance` in `v_invoice_balances`
(receivables) and `v_supplier_payables` (payables). Due today isn't overdue, and neither is a record without a due date.
An invoice follows its newest record that has terms. Terms never change a report total.

The **Outstanding** tabs use the same rules: Receivables lists one row per open invoice of `v_invoice_balances`, and Payables
lists the approved bills of `v_supplier_payables`. Payables also lists unpaid Pending bills, outside its total.

Where payments come from:

- **Inventory purchases:** the import turns Inventory's `amount_paid` into the bill's first payment
  (`is_initial = 1`, `source = 'Inventory'`, `source_ref` = the purchase's ref, dated the purchase date),
  with the same skip / duplicate rules as the bill. Later payments are **recorded in LenSync** (Inventory
  only tells us what was paid when the purchase was entered).
- **Operating expenses:** the amount paid typed in Add Operating Expense becomes the first payment
  (`source = 'LenSync'`, dated the expense date). Editing a Pending or Rejected expense replaces it (old payment
  voided with "Replaced by edit", new one recorded); once later payments exist, Edit can't change the
  payment fields.
- **Record payment** (Expenses: right-click a bill, or the Payments tab): Admin and Staff. Amount > 0 and
  ≤ what is left to pay (total − all non-voided payments), dated on or after the bill and not in the
  future, method required, reference required for methods that need one. Not on deleted or duplicate
  bills.

Rules: a new payment is **Pending** and counts only once the administrator approves it. Approving a bill
also approves the payment that came with it. A **rejected** payment is final: it stays as a record, frees the bill's
balance, and the right payment is recorded instead. **Void** is administrator only, with a reason; a payment is
never edited or deleted (database triggers refuse both). Payments dated in a closed period can't be
recorded, approved, rejected or voided. Every step writes `audit_log` (table `expense_payments`), and the bill's
History shows its payments' rows.

### Reversals

A posted entry is never edited; it is cancelled by a **Reversal** entry (debits and credits swapped,
posted, dated the day it is made). Both are Posted, so both count, each on its own date:

- a report whose range holds both the original and the reversal shows them netting to **zero**,
  exactly as if the original had never been posted;
- a report for only the original's period still shows the original. That period may already be
  closed and reported; history is not rewritten. The correction appears in the period it was made.

## 3. Basis: cash only for the statement (accrual is not available yet)

`studio_settings.accounting_method` says Cash or Accrual. The report prints the basis it used.

**Cash basis** (supported): revenue = payments received in the period (`amount_paid` on
`payment_date`); expenses = **approved payments made in the period** (each payment's `amount` on its
`payment_date`, Phase 7.5). A bill bought in October and paid in December counts in December.

**Accrual for expenses** exists in `ReportRules.ExpenseFactsSql(Accrual)`: each approved, not capitalised
bill's `total_amount` on its `expense_date`, paid or not. It is used by tests to compare the bases; the
statement does not offer it because revenue can't be done on accrual yet:

**Accrual basis is not supported for the statement**, because revenue cannot be done correctly from the
data LenSync has:

1. **Billing sends payments, not invoices.** Each `revenue_transactions` row is one payment that
   carries the invoice number, date and total. An invoice billed in the period with no payment yet
   reaches LenSync only if Billing happens to send a zero-payment row. Nothing guarantees it, so
   "billed in the period" would be understated by an unknown amount.
2. **Approval is per payment, revenue would be per invoice.** If one payment of an invoice is
   approved and another is not, there is no correct answer to "does this invoice count?".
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
- `ReportRules.FactsSql(Accrual)` (the whole statement) throws `NotSupportedException`;
  `FinancialService.AccrualAvailable = False`.
- To add accrual later: an `invoices` feed from Billing (one row per invoice with status and
  total, plus credit notes) and approval per invoice. The expense side is ready
  (`ExpenseFactsSql(Accrual)`). Then add accrual revenue facts and drop the restriction in
  `FinancialService.Basis`.

### Cash-basis expenses follow payment dates (gap closed in Phase 7.5)

Before Phase 7.5 expenses had no payment date: `amount_paid` was dated `expense_date`, and a bill paid
later was never counted. Now each payment is its own fact on its own date, so a bill paid in two months
counts in both, by the amount paid in each.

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
| Rent, Electricity, Water, Internet, Salaries, Transportation, Equipment Maintenance, Marketing and Advertising, Office Supplies, Other Operating Expenses | 6000–6990 | Operating Expenses |
| Equipment | 6090 Equipment | Operating Expenses when below the capitalisation threshold; otherwise capitalised (§4a) |
| (depreciation entries) | 6095 Depreciation Expense | Operating Expenses |

"Inventory purchases = Cost of Services" is applied through the categories Inventory uses for
consumables (Photography Supplies). Inventory purchases of equipment or office supplies keep their
own categories. An Inventory category LenSync doesn't know is filed under *Other Operating
Expenses* (Phase 5) and shows in the import summary so the admin can fix the mapping.

## 4a. Equipment as a depreciated asset (Phase 7.5)

A camera is not an expense in the month it is bought; it is used for years.

- **Capitalisation threshold:** `studio_settings.capitalisation_threshold` (default ₱10,000; Fixed Assets > Threshold). Categories
  marked `can_capitalise` (Equipment in the seed) can be capitalised.
- **Capitalise** (administrator, Expenses: right-click the bill): the expense must be approved, not
  deleted or a duplicate, in a category that can be capitalised, at least the threshold, never adjusted,
  not capitalised already, and neither its date nor an approved payment in a closed period. It becomes a
  `fixed_assets` row (FA-000001…): name, category, cost = the bill's total, salvage value, useful life in
  months, depreciation start (first of a month, default the month after purchase), accounts
  1500 Equipment / 1510 Accumulated Depreciation / 6095 Depreciation Expense.
- From then on the expense **is not an expense on either basis** (`ReportRules.NotCapitalised`). Its
  payments still reduce Payables: the studio still owes the supplier.
- **Straight-line:** depreciation due through month *n* of the life = (cost − salvage) × n ÷ life,
  rounded to the centavo, never more than cost − salvage; the last month evens out the rounding.
- **Post depreciation for <month>** (administrator, Fixed Assets): only a month that has ended and is not
  in a closed period. For each active asset: what is due through that month − what active runs already
  cover. Months never run are **caught up** in this run (`months_covered`). It creates a **Draft** journal
  entry (type Depreciation, dated the month's last day, reference `DEP-yyyy-MM`): one Dr 6095 line per
  asset and one Cr 1510 line for the total, plus `depreciation_runs` / `depreciation_run_lines`. It counts
  once posted in Journal Entries.
- **One run per month**, enforced by the database (unique `active_month`). Voiding the draft or posting a
  reversal of the entry makes the run inactive (trigger), and the month can be run again.
- The database refuses lines that would take an asset past cost − salvage, runs in closed months, and
  edits of cost / salvage / life / start once depreciation has run.
- **Dispose** (administrator, date and reason): the asset becomes Disposed and is never depreciated after
  the disposal month. Refused when a run already covers a later month (void / reverse it first). No gain or
  loss entry is made yet (future work).
- **Book value** = cost − depreciation in posted entries (`v_fixed_asset_balances`).
- **Depreciation Expense** (6095) is an Operating Expense account, so it is under Operating Expenses on the
  statement, the dashboard and the Expenses screen (as a journal adjustment). Accumulated Depreciation
  (1510) is an Asset-type (contra) account and never reaches the P&L.
- Dashboard (administrator): "Depreciation not posted for <last month>" when depreciation is due through
  last month that no run covers.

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

## 5a. Revenue vs Expenses (Phase 11.6)

The second report. It answers "what came in, what went out, and which transactions were they?". It uses the **same facts**
as the Income Statement (§2, cash basis, approved only), so for the same dates:

- Total Revenue = the Income Statement's Total Revenue;
- Total Expenses = its Total Cost of Services + Total Operating Expenses;
- Difference = Total Revenue − Total Expenses = its Net Income or Net Loss.

| Part | What it shows |
|---|---|
| Totals | Total Revenue, Total Expenses and Difference, side by side |
| By category | Revenue by category, then expenses by category (Cost of Services accounts first, then Operating Expenses), each with its share of its own side's total ("% of Total") |
| Chart | Revenue and expenses side by side: per day up to 31 days, per week (7 days from the Start date) up to 92, per month up to 3 years, then per year. The columns add up to the totals |
| Transactions | Every fact: date, number, description, category, type (Revenue / Expense), amount. Revenue rows add up to Total Revenue and expense rows to Total Expenses |

- An expense bill paid in parts has one row per payment. A journal entry has one row per income or expense line.
- Double-clicking a category or total lists what is behind it, as on the Income Statement. Double-clicking a transaction
  opens the income or expense record; a journal row opens its entry's lines.
- Excel has the totals, categories and chart on one sheet and the transactions on a second one. PDF and print start the
  transactions on a new page.
- Opened with dates from another screen (the dashboard, Phase 11.7) the report is only **shown**: nothing is written to
  Report History until Generate is pressed.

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

- Every Generate, of either report, saves a row in `report_history` (number `RPT-000001`…): report type, period type,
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
