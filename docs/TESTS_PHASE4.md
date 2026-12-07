# Phase 4 tests: Income (Revenue) Monitoring

Two scripts plus a manual pass. Both scripts work on the **test** database
`lensync_accounting_test` and refuse the dev database `lensync_accounting_db`.

## How to run

Prerequisites: XAMPP MySQL running, Visual Studio 2022 (MSBuild + Roslyn `vbc`).
Paths can be overridden with the `MSBUILD` and `MYSQL` environment variables.

| What | Command (from the repo root, in PowerShell) |
|---|---|
| Automated tests | `powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1` |
| Tests, keep the changed test DB afterwards | `... tools\tests\run.ps1 -Keep` |
| Tests without rebuilding the app | `... tools\tests\run.ps1 -NoBuild` |
| All screenshots | `powershell -ExecutionPolicy Bypass -File tools\render\run.ps1` |
| Some screenshots | `& .\tools\render\run.ps1 -Only 'admin_1366_income_year','admin_details_history'` |

- `tools/tests/run.ps1` builds the solution, compiles `Phase4Tests.vb` against the built exe, rebuilds
  the test database from `database/schema.sql` + `seed.sql` (database name swapped), runs the tests,
  then rebuilds the test database again so it is left in the seeded state. Exit code = failures.
- `tools/render/run.ps1` renders each screen off-screen into `tools/render/out/*.png` (1366 × 697 and
  1920 × 1001 client areas, i.e. maximized at 1366 × 768 and 1920 × 1080). It does not change data.
  Pass `-Only` from PowerShell with `&`, not through `-File`: `-File` breaks the array.
- Neither script copies `smtp.secret.config`. `bin/` and `out/` are git-ignored.

Seeded starting state: 134 revenue rows, 10 staging rows waiting (BP-10135..BP-10144),
REV-000117 flagged as a duplicate of REV-000116, September 2026 closed (Oct–Dec open).

## Automated cases (`tools/tests/Phase4Tests.vb`, 49 checks)

| # | Area | Checks |
|---|---|---|
| 1 | Refresh from Billing, twice | 1st imports the 10 waiting rows, all unverified, numbered REV-000135..144, one Import audit row each; 2nd imports 0 and skips 144; one summary audit row per Refresh |
| 2 | Duplicate detection | A staging copy of BP-10139 (as BP-10145) is imported and flagged as a duplicate of the BP-10139 row; it is not counted in the invoice balance; View invoice lists both rows |
| 3 | Closed period (September 2026) | Flag, Verify and Unflag on a September row are refused with the friendly closed-period message (closed-period check runs before the state checks); the row and the audit log are unchanged; a direct SQL update is refused by the trigger (error 1644) |
| 4 | Resolve is admin only | staff1 is refused ("Only the administrator…"); REV-000117 stays undeleted |
| 5 | Staff actions | staff1 verifies, can't verify twice, flags (row becomes unverified), can't verify a flagged row, unflags; History = Import/admin, Verify/staff1, Flag Duplicate/staff1, Unflag Duplicate/staff1 |
| 6 | Admin resolve | refused for an unflagged row and without a reason; resolving BP-10145 soft-deletes it with who / when / why and a Delete audit row; "Review: Resolved" lists it |
| 7 | Totals = dashboard | for Today / Week / Month / Year: Total Revenue = dashboard revenue = period strip; Outstanding = dashboard Receivables; service breakdown adds up to the transaction revenue |
| 8 | Search | invoice no. finds the open row only (resolved one hidden); `%` is literal, not a wildcard |
| 9 | UI: Income screen as admin | opens and loads; All dates preset loads; Resolve button visible; selecting REV-000001 and pressing Flag shows the note prompt, then a warning box titled "Flag duplicate" whose message starts "REV-000001 is dated Sep 4, 2026, in September 2026, a closed accounting period"; no data or audit change |
| 10 | UI: Income screen as staff1 | opens and loads; Resolve button hidden |

Sections 9–10 host the real `ucRevenue` in an off-screen window and answer its dialogs from a timer.

## Manual UI checks

Run the app against the dev database (or a copy). Tick each one.

**Layout**
- [ ] Income opens from the sidebar inside the main window (not a pop-up); the window is maximized.
- [ ] 1366 × 768: no horizontal scroll bar on the page or the grid; all grid headers readable;
      long customer / service names end in "…" and show in full as a tooltip.
- [ ] 1920 × 1080: tiles and grid stretch; Customer and Service / Package get the extra width.
- [ ] Restore the window to a small size, then maximize again: the page fills the window again
      (no leftover scroll bar or blank strip on the right). Same on the Dashboard.
- [ ] "This month" with no records: the grid says "No income records for … Choose a wider date range".

**Refresh from Billing**
- [ ] Press Refresh: the screen stays responsive, then a notice says how many were imported / skipped / flagged.
- [ ] Press it again: 0 imported.
- [ ] New rows show gold (Unverified) and are not in Total Revenue until verified.

**Filters and search**
- [ ] Each date preset (Today, This week, This month, This year (fiscal), Last 30 days, All dates).
- [ ] Custom: pick From / To with the calendar pop-ups; the preset switches to Custom.
- [ ] Filters button: the panel lists Service, Payment method and Review as chips; picking one
      reloads at once, the button shows a gold count, and a removable chip appears under the bar.
      ✕ on a chip, "Clear filters", "Reset all" and Esc / Done all work by keyboard too.
- [ ] The All / Paid / Partial / Unpaid / With balance switch.
- [ ] Search by customer, invoice no., transaction no., reference no.; Enter searches at once;
      Esc clears the search box; Ctrl+F focuses it; F5 reloads; Clear resets every filter.
- [ ] The period strip (Daily / Weekly / Monthly / Annual) doesn't change with the filters; the one
      matching the date preset is underlined.

**Actions** (admin unless noted)
- [ ] Double-click a row or press Enter on it: details open on the Details tab.
- [ ] Invoice: lists every row of that invoice with its source ref (open REV-000117: BP-10116 and BP-10117).
- [ ] History: shows audit entries; selecting one shows its before / after values. A record with no
      entries says "No history recorded for this record yet."
- [ ] Verify several selected rows at once: confirm dialog, then totals go up.
- [ ] Flag a row (note optional): red tint, Review = Likely duplicate, leaves the totals. Unflag it.
- [ ] Resolve a flagged row: a reason is required; the row leaves the list and appears under
      Review: Resolved (greyed).
- [ ] Flag a September 2026 row: warning box with the closed-period message; nothing changes.
- [ ] Export and Print: message saying Phase 6 builds them.
- [ ] Close returns to the Dashboard. Clicking Income in the sidebar while on Income does nothing.

**Breakdowns**
- [ ] Records | Breakdowns switch: four tiles (service, package, payment method, customer); a tile
      too short for every bar says "Top N of M".
- [ ] Search, service, method and review are disabled there; the search box still shows its
      placeholder; the dates still apply.

**Staff (log in as staff1)**
- [ ] Sidebar: Dashboard, Income, Expenses, My Account (no Reports / Users / Settings).
- [ ] Income: no Resolve button; Verify, Flag, Unflag work and show in History under staff1.

**From the dashboard**
- [ ] Revenue tile → Income with the dashboard's period.
- [ ] Needs attention: Imports to verify → Review: Unverified, all dates; Likely duplicates →
      Review: Duplicates; Balances due and the Receivables tile → With balance, all dates.
      Each shows an explanatory notice.
- [ ] Quick action Refresh from Billing → Income opens and refreshes once.
