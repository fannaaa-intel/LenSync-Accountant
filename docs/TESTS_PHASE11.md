# Phase 11.9: final check of client revision 4

Checked on 2026-12-14 against the code, the running screens and the test database. The real database was not touched.

## 1. Every decision

Paths are under `LenSyncAccounting/` unless they start with `database/`. Tests are in `tools/tests/Phase11Tests.vb`.

| Item | Decision | Result | Proof |
|---|---|---|---|
| S1 | Staff have their own dashboard; net income not shown or loaded | DONE | `Forms/Main/StaffDashboardGrid.vb`, `Data/DashboardRepository.vb` (`LoadStaff`) |
| S1 | Revenue Today = approved, pending under it; "My expenses waiting for approval"; "My" = typed by that person | DONE | `Data/DashboardRepository.vb` (`LoadPendingAmounts`, `MyExpenses`, `MyPayments`) |
| S2 | Only the admin approves or rejects income, expenses and bill payments; a reason is required and staff see it | DONE | `Data/RevenueRepository.vb`, `Data/ExpenseRepository.vb` (`Approve`, `Reject`, `ApprovePayments`, `RejectPayments`), `Forms/Expenses/frmExpenseDetails.vb` |
| S2 | Pending / Approved / Rejected; records staff verified before stay Approved | DONE | `database/migrations/2026-12-14/005_approval_workflow.sql` |
| S3 | Staff edit only their own Pending or Rejected expense; Rejected goes back to Pending; delete is admin only; staff flag Pending records only | DONE | `Data/ExpenseRepository.vb` (`UpdateOperating`, `RequireOwnEdit`, `FlagDuplicate`), `Data/RevenueRepository.vb` (`FlagDuplicate`) |
| 1 | Credit terms n/30; due date = date + terms; Billing's terms, else the default in Settings | DONE | `Services/IntegrationService.vb`, `Forms/Expenses/frmAddOperatingExpense.vb`, `Forms/Settings/ucSettingsGeneral.vb`, `database/migrations/2026-12-14/007_credit_terms.sql` |
| 2 | Receivables and Payables, opening on Outstanding, with All transactions beside it | DONE | `Forms/Main/AppScreens.vb`, `Forms/Revenue/ucRevenue.vb`, `Forms/Expenses/ucExpenses.vb` |
| 3 | "Salaries" for the category and account 6040 | DONE | `database/migrations/2026-12-14/006_salaries_and_auto_logout.sql`, `seed.sql` |
| 4 | No Clear on input forms; "Are you sure you want to cancel?" only after a change, on Cancel and X | DONE | `Forms/Shared/frmBaseDialog.vb` |
| 5 | Revenue vs Expenses report; same totals; chart click opens it for the admin, without saving | DONE | `Services/FinancialService.vb`, `Forms/Reports/ucFinancialReports.vb`, `Forms/Main/ucDashboard.vb` |
| 6 | Security column gone; locked accounts still visible | DONE | `Forms/Users/ucUserManagement.vb` |
| 7 | Accounting split into Categories and Accounting Periods; fiscal year in General; threshold in Fixed Assets; tax hidden | DONE | `Models/SettingsModels.vb`, `Forms/Settings/ucSettingsGeneral.vb`, `Forms/Expenses/ucFixedAssets.vb` |
| 7 | Cash / Accrual choice hidden | DONE **in 11.9** | `Forms/Reports/ucFinancialReports.vb`: Financial Reports still had the switch, with Accrual greyed out |
| 8, 15 | System information kept, fixed details gone, refreshes when opened and every minute, no Refresh button | DONE | `Forms/Settings/ucSettingsSystem.vb` |
| 9 | Camera icon gone; another icon for Fixed Assets | DONE | `Helpers/Icons.vb` (no camera glyph; `Equipment`) |
| 10, 11, 12 | No "Open items"; Top 3 services; no Quick actions | DONE | `Forms/Main/ucDashboard.vb`, `Data/DashboardRepository.vb` (`TopServicesLimit`) |
| 13 | Auto-logout removed; old history rows stay; the admin can end a session | DONE | migration 006, `Forms/Main/frmMain.vb`, `Forms/Users/ucUserManagement.vb` |
| 14 | Add / Edit / Delete / Other filter, also in Audit Trail | DONE | `Data/UserManagementRepository.vb` (`AuditGroups`), `Forms/Users/ucUserManagement.vb` |
| 16 | One `.lensync` backup file; old `.zip` backups restore | DONE | `Services/BackupService.vb`, `Services/SchemaMigrations.vb` |
| 17 | "Remember me" gone, saved username cleared | DONE | `Forms/Auth/frmLogin.vb` |
| A | Staff may remove a duplicate flag; the record goes back to Pending | DONE | `UnflagDuplicate` in both repositories |
| B | A rejected import stays out of the totals and can be approved later | DONE | `Data/RevenueRepository.vb`, migration 005 |
| C | A rejected bill payment is final | DONE | trigger `trg_payment_bu` in `schema.sql` |
| D | An Inventory purchase keeps its own due date, or has no terms | DONE | `Services/IntegrationService.vb` |
| E | Staff dashboard mockup in `docs/mockups/` | **NOT DONE** | The client hasn't sent one. The screen was built from decision S1 |

## 2. Automatic tests

`powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1`

| Suite | Checks | Suite | Checks |
|---|---|---|---|
| Phase 4 | 52 | Phase 8 | 85 |
| Phase 5 | 77 | Phase 9 | 78 |
| Phase 6 | 44 | Accounting goals | 31 |
| Phase 7 | 105 | Phase 10 | 43 |
| Phase 7.5 | 96 | **Phase 11** | 342 |

953 checks. **One check is not fully stable:** in the last complete run, "Sign up: Esc" in Phase 11 timed out after 15
seconds. Phase 11 was then run three times more and passed completely each time (342 of 342). The check sends a single
Esc key press to a real window, so it depends on the timing of the PC. The form itself wasn't changed.

## 3. Database structure

Compared: tables, columns, indexes, keys, checks, views, triggers and routines (1,146 lines of text).

| Database | Result |
|---|---|
| New install: `schema.sql`, then `seed.sql` | the reference |
| Schema from before revision 4, empty, then 005, 006, 007 | identical |
| The same with sample data and a closed month, then 005, 006, 007 | identical; approved income and payments unchanged |

## 4. Leftovers

| Searched | Found |
|---|---|
| "Skylar" | Only the notes that say it is a typo |
| "Remember me", auto-logout | Only what clears the old username and keeps old history rows readable |
| "Quick actions", "Open items", "Salaries and Wages" | Nothing on screen; only tests, migration 006 and older documents |
| Camera icon | None. "Camera" remains as a kind of equipment |
| Old screen names | Fixed: the dashboard's "Waiting for approval" menu said Income / Expenses; it now says Receivables / Payables |

"Income record" and "expense" are still used for a single record, and reports keep Revenue and Expenses (item 2).

## 5. Screens

All 156 screenshots of `tools\render\run.ps1` ran without errors. The changed screens were looked at as Administrator and
Staff at 1366×768 and 1920×1080. At 1366 the small "Updated…" text in the Payables header is cut short.
