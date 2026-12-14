# Phase 11.8 tests: backup and restore

Rules: `REVISION_4_DECISIONS.md`, item 16, and finding 4 of `REVISION_4_AUDIT.md`.

## What changed

- **One file.** A backup is one `.lensync` file with the database, the receipts and attachments, and a manifest. This goes for
  Back up now, scheduled backups and the safety backup. Inside it is a zip, but LenSync never says so.
- **File picker.** Restore from file shows `.lensync` files. The second choice in the file type list, "All LenSync backups",
  also shows the old `.zip` ones. LenSync recognises a backup by its contents, so both go through the same code.
- **Older backups are brought up to date.** After loading the database, LenSync runs the migrations it doesn't have yet
  (005 and later). The success message and the history say which ones ran. If one fails, the old data is put back.
- **Refused before anything changes:** a file that isn't a LenSync backup, a backup from a newer LenSync, and a backup with
  attachments missing.
- **Not changed:** typing RESTORE, the safety backup, the backup history, the check of every table's row count, and logging
  everyone out.
- **Fixed on the way:** when MySQL stopped with an error, LenSync could show "The pipe has been ended" instead of MySQL's
  own reason.

The migrations are inside the program (`Services/SchemaMigrations.vb`), so this also works on a laptop without the project
folder. Their `USE lensync_accounting_db` line is left out: only the database being restored can change.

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
| **Phase 11** | 340 (34 new for 11.8) |

**Round trip.** Back up, add and approve an expense, change, delete and add receipts, then restore. These match the backup:
- revenue, expenses and net income of six months, and the receivable and payable balances
- every value of every row, except in the history and the audit log, where the restore adds its own rows
- every attachment, byte for byte

**Old backup.** `tools/tests/fixtures/backup_before_migration_005.zip` was made by LenSync as it was just before Phase 11.1
(commit `ce4aee6`), from the sample data, with two receipts and a closed September. After restoring it:
- the totals of September to December 2026 are the ones the old LenSync showed, and the row counts match
- the structure (columns, keys, checks, views, triggers) is the same as a new install's
- both receipts are there, the closed month was left alone, and logging in and approving an expense work

**Failure.** A copy of that file made to fail in migration 005: the data, structure and attachments from before the restore
are put back, and the history says Failed.

## Manual test

Use a test copy, not the studio's real data: a restore replaces everything.

| # | Do this | You should see |
|---|---|---|
| 1 | Log in as `admin`, Settings > Backup & Restore, **Back up now** | "Backed up to …`.lensync`"; a new row in the history |
| 2 | **Open folder** | One `.lensync` file for that backup |
| 3 | Note the dashboard totals. Add an expense with a receipt and approve it | The totals change |
| 4 | **Restore from file…** | Only `.lensync` files are listed |
| 5 | Open the file type list and choose "All LenSync backups" | Old `.zip` backups are listed too |
| 6 | Choose the backup from step 1, type `restore` in small letters | Refused: it must be RESTORE |
| 7 | Type RESTORE | Success message naming the safety backup, then the login screen |
| 8 | Log in again | The totals of step 3 before the expense; older receipts still open |
| 9 | Look at the history | The backup, a `_before-restore.lensync` safety backup, and the restore |
| 10 | Restore `tools/tests/fixtures/backup_before_migration_005.zip` | "This is an older backup" in the question; migrations 005, 006, 007 in the success message |
| 11 | Log in as `admin` / `Admin@123`, open every screen | No errors; the category is called Salaries |
| 12 | Restore the safety backup made by step 10 | Your data is back |
