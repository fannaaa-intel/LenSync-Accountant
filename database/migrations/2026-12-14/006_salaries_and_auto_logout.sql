-- =====================================================================================================
-- 006_salaries_and_auto_logout.sql  (Phase 11.2: settings and small removals)
--
--   1. "Salaries and Wages" becomes "Salaries": ledger account 6040 and its expense category.
--      Expenses and journal lines store the category / account id, not the name, so no transaction row is
--      touched, no amount changes and the closed-period triggers are not involved. Reports already saved in
--      report_history keep the old name (they are read-only snapshots).
--      Only the original name is changed: a name the studio typed itself stays. If another account or category
--      is already called "Salaries" (names are unique), that one is left alone and so is the old name.
--   2. Automatic logout was removed from LenSync: auto_logout_minutes = 0, also as the default. The column stays
--      so old backups restore, and 'Auto Logout' stays allowed in user_sessions / login_history for old rows.
--
-- schema.sql and seed.sql already contain all of this; run this file only on a database created before
-- Phase 11.2 (after 001-005). Back the database up first. Running it twice changes nothing more.
-- =====================================================================================================

SET NAMES utf8mb4;
USE lensync_accounting_db;

UPDATE ledger_accounts a
LEFT JOIN ledger_accounts other ON other.name = 'Salaries' AND other.id <> a.id
SET a.name = 'Salaries'
WHERE a.code = '6040' AND a.name = 'Salaries and Wages' AND other.id IS NULL;

UPDATE expense_categories c
JOIN ledger_accounts a ON a.id = c.account_id
LEFT JOIN expense_categories other ON other.name = 'Salaries' AND other.id <> c.id
SET c.name = 'Salaries'
WHERE a.code = '6040' AND c.name = 'Salaries and Wages' AND other.id IS NULL;

UPDATE studio_settings SET auto_logout_minutes = 0 WHERE auto_logout_minutes <> 0;

ALTER TABLE studio_settings
    MODIFY auto_logout_minutes SMALLINT NOT NULL DEFAULT 0; -- not used since Phase 11.2

-- Result: account and category should both say Salaries, auto_logout_minutes 0.
SELECT a.code, a.name AS account, c.name AS category, (SELECT auto_logout_minutes FROM studio_settings WHERE id = 1) AS auto_logout_minutes
FROM ledger_accounts a LEFT JOIN expense_categories c ON c.account_id = a.id
WHERE a.code = '6040';
