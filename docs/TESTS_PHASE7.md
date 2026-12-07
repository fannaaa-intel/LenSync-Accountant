# Phase 7 tests: Financial Reports (Income Statement)

One script for the automated checks, one for screenshots, and a manual pass. Both scripts work on the
**test** database `lensync_accounting_test` (rebuilt from `schema.sql` + `seed.sql`) and refuse the dev
database `lensync_accounting_db`. The rules being tested are in `docs/REPORT_RULES.md`.

## How to run

Prerequisites: XAMPP MySQL running, Visual Studio 2022 (MSBuild + Roslyn `vbc`), NuGet packages restored.

| What | Command (from the repo root, in PowerShell) |
|---|---|
| All automated tests (Phase 4 + 5 + 6 + 7) | `powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1` |
| Phase 7 only | `... tools\tests\run.ps1 -Only Phase7Tests` (add `-NoBuild` to skip the build) |
| Report screenshots | `powershell -ExecutionPolicy Bypass -File tools\render\run.ps1 -Only admin_1366_reports,admin_1920_reports,admin_1366_reports_quarter,admin_1920_reports_quarter,admin_1366_reports_saved,admin_dlg_report_line,admin_dlg_report_net,admin_dlg_report_excluded,admin_dlg_report_history,staff_1366_reports_refused` |

- The Phase 7 suite also references `System.Runtime.Serialization.dll` (the report snapshot is JSON
  via `DataContractJsonSerializer`).
- Sample files go to `tools\samples\` (git-ignored): `Income_Statement_<from>_to_<to>_RPT-….pdf` /
  `.xlsx` and `report_print_preview_page1.png`. Section 13 adds a ₱5,000,000 verified expense to make
  the month a net loss, so the samples show a large Office Supplies line: that is test data.
- Before the screen test, the suite installs a `WindowsFormsSynchronizationContext` (there is no
  `Application.Run` in a test). Without it, `Await` resumed on the thread pool and touched the
  controls from the wrong thread.

Last run: Phase 4 50, Phase 5 76, Phase 6 44, Phase 7 105 checks, 0 failures.

## Automated cases (`tools/tests/Phase7Tests.vb`, 105 checks)

| # | Area | Checks |
|---|---|---|
| 1 | Periods | Daily = that day; Monthly = calendar month (Feb 2024 has 29 days); with a fiscal year from Jul 1, Mar 15 is in Q3 = Jan 1 – Mar 31 ("Q3 FY 2025–26") and Annual = Jul 1 – Jun 30; with a calendar fiscal year Dec 7 is in Q4 |
| 2 | Independent SQL | This month and this fiscal quarter: Revenue, Cost of Services, Operating Expenses and Net from hand-written SQL equal the report; the warning count equals what SQL says is left out |
| 3 | Arithmetic | To the centavo: Revenue − Cost of Services = Gross Profit; Gross Profit − Operating Expenses = Net; section lines add up to their totals; services add up to their category; % of revenue = line ÷ Total Revenue; line order |
| 4 | Dashboard | Dashboard Month and Year totals = the report for the same dates |
| 5 | Drill-down | Every line's live and snapshot drill-downs add up to the line; Net Income rows: income positive, expenses negative; the dialog's rows add up to Total Operating Expenses |
| 6 | Saving | Generate takes RPT-000001 from `document_sequences`; the row has the five totals, basis and excluded count; one Generate audit row with the report's id; UPDATE and DELETE on `report_history` are refused by triggers (1644) |
| 7 | What counts | An unverified expense changes nothing but is in the warning and its list; soft-deleting it removes it from the warning; a soft-deleted verified payment drops out of revenue and comes back when restored; verifying a payment / expense adds exactly its amount |
| 8 | Journal entries | A Draft adjustment changes nothing and is counted as a draft in the warning; posted, it moves Operating Expenses and Net by exactly its amount and is a fact on its account; its Reversal puts the totals back and both are listed under the line; a voided draft changes nothing |
| 9 | Saved reports | A saved report reopens with its saved totals, lines, facts and drill-downs although the data changed; opening it writes a View audit row; Regenerate saves a new linked report and leaves the old one unchanged; history lists newest first; search by report no., month name, date in range and user; `%` / `_` match literally |
| 10 | Basis | `ReportRules` refuses accrual; `FinancialService.Basis` is always Cash; with Settings on Accrual the report is cash and says so |
| 11 | Closed periods | A report on a closed month names it; this month's report touches none |
| 12 | Screen | Opens as admin with this month filled in; Quarterly fills the fiscal quarter; Generate (off the UI thread) shows the statement and saves it; one grid row per line; Net row shows the amount |
| 13 | Export | Net loss labelled "Net Loss" and shown `(₱…)`; export table admin-only on `report_history`; section / subtotal / bottom-line marks; file name `Income_Statement_<from>_to_<to>_RPT-…`; Excel: amounts are numbers, formats `₱#,##0.00;[Red](₱#,##0.00)` and `0.0%;[Red](0.0%)`, sections bold navy, bottom line double border, indented lines, header names period / basis / report no.; PDF portrait with the lines and the net loss in parentheses; Export audit row on the report; print preview portrait |
| 14 | Staff | Statement, drill-down, excluded items, history and export refused ("administrator only"); nothing saved by staff; the sidebar rule hides Financial Reports; the screen re-checks the role; staff still see the same dashboard totals |

## Screenshots (`tools/render/run.ps1`)

Target `reports[:period=X][:saved][:line=KEY][:excluded][:history]` (write `/` instead of `:` inside a
line key). Jobs: `admin_1366_reports`, `admin_1920_reports`, `admin_1366_reports_quarter`,
`admin_1920_reports_quarter`, `admin_1366_reports_saved`, `admin_dlg_report_line` (Total Operating
Expenses), `admin_dlg_report_net` (Net Loss), `admin_dlg_report_excluded`, `admin_dlg_report_history`.
`staff_1366_reports_refused`: the Reports button is hidden and the dashboard stays.

Fixed after looking at the screenshots and samples:
- The warning said "1 unverified item … (1 draft journal entry)". Now it reads "N unverified items …"
  only when everything left out is unverified, otherwise "N items in this period are not included
  (…)". The follow-up sentence fits too: "Post the draft…", "Verify them…", or both.
- At 1366×697 the statement grid showed about 5 lines. The report card is now as tall as every line
  needs (header + banners + rows) and the page scrolls.
- Drill-down footer "((₱3,060.00))" → "✓ Adds up to the line: (₱3,060.00)"; the "data changed"
  message no longer nests parentheses either.
- Drill-down column "Service / Category / Account" was cut off → "Group". In the excluded-items list
  the journal-lines pane appears only while a draft journal row is selected (it was an empty box).
- Report History columns were cut off at 1060 px: the dialog is 1180 px, the "Report" column is gone
  (only Income Statement exists; it is in the Period tooltip), and the period is short
  ("Quarter: Oct 1 – Dec 31, 2026").
- 1920 header showed "LENSYNC · ADMINISTRATOR" without the studio: `frmMain` loads the settings after
  it is shown, so a screen opened first got "". Screens that show the name (`IStudioNameScreen`:
  Reports, Journal Entries, placeholder) are now given it when it arrives.
- PDF / print / Excel header said "generated by …" twice. The report line now gives the report no.
  only; for a saved report it adds who generated it and when, since the export line names whoever
  exported it.
- A negative % of revenue showed "-51,954.1%" next to "(₱…)": percentages now use parentheses and red
  as well (screen, PDF, print, Excel).

## Manual UI checks

Run the app against the dev database (or a copy). Tick each one.

**Access**
- [ ] Admin: Reports in the sidebar opens Financial Reports; the header reads "LENSYNC · <STUDIO> ·
      ADMINISTRATOR".
- [ ] Staff: no Reports button; the dashboard's "Generate report" quick action is hidden or refused
      ("administrator (owner) only").
- [ ] Dashboard quick action "Generate report" opens Financial Reports with the hint notice.

**Filters**
- [ ] Monthly / Daily / Quarterly / Annual fill Start / End (quarters and years follow the fiscal year
      in Settings); changing End switches to Custom; End before Start gives a warning, no report.
- [ ] Accrual is greyed out; clicking it says why. The tooltip says the same.
- [ ] Clear goes back to this month and empties the report.

**Generate**
- [ ] Generate (or Ctrl+G) shows "Working…" without freezing, then the statement and "Generated and
      saved as RPT-…". F5 does nothing.
- [ ] Order: Revenue (categories, services) → Total Revenue → Cost of Services → Gross Profit →
      Operating Expenses → Total → Net Income / Net Loss. Each line has a % of revenue.
- [ ] A month with a loss shows Net Loss and its % in red parentheses.
- [ ] At 1366×768 every line can be reached by scrolling the page; the grid itself doesn't scroll.
- [ ] Compare the totals with the dashboard's Month tile for the same month.

**Left out and closed**
- [ ] With unverified items / drafts in the period: the yellow bar counts them; Show items (or a
      click on the bar) lists them with the reason; selecting a draft journal row shows its lines.
- [ ] Verify one and Generate again: it moves into the totals and leaves the bar.
- [ ] A range that touches a closed accounting period shows the closed badge.

**Drill-down**
- [ ] Double-click (or Enter on) a line: its rows add up to the line ("✓ Adds up to the line: …").
- [ ] Open record opens the Income / Expense details; a journal row shows its entry's debit / credit lines.
- [ ] Gross Profit / Net Income: income rows positive, expense rows negative.

**History**
- [ ] View Report History lists every report, newest first; search by RPT no., month ("December
      2026"), a date (2026-12-07) and user; columns are not cut off.
- [ ] Open shows the report as saved with the blue banner, even after the data changed; its
      drill-downs show what was counted then.
- [ ] Regenerate with current data saves a new RPT linked to the old one; the old one is unchanged.

**Preview, print, export**
- [ ] Preview: portrait, studio header, period / basis / report no., indented lines, bold totals,
      double rule under the bottom line.
- [ ] Print opens the printer dialog straight away.
- [ ] Export PDF / Export Excel: name `Income_Statement_<from>_to_<to>_RPT-….pdf/.xlsx`; Excel amounts
      are numbers (SUM works), negatives red in parentheses, % formatted `0.0%`.

**Audit**
- [ ] Generate, opening a saved report, Export and Print each add one `audit_log` row on
      `report_history` with the report's id.
