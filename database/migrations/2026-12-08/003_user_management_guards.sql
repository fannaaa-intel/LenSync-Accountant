-- =====================================================================================================
-- 003_user_management_guards.sql  (Phase 8)
--
-- User Management lets the administrator deactivate, suspend, demote and (soft) delete accounts. The app
-- refuses anything that would leave the studio without an active administrator; these triggers are the
-- database's own safety net for the same rules:
--   * trg_users_bu: an update that takes away the LAST active, non-deleted administrator (status not Active,
--     role not Administrator, or is_deleted = 1) is refused.
--   * trg_users_bd: users are never hard-deleted (audit_log, login_history, user_sessions, password_resets and
--     every transaction reference users.id). "Delete user" = is_deleted = 1 + deleted_by / deleted_at.
--
-- No table changes. schema.sql already contains this; run this file only on a database created before
-- Phase 8 (after 001 and 002).
-- =====================================================================================================

SET NAMES utf8mb4;
USE lensync_accounting_db;

DROP TRIGGER IF EXISTS trg_users_bu;
DROP TRIGGER IF EXISTS trg_users_bd;

DELIMITER $$

CREATE TRIGGER trg_users_bu BEFORE UPDATE ON users FOR EACH ROW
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

CREATE TRIGGER trg_users_bd BEFORE DELETE ON users FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Users are never deleted. Deactivate or soft-delete the account instead.';
END$$

DELIMITER ;
