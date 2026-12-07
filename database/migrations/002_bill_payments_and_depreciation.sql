-- =====================================================================================================
-- 002_bill_payments_and_depreciation.sql  (Phase 7.5)
--
-- A. Payments against bills: expense_payments (several partial payments per bill, each with its own date,
--    verified / voided, never edited or deleted). expense_transactions loses amount_paid, balance,
--    payment_method_id and payment_status: they are computed from the payments (v_expense_balances), and
--    v_supplier_payables now counts verified bills and verified payments only.
--    Existing data: each expense's amount_paid becomes its FIRST payment (is_initial = 1), dated the expense
--    date, with the expense's payment method; source 'Inventory' (source_ref = the purchase's) for imported
--    purchases, 'LenSync' for operating expenses. It is verified when the expense is verified and not
--    flagged as a likely duplicate. Totals on the cash basis don't change: the same amounts on the same dates.
-- B. Equipment as a depreciated asset: fixed_assets, depreciation_runs, depreciation_run_lines,
--    v_fixed_asset_balances; studio_settings.capitalisation_threshold (default 10,000.00);
--    expense_categories.can_capitalise (Equipment = 1); ledger accounts 1500 Equipment (Fixed Assets),
--    1510 Accumulated Depreciation, 6095 Depreciation Expense; journal entry type 'Depreciation'.
-- Plus the triggers that guard all of it (see schema.sql §9), and the PAY / FA number sequences.
--
-- schema.sql already contains all of this; run this file only on a database created before Phase 7.5
-- (after 001). Back the database up first: it drops columns.
-- =====================================================================================================

SET NAMES utf8mb4;
USE lensync_accounting_db;

-- ---------- settings, categories, chart of accounts, journal entry type ----------
ALTER TABLE studio_settings
    ADD COLUMN capitalisation_threshold DECIMAL(12,2) NOT NULL DEFAULT 10000.00 AFTER tax_rate,
    ADD CONSTRAINT ck_settings_capital CHECK (capitalisation_threshold >= 0);

ALTER TABLE expense_categories
    ADD COLUMN can_capitalise TINYINT(1) NOT NULL DEFAULT 0 AFTER account_id;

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

ALTER TABLE journal_entries DROP CONSTRAINT ck_journal_type;
ALTER TABLE journal_entries
    ADD CONSTRAINT ck_journal_type CHECK (entry_type IN ('Adjustment', 'Correction', 'Reversal', 'Opening Balance', 'Depreciation', 'Other'));

-- ---------- A. bill payments ----------
CREATE TABLE expense_payments (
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

-- Each bill's amount paid becomes its first payment (before the payment triggers exist, so payments in
-- closed periods are carried over too).
INSERT INTO expense_payments
    (payment_no, expense_transaction_id, payment_date, amount, payment_method_id, reference_no, source, source_ref,
     is_initial, recorded_by, recorded_at, is_verified, verified_by, verified_at)
SELECT CONCAT('PAY-', LPAD(ROW_NUMBER() OVER (ORDER BY e.expense_date, e.created_at, e.id), 6, '0')),
       e.id, e.expense_date, e.amount_paid, e.payment_method_id,
       IF(e.source = 'Operating', e.reference_no, NULL),
       IF(e.source = 'Inventory', 'Inventory', 'LenSync'), IF(e.source = 'Inventory', e.source_ref, NULL),
       1, e.created_by, e.created_at,
       IF(e.is_verified = 1 AND e.is_duplicate = 0, 1, 0),
       IF(e.is_verified = 1 AND e.is_duplicate = 0, e.verified_by, NULL),
       IF(e.is_verified = 1 AND e.is_duplicate = 0, e.verified_at, NULL)
FROM expense_transactions e
WHERE e.amount_paid > 0
ORDER BY e.expense_date, e.created_at, e.id;

INSERT INTO document_sequences (doc_type, prefix, next_no, pad_length)
SELECT 'PAY', 'PAY-', COUNT(*) + 1, 6 FROM expense_payments
ON DUPLICATE KEY UPDATE doc_type = doc_type;

-- Paid / balance / status are computed from the payments from now on.
DROP VIEW IF EXISTS v_supplier_payables;
ALTER TABLE expense_transactions
    DROP CONSTRAINT ck_expense_consist,
    DROP CONSTRAINT ck_expense_status,
    DROP CONSTRAINT ck_expense_amounts;
ALTER TABLE expense_transactions DROP FOREIGN KEY fk_expense_method;
ALTER TABLE expense_transactions
    DROP INDEX ix_expense_status,
    DROP COLUMN balance;
ALTER TABLE expense_transactions
    DROP COLUMN amount_paid,
    DROP COLUMN payment_method_id,
    DROP COLUMN payment_status,
    ADD CONSTRAINT ck_expense_amounts CHECK (quantity > 0 AND unit_price >= 0 AND total_amount >= 0);

-- ---------- B. fixed assets and depreciation ----------
CREATE TABLE fixed_assets (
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

CREATE TABLE depreciation_runs (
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

CREATE TABLE depreciation_run_lines (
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

-- ---------- views ----------
DROP VIEW IF EXISTS v_expense_balances;
DROP VIEW IF EXISTS v_fixed_asset_balances;

CREATE VIEW v_expense_balances AS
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
LEFT JOIN expense_payments p ON p.expense_transaction_id = e.id AND p.is_voided = 0
GROUP BY e.id, e.total_amount;

CREATE VIEW v_supplier_payables AS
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

CREATE VIEW v_fixed_asset_balances AS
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

-- ---------- triggers ----------
DROP TRIGGER IF EXISTS trg_expense_bu;
DROP TRIGGER IF EXISTS trg_payment_bi;
DROP TRIGGER IF EXISTS trg_payment_bu;
DROP TRIGGER IF EXISTS trg_payment_bd;
DROP TRIGGER IF EXISTS trg_journal_au;
DROP TRIGGER IF EXISTS trg_asset_bu;
DROP TRIGGER IF EXISTS trg_asset_bd;
DROP TRIGGER IF EXISTS trg_deprun_bi;
DROP TRIGGER IF EXISTS trg_deprun_bu;
DROP TRIGGER IF EXISTS trg_deprun_bd;
DROP TRIGGER IF EXISTS trg_depline_bi;
DROP TRIGGER IF EXISTS trg_depline_bu;
DROP TRIGGER IF EXISTS trg_depline_bd;

DELIMITER $$

CREATE TRIGGER trg_expense_bu BEFORE UPDATE ON expense_transactions FOR EACH ROW
BEGIN
    IF fn_period_is_closed(OLD.expense_date) OR fn_period_is_closed(NEW.expense_date) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This expense record is in a closed accounting period and cannot be changed.';
    END IF;
    IF NEW.total_amount < (SELECT COALESCE(SUM(amount), 0) FROM expense_payments
                           WHERE expense_transaction_id = NEW.id AND is_voided = 0) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'The total amount cannot be less than the payments recorded against this bill.';
    END IF;
END$$

CREATE TRIGGER trg_payment_bi BEFORE INSERT ON expense_payments FOR EACH ROW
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
      FROM expense_payments WHERE expense_transaction_id = NEW.expense_transaction_id AND is_voided = 0;
    IF v_paid + NEW.amount > v_total THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'The payment is more than the balance of the bill.';
    END IF;
END$$

CREATE TRIGGER trg_payment_bu BEFORE UPDATE ON expense_payments FOR EACH ROW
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
END$$

CREATE TRIGGER trg_payment_bd BEFORE DELETE ON expense_payments FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Payments are never deleted. Void the payment instead.';
END$$

CREATE TRIGGER trg_journal_au AFTER UPDATE ON journal_entries FOR EACH ROW
BEGIN
    IF NEW.status = 'Void' AND OLD.status <> 'Void' THEN
        UPDATE depreciation_runs SET is_active = 0 WHERE journal_entry_id = NEW.id AND is_active = 1;
    END IF;
    IF NEW.status = 'Posted' AND OLD.status <> 'Posted' AND NEW.reverses_entry_id IS NOT NULL THEN
        UPDATE depreciation_runs SET is_active = 0 WHERE journal_entry_id = NEW.reverses_entry_id AND is_active = 1;
    END IF;
END$$

CREATE TRIGGER trg_asset_bu BEFORE UPDATE ON fixed_assets FOR EACH ROW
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

CREATE TRIGGER trg_asset_bd BEFORE DELETE ON fixed_assets FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Fixed assets are never deleted. Dispose of the asset instead.';
END$$

CREATE TRIGGER trg_deprun_bi BEFORE INSERT ON depreciation_runs FOR EACH ROW
BEGIN
    IF NEW.is_active <> 1 THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A new depreciation run must be active.';
    END IF;
    IF fn_period_is_closed(LAST_DAY(NEW.period_month)) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Depreciation cannot be run for a month inside a closed accounting period.';
    END IF;
END$$

CREATE TRIGGER trg_deprun_bu BEFORE UPDATE ON depreciation_runs FOR EACH ROW
BEGIN
    IF NEW.period_month <> OLD.period_month OR NEW.journal_entry_id <> OLD.journal_entry_id
       OR NEW.total_amount <> OLD.total_amount OR NEW.is_active > OLD.is_active THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Depreciation runs are never changed; void or reverse the journal entry instead.';
    END IF;
END$$

CREATE TRIGGER trg_deprun_bd BEFORE DELETE ON depreciation_runs FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Depreciation runs are never deleted.';
END$$

CREATE TRIGGER trg_depline_bi BEFORE INSERT ON depreciation_run_lines FOR EACH ROW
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

CREATE TRIGGER trg_depline_bu BEFORE UPDATE ON depreciation_run_lines FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Depreciation lines are never changed.';
END$$

CREATE TRIGGER trg_depline_bd BEFORE DELETE ON depreciation_run_lines FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Depreciation lines are never deleted.';
END$$

DELIMITER ;
