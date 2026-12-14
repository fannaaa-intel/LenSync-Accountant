# Phase 11.4 tests: Receivables and Payables screens

Rules: `REVISION_4_DECISIONS.md`, item 2.

## What each tab lists

| Tab | Rows | Total |
|---|---|---|
| Receivables > Outstanding | One row per unpaid or partly paid **invoice**, approved or not | = Receivables on the dashboard |
| Payables > Outstanding | Approved **bills** with something left to pay | = Payables on the dashboard |
| | Unpaid **Pending** bills, in gold | Left out until approved; the footer shows them separately |
| All transactions | Every record, with all the filters the screens had before | – |

- Both Outstanding tabs are sorted by due date, soonest first. Rows without a due date come last.
- Days Overdue counts from the due date. Due today isn't overdue.
- On Receivables > Outstanding, Approve and Reject act on every Pending record of the selected invoices, never on rejected ones.
- A payment on an approved bill is still approved in the bill's Payments tab (right-click > Payments).

## Automatic tests

`powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1` rebuilds the test database and runs every suite. The real
database is never touched.

| Suite | Checks | What changed in Phase 11.4 |
|---|---|---|
| Phase 4 | 52 | – |
| Phase 5 | 77 | – |
| Phase 6 | 44 | Export file, sheet and title names say Receivables / Payables |
| Phase 7 | 105 | – |
| Phase 7.5 | 96 | – |
| Phase 8 | 85 | – |
| Phase 9 | 78 | – |
| Goals | 31 | – |
| Phase 10 | 43 | – |
| **Phase 11** | 177 | 53 new checks for 11.4 |

On 2026-12-14 the suites ran on a separate, temporary MySQL server (same XAMPP version, 10.4.32).

## Manual test

Use the sample data. Log in as `admin` / `Admin@123` (or the password you changed it to), unless it says Staff.

| # | Do this | You should see |
|---|---|---|
| 1 | Look at the sidebar | Receivables and Payables; no Income or Expenses |
| 2 | Open Receivables | It opens on Outstanding, soonest due first; overdue dates and days are red |
| 3 | Compare the footer with the dashboard's Receivables tile | The same amount and overdue amount |
| 4 | Type a customer's name in Search | Only their open invoices; the footer says how many of the total |
| 5 | Double-click an invoice | Its payments, total, paid and balance |
| 6 | Select a gold (Pending) invoice and press Approve | Its Pending records are approved; the row turns white |
| 7 | All transactions | The full list with Paid / Partial / Unpaid, dates and filters |
| 8 | Click a period in Revenue totals while on Outstanding | It goes to All transactions for that period |
| 9 | Open Payables | It opens on Outstanding; approved bills add up to the dashboard's Payables; Pending ones are gold |
| 10 | Add Operating Expense: Unpaid, Credit Terms 30 | It appears on Outstanding in gold, with its due date |
| 11 | Select it and press Approve | It turns white and the total goes up |
| 12 | Right-click it > Record payment, pay it in full; then Payments > Approve | It leaves Outstanding |
| 13 | All transactions > Inventory, then Operating | Only that kind of expense |
| 14 | On both screens, export each tab to Excel and PDF, and print | The title names the screen and the tab; Outstanding has Days Overdue |
| 15 | Dashboard: click Receivables, Payables, Receivables due, Payables due | Each opens on Outstanding |
| 16 | Dashboard: click Total Revenue, Total Expenses, Waiting for approval | Each opens on All transactions |
| 17 | Journal Entries and Fixed Assets | The button says Back to Payables |
| 18 | Financial Reports: an Income Statement | It still says Revenue and Expenses |
| 19 | As Staff: open both screens | The same tabs, without Approve and Reject |
