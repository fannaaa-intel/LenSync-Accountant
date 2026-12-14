# Phase 11.5 tests: cancel confirmation

Rules: `REVISION_4_DECISIONS.md`, item 4.

## How it works

Closing an input dialog with **Cancel**, **X** or **Esc** asks "Are you sure you want to cancel?" (Yes / No), but only
when something was typed or changed. No keeps the dialog open with everything in it.

- Putting a value back to what it was counts as not changed. Spaces at the start or end don't count.
- Not asked after saving, when an administrator ends the session, or when Windows shuts down.
- The check is in one place, `Forms/Shared/frmBaseDialog.vb`. A dialog calls `TrackInputs` with its fields, and `MarkClean`
  after loading a record.

| Dialog | Form | Fields checked |
|---|---|---|
| Add / Edit Operating Expense | `frmAddOperatingExpense` | Every field, and the receipt |
| Record payment | `frmRecordPayment` | Date, amount, method, reference no., notes |
| Adjust expense | `frmExpenseAdjustment` | What to adjust, category, amount, account, date, reason |
| Capitalise expense | `frmCapitaliseExpense` | Name, category, salvage value, useful life, start, notes |
| Dispose of an asset | `frmDisposeAsset` | Date, reason |
| Post depreciation | `frmPostDepreciation` | Month |
| Capitalisation threshold | `frmEquipmentThreshold` | Amount |
| Add accounting period | `frmAddPeriod` | Month, year |
| Add / Edit category | `frmCategoryEditor` | Name, description, used for, report group, can be capitalised |
| Restore backup | `frmRestoreBackup` | The typed word |
| Reason or note (Reject, Void, Flag duplicate…) | `frmTextPrompt` | The text |
| Add / Edit user | `frmUserEditor` | Every field, and the temporary password |
| Reset a user's password | `frmResetUserPassword` | Password ("Generate another password" counts as a change) |
| Sign up ("Back to login") | `frmSignUp` | Every field, and the terms box |
| Forgot password ("Back to login", Cancel) | `frmForgotPassword` | Account, code, passwords. "Back" on step 2 only goes back a step and never asks |
| Set a new password ("Log out") | `frmChangePassword` | Both passwords |

Never ask: details windows, View user, report history, message boxes and the Log out question.

Clear / Reset was only on Add / Edit Operating Expense and is gone. The Clear buttons on Receivables, Payables, Journal
Entries, Financial Reports and the dashboard search stay.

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
| **Phase 11** | 212 (35 new for 11.5) |

The new checks open each dialog in the table and close it with Cancel, X and Esc: unchanged, then changed with No and
Yes. One check fails if a dialog is added later without being on the list.

## Manual test

Log in as `admin` / `Admin@123` (or the password you changed it to).

| # | Do this | You should see |
|---|---|---|
| 1 | Payables > Add Operating Expense | Only Cancel and Save Expense; no Clear |
| 2 | Press Cancel without typing. Repeat with X and with Esc | It closes at once |
| 3 | Open it again, choose only a category, press Cancel | "Are you sure you want to cancel?" with Yes and No |
| 4 | Press No | The form is still open with the category chosen |
| 5 | Press X, then Yes | It closes; nothing was saved |
| 6 | Edit a Pending operating expense, click into Credit Terms, press Esc | It closes at once |
| 7 | Edit it again, change the amount, press Esc | The question |
| 8 | Press No, then Save Changes | Saved, no question |
| 9 | Right-click a bill > Record payment, type a note, press X | The question |
| 10 | Reject a Pending record, type a reason, press Cancel, then Yes | The record is still Pending |
| 11 | Users > Add user, type a name, press Cancel | The question |
| 12 | Users > View user, press Close | It closes at once |
| 13 | Log out, then Sign up, type a name, press Back to login | The question |
| 14 | Receivables: choose a filter, press Clear | The filters reset, no question |
