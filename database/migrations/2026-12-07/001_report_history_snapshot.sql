-- =====================================================================================================
-- 001_report_history_snapshot.sql  (Phase 7, Financial Reports)
--
-- report_history gets what a saved Income Statement needs to be reopened exactly as it was saved:
--   * report_no            RPT-000001..., from document_sequences ('RPT')
--   * requested_method     the accounting_method setting at the time (accounting_method = basis used;
--                          they differ while Accrual isn't available, see docs/REPORT_RULES.md)
--   * excluded_items       unverified transactions + likely duplicates + draft journal entries dated in
--                          the period (left out of the totals, shown as a warning)
--   * closed_periods       names of the Closed accounting periods the range touched
--   * regenerated_from_id  "Regenerate with current data" links the new report to the old one
-- and saved reports become read-only (no UPDATE / DELETE), like the audit log.
--
-- No classification change is needed: expense_categories.account_id -> ledger_accounts.account_type
-- ('Cost of Services' / 'Operating Expense') already existed in schema.sql.
-- schema.sql already contains all of this; run this file only on a database created before Phase 7.
-- =====================================================================================================

SET NAMES utf8mb4;
USE lensync_accounting_db;

ALTER TABLE report_history
    ADD COLUMN report_no           VARCHAR(20)  NULL AFTER id,
    ADD COLUMN requested_method    VARCHAR(10)  NULL AFTER accounting_method,
    ADD COLUMN excluded_items      INT          NOT NULL DEFAULT 0 AFTER net_income,
    ADD COLUMN closed_periods      VARCHAR(255) NULL AFTER excluded_items,
    ADD COLUMN regenerated_from_id INT          NULL AFTER generated_at;

UPDATE report_history SET report_no = CONCAT('RPT-', LPAD(id, 6, '0')) WHERE report_no IS NULL;
UPDATE report_history SET requested_method = accounting_method WHERE requested_method IS NULL;

ALTER TABLE report_history
    MODIFY COLUMN report_no        VARCHAR(20)  NOT NULL,
    MODIFY COLUMN requested_method VARCHAR(10)  NOT NULL,
    ADD UNIQUE KEY uq_reports_no (report_no),
    ADD KEY ix_reports_user (generated_by, generated_at),
    ADD CONSTRAINT fk_reports_regenerated FOREIGN KEY (regenerated_from_id) REFERENCES report_history (id),
    ADD CONSTRAINT ck_reports_requested CHECK (requested_method IN ('Cash', 'Accrual')),
    ADD CONSTRAINT ck_reports_excluded  CHECK (excluded_items >= 0);

INSERT INTO document_sequences (doc_type, prefix, next_no, pad_length)
SELECT 'RPT', 'RPT-', COALESCE(MAX(id), 0) + 1, 6 FROM report_history
ON DUPLICATE KEY UPDATE doc_type = doc_type;

DROP TRIGGER IF EXISTS trg_report_history_bu;
DROP TRIGGER IF EXISTS trg_report_history_bd;

DELIMITER $$

CREATE TRIGGER trg_report_history_bu BEFORE UPDATE ON report_history FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Saved reports are read-only. Generate a new report instead.';
END$$

CREATE TRIGGER trg_report_history_bd BEFORE DELETE ON report_history FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Saved reports are never deleted.';
END$$

DELIMITER ;
