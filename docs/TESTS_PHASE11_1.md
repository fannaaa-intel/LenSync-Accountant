# Phase 11.1 tests: approval workflow and permissions

Rules: `REVISION_4_DECISIONS.md` (S2, S3 and the follow-up decisions A–C).

## Automatic tests

`powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1` rebuilds the test database (`lensync_accounting_test`) and runs
every suite. The real database is never touched.

| Suite | Checks | What changed in Phase 11.1 |
|---|---|---|
| Phase 4 | 52 | Staff refused to approve income, or to flag an Approved record |
| Phase 5 | 77 | Staff refused to approve expenses or to edit someone else's |
| Phase 6 | 44 | New words in the exports |
| Phase 7 | 105 | Left-out items are counted as Pending |
| Phase 7.5 | 96 | Staff refused to approve a bill payment |
| Phase 8 | 85 | – |
| Phase 9 | 77 | – |
| Goals | 31 | – |
| Phase 10 | 43 | 6 more admin-only calls in the role matrix (52 in all); one more sample expense |
| **Phase 11** (new) | 56 | Every rule of 11.1 |

**Migration 005** was run on a database made from the old `schema.sql` and `seed.sql`, with 20 income records in a closed month:

- income, expense, receivable and payable totals were the same before and after;
- every verified record stayed Approved;
- the result is identical to a database made from the new `schema.sql`;
- running it a second time stops with "Duplicate column name" and changes nothing.

## Manual test

Use the sample data. Log in as `staff1` / `Staff@123` and as `admin` / `Admin@123` (or the password you changed it to).

### As Staff (staff1)

| # | Do this | You should see |
|---|---|---|
| 1 | Open the Dashboard and scroll to **Needs attention** | "Rejected: please correct", 1, with EXP-000055 and the reason |
| 2 | Click that row | Expenses opens, filtered to Review: Rejected |
| 3 | Open **Details** of EXP-000055 | Status Rejected, the reason, who rejected it and when |
| 4 | **More > Edit…**, attach a receipt, **Save Changes** | "It is Pending again"; the Review column says Pending |
| 5 | Go back to the Dashboard | The Rejected row shows 0 |
| 6 | **Add Operating Expense**, save it | It is Pending; Total Expenses doesn't change |
| 7 | Look for Approve, Reject and Delete (buttons, More, right-click) | None of them is there |
| 8 | Select an expense added by someone else, open **More** | Edit is greyed out |
| 9 | Select an Approved record, open **More** | Flag as duplicate is greyed out |
| 10 | Open **Payments** of a bill | Only Record payment; no Approve, Reject or Void |
| 11 | Open Income | No Approve or Reject button |

### As Admin

| # | Do this | You should see |
|---|---|---|
| 1 | Dashboard > **Waiting for approval** | The screen opens on Review: Pending |
| 2 | Income: select a Pending record, click **Approve** | It says Approved; Revenue goes up by its amount |
| 3 | Select another, click **Reject…**, leave the reason empty | It asks for the reason |
| 4 | Type a reason, click **Reject** | It says Rejected; Revenue doesn't change |
| 5 | Select several Pending records, click **Reject…** | One reason is asked and saved on all of them |
| 6 | Filters > Review | Pending, Approved, Rejected, Duplicates are listed |
| 7 | Select a Rejected record, click **Approve** | It says Approved and counts |
| 8 | Expenses: approve a bill, then **Payments**: record a payment and **Reject payment…** | Status Rejected; "left to pay" goes back up |
| 9 | Open **History** of a record you approved or rejected | Approve / Reject, who, when, and the reason |
| 10 | Reports > Generate for this month | Only Approved records are counted; Rejected ones aren't listed as left out |

### Both together

1. As staff1, add an expense. As admin, reject it with a reason.
2. As staff1, read the reason on the Dashboard, correct the expense and save.
3. As admin, approve it. Total Expenses goes up once, by the corrected amount (if it was marked Paid).
