-- =====================================================================================================
-- LenSync — Accounting Management System
-- database/schema.sql : creates every table, view, function and trigger.
--
-- RE-RUNNABLE: drops and recreates all LenSync objects, so ALL DATA IN THEM IS LOST.
-- Run order: schema.sql, then seed.sql. Includes migrations 001-006.
-- Target: XAMPP MariaDB 10.4+ (also MySQL 8). InnoDB, utf8mb4.
--
-- Rules the database enforces by itself (the app checks them too):
--   * Closed accounting periods are read-only (revenue, expense and journal rows dated inside them).
--   * Revenue and expense rows are never hard-deleted (use is_deleted = 1).
--   * Journal entries start as Draft; only balanced entries (debits = credits > 0) can be Posted;
--     Posted entries can't be edited or deleted: post a Reversal entry instead.
--   * audit_log is append-only.
--   * Bill payments (expense_payments) are never edited or deleted, only verified or voided, and can't
--     exceed the bill. Paid / balance / payment status are computed from them (v_expense_balances).
--   * One active depreciation run per month; depreciation never goes past cost - salvage value.
--   * Users are never hard-deleted (soft delete: is_deleted = 1), and the last active administrator
--     can't be deactivated, suspended, demoted or deleted (migration 003).
--   * Income, expenses and bill payments are Pending, Approved (is_verified = 1) or Rejected (is_rejected = 1,
--     with who, when and why). Rejected ones count nowhere; a rejected payment is final (migration 005).
--   * A closed period is reopened only with reopened_by / reopened_at / reopen_reason, latest closed period
--     first; closed periods keep their dates and can't be deleted; periods never overlap (migration 004).
-- =====================================================================================================

SET NAMES utf8mb4;

CREATE DATABASE IF NOT EXISTS lensync_accounting_db
    DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;
USE lensync_accounting_db;

SET FOREIGN_KEY_CHECKS = 0;

DROP VIEW IF EXISTS v_invoice_balances;
DROP VIEW IF EXISTS v_supplier_payables;
DROP VIEW IF EXISTS v_expense_balances;
DROP VIEW IF EXISTS v_fixed_asset_balances;

DROP FUNCTION IF EXISTS fn_period_is_closed;

DROP TABLE IF EXISTS depreciation_run_lines;
DROP TABLE IF EXISTS depreciation_runs;
DROP TABLE IF EXISTS fixed_assets;
DROP TABLE IF EXISTS expense_payments;
DROP TABLE IF EXISTS document_sequences;
DROP TABLE IF EXISTS notifications;
DROP TABLE IF EXISTS audit_log;
DROP TABLE IF EXISTS backup_history;
DROP TABLE IF EXISTS report_history;
DROP TABLE IF EXISTS expense_adjustments;
DROP TABLE IF EXISTS journal_entry_lines;
DROP TABLE IF EXISTS journal_entries;
DROP TABLE IF EXISTS expense_transactions;
DROP TABLE IF EXISTS revenue_transactions;
DROP TABLE IF EXISTS inventory_purchases;
DROP TABLE IF EXISTS billing_payments;
DROP TABLE IF EXISTS customers;
DROP TABLE IF EXISTS suppliers;
DROP TABLE IF EXISTS payment_methods;
DROP TABLE IF EXISTS packages;
DROP TABLE IF EXISTS services;
DROP TABLE IF EXISTS expense_categories;
DROP TABLE IF EXISTS revenue_categories;
DROP TABLE IF EXISTS accounting_periods;
DROP TABLE IF EXISTS studio_settings;
DROP TABLE IF EXISTS ledger_accounts;
DROP TABLE IF EXISTS password_resets;
DROP TABLE IF EXISTS login_history;
DROP TABLE IF EXISTS user_sessions;
DROP TABLE IF EXISTS users;

SET FOREIGN_KEY_CHECKS = 1;


-- =====================================================================================================
-- 1. USERS AND SECURITY
-- =====================================================================================================

-- Everyone who can log in. Two fixed roles (Administrator = owner, Staff).
-- status: Pending (signed up, waiting for admin approval) / Active / Inactive / Suspended.
-- is_locked is separate from status: set after max_failed_logins wrong passwords; admin unlocks.
CREATE TABLE users (
    id                     INT AUTO_INCREMENT PRIMARY KEY,
    full_name              VARCHAR(120) NOT NULL,
    username               VARCHAR(50)  NOT NULL,
    email                  VARCHAR(150) NOT NULL,
    contact_no             VARCHAR(20)  NULL,
    password_hash          VARCHAR(100) NOT NULL,                 -- BCrypt, never plain text
    role                   VARCHAR(20)  NOT NULL DEFAULT 'Staff',
    status                 VARCHAR(20)  NOT NULL DEFAULT 'Pending',
    is_locked              TINYINT(1)   NOT NULL DEFAULT 0,
    failed_login_attempts  INT          NOT NULL DEFAULT 0,
    locked_at              DATETIME     NULL,
    last_login_at          DATETIME     NULL,
    password_changed_at    DATETIME     NULL,
    must_change_password   TINYINT(1)   NOT NULL DEFAULT 0,        -- forces a new password at next login
    terms_accepted_at      DATETIME     NULL,
    approved_by            INT          NULL,
    approved_at            DATETIME     NULL,
    created_by             INT          NULL,                     -- NULL = self sign-up or seed
    is_deleted             TINYINT(1)   NOT NULL DEFAULT 0,        -- kept for record retention
    deleted_by             INT          NULL,
    deleted_at             DATETIME     NULL,
    created_at             DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at             DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_users_username (username),
    UNIQUE KEY uq_users_email (email),
    KEY ix_users_status (status, role),
    CONSTRAINT fk_users_approved_by FOREIGN KEY (approved_by) REFERENCES users (id),
    CONSTRAINT fk_users_created_by  FOREIGN KEY (created_by)  REFERENCES users (id),
    CONSTRAINT fk_users_deleted_by  FOREIGN KEY (deleted_by)  REFERENCES users (id),
    CONSTRAINT ck_users_role     CHECK (role IN ('Administrator', 'Staff')),
    CONSTRAINT ck_users_status   CHECK (status IN ('Active', 'Inactive', 'Pending', 'Suspended')),
    CONSTRAINT ck_users_failed   CHECK (failed_login_attempts >= 0),
    CONSTRAINT ck_users_deleted  CHECK (is_deleted = 0 OR deleted_at IS NOT NULL)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- One row per login session; active sessions have ended_at NULL. Admin can end a session.
CREATE TABLE user_sessions (
    id                INT AUTO_INCREMENT PRIMARY KEY,
    user_id           INT          NOT NULL,
    session_token     CHAR(64)     NOT NULL,                       -- random, identifies this session
    machine_name      VARCHAR(100) NULL,
    started_at        DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    last_activity_at  DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    ended_at          DATETIME     NULL,
    end_reason        VARCHAR(20)  NULL,
    ended_by          INT          NULL,                           -- admin who ended it, if any
    UNIQUE KEY uq_sessions_token (session_token),
    KEY ix_sessions_active (ended_at, user_id),
    KEY ix_sessions_user (user_id, started_at),
    CONSTRAINT fk_sessions_user     FOREIGN KEY (user_id)  REFERENCES users (id),
    CONSTRAINT fk_sessions_ended_by FOREIGN KEY (ended_by) REFERENCES users (id),
    CONSTRAINT ck_sessions_reason   CHECK (end_reason IS NULL OR end_reason IN ('Logout', 'Auto Logout', 'Ended by Admin', 'App Closed')),
    CONSTRAINT ck_sessions_end      CHECK (ended_at IS NULL OR ended_at >= started_at)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Every login attempt and logout (successful or not). user_id is NULL when the username didn't exist.
CREATE TABLE login_history (
    id            BIGINT AUTO_INCREMENT PRIMARY KEY,
    user_id       INT          NULL,
    username      VARCHAR(50)  NOT NULL,                           -- as typed
    event_type    VARCHAR(20)  NOT NULL,
    session_id    INT          NULL,
    machine_name  VARCHAR(100) NULL,
    details       VARCHAR(255) NULL,
    occurred_at   DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    KEY ix_login_user (user_id, occurred_at),
    KEY ix_login_time (occurred_at),
    KEY ix_login_event (event_type, occurred_at),
    CONSTRAINT fk_login_user    FOREIGN KEY (user_id)    REFERENCES users (id) ON DELETE SET NULL,
    CONSTRAINT fk_login_session FOREIGN KEY (session_id) REFERENCES user_sessions (id) ON DELETE SET NULL,
    CONSTRAINT ck_login_event   CHECK (event_type IN ('Login', 'Logout', 'Failed Login', 'Locked',
                                                       'Blocked', 'Auto Logout', 'Session Ended'))
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Forgot-password OTPs: 6 digits, stored hashed, expire (10 min default), single use.
CREATE TABLE password_resets (
    id             INT AUTO_INCREMENT PRIMARY KEY,
    user_id        INT          NOT NULL,
    otp_hash       VARCHAR(100) NOT NULL,                          -- BCrypt of the 6-digit code
    sent_to_email  VARCHAR(150) NOT NULL,
    requested_at   DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    expires_at     DATETIME     NOT NULL,
    verified_at    DATETIME     NULL,                              -- code accepted
    used_at        DATETIME     NULL,                              -- password actually changed
    attempts       INT          NOT NULL DEFAULT 0,                -- wrong codes typed
    requested_by   INT          NULL,                              -- admin, when an admin started the reset
    machine_name   VARCHAR(100) NULL,
    KEY ix_resets_user (user_id, requested_at),
    CONSTRAINT fk_resets_user      FOREIGN KEY (user_id)      REFERENCES users (id),
    CONSTRAINT fk_resets_requester FOREIGN KEY (requested_by) REFERENCES users (id),
    CONSTRAINT ck_resets_expiry    CHECK (expires_at > requested_at),
    CONSTRAINT ck_resets_attempts  CHECK (attempts >= 0)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;


-- =====================================================================================================
-- 2. CHART OF ACCOUNTS, SETTINGS AND PERIODS
-- =====================================================================================================

-- Chart of accounts used by journal entries. Every revenue / expense category points to exactly one
-- account here, so imported transactions and journal adjustments land on the same report lines.
-- account_type decides where it shows: Revenue / Cost of Services / Operating Expense on the
-- Income Statement; Asset / Liability / Equity are the balancing side of adjustments.
CREATE TABLE ledger_accounts (
    id              INT AUTO_INCREMENT PRIMARY KEY,
    code            VARCHAR(10)  NOT NULL,
    name            VARCHAR(100) NOT NULL,
    account_type    VARCHAR(20)  NOT NULL,
    normal_balance  VARCHAR(6)   AS (CASE WHEN account_type IN ('Asset', 'Cost of Services', 'Operating Expense')
                                          THEN 'Debit' ELSE 'Credit' END) VIRTUAL,
    description     VARCHAR(255) NULL,
    is_system       TINYINT(1)   NOT NULL DEFAULT 0,               -- 1 = can't be deleted/renamed
    is_active       TINYINT(1)   NOT NULL DEFAULT 1,
    sort_order      INT          NOT NULL DEFAULT 0,
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_accounts_code (code),
    UNIQUE KEY uq_accounts_name (name),
    KEY ix_accounts_type (account_type, is_active),
    CONSTRAINT ck_accounts_type CHECK (account_type IN ('Asset', 'Liability', 'Equity', 'Revenue',
                                                        'Cost of Services', 'Operating Expense'))
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- The studio's own details and every app preference. Exactly one row (id = 1).
-- Nothing about the studio is hard-coded in the app: it all comes from here.
CREATE TABLE studio_settings (
    id                          TINYINT       NOT NULL DEFAULT 1 PRIMARY KEY,
    -- General
    studio_name                 VARCHAR(150)  NOT NULL,
    business_description        VARCHAR(255)  NULL,
    owner_name                  VARCHAR(120)  NULL,
    address                     VARCHAR(255)  NULL,
    contact_no                  VARCHAR(50)   NULL,
    email                       VARCHAR(150)  NULL,
    tin                         VARCHAR(20)   NULL,
    logo                        MEDIUMBLOB    NULL,                -- kept in the DB so backups include it
    logo_file_name              VARCHAR(255)  NULL,
    currency_code               CHAR(3)       NOT NULL DEFAULT 'PHP',
    currency_symbol             VARCHAR(5)    NOT NULL DEFAULT '₱',
    date_format                 VARCHAR(12)   NOT NULL DEFAULT 'MM/dd/yyyy',
    time_format                 VARCHAR(3)    NOT NULL DEFAULT '12h',
    -- Accounting
    accounting_method           VARCHAR(10)   NOT NULL DEFAULT 'Cash',
    fiscal_year_start_month     TINYINT       NOT NULL DEFAULT 1,
    fiscal_year_start_day       TINYINT       NOT NULL DEFAULT 1,
    tax_enabled                 TINYINT(1)    NOT NULL DEFAULT 0,
    tax_type                    VARCHAR(30)   NULL,                -- e.g. VAT, Percentage Tax, Non-VAT
    tax_rate                    DECIMAL(5,2)  NOT NULL DEFAULT 0.00,
    capitalisation_threshold    DECIMAL(12,2) NOT NULL DEFAULT 10000.00, -- equipment at or above this can be capitalised
    default_credit_terms_days   SMALLINT      NOT NULL DEFAULT 30,  -- income that Billing sends without terms: n/30
    -- User and access
    password_min_length         TINYINT       NOT NULL DEFAULT 8,
    password_require_uppercase  TINYINT(1)    NOT NULL DEFAULT 1,
    password_require_number     TINYINT(1)    NOT NULL DEFAULT 1,
    password_require_symbol     TINYINT(1)    NOT NULL DEFAULT 0,
    max_failed_logins           TINYINT       NOT NULL DEFAULT 5,
    auto_logout_minutes         SMALLINT      NOT NULL DEFAULT 0, -- not used since Phase 11.2 (kept so old backups restore)
    otp_expiry_minutes          TINYINT       NOT NULL DEFAULT 10,
    -- Email (forgot-password OTP). The password is encrypted by the app (Windows DPAPI).
    smtp_host                   VARCHAR(150)  NULL DEFAULT 'smtp.gmail.com',
    smtp_port                   SMALLINT      NOT NULL DEFAULT 587,
    smtp_use_ssl                TINYINT(1)    NOT NULL DEFAULT 1,
    smtp_username               VARCHAR(150)  NULL,
    smtp_password_protected     TEXT          NULL,
    smtp_from_name              VARCHAR(150)  NULL,
    smtp_from_email             VARCHAR(150)  NULL,
    -- Notifications
    notify_customer_balances    TINYINT(1)    NOT NULL DEFAULT 1,
    notify_supplier_payables    TINYINT(1)    NOT NULL DEFAULT 1,
    notify_unverified           TINYINT(1)    NOT NULL DEFAULT 1,
    notify_duplicates           TINYINT(1)    NOT NULL DEFAULT 1,
    notify_low_cash             TINYINT(1)    NOT NULL DEFAULT 1,
    low_cash_threshold          DECIMAL(12,2) NOT NULL DEFAULT 5000.00,
    -- Backup
    backup_folder               VARCHAR(255)  NULL,
    backup_schedule             VARCHAR(10)   NOT NULL DEFAULT 'Off',
    backup_time                 TIME          NOT NULL DEFAULT '18:00:00',
    mysql_bin_path              VARCHAR(255)  NOT NULL DEFAULT 'C:\\xampp\\mysql\\bin',
    -- 0 until the admin saves General Settings the first time
    setup_completed             TINYINT(1)    NOT NULL DEFAULT 0,
    updated_by                  INT           NULL,
    updated_at                  DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    CONSTRAINT fk_settings_updated_by FOREIGN KEY (updated_by) REFERENCES users (id),
    CONSTRAINT ck_settings_single     CHECK (id = 1),
    CONSTRAINT ck_settings_datefmt    CHECK (date_format IN ('MM/dd/yyyy', 'dd/MM/yyyy')),
    CONSTRAINT ck_settings_timefmt    CHECK (time_format IN ('12h', '24h')),
    CONSTRAINT ck_settings_method     CHECK (accounting_method IN ('Cash', 'Accrual')),
    CONSTRAINT ck_settings_fy_month   CHECK (fiscal_year_start_month BETWEEN 1 AND 12),
    CONSTRAINT ck_settings_fy_day     CHECK (fiscal_year_start_day BETWEEN 1 AND 31),
    CONSTRAINT ck_settings_tax        CHECK (tax_rate BETWEEN 0 AND 100),
    CONSTRAINT ck_settings_capital    CHECK (capitalisation_threshold >= 0),
    CONSTRAINT ck_settings_terms      CHECK (default_credit_terms_days BETWEEN 0 AND 365),
    CONSTRAINT ck_settings_pwlen      CHECK (password_min_length BETWEEN 6 AND 64),
    CONSTRAINT ck_settings_maxfail    CHECK (max_failed_logins BETWEEN 1 AND 20),
    CONSTRAINT ck_settings_logout     CHECK (auto_logout_minutes BETWEEN 0 AND 480),
    CONSTRAINT ck_settings_otp        CHECK (otp_expiry_minutes BETWEEN 1 AND 60),
    CONSTRAINT ck_settings_port       CHECK (smtp_port BETWEEN 1 AND 65535),
    CONSTRAINT ck_settings_lowcash    CHECK (low_cash_threshold >= 0),
    CONSTRAINT ck_settings_backup     CHECK (backup_schedule IN ('Off', 'Daily', 'Weekly', 'Monthly'))
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Accounting periods (normally one per month). A Closed period is read-only for everyone;
-- dates with no period row count as open.
CREATE TABLE accounting_periods (
    id           INT AUTO_INCREMENT PRIMARY KEY,
    period_name  VARCHAR(50)  NOT NULL,                            -- e.g. "November 2026"
    start_date   DATE         NOT NULL,
    end_date     DATE         NOT NULL,
    status       VARCHAR(10)  NOT NULL DEFAULT 'Open',
    closed_by    INT          NULL,
    closed_at    DATETIME     NULL,
    reopened_by   INT          NULL,                               -- last re-open (migration 004): who,
    reopened_at   DATETIME     NULL,                               -- when,
    reopen_reason VARCHAR(255) NULL,                               -- and why (required)
    notes        VARCHAR(255) NULL,
    created_at   DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at   DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_periods_start (start_date),
    KEY ix_periods_range (status, start_date, end_date),
    CONSTRAINT fk_periods_closed_by FOREIGN KEY (closed_by) REFERENCES users (id),
    CONSTRAINT fk_periods_reopened_by FOREIGN KEY (reopened_by) REFERENCES users (id),
    CONSTRAINT ck_periods_range     CHECK (end_date >= start_date),
    CONSTRAINT ck_periods_status    CHECK (status IN ('Open', 'Closed')),
    CONSTRAINT ck_periods_closed    CHECK (status = 'Open' OR (closed_at IS NOT NULL AND closed_by IS NOT NULL)),
    CONSTRAINT ck_periods_reopen    CHECK (reopened_at IS NULL OR (reopened_by IS NOT NULL AND reopen_reason IS NOT NULL))
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;


-- =====================================================================================================
-- 3. LOOKUPS (managed in Settings; seed.sql adds defaults)
-- =====================================================================================================

-- How income is classified on reports (services, packages, prints...).
CREATE TABLE revenue_categories (
    id           INT AUTO_INCREMENT PRIMARY KEY,
    name         VARCHAR(100) NOT NULL,
    description  VARCHAR(255) NULL,
    account_id   INT          NOT NULL,
    is_active    TINYINT(1)   NOT NULL DEFAULT 1,
    sort_order   INT          NOT NULL DEFAULT 0,
    created_at   DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at   DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_revcat_name (name),
    UNIQUE KEY uq_revcat_account (account_id),
    CONSTRAINT fk_revcat_account FOREIGN KEY (account_id) REFERENCES ledger_accounts (id)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- How spending is classified. applies_to filters the dropdowns (Inventory imports vs Add Operating Expense).
-- Whether it is Cost of Services or an Operating Expense comes from its ledger account.
-- can_capitalise: expenses of this category at or above studio_settings.capitalisation_threshold can be
-- turned into a fixed asset (Capitalise), e.g. Equipment.
CREATE TABLE expense_categories (
    id              INT AUTO_INCREMENT PRIMARY KEY,
    name            VARCHAR(100) NOT NULL,
    description     VARCHAR(255) NULL,
    applies_to      VARCHAR(10)  NOT NULL DEFAULT 'Both',
    account_id      INT          NOT NULL,
    can_capitalise  TINYINT(1)   NOT NULL DEFAULT 0,
    is_active       TINYINT(1)   NOT NULL DEFAULT 1,
    sort_order      INT          NOT NULL DEFAULT 0,
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_expcat_name (name),
    UNIQUE KEY uq_expcat_account (account_id),
    CONSTRAINT fk_expcat_account   FOREIGN KEY (account_id) REFERENCES ledger_accounts (id),
    CONSTRAINT ck_expcat_applies   CHECK (applies_to IN ('Inventory', 'Operating', 'Both'))
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Photography services the studio offers (Wedding, Portrait, ID photos...).
CREATE TABLE services (
    id                   INT AUTO_INCREMENT PRIMARY KEY,
    name                 VARCHAR(100)  NOT NULL,
    description          VARCHAR(255)  NULL,
    base_price           DECIMAL(12,2) NOT NULL DEFAULT 0.00,
    revenue_category_id  INT           NOT NULL,
    is_active            TINYINT(1)    NOT NULL DEFAULT 1,
    sort_order           INT           NOT NULL DEFAULT 0,
    created_at           DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at           DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_services_name (name),
    CONSTRAINT fk_services_revcat FOREIGN KEY (revenue_category_id) REFERENCES revenue_categories (id),
    CONSTRAINT ck_services_price  CHECK (base_price >= 0)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Bundled packages, optionally tied to a service (Wedding Basic Package -> Wedding Photography).
CREATE TABLE packages (
    id                   INT AUTO_INCREMENT PRIMARY KEY,
    name                 VARCHAR(100)  NOT NULL,
    service_id           INT           NULL,
    inclusions           TEXT          NULL,
    price                DECIMAL(12,2) NOT NULL DEFAULT 0.00,
    revenue_category_id  INT           NOT NULL,
    is_active            TINYINT(1)    NOT NULL DEFAULT 1,
    sort_order           INT           NOT NULL DEFAULT 0,
    created_at           DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at           DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_packages_name (name),
    CONSTRAINT fk_packages_service FOREIGN KEY (service_id) REFERENCES services (id),
    CONSTRAINT fk_packages_revcat  FOREIGN KEY (revenue_category_id) REFERENCES revenue_categories (id),
    CONSTRAINT ck_packages_price   CHECK (price >= 0)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Cash, GCash, Maya, Bank Transfer... Each lands in a cash-type ledger account.
CREATE TABLE payment_methods (
    id                  INT AUTO_INCREMENT PRIMARY KEY,
    name                VARCHAR(50)  NOT NULL,
    account_id          INT          NOT NULL,
    requires_reference  TINYINT(1)   NOT NULL DEFAULT 0,           -- e-wallet / bank ref no. required
    is_active           TINYINT(1)   NOT NULL DEFAULT 1,
    sort_order          INT          NOT NULL DEFAULT 0,
    created_at          DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at          DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_paymethods_name (name),
    CONSTRAINT fk_paymethods_account FOREIGN KEY (account_id) REFERENCES ledger_accounts (id)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Who the studio buys from (filled from Inventory imports; admin can edit).
CREATE TABLE suppliers (
    id              INT AUTO_INCREMENT PRIMARY KEY,
    name            VARCHAR(150) NOT NULL,
    contact_person  VARCHAR(120) NULL,
    contact_no      VARCHAR(50)  NULL,
    email           VARCHAR(150) NULL,
    address         VARCHAR(255) NULL,
    notes           VARCHAR(255) NULL,
    is_active       TINYINT(1)   NOT NULL DEFAULT 1,
    created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_suppliers_name (name)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Customers (filled from Billing imports). Names aren't unique: two people can share a name.
CREATE TABLE customers (
    id          INT AUTO_INCREMENT PRIMARY KEY,
    full_name   VARCHAR(120) NOT NULL,
    contact_no  VARCHAR(20)  NULL,
    email       VARCHAR(150) NULL,
    address     VARCHAR(255) NULL,
    source      VARCHAR(20)  NOT NULL DEFAULT 'Billing',
    created_at  DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at  DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    KEY ix_customers_name (full_name),
    KEY ix_customers_contact (contact_no)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;


-- =====================================================================================================
-- 4. STAGING: stand-ins for the external Billing and Inventory systems.
--    Only Services/IntegrationService.vb reads these. Plain text values, as the other systems send them.
-- =====================================================================================================

-- One row per Billing System transaction: a payment (full, downpayment or installment) or an
-- invoice issued with nothing paid yet (amount_paid 0, status Unpaid).
-- source_ref is the Billing System's own unique id; Refresh imports each source_ref once.
CREATE TABLE billing_payments (
    id                INT AUTO_INCREMENT PRIMARY KEY,
    source_ref        VARCHAR(40)   NOT NULL,
    invoice_no        VARCHAR(30)   NOT NULL,
    invoice_date      DATE          NOT NULL,
    customer_name     VARCHAR(120)  NOT NULL,
    customer_contact  VARCHAR(20)   NULL,
    customer_email    VARCHAR(150)  NULL,
    service_name      VARCHAR(100)  NOT NULL,
    package_name      VARCHAR(100)  NULL,
    invoice_total     DECIMAL(12,2) NOT NULL,                      -- whole invoice
    amount_paid       DECIMAL(12,2) NOT NULL DEFAULT 0.00,         -- this transaction only
    balance_after     DECIMAL(12,2) NOT NULL,                      -- invoice balance after this transaction
    payment_date      DATE          NULL,
    payment_method    VARCHAR(30)   NULL,
    reference_no      VARCHAR(50)   NULL,
    payment_status    VARCHAR(20)   NOT NULL,                      -- Paid / Partially Paid / Unpaid
    credit_terms_days SMALLINT      NULL,                          -- days to pay from the invoice date (0 = due on receipt); NULL = Billing sent none
    recorded_at       DATETIME      NOT NULL,                      -- when Billing recorded it
    UNIQUE KEY uq_billing_ref (source_ref),
    KEY ix_billing_recorded (recorded_at),
    KEY ix_billing_invoice (invoice_no)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- One row per Inventory System purchase.
CREATE TABLE inventory_purchases (
    id                INT AUTO_INCREMENT PRIMARY KEY,
    source_ref        VARCHAR(40)   NOT NULL,
    purchase_ref_no   VARCHAR(40)   NOT NULL,                      -- purchase order / receipt no.
    supplier_name     VARCHAR(150)  NOT NULL,
    item_description  VARCHAR(255)  NOT NULL,
    category_name     VARCHAR(100)  NOT NULL,
    purchase_date     DATE          NOT NULL,
    quantity          DECIMAL(12,2) NOT NULL,
    unit_price        DECIMAL(12,2) NOT NULL,
    total_amount      DECIMAL(12,2) NOT NULL,
    amount_paid       DECIMAL(12,2) NOT NULL DEFAULT 0.00,
    payment_method    VARCHAR(30)   NULL,
    payment_status    VARCHAR(20)   NOT NULL,
    due_date          DATE          NULL,
    recorded_at       DATETIME      NOT NULL,
    UNIQUE KEY uq_inventory_ref (source_ref),
    KEY ix_inventory_recorded (recorded_at)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;


-- =====================================================================================================
-- 5. CORE TRANSACTIONS
-- =====================================================================================================

-- Income imported from the Billing System, one row per billing transaction.
-- Cash basis: revenue = amount_paid on payment_date. Accrual: revenue = invoice_total on invoice_date
-- (once per invoice). Receivables per invoice: see v_invoice_balances.
-- Only Approved rows (is_verified = 1, is_deleted = 0, is_duplicate = 0) reach Financial Reports.
CREATE TABLE revenue_transactions (
    id                   INT AUTO_INCREMENT PRIMARY KEY,
    transaction_no       VARCHAR(20)   NOT NULL,                   -- REV-000001
    source_system        VARCHAR(20)   NOT NULL DEFAULT 'Billing',
    source_ref           VARCHAR(40)   NOT NULL,                   -- Billing's id; never imported twice
    billing_payment_id   INT           NULL,                       -- staging row it came from (traceability)
    invoice_no           VARCHAR(30)   NOT NULL,
    invoice_date         DATE          NOT NULL,
    credit_terms_days    SMALLINT      NULL,                       -- n/30 = 30; 0 = due on receipt; NULL = no terms recorded
    due_date             DATE          NULL,                       -- invoice_date + credit_terms_days
    customer_id          INT           NULL,
    customer_name        VARCHAR(120)  NOT NULL,                   -- snapshot at import
    service_id           INT           NULL,
    package_id           INT           NULL,
    service_name         VARCHAR(100)  NOT NULL,                   -- snapshot at import
    package_name         VARCHAR(100)  NULL,
    revenue_category_id  INT           NOT NULL,
    invoice_total        DECIMAL(12,2) NOT NULL,
    amount_paid          DECIMAL(12,2) NOT NULL DEFAULT 0.00,
    balance_after        DECIMAL(12,2) NOT NULL,
    payment_date         DATE          NULL,
    payment_method_id    INT           NULL,
    reference_no         VARCHAR(50)   NULL,
    payment_status       VARCHAR(20)   NOT NULL,
    is_verified          TINYINT(1)    NOT NULL DEFAULT 0,
    verified_by          INT           NULL,
    verified_at          DATETIME      NULL,
    is_rejected          TINYINT(1)    NOT NULL DEFAULT 0,         -- sent back by the administrator (Phase 11.1)
    rejected_by          INT           NULL,
    rejected_at          DATETIME      NULL,
    rejection_reason     VARCHAR(255)  NULL,
    is_duplicate         TINYINT(1)    NOT NULL DEFAULT 0,         -- flagged as a likely duplicate
    duplicate_of_id      INT           NULL,
    duplicate_note       VARCHAR(255)  NULL,
    notes                VARCHAR(500)  NULL,
    imported_by          INT           NULL,
    imported_at          DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    is_deleted           TINYINT(1)    NOT NULL DEFAULT 0,
    deleted_by           INT           NULL,
    deleted_at           DATETIME      NULL,
    delete_reason        VARCHAR(255)  NULL,
    updated_at           DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_revenue_no (transaction_no),
    UNIQUE KEY uq_revenue_source (source_system, source_ref),
    KEY ix_revenue_payment_date (payment_date),
    KEY ix_revenue_invoice_date (invoice_date),
    KEY ix_revenue_invoice (invoice_no),
    KEY ix_revenue_due (due_date),
    KEY ix_revenue_customer (customer_name),
    KEY ix_revenue_status (payment_status),
    KEY ix_revenue_review (is_deleted, is_verified, is_duplicate),
    CONSTRAINT fk_revenue_billing   FOREIGN KEY (billing_payment_id) REFERENCES billing_payments (id) ON DELETE SET NULL,
    CONSTRAINT fk_revenue_customer  FOREIGN KEY (customer_id)        REFERENCES customers (id),
    CONSTRAINT fk_revenue_service   FOREIGN KEY (service_id)         REFERENCES services (id),
    CONSTRAINT fk_revenue_package   FOREIGN KEY (package_id)         REFERENCES packages (id),
    CONSTRAINT fk_revenue_category  FOREIGN KEY (revenue_category_id) REFERENCES revenue_categories (id),
    CONSTRAINT fk_revenue_method    FOREIGN KEY (payment_method_id)  REFERENCES payment_methods (id),
    CONSTRAINT fk_revenue_verifier  FOREIGN KEY (verified_by)        REFERENCES users (id),
    CONSTRAINT fk_revenue_duplicate FOREIGN KEY (duplicate_of_id)    REFERENCES revenue_transactions (id),
    CONSTRAINT fk_revenue_importer  FOREIGN KEY (imported_by)        REFERENCES users (id),
    CONSTRAINT fk_revenue_deleter   FOREIGN KEY (deleted_by)         REFERENCES users (id),
    CONSTRAINT ck_revenue_source    CHECK (source_system IN ('Billing')),
    CONSTRAINT ck_revenue_status    CHECK (payment_status IN ('Paid', 'Partially Paid', 'Unpaid')),
    CONSTRAINT ck_revenue_amounts   CHECK (invoice_total >= 0 AND amount_paid >= 0 AND balance_after >= 0
                                           AND amount_paid <= invoice_total AND balance_after <= invoice_total),
    CONSTRAINT ck_revenue_consist   CHECK ((payment_status = 'Paid'           AND balance_after = 0)
                                        OR (payment_status = 'Partially Paid' AND balance_after > 0 AND balance_after < invoice_total)
                                        OR (payment_status = 'Unpaid'         AND amount_paid = 0 AND balance_after = invoice_total)),
    CONSTRAINT ck_revenue_terms     CHECK (credit_terms_days IS NULL OR credit_terms_days BETWEEN 0 AND 365),
    CONSTRAINT ck_revenue_due       CHECK (due_date IS NULL OR due_date >= invoice_date),
    CONSTRAINT ck_revenue_paydate   CHECK (amount_paid = 0 OR payment_date IS NOT NULL),
    CONSTRAINT ck_revenue_verified  CHECK (is_verified = 0 OR verified_at IS NOT NULL),
    CONSTRAINT fk_revenue_rejecter FOREIGN KEY (rejected_by) REFERENCES users (id),
    CONSTRAINT ck_revenue_rejected CHECK (is_rejected = 0 OR (is_verified = 0 AND rejected_by IS NOT NULL
                                              AND rejected_at IS NOT NULL AND rejection_reason IS NOT NULL AND rejection_reason <> '')),
    CONSTRAINT ck_revenue_deleted   CHECK (is_deleted = 0 OR deleted_at IS NOT NULL)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Spending: purchases imported from the Inventory System (source 'Inventory') and operating
-- expenses typed in with Add Operating Expense (source 'Operating'). Each row is a bill: total_amount is
-- what it costs; what was paid, the balance still owed and the payment status are computed from its
-- payments (expense_payments, view v_expense_balances), never stored here (Phase 7.5).
-- Same verify / duplicate / soft-delete rules as revenue.
CREATE TABLE expense_transactions (
    id                     INT AUTO_INCREMENT PRIMARY KEY,
    transaction_no         VARCHAR(20)   NOT NULL,                 -- EXP-000001
    source                 VARCHAR(10)   NOT NULL,
    source_ref             VARCHAR(40)   NULL,                     -- Inventory's id; NULL for Operating
    inventory_purchase_id  INT           NULL,                     -- staging row it came from (traceability)
    reference_no           VARCHAR(50)   NULL,                     -- purchase ref / receipt or OR no.
    expense_name           VARCHAR(150)  NOT NULL,                 -- item description or expense name
    description            TEXT          NULL,
    supplier_id            INT           NULL,
    supplier_name          VARCHAR(150)  NULL,                     -- supplier or payee snapshot
    expense_category_id    INT           NOT NULL,
    expense_date           DATE          NOT NULL,
    credit_terms_days      SMALLINT      NULL,                     -- n/30 = 30; 0 = due on receipt; NULL = no terms recorded
    due_date               DATE          NULL,                     -- expense_date + credit_terms_days, or typed / sent by Inventory
    quantity               DECIMAL(12,2) NOT NULL DEFAULT 1.00,
    unit_price             DECIMAL(12,2) NOT NULL DEFAULT 0.00,
    total_amount           DECIMAL(12,2) NOT NULL,
    attachment_path        VARCHAR(255)  NULL,                     -- receipt copied into the app's folder
    is_verified            TINYINT(1)    NOT NULL DEFAULT 0,
    verified_by            INT           NULL,
    verified_at            DATETIME      NULL,
    is_rejected            TINYINT(1)    NOT NULL DEFAULT 0,         -- sent back by the administrator (Phase 11.1)
    rejected_by            INT           NULL,
    rejected_at            DATETIME      NULL,
    rejection_reason       VARCHAR(255)  NULL,
    is_duplicate           TINYINT(1)    NOT NULL DEFAULT 0,
    duplicate_of_id        INT           NULL,
    duplicate_note         VARCHAR(255)  NULL,
    notes                  VARCHAR(500)  NULL,
    created_by             INT           NULL,                     -- importer or the user who typed it
    created_at             DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_by             INT           NULL,
    updated_at             DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    is_deleted             TINYINT(1)    NOT NULL DEFAULT 0,
    deleted_by             INT           NULL,
    deleted_at             DATETIME      NULL,
    delete_reason          VARCHAR(255)  NULL,
    UNIQUE KEY uq_expense_no (transaction_no),
    UNIQUE KEY uq_expense_source (source, source_ref),
    KEY ix_expense_date (expense_date),
    KEY ix_expense_category (expense_category_id, expense_date),
    KEY ix_expense_due (due_date),
    KEY ix_expense_review (is_deleted, is_verified, is_duplicate),
    CONSTRAINT fk_expense_inventory FOREIGN KEY (inventory_purchase_id) REFERENCES inventory_purchases (id) ON DELETE SET NULL,
    CONSTRAINT fk_expense_supplier  FOREIGN KEY (supplier_id)          REFERENCES suppliers (id),
    CONSTRAINT fk_expense_category  FOREIGN KEY (expense_category_id)  REFERENCES expense_categories (id),
    CONSTRAINT fk_expense_verifier  FOREIGN KEY (verified_by)          REFERENCES users (id),
    CONSTRAINT fk_expense_duplicate FOREIGN KEY (duplicate_of_id)      REFERENCES expense_transactions (id),
    CONSTRAINT fk_expense_creator   FOREIGN KEY (created_by)           REFERENCES users (id),
    CONSTRAINT fk_expense_updater   FOREIGN KEY (updated_by)           REFERENCES users (id),
    CONSTRAINT fk_expense_deleter   FOREIGN KEY (deleted_by)           REFERENCES users (id),
    CONSTRAINT ck_expense_source    CHECK (source IN ('Inventory', 'Operating')),
    CONSTRAINT ck_expense_sourceref CHECK (source = 'Operating' OR source_ref IS NOT NULL),
    CONSTRAINT ck_expense_amounts   CHECK (quantity > 0 AND unit_price >= 0 AND total_amount >= 0),
    CONSTRAINT ck_expense_terms     CHECK (credit_terms_days IS NULL OR credit_terms_days BETWEEN 0 AND 365),
    CONSTRAINT ck_expense_due       CHECK (due_date IS NULL OR due_date >= expense_date),
    CONSTRAINT ck_expense_verified  CHECK (is_verified = 0 OR verified_at IS NOT NULL),
    CONSTRAINT fk_expense_rejecter FOREIGN KEY (rejected_by) REFERENCES users (id),
    CONSTRAINT ck_expense_rejected CHECK (is_rejected = 0 OR (is_verified = 0 AND rejected_by IS NOT NULL
                                              AND rejected_at IS NOT NULL AND rejection_reason IS NOT NULL AND rejection_reason <> '')),
    CONSTRAINT ck_expense_deleted   CHECK (is_deleted = 0 OR deleted_at IS NOT NULL)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Payments against a bill (Phase 7.5): several partial payments per expense, each with its own date.
--   * Inventory purchases: the Inventory feed carries only the amount paid when the purchase was recorded
--     (no payment date, no later payments). Refresh imports that amount as the bill's FIRST payment:
--     source 'Inventory', source_ref = the purchase's source_ref, dated the purchase date, is_initial = 1.
--   * Operating expenses: the amount paid typed in Add Operating Expense is the first payment
--     (source 'LenSync', is_initial = 1, dated the expense date).
--   * Every later payment is recorded in LenSync (Record payment, source 'LenSync').
-- Only verified, non-voided payments count (cash basis: on payment_date; they also lower the balance).
-- Verifying an expense verifies its first payment with it. Never edited or deleted: a wrong payment is
-- voided by an administrator with a reason (triggers).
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
    is_rejected             TINYINT(1)    NOT NULL DEFAULT 0,         -- sent back by the administrator (Phase 11.1)
    rejected_by             INT           NULL,
    rejected_at             DATETIME      NULL,
    rejection_reason        VARCHAR(255)  NULL,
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
    CONSTRAINT fk_payment_rejecter FOREIGN KEY (rejected_by) REFERENCES users (id),
    CONSTRAINT ck_payment_rejected CHECK (is_rejected = 0 OR (is_verified = 0 AND rejected_by IS NOT NULL
                                              AND rejected_at IS NOT NULL AND rejection_reason IS NOT NULL AND rejection_reason <> '')),
    CONSTRAINT ck_payment_voided   CHECK (is_voided = 0 OR (voided_at IS NOT NULL AND voided_by IS NOT NULL
                                                             AND void_reason IS NOT NULL AND void_reason <> ''))
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;


-- =====================================================================================================
-- 6. JOURNAL ENTRIES: every adjustment / correction, so history is never overwritten
--    and the books always balance.
--    Draft -> Posted (by an admin; debits must equal credits) or Draft -> Void.
--    A Posted entry is corrected by posting a Reversal entry (reverses_entry_id), never by editing it.
--    Only Posted entries count in reports.
-- =====================================================================================================

CREATE TABLE journal_entries (
    id                  INT AUTO_INCREMENT PRIMARY KEY,
    entry_no            VARCHAR(20)   NOT NULL,                    -- JE-000001
    entry_date          DATE          NOT NULL,
    reference           VARCHAR(60)   NULL,                        -- e.g. the EXP-/REV- number it adjusts
    description         VARCHAR(500)  NOT NULL,
    entry_type          VARCHAR(20)   NOT NULL DEFAULT 'Adjustment',
    related_expense_id  INT           NULL,
    related_revenue_id  INT           NULL,
    reverses_entry_id   INT           NULL,                        -- set on a Reversal entry
    status              VARCHAR(10)   NOT NULL DEFAULT 'Draft',
    created_by          INT           NOT NULL,
    created_at          DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    approved_by         INT           NULL,                        -- admin who posted it
    posted_at           DATETIME      NULL,
    voided_by           INT           NULL,
    voided_at           DATETIME      NULL,
    void_reason         VARCHAR(255)  NULL,
    updated_at          DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_journal_no (entry_no),
    UNIQUE KEY uq_journal_reverses (reverses_entry_id),            -- an entry can be reversed only once
    KEY ix_journal_status (status, entry_date),
    KEY ix_journal_date (entry_date),
    CONSTRAINT fk_journal_expense  FOREIGN KEY (related_expense_id) REFERENCES expense_transactions (id),
    CONSTRAINT fk_journal_revenue  FOREIGN KEY (related_revenue_id) REFERENCES revenue_transactions (id),
    CONSTRAINT fk_journal_reverses FOREIGN KEY (reverses_entry_id)  REFERENCES journal_entries (id),
    CONSTRAINT fk_journal_creator  FOREIGN KEY (created_by)  REFERENCES users (id),
    CONSTRAINT fk_journal_approver FOREIGN KEY (approved_by) REFERENCES users (id),
    CONSTRAINT fk_journal_voider   FOREIGN KEY (voided_by)   REFERENCES users (id),
    CONSTRAINT ck_journal_type     CHECK (entry_type IN ('Adjustment', 'Correction', 'Reversal', 'Opening Balance', 'Depreciation', 'Other')),
    CONSTRAINT ck_journal_status   CHECK (status IN ('Draft', 'Posted', 'Void')),
    CONSTRAINT ck_journal_posted   CHECK (status <> 'Posted' OR (approved_by IS NOT NULL AND posted_at IS NOT NULL)),
    CONSTRAINT ck_journal_void     CHECK (status <> 'Void' OR voided_at IS NOT NULL),
    CONSTRAINT ck_journal_reversal CHECK (entry_type <> 'Reversal' OR reverses_entry_id IS NOT NULL)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Debit / credit lines of a journal entry. Each line is one side only.
CREATE TABLE journal_entry_lines (
    id                INT AUTO_INCREMENT PRIMARY KEY,
    journal_entry_id  INT           NOT NULL,
    line_no           SMALLINT      NOT NULL,
    account_id        INT           NOT NULL,
    description       VARCHAR(255)  NULL,
    debit             DECIMAL(12,2) NOT NULL DEFAULT 0.00,
    credit            DECIMAL(12,2) NOT NULL DEFAULT 0.00,
    UNIQUE KEY uq_jel_line (journal_entry_id, line_no),
    KEY ix_jel_account (account_id),
    CONSTRAINT fk_jel_entry   FOREIGN KEY (journal_entry_id) REFERENCES journal_entries (id) ON DELETE CASCADE,
    CONSTRAINT fk_jel_account FOREIGN KEY (account_id)       REFERENCES ledger_accounts (id),
    CONSTRAINT ck_jel_amounts CHECK (debit >= 0 AND credit >= 0),
    CONSTRAINT ck_jel_oneside CHECK ((debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0))
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Expense Adjustment requests (reclassify and/or correct an amount). Each one creates a journal
-- entry; its status (Draft / Posted / Void) is the journal entry's status.
CREATE TABLE expense_adjustments (
    id                      INT AUTO_INCREMENT PRIMARY KEY,
    expense_transaction_id  INT           NOT NULL,
    journal_entry_id        INT           NOT NULL,
    adjustment_type         VARCHAR(20)   NOT NULL,
    old_category_id         INT           NULL,
    new_category_id         INT           NULL,
    old_amount              DECIMAL(12,2) NULL,
    new_amount              DECIMAL(12,2) NULL,
    reason                  VARCHAR(500)  NOT NULL,
    requested_by            INT           NOT NULL,
    created_at              DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UNIQUE KEY uq_adjust_journal (journal_entry_id),
    KEY ix_adjust_expense (expense_transaction_id),
    CONSTRAINT fk_adjust_expense   FOREIGN KEY (expense_transaction_id) REFERENCES expense_transactions (id),
    CONSTRAINT fk_adjust_journal   FOREIGN KEY (journal_entry_id)       REFERENCES journal_entries (id),
    CONSTRAINT fk_adjust_oldcat    FOREIGN KEY (old_category_id)        REFERENCES expense_categories (id),
    CONSTRAINT fk_adjust_newcat    FOREIGN KEY (new_category_id)        REFERENCES expense_categories (id),
    CONSTRAINT fk_adjust_requester FOREIGN KEY (requested_by)           REFERENCES users (id),
    CONSTRAINT ck_adjust_type      CHECK (adjustment_type IN ('Reclassification', 'Amount Correction', 'Both')),
    CONSTRAINT ck_adjust_category  CHECK (adjustment_type = 'Amount Correction'
                                          OR (old_category_id IS NOT NULL AND new_category_id IS NOT NULL
                                              AND old_category_id <> new_category_id)),
    CONSTRAINT ck_adjust_amount    CHECK (adjustment_type = 'Reclassification'
                                          OR (old_amount IS NOT NULL AND new_amount IS NOT NULL
                                              AND new_amount >= 0 AND old_amount <> new_amount))
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;


-- =====================================================================================================
-- 6b. FIXED ASSETS AND DEPRECIATION (Phase 7.5)
--     Equipment at or above the capitalisation threshold is capitalised: the expense leaves the Income
--     Statement (its payments still lower Payables) and becomes an asset depreciated straight-line, month
--     by month, through Draft journal entries (Dr Depreciation Expense / Cr Accumulated Depreciation) that
--     an administrator posts like any other entry.
-- =====================================================================================================

-- The fixed-asset register. Book value = cost - accumulated depreciation (posted runs): v_fixed_asset_balances.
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

-- One depreciation run per month (the month's Draft journal entry). A run stops counting (is_active = 0)
-- when its entry is voided or reversed (trigger on journal_entries); only then can the month be run again.
-- A run covers every month an asset missed before it (catch-up), so posting May after skipping April
-- depreciates both months in May's entry.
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

-- Each asset's share of a run (= its line on the journal entry).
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


-- =====================================================================================================
-- 7. HISTORY, AUDIT AND NOTIFICATIONS
-- =====================================================================================================

-- Every generated Income Statement: totals plus a JSON snapshot of every line and every amount behind
-- it, so it can be reopened exactly as it was even if data changes later (docs/REPORT_RULES.md §7).
-- accounting_method = basis used; requested_method = the setting at the time. Read-only (triggers).
CREATE TABLE report_history (
    id                  INT AUTO_INCREMENT PRIMARY KEY,
    report_no           VARCHAR(20)   NOT NULL,                    -- RPT-000001
    report_type         VARCHAR(40)   NOT NULL DEFAULT 'Income Statement',
    period_type         VARCHAR(10)   NOT NULL,
    start_date          DATE          NOT NULL,
    end_date            DATE          NOT NULL,
    accounting_method   VARCHAR(10)   NOT NULL,
    requested_method    VARCHAR(10)   NOT NULL,
    total_revenue       DECIMAL(14,2) NOT NULL DEFAULT 0.00,
    cost_of_services    DECIMAL(14,2) NOT NULL DEFAULT 0.00,
    gross_profit        DECIMAL(14,2) NOT NULL DEFAULT 0.00,
    operating_expenses  DECIMAL(14,2) NOT NULL DEFAULT 0.00,
    net_income          DECIMAL(14,2) NOT NULL DEFAULT 0.00,
    excluded_items      INT           NOT NULL DEFAULT 0,          -- unverified / duplicates / drafts left out
    closed_periods      VARCHAR(255)  NULL,                        -- closed periods the range touched
    report_data         LONGTEXT      NULL,                        -- JSON snapshot (lines + facts)
    generated_by        INT           NOT NULL,
    generated_at        DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    regenerated_from_id INT           NULL,                        -- "Regenerate with current data"
    export_path         VARCHAR(500)  NULL,
    UNIQUE KEY uq_reports_no (report_no),
    KEY ix_reports_generated (generated_at),
    KEY ix_reports_range (start_date, end_date),
    KEY ix_reports_user (generated_by, generated_at),
    CONSTRAINT fk_reports_user        FOREIGN KEY (generated_by)        REFERENCES users (id),
    CONSTRAINT fk_reports_regenerated FOREIGN KEY (regenerated_from_id) REFERENCES report_history (id),
    CONSTRAINT ck_reports_period    CHECK (period_type IN ('Daily', 'Monthly', 'Quarterly', 'Annual', 'Custom')),
    CONSTRAINT ck_reports_method    CHECK (accounting_method IN ('Cash', 'Accrual')),
    CONSTRAINT ck_reports_requested CHECK (requested_method IN ('Cash', 'Accrual')),
    CONSTRAINT ck_reports_excluded  CHECK (excluded_items >= 0),
    CONSTRAINT ck_reports_range     CHECK (end_date >= start_date)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Every backup and restore (manual or scheduled), with its result. A backup is one .zip: the mysqldump
-- (routines + triggers) and the attachments folder. Deleting a backup removes the file but keeps the row.
CREATE TABLE backup_history (
    id               INT AUTO_INCREMENT PRIMARY KEY,
    operation        VARCHAR(10)   NOT NULL,
    trigger_type     VARCHAR(10)   NOT NULL DEFAULT 'Manual',
    file_path        VARCHAR(500)  NOT NULL,
    file_size_bytes  BIGINT        NULL,
    database_name    VARCHAR(64)   NULL,                            -- migration 004
    includes_attachments TINYINT(1) NOT NULL DEFAULT 0,
    attachment_files INT           NULL,
    status           VARCHAR(10)   NOT NULL,
    message          VARCHAR(1000) NULL,
    performed_by     INT           NULL,                            -- NULL for scheduled runs
    is_deleted       TINYINT(1)    NOT NULL DEFAULT 0,              -- the file was deleted (admin)
    deleted_by       INT           NULL,
    deleted_at       DATETIME      NULL,
    started_at       DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    finished_at      DATETIME      NULL,
    KEY ix_backup_started (started_at),
    CONSTRAINT fk_backup_user      FOREIGN KEY (performed_by) REFERENCES users (id),
    CONSTRAINT fk_backup_deleted_by FOREIGN KEY (deleted_by) REFERENCES users (id),
    CONSTRAINT ck_backup_operation CHECK (operation IN ('Backup', 'Restore')),
    CONSTRAINT ck_backup_trigger   CHECK (trigger_type IN ('Manual', 'Scheduled')),
    CONSTRAINT ck_backup_status    CHECK (status IN ('Success', 'Failed')),
    CONSTRAINT ck_backup_deleted   CHECK (is_deleted = 0 OR (deleted_at IS NOT NULL AND deleted_by IS NOT NULL))
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Who did what, when: every add / edit / delete / verify / post of financial records and users,
-- with old -> new values as JSON. Append-only (see triggers).
CREATE TABLE audit_log (
    id            BIGINT AUTO_INCREMENT PRIMARY KEY,
    user_id       INT          NULL,
    username      VARCHAR(50)  NULL,                               -- snapshot, survives user changes
    action        VARCHAR(30)  NOT NULL,                           -- Add, Edit, Delete, Approve, Reject, Post, Reverse, Login...
    table_name    VARCHAR(64)  NULL,
    record_id     BIGINT       NULL,
    old_values    LONGTEXT     NULL,                               -- JSON
    new_values    LONGTEXT     NULL,                               -- JSON
    description   VARCHAR(500) NULL,
    machine_name  VARCHAR(100) NULL,
    created_at    DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    KEY ix_audit_time (created_at),
    KEY ix_audit_user (user_id, created_at),
    KEY ix_audit_record (table_name, record_id),
    KEY ix_audit_action (action, created_at),
    CONSTRAINT fk_audit_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE SET NULL
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- In-app alerts (balances due, unpaid bills, imports to verify, duplicates, low cash...).
-- dedupe_key stops the same alert from being created twice.
CREATE TABLE notifications (
    id                 INT AUTO_INCREMENT PRIMARY KEY,
    notification_type  VARCHAR(30)  NOT NULL,
    title              VARCHAR(150) NOT NULL,
    message            VARCHAR(500) NOT NULL,
    related_table      VARCHAR(64)  NULL,
    related_id         INT          NULL,
    target_role        VARCHAR(20)  NOT NULL DEFAULT 'All',
    user_id            INT          NULL,                          -- for one specific user
    dedupe_key         VARCHAR(120) NULL,
    is_read            TINYINT(1)   NOT NULL DEFAULT 0,
    read_by            INT          NULL,
    read_at            DATETIME     NULL,
    created_at         DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UNIQUE KEY uq_notifications_dedupe (dedupe_key),
    KEY ix_notifications_unread (is_read, created_at),
    CONSTRAINT fk_notifications_user   FOREIGN KEY (user_id) REFERENCES users (id),
    CONSTRAINT fk_notifications_reader FOREIGN KEY (read_by) REFERENCES users (id),
    CONSTRAINT ck_notifications_type   CHECK (notification_type IN ('Customer Balance', 'Supplier Payable',
                                              'Unverified Transaction', 'Duplicate Transaction', 'Low Cash',
                                              'Journal Pending', 'System')),
    CONSTRAINT ck_notifications_role   CHECK (target_role IN ('All', 'Administrator', 'Staff'))
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;

-- Next number for REV- / EXP- / JE- codes. Take one atomically:
--   UPDATE document_sequences SET next_no = LAST_INSERT_ID(next_no) + 1 WHERE doc_type = @type;
--   SELECT LAST_INSERT_ID();   -- the number to use
CREATE TABLE document_sequences (
    doc_type    VARCHAR(10) NOT NULL PRIMARY KEY,
    prefix      VARCHAR(10) NOT NULL,
    next_no     INT         NOT NULL DEFAULT 1,
    pad_length  TINYINT     NOT NULL DEFAULT 6,
    CONSTRAINT ck_sequences_next CHECK (next_no >= 1)
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_unicode_ci;


-- =====================================================================================================
-- 8. VIEWS: one definition of receivables and payables, shared by the dashboard and reports.
--    Deleted rows and rows flagged as likely duplicates are left out.
-- =====================================================================================================

-- Receivables: per invoice, total billed minus everything paid so far (Pending and Approved; Rejected records
-- are left out, so a rejected payment doesn't lower what the customer owes).
-- Credit terms and due date: those of the invoice's newest record that has them (an invoice has one record per
-- payment). overdue_balance: the balance once the due date has passed. Terms never change a report total.
CREATE VIEW v_invoice_balances AS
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
LEFT JOIN expense_payments p ON p.expense_transaction_id = e.id AND p.is_voided = 0 AND p.is_rejected = 0
GROUP BY e.id, e.total_amount;

-- Payables: per supplier / payee, what is still owed on verified bills (balances from v_expense_balances:
-- verified payments only). Bills and payments waiting for verification don't count until verified.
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

-- Per fixed asset: depreciation posted (accumulated), depreciation waiting in Draft runs, book value.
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


-- =====================================================================================================
-- 9. FUNCTION AND TRIGGERS (the database's own safety net)
-- =====================================================================================================

DELIMITER $$

-- 1 when the date falls inside a Closed accounting period.
CREATE FUNCTION fn_period_is_closed(p_date DATE) RETURNS TINYINT(1)
    READS SQL DATA
BEGIN
    IF p_date IS NULL THEN
        RETURN 0;
    END IF;
    RETURN EXISTS (SELECT 1 FROM accounting_periods
                   WHERE status = 'Closed' AND p_date BETWEEN start_date AND end_date);
END$$

-- ---------- revenue_transactions ----------
CREATE TRIGGER trg_revenue_bi BEFORE INSERT ON revenue_transactions FOR EACH ROW
BEGIN
    IF fn_period_is_closed(COALESCE(NEW.payment_date, NEW.invoice_date)) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This revenue is dated inside a closed accounting period. Closed periods are read-only.';
    END IF;
END$$

CREATE TRIGGER trg_revenue_bu BEFORE UPDATE ON revenue_transactions FOR EACH ROW
BEGIN
    IF fn_period_is_closed(COALESCE(OLD.payment_date, OLD.invoice_date))
       OR fn_period_is_closed(COALESCE(NEW.payment_date, NEW.invoice_date)) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This revenue record is in a closed accounting period and cannot be changed.';
    END IF;
END$$

CREATE TRIGGER trg_revenue_bd BEFORE DELETE ON revenue_transactions FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Revenue records are never deleted. Mark them as deleted (soft delete) instead.';
END$$

-- ---------- expense_transactions ----------
CREATE TRIGGER trg_expense_bi BEFORE INSERT ON expense_transactions FOR EACH ROW
BEGIN
    IF fn_period_is_closed(NEW.expense_date) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This expense is dated inside a closed accounting period. Closed periods are read-only.';
    END IF;
END$$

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

CREATE TRIGGER trg_expense_bd BEFORE DELETE ON expense_transactions FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Expense records are never deleted. Mark them as deleted (soft delete) instead.';
END$$

-- ---------- expense_payments (Phase 7.5): added, verified or voided; never edited or deleted ----------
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

CREATE TRIGGER trg_payment_bd BEFORE DELETE ON expense_payments FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Payments are never deleted. Void the payment instead.';
END$$

-- ---------- journal_entries ----------
CREATE TRIGGER trg_journal_bi BEFORE INSERT ON journal_entries FOR EACH ROW
BEGIN
    IF NEW.status <> 'Draft' THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'New journal entries must start as Draft, then be posted.';
    END IF;
    IF fn_period_is_closed(NEW.entry_date) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This journal entry is dated inside a closed accounting period.';
    END IF;
END$$

CREATE TRIGGER trg_journal_bu BEFORE UPDATE ON journal_entries FOR EACH ROW
BEGIN
    DECLARE v_lines  INT DEFAULT 0;
    DECLARE v_debit  DECIMAL(14,2) DEFAULT 0;
    DECLARE v_credit DECIMAL(14,2) DEFAULT 0;

    IF OLD.status = 'Posted' THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Posted journal entries cannot be changed. Post a reversal entry instead.';
    END IF;
    IF OLD.status = 'Void' THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Void journal entries cannot be changed.';
    END IF;
    IF fn_period_is_closed(OLD.entry_date) OR fn_period_is_closed(NEW.entry_date) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This journal entry is in a closed accounting period and cannot be changed.';
    END IF;
    IF NEW.status = 'Posted' THEN
        SELECT COUNT(*), COALESCE(SUM(debit), 0), COALESCE(SUM(credit), 0)
          INTO v_lines, v_debit, v_credit
          FROM journal_entry_lines
         WHERE journal_entry_id = NEW.id;
        IF v_lines < 2 OR v_debit = 0 OR v_debit <> v_credit THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Cannot post: the entry needs at least two lines and total debits must equal total credits.';
        END IF;
    END IF;
END$$

CREATE TRIGGER trg_journal_bd BEFORE DELETE ON journal_entries FOR EACH ROW
BEGIN
    IF OLD.status <> 'Draft' THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Only draft journal entries can be deleted.';
    END IF;
END$$

-- ---------- journal_entry_lines: only editable while the entry is a Draft ----------
CREATE TRIGGER trg_jel_bi BEFORE INSERT ON journal_entry_lines FOR EACH ROW
BEGIN
    IF (SELECT status FROM journal_entries WHERE id = NEW.journal_entry_id) <> 'Draft' THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Lines can only be added to a draft journal entry.';
    END IF;
END$$

CREATE TRIGGER trg_jel_bu BEFORE UPDATE ON journal_entry_lines FOR EACH ROW
BEGIN
    IF (SELECT status FROM journal_entries WHERE id = OLD.journal_entry_id) <> 'Draft'
       OR (SELECT status FROM journal_entries WHERE id = NEW.journal_entry_id) <> 'Draft' THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Lines of a posted or void journal entry cannot be changed.';
    END IF;
END$$

CREATE TRIGGER trg_jel_bd BEFORE DELETE ON journal_entry_lines FOR EACH ROW
BEGIN
    IF (SELECT status FROM journal_entries WHERE id = OLD.journal_entry_id) <> 'Draft' THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Lines of a posted or void journal entry cannot be deleted.';
    END IF;
END$$

-- A depreciation run stops counting when its entry is voided, or when a reversal of it is posted
-- (then the month can be run again).
CREATE TRIGGER trg_journal_au AFTER UPDATE ON journal_entries FOR EACH ROW
BEGIN
    IF NEW.status = 'Void' AND OLD.status <> 'Void' THEN
        UPDATE depreciation_runs SET is_active = 0 WHERE journal_entry_id = NEW.id AND is_active = 1;
    END IF;
    IF NEW.status = 'Posted' AND OLD.status <> 'Posted' AND NEW.reverses_entry_id IS NOT NULL THEN
        UPDATE depreciation_runs SET is_active = 0 WHERE journal_entry_id = NEW.reverses_entry_id AND is_active = 1;
    END IF;
END$$

-- ---------- fixed assets and depreciation (Phase 7.5) ----------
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

-- Never past cost - salvage value, never for a disposed asset, only on an active run.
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

-- ---------- users: never hard-deleted; always one active administrator (migration 003) ----------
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

-- ---------- accounting_periods: re-open rules (migration 004) ----------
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

-- ---------- audit_log: append-only ----------
CREATE TRIGGER trg_audit_bu BEFORE UPDATE ON audit_log FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'The audit log is append-only.';
END$$

CREATE TRIGGER trg_audit_bd BEFORE DELETE ON audit_log FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'The audit log is append-only.';
END$$

-- ---------- report_history: a saved report never changes (migration 001) ----------
CREATE TRIGGER trg_report_history_bu BEFORE UPDATE ON report_history FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Saved reports are read-only. Generate a new report instead.';
END$$

CREATE TRIGGER trg_report_history_bd BEFORE DELETE ON report_history FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Saved reports are never deleted.';
END$$

DELIMITER ;
