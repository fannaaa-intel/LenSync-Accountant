# Phase 9 tests: Settings

One new suite (`tools/tests/Phase9Tests.vb`), changes to three earlier suites, every suite re-run, and
screenshots. Everything runs on the **test** database `lensync_accounting_test` (rebuilt from `schema.sql` +
`seed.sql` before each suite); the suites refuse to run against the dev database `lensync_accounting_db`.
The backup / restore cases also create and drop a scratch database for loading a backup's `database.sql`.

## How to run

| What | Command (from the repo root, in PowerShell) |
|---|---|
| All automated tests | `powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1` |
| Phase 9 only | `... tools\tests\run.ps1 -Only Phase9Tests` (add `-NoBuild` to skip the build) |
| Screenshots | `powershell -ExecutionPolicy Bypass -File tools\render\run.ps1` (all), or `-Only` with the job names below |

Let a run finish: piping it into `Select-Object -First N` stops it part way (exit 255) and can leave the test
database half rebuilt.

`Phase9Tests` was added to run.ps1's default list, and the suites now also compile against `System.Security`
(DPAPI for the SMTP password) and `System.IO.Compression` / `System.IO.Compression.FileSystem` (backup zips).
The backup cases need XAMPP's `mysqldump.exe` / `mysql.exe` (`C:\xampp\mysql\bin`).

**Last run (2026-12-08):** Phase 4 50, Phase 5 76, Phase 6 44, Phase 7 105, Phase 7.5 96, Phase 8 85,
**Phase 9 77**, Goals 31: **564 checks, 0 failures**. Before Phase 9: 487 checks, 0 failures.

## What changed in the database (migration 004)

`database/migrations/2026-12-08/004_settings_periods_backup.sql` (also in `schema.sql`). Apply it to a database created
before Phase 9 (after 001–003):
`C:\xampp\mysql\bin\mysql.exe -uroot lensync_accounting_db < database\migrations\2026-12-08\004_settings_periods_backup.sql`

- **`accounting_periods`**: `reopened_by`, `reopened_at`, `reopen_reason` (FK to users; a check constraint
  keeps the three together). Reopening a closed period is administrator-only with a reason and an audit row.
- **Triggers** (the database's own safety net for the rules the app checks):
  - `trg_periods_bi` / `trg_periods_bu`: periods may not overlap; Closed → Open needs `reopened_by`, a **new**
    `reopened_at` and a non-empty `reopen_reason`; a period can't be reopened while a later one is still
    Closed (reopen the latest first); a closed period's dates can't change.
  - `trg_periods_bd`: a closed period can't be deleted.
- **`backup_history`**: `database_name`, `includes_attachments`, `attachment_files`, and soft delete
  (`is_deleted`, `deleted_by`, `deleted_at`, with a check constraint). Deleting a backup removes the file; the
  row stays, marked deleted.

## Automated cases (`tools/tests/Phase9Tests.vb`, 77 checks)

| § | Area | What is checked |
|---|---|---|
| 1 | Staff refused | everyone can read the studio's public settings (name, formats) for headers and reports; as staff, every Settings repository / service call (general, access, accounting, notifications, email, categories, periods incl. `GetCloseCheck`, backup, restore, delete backup…) throws "…administrator (owner) only" and a fingerprint of studio_settings, periods, categories, ledger, backups and audit_log is unchanged; `AppScreens`: Settings admin-only, phase 0; `ucSettings` re-checks the role when it opens (refused, no section shown) and so does each section (`ucSettingsGeneral.IsAllowed`); Audit Trail (User Management in audit mode) refuses staff and its export `RequiresAdmin` |
| 2 | General | ucSettings opens the section named in the context; My Account is embedded (no Close), Audit Trail is audit mode; `SettingsRules.ParseSection` (titles and enum names); `SaveGeneral` returns the 2 changed fields, one audit row holds only `studio_name` and `contact_no`; saving unchanged writes nothing; an empty studio name is refused; date / time formats saved and applied by `Formatters`; logo: non-image and too-big refused, PNG accepted, bytes round-trip, the audit row says "image N KB" not the bytes |
| 3 | User & Access | stricter password rules (length 10 + symbol) saved and described; enforced at sign-up, admin reset (temporary password) and My Account; auto-logout minutes read back; a too-short minimum refused |
| 4 | Accounting | fiscal year start April 1 and method Accrual reach `FinancialService.OptionsFor`; a generated report records `requested_method` = Accrual (computed on Cash, accrual isn't tracked yet); February 30 refused |
| 5 | Notifications, Email | a notification switch saved; the SMTP password is stored DPAPI-encrypted (`dpapi:v1:…`) and decrypts to what was typed, and is in no audit_log row; `EmailService` uses Settings first; `GetAll` says a password is set but never returns it; an empty box keeps it; removing it sets NULL with a "removed" audit row; a test email to an invalid address is refused before sending |
| 6 | Categories | adding an expense category creates its own ledger account (right type, not a system account) with 2 audit rows; the Add Operating Expense form offers it; duplicate name refused; rename carries to its ledger account; deactivate hides it from the form; the last active revenue category can't be deactivated; expense categories must keep covering Inventory purchases |
| 7 | Accounting periods | the current month can't close before it ends; closing in order only; the close check; Close Period audit rows; reopen needs a reason (≥ 5 characters) and the latest first; raw SQL: reopening without who/when/why, reopening an earlier period while a later one is closed, deleting or re-dating a closed period are all refused by the triggers (1644); reopen records `reopened_by` / `_at` / reason with Reopen Period audit rows; close + reopen again in the same second still works; Add period (next month, overlap refused in the app and by the trigger) |
| 8 | Backup schedule | `IsDue` / `NextDue` for Off, Daily (before / after the time, done today), Weekly (3 vs 7 days), Monthly (20 days vs a month, never backed up) |
| 9 | Backup → change → restore | settings saved; Back up now makes a zip (database.sql, manifest.txt, attachments/…) with a Backup / Manual / Success history row and audit row; the manifest lists product, database, trigger count and per-table row counts (`rows.<table>`); `database.sql` loaded into a scratch database matches every table's count and the triggers; after changing data, Restore needs the word RESTORE (wrong case refused, nothing changed); Restore puts back every table's row count, the data (studio name, the later period gone), the triggers (which still fire), log-in, attachments; history has the backup, a `_before-restore` safety backup and a Restore row; audit Restore row; Delete backup removes the file, keeps the row marked deleted, and refuses a second delete |

## Changes to earlier suites

- **Phase5Tests, Phase75Tests**: their clean-up reopens closed periods with `reopened_at` / `reopened_by` /
  `reopen_reason` set and `WHERE status = 'Closed'`, because `trg_periods_bu` now refuses a bare reopen.
  Same counts as before (76, 96).
- **GoalsTests §5 (goals 7, 9, 10)**: the Settings placeholder check is replaced by the real screen
  (`ucSettings.IsAllowed` false for staff) plus a `SettingsRepository.GetAll` refusal. Still 31 checks.
  `docs/ACCOUNTING_GOALS.md` goals 7, 9 and 10 are now PASS.
- **BackupService.ReadBackupInfo** now returns the manifest's `rows.<table>` keys too (before, only the
  values came back), which §9 uses to compare row counts.

## Screenshots (`tools/render/run.ps1`, written to `tools/render/out/`, not committed)

All at 1366 × 697 or 1920 × 1001 content (1366×768 / 1920×1080 windows less the taskbar and title bar).
The old `admin_1366_settings_account` job (the Phase 8 placeholder) is gone.

| Job | What it shows |
|---|---|
| admin_{1366,1920}_settings_general | section list (navy active item, gold bar, divider before My Account), Studio details, Logo, formats |
| admin_{1366,1920}_settings_accounting, admin_1366_settings_accounting_scroll | method + fiscal year, tax and equipment; scrolled: categories and accounting periods |
| admin_{1366,1920}_settings_useraccess | password rules, sign-in and sessions |
| admin_{1366,1920}_settings_notifications | notification switches |
| admin_{1366,1920}_settings_email | SMTP server, DPAPI note, Test card ("Remove the stored password" only takes room when a password is stored) |
| admin_{1366,1920}_settings_backup, admin_1366_settings_backup_scroll | Back up now / Restore from file; folder boxes with Browse; schedule; scrolled: History grid |
| admin_{1366,1920}_settings_audittrail | Activity log / Login history inside Settings: one subtitle line with Export, no second header |
| admin_{1366,1920}_settings_systeminfo | application (Windows edition from the registry), database, studio, backups / email / files; About; Help |
| admin_{1366,1920}_settings_myaccount, admin_{1366,1920}_account | My Account inside Settings: no second header, no horizontal scroll at 1366 |
| admin_dlg_category_add, admin_dlg_category_edit | frmCategoryEditor: add expense category (Used For / Report Group), edit "Photo Packages" |
| admin_dlg_add_period | frmAddPeriod: next month |
| admin_dlg_restore | frmRestoreBackup: backup details and "Type RESTORE to confirm" |
| staff_1366_settings_refused | staff navigating to Settings: refused, the dashboard stays |
| staff_1366_settings_direct | a ucSettings opened as staff anyway: its own "Settings are for the administrator" card |

Fixed while reviewing the screenshots: the staff_direct render (the new view had no room beside the docked
dashboard); "&" lost in "Backup & Restore" (labels / dialog headers now have `UseMnemonic = False`); the
truncated "Used For" items; the empty band under App Password; Audit Trail and My Account drew their own
header under the Settings header (and My Account scrolled sideways at 1366); System Info said "Windows NT
6.2" (no compatibility manifest), now it reads the edition from the registry. run.ps1 now quotes render
targets that contain a space.

## Not automated (checked by hand / by reading the code)

- The scheduled backup timer in frmMain (every 60 s → `RunScheduledIfDue`, one hour's wait after a failure):
  the decision (`IsDue` / `NextDue`) is tested in §8, the timer only calls it.
- The Browse folder pickers and Open folder (Explorer) need a desktop session.
- Sending a real test email (needs SMTP credentials; the invalid-address refusal is tested).
- Logging everyone out after a restore (`LogoutRequested` → `FinishLogout(AfterRestore)`).
