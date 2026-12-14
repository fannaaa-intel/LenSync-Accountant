# LenSync database files

**Latest version: 2026-12-14, migration 007.** The newest date folder is always the latest.

```
database/
├─ full_install/
│  └─ 2026-12-14/           for a NEW laptop: the whole database, includes migrations 001–007
│     ├─ schema.sql         import 1st
│     └─ seed.sql           import 2nd
├─ update_to_latest.sql     for a laptop that ALREADY has LenSync data: migrations 001–007 in one file
└─ migrations/              the same changes one by one (used by LenSync's restore; no need to import them)
   ├─ 2026-12-07/
   │  └─ 001_report_history_snapshot.sql
   ├─ 2026-12-08/
   │  ├─ 002_bill_payments_and_depreciation.sql
   │  ├─ 003_user_management_guards.sql
   │  └─ 004_settings_periods_backup.sql
   └─ 2026-12-14/
      ├─ 005_approval_workflow.sql
      ├─ 006_salaries_and_auto_logout.sql
      └─ 007_credit_terms.sql
```

## Which files do I import?

| This laptop has | Import | Existing data |
|---|---|---|
| No `lensync_accounting_db` yet | Newest `full_install` folder: `schema.sql`, then `seed.sql`. **No migrations.** | – |
| `lensync_accounting_db`, but an older version (or you aren't sure) | **`update_to_latest.sql`, one file.** It adds only what is missing and can be run again safely | Kept |
| `lensync_accounting_db`, and you want to start over | Newest `full_install` folder, as above | **Erased** |

**Warning:** `schema.sql` and `seed.sql` erase all LenSync data on that laptop. Never use them to update a database
that has real records. Other databases in XAMPP aren't affected.

## How to import

**phpMyAdmin:** start MySQL in XAMPP, open phpMyAdmin, click **Import**, choose the file, click **Import**. One file at a
time, in order.

**Command line** (PowerShell, from the project folder; change the path for other files):

```
C:\xampp\mysql\bin\mysql.exe -uroot --default-character-set=utf8mb4 -e "source database/full_install/2026-12-14/schema.sql"
C:\xampp\mysql\bin\mysql.exe -uroot --default-character-set=utf8mb4 -e "source database/full_install/2026-12-14/seed.sql"
```

## Which migrations does this laptop have?

Open `lensync_accounting_db` in phpMyAdmin, click **SQL**, and run this. 1 = already there, 0 = missing.
If any shows 0, back up and import `update_to_latest.sql`. Don't import a single migration that shows 1: it stops with
"#1060 - Duplicate column name" (nothing is changed or lost, the database simply has it already).

```sql
SELECT
 (SELECT COUNT(*) FROM information_schema.columns  WHERE table_schema = 'lensync_accounting_db'
   AND table_name = 'report_history' AND column_name = 'report_no')           AS migration_001,
 (SELECT COUNT(*) FROM information_schema.tables   WHERE table_schema = 'lensync_accounting_db'
   AND table_name = 'expense_payments')                                       AS migration_002,
 (SELECT COUNT(*) FROM information_schema.triggers WHERE trigger_schema = 'lensync_accounting_db'
   AND trigger_name = 'trg_users_bd')                                         AS migration_003,
 (SELECT COUNT(*) FROM information_schema.columns  WHERE table_schema = 'lensync_accounting_db'
   AND table_name = 'accounting_periods' AND column_name = 'reopen_reason')   AS migration_004,
 (SELECT COUNT(*) FROM information_schema.columns  WHERE table_schema = 'lensync_accounting_db'
   AND table_name = 'expense_transactions' AND column_name = 'is_rejected')   AS migration_005,
 (SELECT COUNT(*) FROM information_schema.columns  WHERE table_schema = 'lensync_accounting_db'
   AND table_name = 'studio_settings' AND column_name = 'auto_logout_minutes' AND column_default = '0') AS migration_006,
 (SELECT COUNT(*) FROM information_schema.columns  WHERE table_schema = 'lensync_accounting_db'
   AND table_name = 'revenue_transactions' AND column_name = 'credit_terms_days') AS migration_007;
```

## Moving your real data to another laptop

These files hold only the structure and sample data, not your records. Use **Settings > Backup & Restore** in LenSync
to make a backup (one `.lensync` file), then restore it on the other laptop. If the backup is from an older LenSync, the
migrations it needs run by themselves.

## When the database changes (for developers)

1. Add `migrations/<today, yyyy-mm-dd>/NNN_description.sql`. The number keeps counting up across folders.
2. Make the same change in `schema.sql` and `seed.sql`, and rename their folder to the same date. Keep only **one**
   `full_install` folder; older versions are in git.
3. Embed the migration in `LenSyncAccounting.vbproj` and add it to `Services/SchemaMigrations.vb`, so restoring an older
   backup runs it. Keep its `USE lensync_accounting_db;` on its own line and don't name the database anywhere else.
4. Add the same change to `update_to_latest.sql`, written so it can run twice (`IF NOT EXISTS`, `CREATE OR REPLACE`).
5. Update this file: the latest version, the folder list and the check above.
