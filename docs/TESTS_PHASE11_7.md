# Phase 11.7 tests: dashboard

Rules: `REVISION_4_DECISIONS.md`, S1 and items 5, 10, 11 and 12. There is no staff mockup in `docs/mockups/`, so the staff
layout follows S1.

## What changed

| | Administrator | Staff |
|---|---|---|
| Period | Today / Week / Month / Year | Today only |
| Totals | Net Income, Revenue, Expenses, Receivables, Payables | Revenue Today and Expenses Today: approved, with the pending amount under it |
| Waiting | "Waiting for approval" in Needs attention | Pending transactions (everyone's), My expenses waiting for approval |
| Charts | Last 6 months; Top 3 services of the period | Today: revenue and expenses; Top 3 services |
| Lists | Recent transactions, Needs attention | My recent transactions with status, Notifications |

- **Removed for both:** Quick actions, and the "Open items" label. "Alerts are off" still shows when all four alerts are off.
- **Chart click:** the administrator gets the Revenue vs Expenses report for the selected period, shown and not saved. It isn't
  a link for staff, because reports are for the administrator only (item 5).
- **Waiting for approval:** income, expenses and bill payments are separate lists. If only one has something, it opens;
  otherwise a small menu asks which.
- **"My"** means operating expenses the person added and payments they recorded, not automatic imports.
- **Notifications** are the administrator's latest approvals and rejections of those. A rejected one opens the Rejected list in
  Payables, where it can be corrected; an approved one opens its record.
- Clicking a row in either recent list opens its record. Hovering shows the status and the reason for a rejection.
- **Nothing today:** the charts are replaced by a short message, which says how much is waiting if something is.

## Automatic tests

`powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1` rebuilds `lensync_accounting_test` and runs every suite.
The real database is never touched. On 2026-12-14 (XAMPP MySQL) every suite passed:

| Suite | Checks |
|---|---|
| Phase 4 | 52 |
| Phase 5 | 77 |
| Phase 6 | 44 |
| Phase 7 | 105 |
| Phase 7.5 | 96 |
| Phase 8 | 85 |
| Phase 9 | 78 |
| Goals | 31 |
| Phase 10 | 43 |
| **Phase 11** | 306 (41 new for 11.7) |

The staff screen is checked with data at the sizes it has in a 1366×768 and a 1920×1080 window: no scrolling at either.
Screenshots: `tools\samples\staff_dashboard_*.png`, and the `dashboard` jobs of `tools\render\run.ps1`.

## Manual test

| # | Do this | You should see |
|---|---|---|
| 1 | Log in as `admin` | No Quick actions, no "Open items"; Top 3 services |
| 2 | Press Today, Week, Month, Year, and click the chart each time | Revenue vs Expenses for those dates; "shown but not saved" |
| 3 | Dashboard: click Waiting for approval | A menu: Receivables: income, Payables: expenses, Payables: bill payments (those that have something) |
| 4 | Choose Payables: expenses | Payables with only Pending expenses, all dates |
| 5 | Settings > Notifications: turn all four off, go back | "Alerts are off" on the tile. Turn them on again |
| 6 | Log in as Staff on a day with no approved records | Friendly messages instead of charts; no Net Income, no period switch |
| 7 | As Staff: add an operating expense dated today, paid | It is first in My recent transactions as Pending; Expenses Today shows it as pending |
| 8 | As `admin`: approve it. Add another as Staff and reject it with a reason | – |
| 9 | As Staff, press F5 on the dashboard | One Approved, one Rejected; Expenses Today and the chart show the approved one; both are in Notifications |
| 10 | Hover the Rejected row, then click it | The reason; then the record |
| 11 | Click the rejected notification | Payables with Rejected expenses; Edit corrects your own |
| 12 | As Staff: click the chart | Nothing happens |
| 13 | Search a transaction number, press Enter, click the result | Its record opens |
