-- =====================================================================================================
-- 005_approval_workflow.sql  (Phase 11.1: approval workflow and permissions)
--
-- Income, expenses and bill payments are now Pending, Approved or Rejected:
--   * Approved = is_verified = 1 (unchanged, so every verified record stays Approved and no total moves)
--   * Rejected = is_rejected = 1, with rejected_by, rejected_at and rejection_reason (NEW)
--   * Pending  = neither
-- Rejected records count nowhere:
--   * v_invoice_balances leaves rejected income out, so a rejected payment no longer lowers what is owed;
--   * v_expense_balances leaves rejected payments out, so the right payment can be recorded instead;
--   * trg_payment_bi / trg_expense_bu ignore rejected payments when they compare payments with the bill;
--   * trg_payment_bu: a rejected payment is final (it can only be voided).
--
-- Closed periods: the new columns are filled by their DEFAULT (ALTER TABLE doesn't fire the closed-period
-- triggers), so this runs on a database with closed months.
--
-- schema.sql already contains all of this; run this file only on a database created before Phase 11.1
-- (after 001-004). Back the database up first. If it was already applied, the first statement stops with
-- "Duplicate column name" and nothing changes.
-- =====================================================================================================

SET NAMES utf8mb4;
USE lensync_accounting_db;

ALTER TABLE revenue_transactions
    ADD COLUMN is_rejected      TINYINT(1)   NOT NULL DEFAULT 0 AFTER verified_at,
    ADD COLUMN rejected_by      INT          NULL AFTER is_rejected,
    ADD COLUMN rejected_at      DATETIME     NULL AFTER rejected_by,
    ADD COLUMN rejection_reason VARCHAR(255) NULL AFTER rejected_at,
    ADD CONSTRAINT fk_revenue_rejecter FOREIGN KEY (rejected_by) REFERENCES users (id),
    ADD CONSTRAINT ck_revenue_rejected CHECK (is_rejected = 0 OR (is_verified = 0 AND rejected_by IS NOT NULL
                                              AND rejected_at IS NOT NULL AND rejection_reason IS NOT NULL AND rejection_reason <> ''));

ALTER TABLE expense_transactions
    ADD COLUMN is_rejected      TINYINT(1)   NOT NULL DEFAULT 0 AFTER verified_at,
    ADD COLUMN rejected_by      INT          NULL AFTER is_rejected,
    ADD COLUMN rejected_at      DATETIME     NULL AFTER rejected_by,
    ADD COLUMN rejection_reason VARCHAR(255) NULL AFTER rejected_at,
    ADD CONSTRAINT fk_expense_rejecter FOREIGN KEY (rejected_by) REFERENCES users (id),
    ADD CONSTRAINT ck_expense_rejected CHECK (is_rejected = 0 OR (is_verified = 0 AND rejected_by IS NOT NULL
                                              AND rejected_at IS NOT NULL AND rejection_reason IS NOT NULL AND rejection_reason <> ''));

ALTER TABLE expense_payments
    ADD COLUMN is_rejected      TINYINT(1)   NOT NULL DEFAULT 0 AFTER verified_at,
    ADD COLUMN rejected_by      INT          NULL AFTER is_rejected,
    ADD COLUMN rejected_at      DATETIME     NULL AFTER rejected_by,
    ADD COLUMN rejection_reason VARCHAR(255) NULL AFTER rejected_at,
    ADD CONSTRAINT fk_payment_rejecter FOREIGN KEY (rejected_by) REFERENCES users (id),
    ADD CONSTRAINT ck_payment_rejected CHECK (is_rejected = 0 OR (is_verified = 0 AND rejected_by IS NOT NULL
                                              AND rejected_at IS NOT NULL AND rejection_reason IS NOT NULL AND rejection_reason <> ''));

-- -----------------------------------------------------------------------------------------------------
-- Views (same text as schema.sql; v_supplier_payables reads v_expense_balances and needs no change)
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
       COUNT(*)                               AS transaction_count
FROM revenue_transactions r
WHERE r.is_deleted = 0
  AND r.is_duplicate = 0
  AND r.is_rejected = 0
GROUP BY r.invoice_no;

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

-- -----------------------------------------------------------------------------------------------------
-- Triggers (same text as schema.sql)
-- -----------------------------------------------------------------------------------------------------
DROP TRIGGER IF EXISTS trg_expense_bu;
DROP TRIGGER IF EXISTS trg_payment_bi;
DROP TRIGGER IF EXISTS trg_payment_bu;

DELIMITER $$

CREATE TRIGGER trg_expense_bu BEFORE UPDATE ON expense_transactions FOR EACH ROW
BEGIN
    IF fn_period_is_closed(OLD.expense_date) OR fn_period_is_closed(NEW.expense_date) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This expense record is in a closed accounting period and cannot be changed.';
    END IF;
    IF NEW.total_amount < (SELECT COALESCE(SUM(amount), 0) FROM expense_payments
                           WHERE expense_transaction_id = NEW.id AND is_voided = 0 AND is_rejected = 0) THEN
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
      FROM expense_payments WHERE expense_transaction_id = NEW.expense_transaction_id AND is_voided = 0 AND is_rejected = 0;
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
    IF OLD.is_rejected = 1 AND (NEW.is_rejected = 0 OR NEW.is_verified = 1) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A rejected payment cannot be approved. Record the right payment instead.';
    END IF;
END$$

DELIMITER ;
