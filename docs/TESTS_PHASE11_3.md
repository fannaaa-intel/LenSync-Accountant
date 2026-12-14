# Phase 11.3 tests: credit terms

Rules: `REVISION_4_DECISIONS.md`, item 1 and follow-up D.

## What the Billing System has to send

| Field | Type | Meaning |
|---|---|---|
| `credit_terms_days` | whole number, 0 to 365 | Days to pay, counted from the invoice date. 30 = n/30, 0 = due on receipt |

- Every payment of an invoice should carry the same number. If a later payment has a different one, the newest is used.
- If the field is missing, empty or out of range, LenSync uses the terms the invoice already has here. For a new invoice it
  uses **Settings > General > Default credit terms**.
- If Billing uses another name for it, change only `BillingTermsField` in `Services/IntegrationService.vb`.

## Automatic tests

`powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1` rebuilds the test database and runs every suite. The real
database is never touched.

| Suite | Checks | What changed in Phase 11.3 |
|---|---|---|
| Phase 4 | 52 | – |
| Phase 5 | 77 | – |
| Phase 6 | 44 | An export may include columns the screen hides only for lack of room |
| Phase 7 | 105 | – |
| Phase 7.5 | 96 | – |
| Phase 8 | 85 | – |
| Phase 9 | 78 | – |
| Goals | 31 | – |
| Phase 10 | 43 | – |
| **Phase 11** | 124 | 42 new checks for 11.3 |

On 2026-12-14 the suites ran on a separate, temporary MySQL server (same XAMPP version, 10.4.32), because the XAMPP server
had stopped responding.

**Migration 007** was run on a database made from the 11.2 `schema.sql` and `seed.sql`, where September 2026 is closed:

- counts, amounts, receivables, payables and journal totals were the same before and after;
- 120 of 140 income records and 42 of 55 expenses got n/30. The others are in the closed month and weren't touched;
- 33 empty due dates on expenses were filled in, and the 9 that already had one kept it. 7 of those 9 aren't 30 days after the
  expense date, so they show n/30 beside a different due date;
- columns, keys, constraints, views and triggers are the same as in a database made from the new `schema.sql`;
- running it a second time stops at the first statement and changes nothing.

## Manual test

Use the sample data. Log in as `admin` / `Admin@123` (or the password you changed it to), unless it says Staff.

| # | Do this | You should see |
|---|---|---|
| 1 | Settings > General > Credit terms | Default credit terms (days): 30 |
| 2 | Type `abc`, then `400`, and save each time | Refused; the box is marked |
| 3 | Type 15 and save; then look at Settings > Audit Trail | Saved; the entry shows 30 → 15. Put 30 back |
| 4 | Dashboard | Receivables and Payables each show an overdue amount in red |
| 5 | Dashboard > Needs attention | Balances due and Unpaid supplier bills start with the overdue amount |
| 6 | Income, With balance | Terms (n/30, On receipt) and Due Date; overdue dates are red |
| 7 | Income on a small screen (1366 wide) | Method and Paid are hidden to make room; hover over Balance to see them |
| 8 | Open an income record | Credit terms and Due date under Invoice; the Invoice tab shows them too |
| 9 | Income and Expenses: export to Excel and PDF, and print | Terms, Due Date, Method and the overdue total are included |
| 10 | As Staff: Expenses > Add Operating Expense, type 30 in Credit Terms and press Tab | It shows n/30; the due date is 30 days after the expense date and can't be typed |
| 11 | Change the expense date | The due date moves with it |
| 12 | Type 0 in Credit Terms | The due date is the expense date |
| 13 | Empty Credit Terms | The due date can be picked, or left out |
| 14 | Save it with n/30, then open it and use Edit | n/30 and the due date are there; change the terms and the due date follows |
| 15 | Income Statement for November, before and after changing any terms | The same amounts |
