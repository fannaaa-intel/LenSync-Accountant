-- =====================================================================================================
-- 007_credit_terms.sql  (Phase 11.3: credit terms)
--
--   1. credit_terms_days on income and expenses (30 = "n/30", 0 = due on receipt, NULL = no terms recorded),
--      due_date on income, and studio_settings.default_credit_terms_days (30).
--   2. billing_payments.credit_terms_days: the terms the Billing System sends (NULL = it sent none).
--   3. Existing records get the default terms. Their due date is filled in (date + terms) only where it was
--      empty: a due date that was already there stays, even when it isn't date + terms.
--   4. v_invoice_balances gets the terms, the due date and the overdue balance.
--
-- Closed periods: records dated in a closed month are read-only (triggers), so step 3 leaves them out. They
-- keep no terms, and income there has no due date, so it never shows as overdue. No amount and no report total
-- changes. updated_at is kept; one audit_log row per table says how many records were filled in.
--
-- schema.sql and seed.sql already contain all of this; run this file only on a database created before
-- Phase 11.3 (after 001-006). Back the database up first. If it was already applied, the first statement stops
-- with "Duplicate column name" and nothing changes.
-- =====================================================================================================

SET NAMES utf8mb4;
USE lensync_accounting_db;

ALTER TABLE studio_settings
    ADD COLUMN default_credit_terms_days SMALLINT NOT NULL DEFAULT 30 AFTER capitalisation_threshold,
    ADD CONSTRAINT ck_settings_terms CHECK (default_credit_terms_days BETWEEN 0 AND 365);

ALTER TABLE billing_payments
    ADD COLUMN credit_terms_days SMALLINT NULL AFTER payment_status;

ALTER TABLE revenue_transactions
    ADD COLUMN credit_terms_days SMALLINT NULL AFTER invoice_date,
    ADD COLUMN due_date          DATE     NULL AFTER credit_terms_days,
    ADD KEY ix_revenue_due (due_date),
    ADD CONSTRAINT ck_revenue_terms CHECK (credit_terms_days IS NULL OR credit_terms_days BETWEEN 0 AND 365),
    ADD CONSTRAINT ck_revenue_due   CHECK (due_date IS NULL OR due_date >= invoice_date);

ALTER TABLE expense_transactions
    ADD COLUMN credit_terms_days SMALLINT NULL AFTER expense_date,
    ADD CONSTRAINT ck_expense_terms CHECK (credit_terms_days IS NULL OR credit_terms_days BETWEEN 0 AND 365);

-- -----------------------------------------------------------------------------------------------------
-- Existing records (open months only)
-- -----------------------------------------------------------------------------------------------------
SET @terms = (SELECT default_credit_terms_days FROM studio_settings WHERE id = 1);
SET @terms = COALESCE(@terms, 30);

START TRANSACTION;

UPDATE revenue_transactions
SET credit_terms_days = @terms,
    due_date          = COALESCE(due_date, invoice_date + INTERVAL @terms DAY),
    updated_at        = updated_at
WHERE fn_period_is_closed(COALESCE(payment_date, invoice_date)) = 0;
SET @rev = ROW_COUNT();

SET @exp_filled = (SELECT COUNT(*) FROM expense_transactions WHERE due_date IS NULL AND fn_period_is_closed(expense_date) = 0);
UPDATE expense_transactions
SET credit_terms_days = @terms,
    due_date          = COALESCE(due_date, expense_date + INTERVAL @terms DAY),
    updated_at        = updated_at
WHERE fn_period_is_closed(expense_date) = 0;
SET @exp = ROW_COUNT();

INSERT INTO audit_log (username, action, table_name, description) VALUES
('(migration 007)', 'Edit', 'revenue_transactions',
 CONCAT('Credit terms added: ', @rev, ' income records set to n/', @terms, ', due date = invoice date + terms. Closed months left as they were.')),
('(migration 007)', 'Edit', 'expense_transactions',
 CONCAT('Credit terms added: ', @exp, ' expenses set to n/', @terms, '; ', @exp_filled, ' empty due dates filled in. Closed months left as they were.'));

COMMIT;

-- -----------------------------------------------------------------------------------------------------
-- View (same text as schema.sql)
-- -----------------------------------------------------------------------------------------------------
CREATE OR REPLACE VIEW v_invoice_balances AS
SELECT r.invoice_no,
       MIN(r.invoice_date)                    AS invoice_date,
       MAX(r.customer_id)                     AS customer_id,
       MAX(r.customer_name)                   AS customer_name,
       MAX(r.service_name)                    AS service_name,
       MAX(r.package_name)                    AS package_name,
       MAX(r.invoice_total)                   AS invoice_total,
       SUM(r.amount_paid)                     AS total_paid,
       MAX(r.invoice_total) - SUM(r.amount_paid) AS balance,
       MAX(r.payment_date)                    AS last_payment_date,
       COUNT(*)                               AS transaction_count,
       CAST(SUBSTRING_INDEX(GROUP_CONCAT(r.credit_terms_days ORDER BY r.id DESC), ',', 1) AS SIGNED) AS credit_terms_days,
       CAST(SUBSTRING_INDEX(GROUP_CONCAT(r.due_date ORDER BY r.id DESC), ',', 1) AS DATE)            AS due_date,
       CASE WHEN CAST(SUBSTRING_INDEX(GROUP_CONCAT(r.due_date ORDER BY r.id DESC), ',', 1) AS DATE) < CURDATE()
            THEN MAX(r.invoice_total) - SUM(r.amount_paid) ELSE 0 END                                AS overdue_balance
FROM revenue_transactions r
WHERE r.is_deleted = 0
  AND r.is_duplicate = 0
  AND r.is_rejected = 0
GROUP BY r.invoice_no;

-- Result: how many records have terms, and how many were left alone because their month is closed.
SELECT 'income' AS records, COUNT(*) AS total, COUNT(credit_terms_days) AS with_terms, COUNT(*) - COUNT(credit_terms_days) AS closed_month
FROM revenue_transactions
UNION ALL
SELECT 'expenses', COUNT(*), COUNT(credit_terms_days), COUNT(*) - COUNT(credit_terms_days) FROM expense_transactions;
