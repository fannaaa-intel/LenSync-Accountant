# Phase 11.6 tests: Revenue vs Expenses report

Rules: `REPORT_RULES.md` §5a and `REVISION_4_DECISIONS.md`, item 5.

## How it works

Financial Reports > **Report Type** has "Income Statement" and "Revenue vs Expenses". Both are built by
`FinancialService` from the same facts (`GetFacts`, `ReportRules`), so they can't disagree:

| Revenue vs Expenses | = Income Statement |
|---|---|
| Total Revenue | Total Revenue |
| Total Expenses | Total Cost of Services + Total Operating Expenses |
| Difference | Net Income / Net Loss |

- No migration: `report_history.report_type` already accepted a second report.
- **Opening it from another screen (for the dashboard, 11.7):**
  `Navigate(AppScreen.Reports, NavContexts.RevenueVsExpensesFor(first, last))`. The last day is included. The report is
  shown for those dates as Custom and isn't saved until Generate is pressed.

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
| **Phase 11** | 265 (51 new for 11.6, 2 for staff opening Edit, S3) |

**The proof that the totals are equal** (`CompareReports`): for this month, last month, this quarter, this fiscal year, today,
45 days across months, five years and an empty period, the report's revenue, expenses and difference equal

1. the Income Statement for the same dates, category by category;
2. the dashboard's calculation (`FinancialService.GetTotals`), and the dashboard tiles for Today, Week, Month and Year;
3. SQL written separately in the test from `REPORT_RULES.md` §2.

The transactions and the chart columns add up to the same totals. It is checked again after an expense is added, approved
and rejected.

The other new checks: drill-downs, saving and reopening exactly as saved, regenerating, the screen, opening with dates
without saving, Excel, PDF and print, and staff being refused. Sample files: `tools\samples\Revenue_vs_Expenses.*`.

## Manual test

Log in as `admin` / `Admin@123` (or the password you changed it to), unless it says Staff.

| # | Do this | You should see |
|---|---|---|
| 1 | Reports > Report Type | Income Statement and Revenue vs Expenses |
| 2 | Choose Revenue vs Expenses, Monthly, press Generate | Three totals, categories, a chart and the transactions |
| 3 | Write down the totals, choose Income Statement, press Generate | The same Total Revenue. Cost of Services + Operating Expenses = Total Expenses. The same net |
| 4 | Back to Revenue vs Expenses; hover a chart column | Its dates, revenue, expenses and difference |
| 5 | Double-click a REV- transaction, then an EXP- one | The income record, then the expense record |
| 6 | Quarterly, Generate, double-click a JE- transaction | The entry is selected, with all its debit and credit lines |
| 7 | Double-click a category, then Total Expenses | What is behind it; the footer says it adds up |
| 8 | Click the Amount column header | The list is sorted by amount |
| 9 | Export Excel | Sheet 1: totals, categories, chart. Sheet 2: transactions |
| 10 | Export PDF, then Preview | The same on paper; transactions start on page 2 |
| 11 | Approve a Pending expense dated this month, then View Report History and open the report from step 2 | Unchanged, "shown exactly as saved" |
| 12 | Press Regenerate with current data | A new report number that includes the expense |
| 13 | View Report History | The Report column tells the two reports apart |
| 14 | As Staff | No Reports button |
| 15 | As Staff: Payables, right-click your own Pending expense > Edit | The form opens and saves |
