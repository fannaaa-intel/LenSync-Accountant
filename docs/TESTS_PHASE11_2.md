# Phase 11.2 tests: settings and small removals

Rules: `REVISION_4_DECISIONS.md`, items 3, 6, 7, 8, 9, 13, 14, 15 and 17.

## Automatic tests

`powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1` rebuilds the test database (`lensync_accounting_test`) and runs
every suite. The real database is never touched.

| Suite | Checks | What changed in Phase 11.2 |
|---|---|---|
| Phase 4 | 52 | – |
| Phase 5 | 77 | – |
| Phase 6 | 44 | – |
| Phase 7 | 105 | – |
| Phase 7.5 | 96 | – |
| Phase 8 | 85 | – |
| Phase 9 | 78 | Auto-logout removed; the fiscal year is saved with General; one new check for the equipment threshold |
| Goals | 31 | – |
| Phase 10 | 43 | Opens Categories and Accounting Periods with the database down, instead of Accounting |
| **Phase 11** | 82 | 26 new checks for 11.2 |

**Migration 006** was run on a database made from the 11.1 `schema.sql` and `seed.sql`, where September 2026 is closed:

- account 6040 and its category both became "Salaries", and auto-logout became 0;
- expense, payment, balance and journal totals were the same before and after, and the closed month stayed closed;
- the structure is identical to a database made from the new `schema.sql`;
- running it a second time changes nothing;
- if another category is already called "Salaries", the old name is left alone instead of stopping with an error.

## Manual test

Use the sample data. Log in as `admin` / `Admin@123` (or the password you changed it to), unless it says Staff.

| # | Item | Do this | You should see |
|---|---|---|---|
| 1 | 17 | Open LenSync | No "Remember me"; the username box is empty |
| 2 | 17 | Log in, then log out | The username box is empty again |
| 3 | 9 | Look at the login screen and the sidebar, with no logo uploaded | The studio's name as text, no camera icon |
| 4 | 9 | Settings > General > Logo: upload a logo, save, then remove it and save | The logo shows in the sidebar, then the name comes back; the empty preview box has no icon |
| 5 | 7 | Look at the Settings list | Categories and Accounting Periods are there; Accounting is not |
| 6 | 7 | Categories: add an expense category, edit it, deactivate it | Each works, and the list updates |
| 7 | 7 | Accounting Periods: close the oldest open month that has ended, then reopen it | Closing asks for a note; reopening needs a reason |
| 8 | 7 | Income: edit or approve a record dated in a closed month | Refused; the message names Settings > Accounting Periods |
| 9 | 7 | General > Fiscal year: change the month, save, open the dashboard's Year | Year starts on the new date. Change it back |
| 10 | 7 | Expenses > Fixed Assets > **Threshold…**: change it, save | The new amount shows under the title. Change it back |
| 11 | 8, 15 | Open System Information and wait a minute | The date / time moves by itself; no Refresh button, no .NET or Windows version |
| 12 | 8, 15 | Stay there, stop MySQL in XAMPP, wait a minute, start it again | Status turns red, then Connected again; the window never freezes |
| 13 | 13 | User & Access | No auto-logout setting |
| 14 | 13 | Leave LenSync alone for 20 minutes | Still logged in |
| 15 | 13 | Users > Login & security > Login history, filter Auto Logout | Old rows are still listed |
| 16 | 6 | Users > Registered users, then export it | No Security column in either |
| 17 | 6 | View a locked user; click the Locked tile | The lock and failed tries are shown; the list is filtered |
| 18 | 14 | Users > Activity log: click Add, Edit, Delete, Other | Only that kind is listed, and the actions drop-down follows |
| 19 | 14 | Settings > Audit Trail | The same filter is there |
| 20 | 3 | Add Operating Expense > Category; then a November Income Statement | "Salaries" in both |
| 21 | – | As Staff: look at the sidebar | No Settings and no Users |

## What each type in the activity filter includes

| Type | Actions |
|---|---|
| Add | Add, Import, Sign Up, Record Payment |
| Edit | Edit, Adjust, Change Password, Reset Password |
| Delete | Delete, Delete Backup, Void |
| Other | Everything else, such as Approve, Reject, Post, Close Period, Deactivate, Backup, Export and Print |
