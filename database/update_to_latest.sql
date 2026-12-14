-- =====================================================================================================
-- update_to_latest.sql  (migrations 001 to 007 in ONE file)
--
-- Brings any existing LenSync database up to date and keeps its records. Use this instead of importing the files
-- in migrations/ one by one.
--   * It looks at what the database already has and adds only what is missing, so there is no
--     "#1060 - Duplicate column name" error, whichever migrations were imported before.
--   * Running it again is safe: on a database that is already up to date, no record changes.
--   * What each change is for is explained in migrations/.../001 to 007.
--
-- phpMyAdmin: Import > choose this file > Import. No red "Error" box = the database is up to date.
-- Back the database up first (phpMyAdmin > Export). For a laptop with no LenSync database yet, use full_install/.
-- Needs XAMPP's MariaDB (10.2 or later).
-- =====================================================================================================

SET NAMES utf8mb4;
USE lensync_accounting_db;

DROP PROCEDURE IF EXISTS lensync_update_to_latest;

DELIMITER $$

CREATE PROCEDURE lensync_update_to_latest()
BEGIN
    DECLARE v_equipment TINYINT DEFAULT 0;      -- 1 = the equipment settings (002) are new here
    DECLARE v_terms     TINYINT DEFAULT 0;      -- 1 = credit terms (007) are new here
    DECLARE v_last_pay  INT DEFAULT 0;
    DECLARE v_rev       INT DEFAULT 0;
    DECLARE v_exp       INT DEFAULT 0;
    DECLARE v_filled    INT DEFAULT 0;

    IF (SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = DATABASE()
        AND table_name IN ('report_history', 'expense_transactions', 'revenue_transactions', 'studio_settings')) < 4 THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This database has no LenSync tables. Import full_install (schema.sql, then seed.sql) instead.';
    END IF;

    -- ---------- 001: report history ----------
    ALTER TABLE report_history
        ADD COLUMN IF NOT EXISTS report_no           VARCHAR(20)  NULL AFTER id,
        ADD COLUMN IF NOT EXISTS requested_method    VARCHAR(10)  NULL AFTER accounting_method,
        ADD COLUMN IF NOT EXISTS excluded_items      INT          NOT NULL DEFAULT 0 AFTER net_income,
        ADD COLUMN IF NOT EXISTS closed_periods      VARCHAR(255) NULL AFTER excluded_items,
        ADD COLUMN IF NOT EXISTS regenerated_from_id INT          NULL AFTER generated_at;

    UPDATE report_history SET report_no = CONCAT('RPT-', LPAD(id, 6, '0')) WHERE report_no IS NULL;
    UPDATE report_history SET requested_method = accounting_method WHERE requested_method IS NULL;

    ALTER TABLE report_history
        MODIFY COLUMN report_no        VARCHAR(20) NOT NULL,
        MODIFY COLUMN requested_method VARCHAR(10) NOT NULL,
        ADD UNIQUE KEY IF NOT EXISTS uq_reports_no (report_no),
        ADD KEY IF NOT EXISTS ix_reports_user (generated_by, generated_at),
        ADD CONSTRAINT fk_reports_regenerated FOREIGN KEY IF NOT EXISTS (regenerated_from_id) REFERENCES report_history (id),
        ADD CONSTRAINT IF NOT EXISTS ck_reports_requested CHECK (requested_method IN ('Cash', 'Accrual')),
        ADD CONSTRAINT IF NOT EXISTS ck_reports_excluded  CHECK (excluded_items >= 0);

    INSERT INTO document_sequences (doc_type, prefix, next_no, pad_length)
    SELECT 'RPT', 'RPT-', COALESCE(MAX(id), 0) + 1, 6 FROM report_history
    ON DUPLICATE KEY UPDATE doc_type = doc_type;

    -- ---------- 002: equipment settings (capitalisation_threshold is added last: it marks this part as done) ----------
    SET v_equipment = (SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = DATABASE()
                       AND table_name = 'studio_settings' AND column_name = 'capitalisation_threshold') = 0;

    ALTER TABLE expense_categories
        ADD COLUMN IF NOT EXISTS can_capitalise TINYINT(1) NOT NULL DEFAULT 0 AFTER account_id;

    IF v_equipment = 1 THEN
        INSERT IGNORE INTO ledger_accounts (code, name, account_type, description, is_system, sort_order) VALUES
        ('1500', 'Equipment (Fixed Assets)', 'Asset',             'Capitalised cameras, lenses and lighting, at cost', 1, 45),
        ('1510', 'Accumulated Depreciation', 'Asset',             'Depreciation posted on fixed assets so far (contra-asset, credit balance)', 1, 46),
        ('6095', 'Depreciation Expense',     'Operating Expense', 'Monthly straight-line depreciation of fixed assets', 1, 395);

        UPDATE ledger_accounts
        SET description = 'Cameras, lenses, tripods, lighting below the capitalisation threshold (expensed when bought)'
        WHERE code = '6090';

        UPDATE expense_categories ec JOIN ledger_accounts a ON a.id = ec.account_id
        SET ec.can_capitalise = 1
        WHERE a.code = '6090';
    END IF;

    ALTER TABLE studio_settings
        ADD COLUMN IF NOT EXISTS capitalisation_threshold DECIMAL(12,2) NOT NULL DEFAULT 10000.00 AFTER tax_rate,
        ADD CONSTRAINT IF NOT EXISTS ck_settings_capital CHECK (capitalisation_threshold >= 0);

    IF NOT EXISTS (SELECT 1 FROM information_schema.check_constraints WHERE constraint_schema = DATABASE()
                   AND constraint_name = 'ck_journal_type' AND check_clause LIKE '%Depreciation%') THEN
        ALTER TABLE journal_entries DROP CONSTRAINT IF EXISTS ck_journal_type;
        ALTER TABLE journal_entries
            ADD CONSTRAINT ck_journal_type CHECK (entry_type IN ('Adjustment', 'Correction', 'Reversal', 'Opening Balance', 'Depreciation', 'Other'));
    END IF;

    -- ---------- 002: bill payments ----------

    CREATE TABLE IF NOT EXISTS expense_payments (
        id                      INT AUTO_INCREMENT PRIMARY KEY,
        payment_no              VARCHAR(20)   NOT NULL,                -- PAY-000001
        expense_transaction_id  INT           NOT NULL,
        payment_date            DATE          NOT NULL,
        amount                  DECIMAL(12,2) NOT NULL,
        payment_method_id       INT           NULL,
        reference_no            VARCHAR(50)   NULL,                    -- OR / bank / e-wallet reference
        notes                   VARCHAR(255)  NULL,
        source                  VARCHAR(10)   NOT NULL DEFAULT 'LenSync',
        source_ref              VARCHAR(40)   NULL,                    -- Inventory's id for an imported first payment
        is_initial              TINYINT(1)    NOT NULL DEFAULT 0,      -- paid when the bill was recorded
        recorded_by             INT           NULL,
        recorded_at             DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
        is_verified             TINYINT(1)    NOT NULL DEFAULT 0,
        verified_by             INT           NULL,
        verified_at             DATETIME      NULL,
        is_voided               TINYINT(1)    NOT NULL DEFAULT 0,
        voided_by               INT           NULL,
        voided_at               DATETIME      NULL,
        void_reason             VARCHAR(255)  NULL,
        UNIQUE KEY uq_payment_no (payment_no),
        UNIQUE KEY uq_payment_source (source, source_ref),             -- an imported payment is never imported twice
        KEY ix_payment_expense (expense_transaction_id, is_voided),
        KEY ix_payment_date (payment_date),
        KEY ix_payment_review (is_voided, is_verified),
        CONSTRAINT fk_payment_expense  FOREIGN KEY (expense_transaction_id) REFERENCES expense_transactions (id),
        CONSTRAINT fk_payment_method   FOREIGN KEY (payment_method_id)      REFERENCES payment_methods (id),
        CONSTRAINT fk_payment_recorder FOREIGN KEY (recorded_by)            REFERENCES users (id),
        CONSTRAINT fk_payment_verifier FOREIGN KEY (verified_by)            REFERENCES users (id),
        CONSTRAINT fk_payment_voider   FOREIGN KEY (voided_by)              REFERENCES users (id),
        CONSTRAINT ck_payment_amount   CHECK (amount > 0),
        CONSTRAINT ck_payment_source   CHECK (source IN ('Inventory', 'LenSync')),
        CONSTRAINT ck_payment_ref      CHECK (source = 'LenSync' OR source_ref IS NOT NULL),
        CONSTRAINT ck_payment_verified CHECK (is_verified = 0 OR verified_at IS NOT NULL),
        CONSTRAINT ck_payment_voided   CHECK (is_voided = 0 OR (voided_at IS NOT NULL AND voided_by IS NOT NULL
                                                                 AND void_reason IS NOT NULL AND void_reason <> ''))
    ) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

    -- Only a database from before 002 still has amount_paid: each bill's amount paid becomes its first payment.
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = DATABASE()
               AND table_name = 'expense_transactions' AND column_name = 'amount_paid') THEN
        SET v_last_pay = (SELECT COALESCE(MAX(CAST(SUBSTRING(payment_no, 5) AS UNSIGNED)), 0) FROM expense_payments);

        INSERT INTO expense_payments
            (payment_no, expense_transaction_id, payment_date, amount, payment_method_id, reference_no, source, source_ref,
             is_initial, recorded_by, recorded_at, is_verified, verified_by, verified_at)
        SELECT CONCAT('PAY-', LPAD(v_last_pay + ROW_NUMBER() OVER (ORDER BY e.expense_date, e.created_at, e.id), 6, '0')),
               e.id, e.expense_date, e.amount_paid, e.payment_method_id,
               IF(e.source = 'Operating', e.reference_no, NULL),
               IF(e.source = 'Inventory', 'Inventory', 'LenSync'), IF(e.source = 'Inventory', e.source_ref, NULL),
               1, e.created_by, e.created_at,
               IF(e.is_verified = 1 AND e.is_duplicate = 0, 1, 0),
               IF(e.is_verified = 1 AND e.is_duplicate = 0, e.verified_by, NULL),
               IF(e.is_verified = 1 AND e.is_duplicate = 0, e.verified_at, NULL)
        FROM expense_transactions e
        WHERE e.amount_paid > 0
          AND NOT EXISTS (SELECT 1 FROM expense_payments p WHERE p.expense_transaction_id = e.id)
        ORDER BY e.expense_date, e.created_at, e.id;

        -- Paid / balance / status are computed from the payments from now on.
        ALTER TABLE expense_transactions
            DROP CONSTRAINT IF EXISTS ck_expense_consist,
            DROP CONSTRAINT IF EXISTS ck_expense_status,
            DROP CONSTRAINT IF EXISTS ck_expense_amounts;
        ALTER TABLE expense_transactions DROP FOREIGN KEY IF EXISTS fk_expense_method;
        ALTER TABLE expense_transactions
            DROP INDEX IF EXISTS ix_expense_status,
            DROP COLUMN IF EXISTS balance;
        ALTER TABLE expense_transactions
            DROP COLUMN amount_paid,
            DROP COLUMN IF EXISTS payment_method_id,
            DROP COLUMN IF EXISTS payment_status,
            ADD CONSTRAINT ck_expense_amounts CHECK (quantity > 0 AND unit_price >= 0 AND total_amount >= 0);
    END IF;

    INSERT INTO document_sequences (doc_type, prefix, next_no, pad_length)
    SELECT 'PAY', 'PAY-', COUNT(*) + 1, 6 FROM expense_payments
    ON DUPLICATE KEY UPDATE doc_type = doc_type;

    -- ---------- 002: fixed assets and depreciation ----------

    CREATE TABLE IF NOT EXISTS fixed_assets (
        id                      INT AUTO_INCREMENT PRIMARY KEY,
        asset_no                VARCHAR(20)   NOT NULL,                -- FA-000001
        asset_name              VARCHAR(150)  NOT NULL,
        asset_category          VARCHAR(60)   NOT NULL,                -- e.g. Camera, Lens, Lighting (free text)
        expense_transaction_id  INT           NULL,                    -- the capitalised expense (out of the P&L)
        purchase_date           DATE          NOT NULL,
        cost                    DECIMAL(12,2) NOT NULL,
        salvage_value           DECIMAL(12,2) NOT NULL DEFAULT 0.00,
        useful_life_months      SMALLINT      NOT NULL,
        depreciation_start      DATE          NOT NULL,                -- first day of the first month depreciated
        asset_account_id        INT           NOT NULL,                -- Equipment (fixed assets), an Asset account
        accumulated_account_id  INT           NOT NULL,                -- Accumulated Depreciation (credit side)
        expense_account_id      INT           NOT NULL,                -- Depreciation Expense (Operating Expense)
        status                  VARCHAR(10)   NOT NULL DEFAULT 'Active',
        disposed_date           DATE          NULL,                    -- no depreciation after it (no gain / loss yet)
        disposed_by             INT           NULL,
        disposed_at             DATETIME      NULL,
        dispose_reason          VARCHAR(255)  NULL,
        notes                   VARCHAR(500)  NULL,
        created_by              INT           NOT NULL,
        created_at              DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
        updated_at              DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
        UNIQUE KEY uq_assets_no (asset_no),
        UNIQUE KEY uq_assets_expense (expense_transaction_id),         -- an expense is capitalised once
        KEY ix_assets_status (status),
        CONSTRAINT fk_assets_expense     FOREIGN KEY (expense_transaction_id) REFERENCES expense_transactions (id),
        CONSTRAINT fk_assets_account     FOREIGN KEY (asset_account_id)       REFERENCES ledger_accounts (id),
        CONSTRAINT fk_assets_accumulated FOREIGN KEY (accumulated_account_id) REFERENCES ledger_accounts (id),
        CONSTRAINT fk_assets_expense_acc FOREIGN KEY (expense_account_id)     REFERENCES ledger_accounts (id),
        CONSTRAINT fk_assets_disposer    FOREIGN KEY (disposed_by)            REFERENCES users (id),
        CONSTRAINT fk_assets_creator     FOREIGN KEY (created_by)             REFERENCES users (id),
        CONSTRAINT ck_assets_cost        CHECK (cost > 0 AND salvage_value >= 0 AND salvage_value < cost),
        CONSTRAINT ck_assets_life        CHECK (useful_life_months BETWEEN 1 AND 600),
        CONSTRAINT ck_assets_start       CHECK (DAYOFMONTH(depreciation_start) = 1
                                                AND depreciation_start >= purchase_date - INTERVAL (DAYOFMONTH(purchase_date) - 1) DAY),
        CONSTRAINT ck_assets_status      CHECK (status IN ('Active', 'Disposed')),
        CONSTRAINT ck_assets_disposed    CHECK (status = 'Active' OR (disposed_date IS NOT NULL AND disposed_at IS NOT NULL
                                                                      AND disposed_by IS NOT NULL AND dispose_reason IS NOT NULL))
    ) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

    CREATE TABLE IF NOT EXISTS depreciation_runs (
        id                INT AUTO_INCREMENT PRIMARY KEY,
        period_month      DATE          NOT NULL,                      -- first day of the month
        journal_entry_id  INT           NOT NULL,
        total_amount      DECIMAL(12,2) NOT NULL,
        is_active         TINYINT(1)    NOT NULL DEFAULT 1,
        active_month      DATE          AS (IF(is_active = 1, period_month, NULL)) STORED,
        created_by        INT           NOT NULL,
        created_at        DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
        UNIQUE KEY uq_deprun_active (active_month),                    -- one active run per month
        UNIQUE KEY uq_deprun_journal (journal_entry_id),
        KEY ix_deprun_month (period_month),
        CONSTRAINT fk_deprun_journal FOREIGN KEY (journal_entry_id) REFERENCES journal_entries (id),
        CONSTRAINT fk_deprun_creator FOREIGN KEY (created_by)       REFERENCES users (id),
        CONSTRAINT ck_deprun_month   CHECK (DAYOFMONTH(period_month) = 1),
        CONSTRAINT ck_deprun_total   CHECK (total_amount > 0)
    ) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

    CREATE TABLE IF NOT EXISTS depreciation_run_lines (
        id               INT AUTO_INCREMENT PRIMARY KEY,
        run_id           INT           NOT NULL,
        fixed_asset_id   INT           NOT NULL,
        months_covered   SMALLINT      NOT NULL DEFAULT 1,             -- > 1 when it catches up missed months
        amount           DECIMAL(12,2) NOT NULL,
        UNIQUE KEY uq_deprun_line (run_id, fixed_asset_id),
        KEY ix_deprun_asset (fixed_asset_id),
        CONSTRAINT fk_depline_run   FOREIGN KEY (run_id)         REFERENCES depreciation_runs (id),
        CONSTRAINT fk_depline_asset FOREIGN KEY (fixed_asset_id) REFERENCES fixed_assets (id),
        CONSTRAINT ck_depline_amt   CHECK (amount > 0 AND months_covered >= 1)
    ) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

    INSERT INTO document_sequences (doc_type, prefix, next_no, pad_length)
    VALUES ('FA', 'FA-', 1, 6)
    ON DUPLICATE KEY UPDATE doc_type = doc_type;

    -- ---------- 003 is triggers only (below) ----------

    -- ---------- 004: reopening periods, backup history ----------
    ALTER TABLE accounting_periods
        ADD COLUMN IF NOT EXISTS reopened_by   INT          NULL AFTER closed_at,
        ADD COLUMN IF NOT EXISTS reopened_at   DATETIME     NULL AFTER reopened_by,
        ADD COLUMN IF NOT EXISTS reopen_reason VARCHAR(255) NULL AFTER reopened_at,
        ADD CONSTRAINT fk_periods_reopened_by FOREIGN KEY IF NOT EXISTS (reopened_by) REFERENCES users (id),
        ADD CONSTRAINT IF NOT EXISTS ck_periods_reopen CHECK (reopened_at IS NULL OR (reopened_by IS NOT NULL AND reopen_reason IS NOT NULL));

    ALTER TABLE backup_history
        ADD COLUMN IF NOT EXISTS database_name        VARCHAR(64) NULL AFTER file_size_bytes,
        ADD COLUMN IF NOT EXISTS includes_attachments TINYINT(1)  NOT NULL DEFAULT 0 AFTER database_name,
        ADD COLUMN IF NOT EXISTS attachment_files     INT         NULL AFTER includes_attachments,
        ADD COLUMN IF NOT EXISTS is_deleted           TINYINT(1)  NOT NULL DEFAULT 0 AFTER performed_by,
        ADD COLUMN IF NOT EXISTS deleted_by           INT         NULL AFTER is_deleted,
        ADD COLUMN IF NOT EXISTS deleted_at           DATETIME    NULL AFTER deleted_by,
        ADD CONSTRAINT fk_backup_deleted_by FOREIGN KEY IF NOT EXISTS (deleted_by) REFERENCES users (id),
        ADD CONSTRAINT IF NOT EXISTS ck_backup_deleted CHECK (is_deleted = 0 OR (deleted_at IS NOT NULL AND deleted_by IS NOT NULL));

    -- ---------- 005: Pending / Approved / Rejected ----------
    ALTER TABLE revenue_transactions
        ADD COLUMN IF NOT EXISTS is_rejected      TINYINT(1)   NOT NULL DEFAULT 0 AFTER verified_at,
        ADD COLUMN IF NOT EXISTS rejected_by      INT          NULL AFTER is_rejected,
        ADD COLUMN IF NOT EXISTS rejected_at      DATETIME     NULL AFTER rejected_by,
        ADD COLUMN IF NOT EXISTS rejection_reason VARCHAR(255) NULL AFTER rejected_at,
        ADD CONSTRAINT fk_revenue_rejecter FOREIGN KEY IF NOT EXISTS (rejected_by) REFERENCES users (id),
        ADD CONSTRAINT IF NOT EXISTS ck_revenue_rejected CHECK (is_rejected = 0 OR (is_verified = 0 AND rejected_by IS NOT NULL
                                                  AND rejected_at IS NOT NULL AND rejection_reason IS NOT NULL AND rejection_reason <> ''));

    ALTER TABLE expense_transactions
        ADD COLUMN IF NOT EXISTS is_rejected      TINYINT(1)   NOT NULL DEFAULT 0 AFTER verified_at,
        ADD COLUMN IF NOT EXISTS rejected_by      INT          NULL AFTER is_rejected,
        ADD COLUMN IF NOT EXISTS rejected_at      DATETIME     NULL AFTER rejected_by,
        ADD COLUMN IF NOT EXISTS rejection_reason VARCHAR(255) NULL AFTER rejected_at,
        ADD CONSTRAINT fk_expense_rejecter FOREIGN KEY IF NOT EXISTS (rejected_by) REFERENCES users (id),
        ADD CONSTRAINT IF NOT EXISTS ck_expense_rejected CHECK (is_rejected = 0 OR (is_verified = 0 AND rejected_by IS NOT NULL
                                                  AND rejected_at IS NOT NULL AND rejection_reason IS NOT NULL AND rejection_reason <> ''));

    ALTER TABLE expense_payments
        ADD COLUMN IF NOT EXISTS is_rejected      TINYINT(1)   NOT NULL DEFAULT 0 AFTER verified_at,
        ADD COLUMN IF NOT EXISTS rejected_by      INT          NULL AFTER is_rejected,
        ADD COLUMN IF NOT EXISTS rejected_at      DATETIME     NULL AFTER rejected_by,
        ADD COLUMN IF NOT EXISTS rejection_reason VARCHAR(255) NULL AFTER rejected_at,
        ADD CONSTRAINT fk_payment_rejecter FOREIGN KEY IF NOT EXISTS (rejected_by) REFERENCES users (id),
        ADD CONSTRAINT IF NOT EXISTS ck_payment_rejected CHECK (is_rejected = 0 OR (is_verified = 0 AND rejected_by IS NOT NULL
                                                  AND rejected_at IS NOT NULL AND rejection_reason IS NOT NULL AND rejection_reason <> ''));

    -- ---------- 006: "Salaries", automatic logout removed ----------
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
    ALTER TABLE studio_settings MODIFY auto_logout_minutes SMALLINT NOT NULL DEFAULT 0;

    -- ---------- 007: credit terms (default_credit_terms_days is added last: it marks this part as done) ----------
    SET v_terms = (SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = DATABASE()
                   AND ((table_name = 'studio_settings' AND column_name = 'default_credit_terms_days')
                     OR (table_name IN ('revenue_transactions', 'expense_transactions') AND column_name = 'credit_terms_days'))) < 3;

    ALTER TABLE billing_payments
        ADD COLUMN IF NOT EXISTS credit_terms_days SMALLINT NULL AFTER payment_status;

    ALTER TABLE revenue_transactions
        ADD COLUMN IF NOT EXISTS credit_terms_days SMALLINT NULL AFTER invoice_date,
        ADD COLUMN IF NOT EXISTS due_date          DATE     NULL AFTER credit_terms_days,
        ADD KEY IF NOT EXISTS ix_revenue_due (due_date),
        ADD CONSTRAINT IF NOT EXISTS ck_revenue_terms CHECK (credit_terms_days IS NULL OR credit_terms_days BETWEEN 0 AND 365),
        ADD CONSTRAINT IF NOT EXISTS ck_revenue_due   CHECK (due_date IS NULL OR due_date >= invoice_date);

    ALTER TABLE expense_transactions
        ADD COLUMN IF NOT EXISTS credit_terms_days SMALLINT NULL AFTER expense_date,
        ADD CONSTRAINT IF NOT EXISTS ck_expense_terms CHECK (credit_terms_days IS NULL OR credit_terms_days BETWEEN 0 AND 365);

    -- Existing records get n/30, in open months only (closed months are read-only). Never on a database that
    -- already has credit terms: the terms entered there stay.
    IF v_terms = 1 THEN
        START TRANSACTION;

        UPDATE revenue_transactions
        SET credit_terms_days = 30,
            due_date          = COALESCE(due_date, invoice_date + INTERVAL 30 DAY),
            updated_at        = updated_at
        WHERE credit_terms_days IS NULL AND fn_period_is_closed(COALESCE(payment_date, invoice_date)) = 0;
        SET v_rev = ROW_COUNT();

        SET v_filled = (SELECT COUNT(*) FROM expense_transactions
                        WHERE credit_terms_days IS NULL AND due_date IS NULL AND fn_period_is_closed(expense_date) = 0);
        UPDATE expense_transactions
        SET credit_terms_days = 30,
            due_date          = COALESCE(due_date, expense_date + INTERVAL 30 DAY),
            updated_at        = updated_at
        WHERE credit_terms_days IS NULL AND fn_period_is_closed(expense_date) = 0;
        SET v_exp = ROW_COUNT();

        INSERT INTO audit_log (username, action, table_name, description) VALUES
        ('(migration 007)', 'Edit', 'revenue_transactions',
         CONCAT('Credit terms added: ', v_rev, ' income records set to n/30, due date = invoice date + terms. Closed months left as they were.')),
        ('(migration 007)', 'Edit', 'expense_transactions',
         CONCAT('Credit terms added: ', v_exp, ' expenses set to n/30; ', v_filled, ' empty due dates filled in. Closed months left as they were.'));

        COMMIT;
    END IF;

    ALTER TABLE studio_settings
        ADD COLUMN IF NOT EXISTS default_credit_terms_days SMALLINT NOT NULL DEFAULT 30 AFTER capitalisation_threshold,
        ADD CONSTRAINT IF NOT EXISTS ck_settings_terms CHECK (default_credit_terms_days BETWEEN 0 AND 365);
END$$

DELIMITER ;

CALL lensync_update_to_latest();

DROP PROCEDURE IF EXISTS lensync_update_to_latest;

-- =====================================================================================================
-- Views (same text as schema.sql)
-- =====================================================================================================

-- Receivables: per invoice, total billed minus everything paid so far (Pending and Approved; Rejected records
-- are left out, so a rejected payment doesn't lower what the customer owes).
-- Credit terms and due date: those of the invoice's newest record that has them (an invoice has one record per
-- payment). overdue_balance: the balance once the due date has passed. Terms never change a report total.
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

-- Per bill: what was paid, what is still owed and the payment status, computed from its payments
-- (Phase 7.5). Only approved (is_verified), non-voided, non-rejected payments count: amount_paid, balance and payment_status use them.
-- pending_amount = recorded but not verified yet; open_amount = what can still be recorded as paid;
-- recorded_status = the status if every recorded payment were verified (what was entered, shown for bills
-- that aren't verified yet).
CREATE OR REPLACE VIEW v_expense_balances AS
SELECT e.id                                                                       AS expense_id,
       e.total_amount                                                             AS total_amount,
       COALESCE(SUM(CASE WHEN p.is_verified = 1 THEN p.amount END), 0)            AS amount_paid,
       COALESCE(SUM(CASE WHEN p.is_verified = 0 THEN p.amount END), 0)            AS pending_amount,
       e.total_amount - COALESCE(SUM(CASE WHEN p.is_verified = 1 THEN p.amount END), 0) AS balance,
       e.total_amount - COALESCE(SUM(p.amount), 0)                                AS open_amount,
       CASE WHEN COALESCE(SUM(CASE WHEN p.is_verified = 1 THEN p.amount END), 0) >= e.total_amount THEN 'Paid'
            WHEN COALESCE(SUM(CASE WHEN p.is_verified = 1 THEN p.amount END), 0) > 0 THEN 'Partially Paid'
            ELSE 'Unpaid' END                                                     AS payment_status,
       CASE WHEN COALESCE(SUM(p.amount), 0) >= e.total_amount THEN 'Paid'
            WHEN COALESCE(SUM(p.amount), 0) > 0 THEN 'Partially Paid'
            ELSE 'Unpaid' END                                                     AS recorded_status,
       COUNT(p.id)                                                                AS payment_count,
       COALESCE(SUM(p.is_verified = 0), 0)                                        AS unverified_payments,
       MAX(CASE WHEN p.is_verified = 1 THEN p.payment_date END)                   AS last_payment_date,
       SUBSTRING_INDEX(GROUP_CONCAT(p.payment_method_id ORDER BY p.payment_date DESC, p.id DESC), ',', 1) AS last_method_id
FROM expense_transactions e
LEFT JOIN expense_payments p ON p.expense_transaction_id = e.id AND p.is_voided = 0 AND p.is_rejected = 0
GROUP BY e.id, e.total_amount;

-- Payables: per supplier / payee, what is still owed on verified bills (balances from v_expense_balances:
-- verified payments only). Bills and payments waiting for verification don't count until verified.
CREATE OR REPLACE VIEW v_supplier_payables AS
SELECT e.supplier_id,
       COALESCE(e.supplier_name, '(No supplier)') AS supplier_name,
       COUNT(*)                                   AS open_bills,
       SUM(e.total_amount)                        AS total_owed,
       SUM(b.amount_paid)                         AS total_paid,
       SUM(b.balance)                             AS balance,
       MIN(e.due_date)                            AS earliest_due_date,
       SUM(CASE WHEN e.due_date < CURDATE() THEN b.balance ELSE 0 END) AS overdue_balance
FROM expense_transactions e
JOIN v_expense_balances b ON b.expense_id = e.id
WHERE e.is_deleted = 0
  AND e.is_duplicate = 0
  AND e.is_verified = 1
  AND b.balance > 0
GROUP BY e.supplier_id, COALESCE(e.supplier_name, '(No supplier)');

-- Per fixed asset: depreciation posted (accumulated), depreciation waiting in Draft runs, book value.
CREATE OR REPLACE VIEW v_fixed_asset_balances AS
SELECT fa.id                                                                      AS fixed_asset_id,
       fa.cost                                                                    AS cost,
       COALESCE(SUM(CASE WHEN je.status = 'Posted' THEN l.amount END), 0)         AS accumulated,
       COALESCE(SUM(CASE WHEN je.status = 'Draft' THEN l.amount END), 0)          AS pending,
       fa.cost - COALESCE(SUM(CASE WHEN je.status = 'Posted' THEN l.amount END), 0) AS book_value,
       MAX(CASE WHEN je.status = 'Posted' THEN r.period_month END)                AS last_posted_month,
       MAX(CASE WHEN je.status IN ('Draft', 'Posted') THEN r.period_month END)    AS last_run_month
FROM fixed_assets fa
LEFT JOIN depreciation_run_lines l ON l.fixed_asset_id = fa.id
LEFT JOIN depreciation_runs r ON r.id = l.run_id AND r.is_active = 1
LEFT JOIN journal_entries je ON je.id = r.journal_entry_id
GROUP BY fa.id, fa.cost;

-- =====================================================================================================
-- Triggers (same text as schema.sql)
-- =====================================================================================================
DELIMITER $$

CREATE OR REPLACE TRIGGER trg_expense_bu BEFORE UPDATE ON expense_transactions FOR EACH ROW
BEGIN
    IF fn_period_is_closed(OLD.expense_date) OR fn_period_is_closed(NEW.expense_date) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This expense record is in a closed accounting period and cannot be changed.';
    END IF;
    IF NEW.total_amount < (SELECT COALESCE(SUM(amount), 0) FROM expense_payments
                           WHERE expense_transaction_id = NEW.id AND is_voided = 0 AND is_rejected = 0) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'The total amount cannot be less than the payments recorded against this bill.';
    END IF;
END$$

-- ---------- expense_payments (Phase 7.5): added, verified or voided; never edited or deleted ----------
CREATE OR REPLACE TRIGGER trg_payment_bi BEFORE INSERT ON expense_payments FOR EACH ROW
BEGIN
    DECLARE v_total   DECIMAL(12,2) DEFAULT NULL;
    DECLARE v_date    DATE DEFAULT NULL;
    DECLARE v_deleted TINYINT DEFAULT 0;
    DECLARE v_paid    DECIMAL(14,2) DEFAULT 0;

    IF NEW.is_voided <> 0 THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A new payment cannot start as voided.';
    END IF;
    IF fn_period_is_closed(NEW.payment_date) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This payment is dated inside a closed accounting period. Closed periods are read-only.';
    END IF;
    SELECT total_amount, expense_date, is_deleted INTO v_total, v_date, v_deleted
      FROM expense_transactions WHERE id = NEW.expense_transaction_id;
    IF v_deleted = 1 THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Payments cannot be recorded against a deleted expense.';
    END IF;
    IF NEW.payment_date < v_date THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A payment cannot be dated before the bill it pays.';
    END IF;
    SELECT COALESCE(SUM(amount), 0) INTO v_paid
      FROM expense_payments WHERE expense_transaction_id = NEW.expense_transaction_id AND is_voided = 0 AND is_rejected = 0;
    IF v_paid + NEW.amount > v_total THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'The payment is more than the balance of the bill.';
    END IF;
END$$

CREATE OR REPLACE TRIGGER trg_payment_bu BEFORE UPDATE ON expense_payments FOR EACH ROW
BEGIN
    IF fn_period_is_closed(OLD.payment_date) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This payment is in a closed accounting period and cannot be changed.';
    END IF;
    IF NEW.expense_transaction_id <> OLD.expense_transaction_id OR NEW.payment_date <> OLD.payment_date
       OR NEW.amount <> OLD.amount OR NOT (NEW.payment_method_id <=> OLD.payment_method_id)
       OR NOT (NEW.reference_no <=> OLD.reference_no) OR NEW.payment_no <> OLD.payment_no
       OR NEW.source <> OLD.source OR NOT (NEW.source_ref <=> OLD.source_ref) OR NEW.is_initial <> OLD.is_initial THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Payments are never edited. Void the payment and record the right one.';
    END IF;
    IF OLD.is_voided = 1 THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A voided payment cannot be changed.';
    END IF;
    IF NEW.is_verified < OLD.is_verified THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A verified payment cannot be un-verified. Void it instead.';
    END IF;
    IF OLD.is_rejected = 1 AND (NEW.is_rejected = 0 OR NEW.is_verified = 1) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A rejected payment cannot be approved. Record the right payment instead.';
    END IF;
END$$

CREATE OR REPLACE TRIGGER trg_payment_bd BEFORE DELETE ON expense_payments FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Payments are never deleted. Void the payment instead.';
END$$

-- A depreciation run stops counting when its entry is voided, or when a reversal of it is posted
-- (then the month can be run again).
CREATE OR REPLACE TRIGGER trg_journal_au AFTER UPDATE ON journal_entries FOR EACH ROW
BEGIN
    IF NEW.status = 'Void' AND OLD.status <> 'Void' THEN
        UPDATE depreciation_runs SET is_active = 0 WHERE journal_entry_id = NEW.id AND is_active = 1;
    END IF;
    IF NEW.status = 'Posted' AND OLD.status <> 'Posted' AND NEW.reverses_entry_id IS NOT NULL THEN
        UPDATE depreciation_runs SET is_active = 0 WHERE journal_entry_id = NEW.reverses_entry_id AND is_active = 1;
    END IF;
END$$

-- ---------- fixed assets and depreciation (Phase 7.5) ----------
CREATE OR REPLACE TRIGGER trg_asset_bu BEFORE UPDATE ON fixed_assets FOR EACH ROW
BEGIN
    IF OLD.status = 'Disposed' THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A disposed asset cannot be changed.';
    END IF;
    IF (NEW.cost <> OLD.cost OR NEW.salvage_value <> OLD.salvage_value OR NEW.useful_life_months <> OLD.useful_life_months
        OR NEW.depreciation_start <> OLD.depreciation_start OR NEW.purchase_date <> OLD.purchase_date
        OR NOT (NEW.expense_transaction_id <=> OLD.expense_transaction_id))
       AND EXISTS (SELECT 1 FROM depreciation_run_lines l JOIN depreciation_runs r ON r.id = l.run_id
                   WHERE l.fixed_asset_id = OLD.id AND r.is_active = 1) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'The cost, salvage value, useful life and dates are fixed once depreciation has been run.';
    END IF;
    IF NEW.status = 'Disposed' AND fn_period_is_closed(NEW.disposed_date) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'The disposal date is inside a closed accounting period.';
    END IF;
END$$

CREATE OR REPLACE TRIGGER trg_asset_bd BEFORE DELETE ON fixed_assets FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Fixed assets are never deleted. Dispose of the asset instead.';
END$$

CREATE OR REPLACE TRIGGER trg_deprun_bi BEFORE INSERT ON depreciation_runs FOR EACH ROW
BEGIN
    IF NEW.is_active <> 1 THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A new depreciation run must be active.';
    END IF;
    IF fn_period_is_closed(LAST_DAY(NEW.period_month)) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Depreciation cannot be run for a month inside a closed accounting period.';
    END IF;
END$$

CREATE OR REPLACE TRIGGER trg_deprun_bu BEFORE UPDATE ON depreciation_runs FOR EACH ROW
BEGIN
    IF NEW.period_month <> OLD.period_month OR NEW.journal_entry_id <> OLD.journal_entry_id
       OR NEW.total_amount <> OLD.total_amount OR NEW.is_active > OLD.is_active THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Depreciation runs are never changed; void or reverse the journal entry instead.';
    END IF;
END$$

CREATE OR REPLACE TRIGGER trg_deprun_bd BEFORE DELETE ON depreciation_runs FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Depreciation runs are never deleted.';
END$$

-- Never past cost - salvage value, never for a disposed asset, only on an active run.
CREATE OR REPLACE TRIGGER trg_depline_bi BEFORE INSERT ON depreciation_run_lines FOR EACH ROW
BEGIN
    DECLARE v_limit  DECIMAL(12,2) DEFAULT 0;
    DECLARE v_status VARCHAR(10) DEFAULT NULL;
    DECLARE v_done   DECIMAL(14,2) DEFAULT 0;
    SELECT cost - salvage_value, status INTO v_limit, v_status FROM fixed_assets WHERE id = NEW.fixed_asset_id;
    IF v_status <> 'Active' THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A disposed asset is not depreciated any more.';
    END IF;
    IF (SELECT is_active FROM depreciation_runs WHERE id = NEW.run_id) <> 1 THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Lines can only be added to an active depreciation run.';
    END IF;
    SELECT COALESCE(SUM(l.amount), 0) INTO v_done
      FROM depreciation_run_lines l JOIN depreciation_runs r ON r.id = l.run_id
     WHERE l.fixed_asset_id = NEW.fixed_asset_id AND r.is_active = 1;
    IF v_done + NEW.amount > v_limit THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Depreciation cannot go past the asset''s cost minus its salvage value.';
    END IF;
END$$

CREATE OR REPLACE TRIGGER trg_depline_bu BEFORE UPDATE ON depreciation_run_lines FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Depreciation lines are never changed.';
END$$

CREATE OR REPLACE TRIGGER trg_depline_bd BEFORE DELETE ON depreciation_run_lines FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Depreciation lines are never deleted.';
END$$

-- ---------- users: never hard-deleted; always one active administrator (migration 003) ----------
CREATE OR REPLACE TRIGGER trg_users_bu BEFORE UPDATE ON users FOR EACH ROW
BEGIN
    IF OLD.role = 'Administrator' AND OLD.status = 'Active' AND OLD.is_deleted = 0
       AND NOT (NEW.role = 'Administrator' AND NEW.status = 'Active' AND NEW.is_deleted = 0)
       AND NOT EXISTS (SELECT 1 FROM users
                       WHERE id <> OLD.id AND role = 'Administrator' AND status = 'Active' AND is_deleted = 0) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This is the only active administrator. Make another administrator active first.';
    END IF;
    IF NEW.is_deleted = 1 AND (NEW.deleted_at IS NULL OR NEW.deleted_by IS NULL) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A deleted user needs deleted_by and deleted_at.';
    END IF;
    IF OLD.is_deleted = 1 AND NEW.is_deleted = 0 THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A deleted user cannot be restored. Add a new account instead.';
    END IF;
END$$

CREATE OR REPLACE TRIGGER trg_users_bd BEFORE DELETE ON users FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Users are never deleted. Deactivate or soft-delete the account instead.';
END$$

-- ---------- accounting_periods: re-open rules (migration 004) ----------
CREATE OR REPLACE TRIGGER trg_periods_bi BEFORE INSERT ON accounting_periods FOR EACH ROW
BEGIN
    IF EXISTS (SELECT 1 FROM accounting_periods WHERE NEW.start_date <= end_date AND NEW.end_date >= start_date) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This period overlaps an existing accounting period.';
    END IF;
END$$

CREATE OR REPLACE TRIGGER trg_periods_bu BEFORE UPDATE ON accounting_periods FOR EACH ROW
BEGIN
    IF OLD.status = 'Closed' AND NEW.status = 'Open' THEN
        IF NEW.reopened_by IS NULL OR NEW.reopened_at IS NULL OR NEW.reopen_reason IS NULL OR TRIM(NEW.reopen_reason) = ''
           OR (OLD.reopened_at IS NOT NULL AND NEW.reopened_at <= OLD.reopened_at) THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Reopening a closed period needs who reopened it, when, and a reason.';
        END IF;
        IF EXISTS (SELECT 1 FROM accounting_periods WHERE status = 'Closed' AND start_date > OLD.start_date) THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A later accounting period is still closed. Reopen the latest closed period first.';
        END IF;
    END IF;
    IF OLD.status = 'Closed' AND (NEW.start_date <> OLD.start_date OR NEW.end_date <> OLD.end_date) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'The dates of a closed accounting period cannot change.';
    END IF;
    IF (NEW.start_date <> OLD.start_date OR NEW.end_date <> OLD.end_date)
       AND EXISTS (SELECT 1 FROM accounting_periods WHERE id <> OLD.id AND NEW.start_date <= end_date AND NEW.end_date >= start_date) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This period overlaps an existing accounting period.';
    END IF;
END$$

CREATE OR REPLACE TRIGGER trg_periods_bd BEFORE DELETE ON accounting_periods FOR EACH ROW
BEGIN
    IF OLD.status = 'Closed' THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A closed accounting period cannot be deleted.';
    END IF;
END$$

-- ---------- report_history: a saved report never changes (migration 001) ----------
CREATE OR REPLACE TRIGGER trg_report_history_bu BEFORE UPDATE ON report_history FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Saved reports are read-only. Generate a new report instead.';
END$$

CREATE OR REPLACE TRIGGER trg_report_history_bd BEFORE DELETE ON report_history FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Saved reports are never deleted.';
END$$

DELIMITER ;

-- =====================================================================================================
-- Result (mysql command line; phpMyAdmin may not show it): UP TO DATE, and every column 1.
-- =====================================================================================================
SELECT IF(m001 + m002 + m003 + m004 + m005 + m006 + m007 = 7, 'UP TO DATE', 'NOT COMPLETE') AS lensync_database, x.*
FROM (SELECT
    (SELECT COUNT(*) FROM information_schema.columns  WHERE table_schema = DATABASE() AND table_name = 'report_history' AND column_name = 'report_no') AS m001,
    (SELECT COUNT(*) FROM information_schema.tables   WHERE table_schema = DATABASE() AND table_name = 'expense_payments') AS m002,
    (SELECT COUNT(*) FROM information_schema.triggers WHERE trigger_schema = DATABASE() AND trigger_name = 'trg_users_bd') AS m003,
    (SELECT COUNT(*) FROM information_schema.columns  WHERE table_schema = DATABASE() AND table_name = 'accounting_periods' AND column_name = 'reopen_reason') AS m004,
    (SELECT COUNT(*) FROM information_schema.columns  WHERE table_schema = DATABASE() AND table_name = 'expense_transactions' AND column_name = 'is_rejected') AS m005,
    (SELECT COUNT(*) FROM information_schema.columns  WHERE table_schema = DATABASE() AND table_name = 'studio_settings' AND column_name = 'auto_logout_minutes' AND column_default = '0') AS m006,
    (SELECT COUNT(*) FROM information_schema.columns  WHERE table_schema = DATABASE() AND table_name = 'studio_settings' AND column_name = 'default_credit_terms_days') AS m007
) x;
