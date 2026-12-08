-- =====================================================================================================
-- 004_settings_periods_backup.sql  (Phase 9: Settings)
--
-- 1. Re-opening a closed accounting period (decided 2026-12-08): administrator only, with a required reason
--    and an audit_log row. The database's own rules (trg_periods_bu):
--      * Closed -> Open needs reopened_by, a NEW reopened_at and a non-empty reopen_reason;
--      * a period can't be reopened while any LATER period is still Closed (reopen the latest first);
--      * a Closed period's dates can't change; periods may not overlap (trg_periods_bi / _bu);
--      * a Closed period can't be deleted (trg_periods_bd).
-- 2. backup_history: database name, attachments included, and soft delete (a deleted backup file stays in
--    the history, marked deleted, with who and when).
--
-- schema.sql already contains all of this; run this file only on a database created before Phase 9
-- (after 001, 002 and 003).
-- =====================================================================================================

SET NAMES utf8mb4;
USE lensync_accounting_db;

ALTER TABLE accounting_periods
    ADD COLUMN reopened_by   INT          NULL AFTER closed_at,
    ADD COLUMN reopened_at   DATETIME     NULL AFTER reopened_by,
    ADD COLUMN reopen_reason VARCHAR(255) NULL AFTER reopened_at,
    ADD CONSTRAINT fk_periods_reopened_by FOREIGN KEY (reopened_by) REFERENCES users (id),
    ADD CONSTRAINT ck_periods_reopen CHECK (reopened_at IS NULL OR (reopened_by IS NOT NULL AND reopen_reason IS NOT NULL));

ALTER TABLE backup_history
    ADD COLUMN database_name       VARCHAR(64) NULL AFTER file_size_bytes,
    ADD COLUMN includes_attachments TINYINT(1) NOT NULL DEFAULT 0 AFTER database_name,
    ADD COLUMN attachment_files    INT         NULL AFTER includes_attachments,
    ADD COLUMN is_deleted          TINYINT(1)  NOT NULL DEFAULT 0 AFTER performed_by,
    ADD COLUMN deleted_by          INT         NULL AFTER is_deleted,
    ADD COLUMN deleted_at          DATETIME    NULL AFTER deleted_by,
    ADD CONSTRAINT fk_backup_deleted_by FOREIGN KEY (deleted_by) REFERENCES users (id),
    ADD CONSTRAINT ck_backup_deleted CHECK (is_deleted = 0 OR (deleted_at IS NOT NULL AND deleted_by IS NOT NULL));

DROP TRIGGER IF EXISTS trg_periods_bi;
DROP TRIGGER IF EXISTS trg_periods_bu;
DROP TRIGGER IF EXISTS trg_periods_bd;

DELIMITER $$

CREATE TRIGGER trg_periods_bi BEFORE INSERT ON accounting_periods FOR EACH ROW
BEGIN
    IF EXISTS (SELECT 1 FROM accounting_periods WHERE NEW.start_date <= end_date AND NEW.end_date >= start_date) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This period overlaps an existing accounting period.';
    END IF;
END$$

CREATE TRIGGER trg_periods_bu BEFORE UPDATE ON accounting_periods FOR EACH ROW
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

CREATE TRIGGER trg_periods_bd BEFORE DELETE ON accounting_periods FOR EACH ROW
BEGIN
    IF OLD.status = 'Closed' THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A closed accounting period cannot be deleted.';
    END IF;
END$$

DELIMITER ;
