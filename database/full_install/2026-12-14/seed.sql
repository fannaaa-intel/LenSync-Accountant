-- =====================================================================================================
-- LenSync — Accounting Management System
-- database/seed.sql : default settings, logins, categories and ~3 months of sample data.
--
-- Run AFTER schema.sql. Re-runnable: it empties every table first (ALL DATA IS REPLACED).
-- Sample dates are relative to the day you run it (CURDATE()), so the dashboard always has
-- recent data. What it builds:
--   * Billing / Inventory staging rows for the last ~92 days (stand-ins for the other systems).
--   * Everything older than 2 days already imported into revenue_transactions /
--     expense_transactions (as if Refresh had run); the last 2 days are left for Refresh to import.
--   * Imports and operating expenses older than 21 days, or from the last 3-6 days, are Approved
--     (so "This month" has approved totals even early in the month); the ones in between are Pending,
--     waiting for the administrator.
--   * One likely-duplicate payment and one likely-duplicate purchase, already flagged.
--   * One Rejected expense (entered by staff1 without a receipt), so the rejection reason can be seen.
--   * Monthly operating expenses (rent, utilities, salaries...) entered by hand.
--   * JE-000001 Posted (reclassification) and JE-000002 Draft (awaiting posting).
--   * Bill payments (Phase 7.5): every amount paid is a payment row; the Electric cooperative bill of last
--     month has a later partial payment, and the LED lights bill is paid off by a later payment.
--   * A camera bought 3 months ago, capitalised as a fixed asset, depreciation posted up to last month.
--   * Monthly accounting periods; the oldest one is Closed (read-only).
--
-- Logins:  admin / Admin@123  (Administrator, must change the password at first login)
--          staff1 / Staff@123, staff2 / Staff@123  (Staff)
--          staff3 / Staff@123  (Staff sign-up still Pending: can't log in until an administrator approves it)
-- =====================================================================================================

SET NAMES utf8mb4;
USE lensync_accounting_db;

-- -----------------------------------------------------------------------------------------------------
-- 0. Empty every table (TRUNCATE skips the no-delete triggers on purpose)
-- -----------------------------------------------------------------------------------------------------
SET FOREIGN_KEY_CHECKS = 0;
TRUNCATE TABLE document_sequences;
TRUNCATE TABLE notifications;
TRUNCATE TABLE audit_log;
TRUNCATE TABLE backup_history;
TRUNCATE TABLE report_history;
TRUNCATE TABLE expense_adjustments;
TRUNCATE TABLE depreciation_run_lines;
TRUNCATE TABLE depreciation_runs;
TRUNCATE TABLE fixed_assets;
TRUNCATE TABLE expense_payments;
TRUNCATE TABLE journal_entry_lines;
TRUNCATE TABLE journal_entries;
TRUNCATE TABLE expense_transactions;
TRUNCATE TABLE revenue_transactions;
TRUNCATE TABLE inventory_purchases;
TRUNCATE TABLE billing_payments;
TRUNCATE TABLE customers;
TRUNCATE TABLE suppliers;
TRUNCATE TABLE payment_methods;
TRUNCATE TABLE packages;
TRUNCATE TABLE services;
TRUNCATE TABLE expense_categories;
TRUNCATE TABLE revenue_categories;
TRUNCATE TABLE accounting_periods;
TRUNCATE TABLE studio_settings;
TRUNCATE TABLE ledger_accounts;
TRUNCATE TABLE password_resets;
TRUNCATE TABLE login_history;
TRUNCATE TABLE user_sessions;
TRUNCATE TABLE users;
SET FOREIGN_KEY_CHECKS = 1;

-- -----------------------------------------------------------------------------------------------------
-- 1. Users (passwords are BCrypt hashes; plain text is never stored)
--    admin / Admin@123   staff1 / Staff@123   staff2 / Staff@123
-- -----------------------------------------------------------------------------------------------------
INSERT INTO users (id, full_name, username, email, contact_no, password_hash, role, status,
                   must_change_password, password_changed_at, terms_accepted_at,
                   approved_by, approved_at, created_by, created_at) VALUES
(1, 'System Administrator', 'admin', 'admin@example.com', NULL,
    '$2a$11$OLSbHV/2pvqMODU3MeaxpOrqHk1pfJFGzUtO62kUOFQPUGfA6ofa.',
    'Administrator', 'Active', 1, NULL, NULL, NULL, NULL, NULL, NOW() - INTERVAL 100 DAY),
(2, 'Liza Ramirez', 'staff1', 'staff1@example.com', '09171230001',
    '$2a$11$xV4Hw/DN6GuDUOTbSjr/.u/YpkL9MOI0BaEdFsRtJXmLs/delizVu',
    'Staff', 'Active', 0, NOW() - INTERVAL 99 DAY, NOW() - INTERVAL 99 DAY, 1, NOW() - INTERVAL 99 DAY, 1, NOW() - INTERVAL 99 DAY),
(3, 'Paolo Agustin', 'staff2', 'staff2@example.com', '09171230002',
    '$2a$11$xV4Hw/DN6GuDUOTbSjr/.u/YpkL9MOI0BaEdFsRtJXmLs/delizVu',
    'Staff', 'Active', 0, NOW() - INTERVAL 99 DAY, NOW() - INTERVAL 99 DAY, 1, NOW() - INTERVAL 99 DAY, 1, NOW() - INTERVAL 99 DAY);

SET @admin  = 1;
SET @staff1 = 2;
SET @staff2 = 3;

-- -----------------------------------------------------------------------------------------------------
-- 2. Studio settings: placeholder details the admin replaces in Settings > General.
-- -----------------------------------------------------------------------------------------------------
INSERT INTO studio_settings (id, studio_name, business_description, address, contact_no, email,
                             currency_code, currency_symbol, date_format, time_format,
                             accounting_method, fiscal_year_start_month, fiscal_year_start_day,
                             default_credit_terms_days, setup_completed, updated_by)
VALUES (1, 'My Photo Studio', 'Photography studio', 'Aparri, Cagayan', NULL, NULL,
        'PHP', '₱', 'MM/dd/yyyy', '12h', 'Cash', 1, 1, 30, 0, @admin);

-- -----------------------------------------------------------------------------------------------------
-- 3. Chart of accounts
-- -----------------------------------------------------------------------------------------------------
INSERT INTO ledger_accounts (code, name, account_type, description, is_system, sort_order) VALUES
('1000', 'Cash on Hand',                  'Asset',             'Cash kept in the studio',                     1, 10),
('1010', 'Cash in Bank',                  'Asset',             'Bank account balance',                        1, 20),
('1020', 'E-Wallet',                      'Asset',             'GCash / Maya balances',                       1, 30),
('1100', 'Accounts Receivable',           'Asset',             'Unpaid customer balances',                    1, 40),
('1500', 'Equipment (Fixed Assets)',      'Asset',             'Capitalised cameras, lenses and lighting, at cost', 1, 45),
('1510', 'Accumulated Depreciation',      'Asset',             'Depreciation posted on fixed assets so far (contra-asset, credit balance)', 1, 46),
('2000', 'Accounts Payable',              'Liability',         'Unpaid supplier bills and other payables',    1, 50),
('3000', 'Owner''s Capital',              'Equity',            'Owner investment',                            1, 60),
('3100', 'Owner''s Drawings',             'Equity',            'Owner withdrawals',                           1, 70),
('4000', 'Photography Services Revenue',  'Revenue',           'Shoots and coverage billed per service',      1, 100),
('4010', 'Photo Package Revenue',         'Revenue',           'Bundled photography packages',                1, 110),
('4020', 'Prints and Photo Products',     'Revenue',           'ID photos, printing, frames',                 1, 120),
('4090', 'Other Income',                  'Revenue',           'Income not classified above',                 1, 190),
('5000', 'Photography Supplies',          'Cost of Services',  'Photo paper, ink, printing materials, frames',1, 200),
('6000', 'Rent',                          'Operating Expense', 'Studio rental',                               1, 300),
('6010', 'Electricity',                   'Operating Expense', 'Electric bill',                               1, 310),
('6020', 'Water',                         'Operating Expense', 'Water bill',                                  1, 320),
('6030', 'Internet',                      'Operating Expense', 'Internet subscription',                       1, 330),
('6040', 'Salaries',                      'Operating Expense', 'Employee compensation',                       1, 340),
('6050', 'Transportation',                'Operating Expense', 'Delivery and travel',                         1, 350),
('6060', 'Equipment Maintenance',         'Operating Expense', 'Camera repair and equipment servicing',       1, 360),
('6070', 'Marketing and Advertising',     'Operating Expense', 'Ads and promotional materials',               1, 370),
('6080', 'Office Supplies',               'Operating Expense', 'Paper, pens, folders',                        1, 380),
('6090', 'Equipment',                     'Operating Expense', 'Cameras, lenses, tripods, lighting below the capitalisation threshold (expensed when bought)', 1, 390),
('6095', 'Depreciation Expense',          'Operating Expense', 'Monthly straight-line depreciation of fixed assets', 1, 395),
('6990', 'Other Operating Expenses',      'Operating Expense', 'Miscellaneous business expenses',             1, 490);

-- -----------------------------------------------------------------------------------------------------
-- 4. Revenue and expense categories (from SPEC.md), each tied to its account
-- -----------------------------------------------------------------------------------------------------
INSERT INTO revenue_categories (name, description, account_id, sort_order)
SELECT v.name, v.description, a.id, v.sort_order
FROM (SELECT 'Photography Services' AS name, 'Income from photography services' AS description, '4000' AS code, 1 AS sort_order
      UNION ALL SELECT 'Photo Packages',          'Income from photography packages',      '4010', 2
      UNION ALL SELECT 'Prints and Photo Products','ID photos, prints and frames',          '4020', 3
      UNION ALL SELECT 'Other Income',            'Income not classified elsewhere',       '4090', 9) v
JOIN ledger_accounts a ON a.code = v.code;

-- SPEC lists two category sets; where they overlap the updated names are used:
-- Utilities -> Electricity / Water / Internet, Maintenance -> Equipment Maintenance,
-- Marketing -> Marketing and Advertising, Other Expenses -> Other Operating Expenses.
INSERT INTO expense_categories (name, description, applies_to, account_id, sort_order)
SELECT v.name, v.description, v.applies_to, a.id, v.sort_order
FROM (SELECT 'Equipment' AS name, 'Cameras, lenses, tripods, lighting equipment' AS description, 'Inventory' AS applies_to, '6090' AS code, 1 AS sort_order
      UNION ALL SELECT 'Photography Supplies',      'Photo paper, ink, printing materials',      'Inventory', '5000', 2
      UNION ALL SELECT 'Office Supplies',           'Paper, pens, folders',                      'Both',      '6080', 3
      UNION ALL SELECT 'Rent',                      'Studio rental payments',                    'Operating', '6000', 4
      UNION ALL SELECT 'Electricity',               'Electric bill',                             'Operating', '6010', 5
      UNION ALL SELECT 'Water',                     'Water bill',                                'Operating', '6020', 6
      UNION ALL SELECT 'Internet',                  'Internet subscription',                     'Operating', '6030', 7
      UNION ALL SELECT 'Salaries',                  'Employee compensation',                     'Operating', '6040', 8
      UNION ALL SELECT 'Transportation',            'Delivery and travel expenses',              'Operating', '6050', 9
      UNION ALL SELECT 'Equipment Maintenance',     'Camera repair and equipment servicing',     'Operating', '6060', 10
      UNION ALL SELECT 'Marketing and Advertising', 'Advertisements and promotional materials',  'Operating', '6070', 11
      UNION ALL SELECT 'Other Operating Expenses',  'Miscellaneous business expenditures',       'Both',      '6990', 12) v
JOIN ledger_accounts a ON a.code = v.code;

-- Equipment at or above studio_settings.capitalisation_threshold (default ₱10,000) can be capitalised.
UPDATE expense_categories SET can_capitalise = 1 WHERE name = 'Equipment';

-- -----------------------------------------------------------------------------------------------------
-- 5. Services and packages (defaults; the studio edits them in Settings)
-- -----------------------------------------------------------------------------------------------------
INSERT INTO services (name, description, base_price, revenue_category_id, sort_order)
SELECT v.name, v.description, v.base_price, c.id, v.sort_order
FROM (SELECT 'Wedding Photography' AS name, 'Ceremony and reception coverage' AS description, 25000.00 AS base_price, 'Photography Services' AS cat, 1 AS sort_order
      UNION ALL SELECT 'Prenup Photoshoot',           'Pre-wedding outdoor or studio shoot', 8000.00,  'Photography Services', 2
      UNION ALL SELECT 'Debut Photography',           '18th birthday coverage',              12000.00, 'Photography Services', 3
      UNION ALL SELECT 'Birthday and Event Coverage', 'Parties and events',                  6000.00,  'Photography Services', 4
      UNION ALL SELECT 'Christening Photography',     'Baptism coverage',                    5000.00,  'Photography Services', 5
      UNION ALL SELECT 'Graduation Photoshoot',       'Toga and creative graduation shots',  1500.00,  'Photography Services', 6
      UNION ALL SELECT 'Family Portrait',             'Studio family session',               2500.00,  'Photography Services', 7
      UNION ALL SELECT 'Portrait Photography',        'Individual studio portrait',          1500.00,  'Photography Services', 8
      UNION ALL SELECT 'Product Photography',         'Product shots for small businesses',  3500.00,  'Photography Services', 9
      UNION ALL SELECT 'ID and Passport Photos',      'ID, passport and visa photos',        150.00,   'Prints and Photo Products', 10
      UNION ALL SELECT 'Photo Printing and Framing',  'Prints, enlargements and frames',     350.00,   'Prints and Photo Products', 11) v
JOIN revenue_categories c ON c.name = v.cat;

INSERT INTO packages (name, service_id, inclusions, price, revenue_category_id, sort_order)
SELECT v.name, s.id, v.inclusions, v.price, c.id, v.sort_order
FROM (SELECT 'Wedding Basic Package' AS name, 'Wedding Photography' AS service, '1 photographer, 6 hours, 300 edited photos, online gallery' AS inclusions, 18000.00 AS price, 1 AS sort_order
      UNION ALL SELECT 'Wedding Premium Package', 'Wedding Photography',     '2 photographers, full day, prenup shoot, 20-page album', 35000.00, 2
      UNION ALL SELECT 'Debut Package',           'Debut Photography',       'Pre-debut shoot, event coverage, 18 prints',              15000.00, 3
      UNION ALL SELECT 'Christening Package',     'Christening Photography', 'Church and reception coverage, 100 edited photos',        7000.00,  4
      UNION ALL SELECT 'Graduation Package',      'Graduation Photoshoot',   'Toga and creative shots, 2 framed 8x10 prints',           2500.00,  5
      UNION ALL SELECT 'Family Portrait Package', 'Family Portrait',         'Studio session, 1 framed 11x14 print, 10 soft copies',    3500.00,  6) v
JOIN services s ON s.name = v.service
JOIN revenue_categories c ON c.name = 'Photo Packages';

-- -----------------------------------------------------------------------------------------------------
-- 6. Payment methods, suppliers
-- -----------------------------------------------------------------------------------------------------
INSERT INTO payment_methods (name, account_id, requires_reference, sort_order)
SELECT v.name, a.id, v.requires_reference, v.sort_order
FROM (SELECT 'Cash' AS name, '1000' AS code, 0 AS requires_reference, 1 AS sort_order
      UNION ALL SELECT 'GCash',         '1020', 1, 2
      UNION ALL SELECT 'Maya',          '1020', 1, 3
      UNION ALL SELECT 'Bank Transfer', '1010', 1, 4
      UNION ALL SELECT 'Check',         '1010', 1, 5) v
JOIN ledger_accounts a ON a.code = v.code;

INSERT INTO suppliers (name, contact_person, contact_no, address) VALUES
('Aparri Photo Supply',             'Store counter', '09171110001', 'Aparri, Cagayan'),
('North Luzon Camera Center',       'Sales desk',    '09171110002', 'Tuguegarao City, Cagayan'),
('Valley Office Supplies',          'Store counter', '09171110003', 'Aparri, Cagayan'),
('Cagayan Paper and Print Trading', 'Sales desk',    '09171110004', 'Tuguegarao City, Cagayan'),
('Lensworks Equipment Trading',     'Sales desk',    '09171110005', 'Santiago City, Isabela'),
('Northpoint Electronics',          'Store counter', '09171110006', 'Aparri, Cagayan');

-- -----------------------------------------------------------------------------------------------------
-- 7. STAGING: what the Billing System has recorded (last ~92 days)
-- -----------------------------------------------------------------------------------------------------
INSERT INTO billing_payments (source_ref, invoice_no, invoice_date, customer_name, customer_contact, customer_email,
    service_name, package_name, invoice_total, amount_paid, balance_after, payment_date, payment_method, reference_no,
    payment_status, recorded_at) VALUES
('BP-10001', 'INV-02001', CURDATE() - INTERVAL 91 DAY, 'Harold Rapanut', '09838087745', 'harold.rapanut@example.com', 'ID and Passport Photos', '', 150.00, 150.00, 0.00, CURDATE() - INTERVAL 91 DAY, 'GCash', '1025972325048', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 91 DAY, '12:56:00')),
('BP-10002', 'INV-02003', CURDATE() - INTERVAL 90 DAY, 'Ryan Taguinod', '09899951148', 'ryan.taguinod@example.com', 'ID and Passport Photos', '', 150.00, 150.00, 0.00, CURDATE() - INTERVAL 90 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 90 DAY, '13:47:00')),
('BP-10003', 'INV-02002', CURDATE() - INTERVAL 90 DAY, 'Francis Mallillin', '09389652825', '', 'ID and Passport Photos', '', 200.00, 200.00, 0.00, CURDATE() - INTERVAL 90 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 90 DAY, '15:15:00')),
('BP-10004', 'INV-02004', CURDATE() - INTERVAL 88 DAY, 'Harold Rapanut', '09838087745', 'harold.rapanut@example.com', 'ID and Passport Photos', '', 250.00, 250.00, 0.00, CURDATE() - INTERVAL 88 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 88 DAY, '16:21:00')),
('BP-10005', 'INV-02006', CURDATE() - INTERVAL 87 DAY, 'Ryan Taguinod', '09899951148', 'ryan.taguinod@example.com', 'Wedding Photography', 'Wedding Basic Package', 18000.00, 7000.00, 11000.00, CURDATE() - INTERVAL 87 DAY, 'Cash', '', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 87 DAY, '11:34:00')),
('BP-10006', 'INV-02005', CURDATE() - INTERVAL 87 DAY, 'Jerome Pascual', '09341442899', '', 'Photo Printing and Framing', '', 650.00, 650.00, 0.00, CURDATE() - INTERVAL 87 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 87 DAY, '12:15:00')),
('BP-10007', 'INV-02007', CURDATE() - INTERVAL 84 DAY, 'Kristine Bautista', '09850038326', '', 'Portrait Photography', '', 1500.00, 1500.00, 0.00, CURDATE() - INTERVAL 84 DAY, 'GCash', '1092650294452', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 84 DAY, '10:08:00')),
('BP-10008', 'INV-02008', CURDATE() - INTERVAL 84 DAY, 'Irene Mangabat', '09724338836', 'irene.mangabat@example.com', 'Photo Printing and Framing', '', 1200.00, 1200.00, 0.00, CURDATE() - INTERVAL 84 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 84 DAY, '11:04:00')),
('BP-10009', 'INV-02009', CURDATE() - INTERVAL 83 DAY, 'Jasmine Aquino', '09014021890', 'jasmine.aquino@example.com', 'ID and Passport Photos', '', 200.00, 200.00, 0.00, CURDATE() - INTERVAL 83 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 83 DAY, '15:01:00')),
('BP-10010', 'INV-02010', CURDATE() - INTERVAL 82 DAY, 'Ronald Esteban', '09238126549', 'ronald.esteban@example.com', 'Graduation Photoshoot', 'Graduation Package', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 82 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 82 DAY, '11:47:00')),
('BP-10011', 'INV-02011', CURDATE() - INTERVAL 81 DAY, 'Patricia Flores', '09782419561', '', 'ID and Passport Photos', '', 250.00, 250.00, 0.00, CURDATE() - INTERVAL 81 DAY, 'GCash', '1019249785060', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 81 DAY, '15:10:00')),
('BP-10012', 'INV-02012', CURDATE() - INTERVAL 80 DAY, 'Ana Reyes', '09488303312', '', 'Birthday and Event Coverage', '', 6000.00, 2500.00, 3500.00, CURDATE() - INTERVAL 80 DAY, 'GCash', '1009219629348', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 80 DAY, '10:55:00')),
('BP-10013', 'INV-02013', CURDATE() - INTERVAL 79 DAY, 'Ana Reyes', '09488303312', '', 'Christening Photography', 'Christening Package', 7000.00, 3000.00, 4000.00, CURDATE() - INTERVAL 79 DAY, 'Maya', '334999385008', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 79 DAY, '15:37:00')),
('BP-10014', 'INV-02006', CURDATE() - INTERVAL 87 DAY, 'Ryan Taguinod', '09899951148', 'ryan.taguinod@example.com', 'Wedding Photography', 'Wedding Basic Package', 18000.00, 11000.00, 0.00, CURDATE() - INTERVAL 79 DAY, 'Bank Transfer', 'BT9097051375', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 79 DAY, '15:43:00')),
('BP-10015', 'INV-02014', CURDATE() - INTERVAL 79 DAY, 'Dennis Cabalza', '09138194911', '', 'ID and Passport Photos', '', 300.00, 300.00, 0.00, CURDATE() - INTERVAL 79 DAY, 'Maya', '177682969173', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 79 DAY, '16:25:00')),
('BP-10016', 'INV-02015', CURDATE() - INTERVAL 78 DAY, 'Patricia Flores', '09782419561', '', 'Family Portrait', '', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 78 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 78 DAY, '11:18:00')),
('BP-10017', 'INV-02016', CURDATE() - INTERVAL 77 DAY, 'Bea Navarro', '09914925555', 'bea.navarro@example.com', 'Birthday and Event Coverage', '', 6000.00, 2500.00, 3500.00, CURDATE() - INTERVAL 77 DAY, 'Maya', '045162701069', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 77 DAY, '12:19:00')),
('BP-10018', 'INV-02017', CURDATE() - INTERVAL 76 DAY, 'Jerome Pascual', '09341442899', '', 'ID and Passport Photos', '', 300.00, 300.00, 0.00, CURDATE() - INTERVAL 76 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 76 DAY, '10:57:00')),
('BP-10019', 'INV-02018', CURDATE() - INTERVAL 76 DAY, 'Jasmine Aquino', '09014021890', 'jasmine.aquino@example.com', 'Wedding Photography', 'Wedding Premium Package', 35000.00, 10000.00, 25000.00, CURDATE() - INTERVAL 76 DAY, 'Cash', '', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 76 DAY, '18:18:00')),
('BP-10020', 'INV-02019', CURDATE() - INTERVAL 75 DAY, 'Edwin Talosig', '09482429006', 'edwin.talosig@example.com', 'Wedding Photography', 'Wedding Basic Package', 18000.00, 7000.00, 11000.00, CURDATE() - INTERVAL 75 DAY, 'Maya', '778753004482', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 75 DAY, '18:20:00')),
('BP-10021', 'INV-02013', CURDATE() - INTERVAL 79 DAY, 'Ana Reyes', '09488303312', '', 'Christening Photography', 'Christening Package', 7000.00, 4000.00, 0.00, CURDATE() - INTERVAL 73 DAY, 'GCash', '1042394639373', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 73 DAY, '09:39:00')),
('BP-10022', 'INV-02021', CURDATE() - INTERVAL 72 DAY, 'Paul Andres', '09017521897', '', 'ID and Passport Photos', '', 200.00, 200.00, 0.00, CURDATE() - INTERVAL 72 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 72 DAY, '13:41:00')),
('BP-10023', 'INV-02020', CURDATE() - INTERVAL 72 DAY, 'Diane Lorenzo', '09481960879', 'diane.lorenzo@example.com', 'Photo Printing and Framing', '', 650.00, 650.00, 0.00, CURDATE() - INTERVAL 72 DAY, 'Maya', '590050568290', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 72 DAY, '15:13:00')),
('BP-10024', 'INV-02022', CURDATE() - INTERVAL 71 DAY, 'Joyce Baquiran', '09558612952', '', 'Portrait Photography', '', 1500.00, 1500.00, 0.00, CURDATE() - INTERVAL 71 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 71 DAY, '09:58:00')),
('BP-10025', 'INV-02023', CURDATE() - INTERVAL 71 DAY, 'Mark Anthony Garcia', '09148051573', 'mark.anthony.garcia@example.com', 'Photo Printing and Framing', '', 650.00, 650.00, 0.00, CURDATE() - INTERVAL 71 DAY, 'GCash', '1026544125155', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 71 DAY, '11:21:00')),
('BP-10026', 'INV-02024', CURDATE() - INTERVAL 70 DAY, 'Carlo Ramos', '09956360625', '', 'Product Photography', '', 3500.00, 3500.00, 0.00, CURDATE() - INTERVAL 70 DAY, 'GCash', '1025448471148', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 70 DAY, '11:54:00')),
('BP-10027', 'INV-02012', CURDATE() - INTERVAL 80 DAY, 'Ana Reyes', '09488303312', '', 'Birthday and Event Coverage', '', 6000.00, 3500.00, 0.00, CURDATE() - INTERVAL 70 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 70 DAY, '13:53:00')),
('BP-10028', 'INV-02025', CURDATE() - INTERVAL 70 DAY, 'Kimberly Valdez', '09981729603', 'kimberly.valdez@example.com', 'Wedding Photography', 'Wedding Basic Package', 18000.00, 7000.00, 11000.00, CURDATE() - INTERVAL 70 DAY, 'GCash', '1063264649118', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 70 DAY, '17:37:00')),
('BP-10029', 'INV-02026', CURDATE() - INTERVAL 69 DAY, 'Vincent Soriano', '09677165422', 'vincent.soriano@example.com', 'Birthday and Event Coverage', '', 6000.00, 2500.00, 3500.00, CURDATE() - INTERVAL 69 DAY, 'Cash', '', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 69 DAY, '16:35:00')),
('BP-10030', 'INV-02028', CURDATE() - INTERVAL 68 DAY, 'Mylene Cortez', '09099889757', '', 'Photo Printing and Framing', '', 900.00, 900.00, 0.00, CURDATE() - INTERVAL 68 DAY, 'GCash', '1074647488520', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 68 DAY, '09:47:00')),
('BP-10031', 'INV-02029', CURDATE() - INTERVAL 68 DAY, 'Ramon Villanueva', '09018189770', 'ramon.villanueva@example.com', 'Prenup Photoshoot', '', 8000.00, 3000.00, 5000.00, CURDATE() - INTERVAL 68 DAY, 'Bank Transfer', 'BT5890774642', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 68 DAY, '12:03:00')),
('BP-10032', 'INV-02027', CURDATE() - INTERVAL 68 DAY, 'Mark Anthony Garcia', '09148051573', 'mark.anthony.garcia@example.com', 'Photo Printing and Framing', '', 900.00, 900.00, 0.00, CURDATE() - INTERVAL 68 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 68 DAY, '13:31:00')),
('BP-10033', 'INV-02019', CURDATE() - INTERVAL 75 DAY, 'Edwin Talosig', '09482429006', 'edwin.talosig@example.com', 'Wedding Photography', 'Wedding Basic Package', 18000.00, 11000.00, 0.00, CURDATE() - INTERVAL 67 DAY, 'GCash', '1025123202631', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 67 DAY, '14:48:00')),
('BP-10034', 'INV-02030', CURDATE() - INTERVAL 66 DAY, 'Nicole Saquing', '09180473426', 'nicole.saquing@example.com', 'ID and Passport Photos', '', 200.00, 200.00, 0.00, CURDATE() - INTERVAL 66 DAY, 'Maya', '329476100004', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 66 DAY, '10:39:00')),
('BP-10035', 'INV-02031', CURDATE() - INTERVAL 66 DAY, 'Rogelio Castillo', '09477191385', '', 'Graduation Photoshoot', 'Graduation Package', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 66 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 66 DAY, '12:54:00')),
('BP-10036', 'INV-02018', CURDATE() - INTERVAL 76 DAY, 'Jasmine Aquino', '09014021890', 'jasmine.aquino@example.com', 'Wedding Photography', 'Wedding Premium Package', 35000.00, 10000.00, 15000.00, CURDATE() - INTERVAL 66 DAY, 'GCash', '1028306478973', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 66 DAY, '15:57:00')),
('BP-10037', 'INV-02032', CURDATE() - INTERVAL 65 DAY, 'Edwin Talosig', '09482429006', 'edwin.talosig@example.com', 'Wedding Photography', 'Wedding Basic Package', 18000.00, 7000.00, 11000.00, CURDATE() - INTERVAL 65 DAY, 'Maya', '633045635739', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 65 DAY, '11:53:00')),
('BP-10038', 'INV-02033', CURDATE() - INTERVAL 64 DAY, 'Jerome Pascual', '09341442899', '', 'Christening Photography', 'Christening Package', 7000.00, 3000.00, 4000.00, CURDATE() - INTERVAL 64 DAY, 'Cash', '', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 64 DAY, '16:31:00')),
('BP-10039', 'INV-02034', CURDATE() - INTERVAL 63 DAY, 'Joyce Baquiran', '09558612952', '', 'Birthday and Event Coverage', '', 6000.00, 2500.00, 3500.00, CURDATE() - INTERVAL 63 DAY, 'GCash', '1056859365711', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 63 DAY, '16:02:00')),
('BP-10040', 'INV-02035', CURDATE() - INTERVAL 62 DAY, 'Bea Navarro', '09914925555', 'bea.navarro@example.com', 'Portrait Photography', '', 1500.00, 1500.00, 0.00, CURDATE() - INTERVAL 62 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 62 DAY, '10:39:00')),
('BP-10041', 'INV-02026', CURDATE() - INTERVAL 69 DAY, 'Vincent Soriano', '09677165422', 'vincent.soriano@example.com', 'Birthday and Event Coverage', '', 6000.00, 3500.00, 0.00, CURDATE() - INTERVAL 61 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 61 DAY, '11:31:00')),
('BP-10042', 'INV-02036', CURDATE() - INTERVAL 61 DAY, 'Ramon Villanueva', '09018189770', 'ramon.villanueva@example.com', 'ID and Passport Photos', '', 300.00, 300.00, 0.00, CURDATE() - INTERVAL 61 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 61 DAY, '13:10:00')),
('BP-10043', 'INV-02037', CURDATE() - INTERVAL 60 DAY, 'Mark Anthony Garcia', '09148051573', 'mark.anthony.garcia@example.com', 'ID and Passport Photos', '', 300.00, 300.00, 0.00, CURDATE() - INTERVAL 60 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 60 DAY, '12:24:00')),
('BP-10044', 'INV-02018', CURDATE() - INTERVAL 76 DAY, 'Jasmine Aquino', '09014021890', 'jasmine.aquino@example.com', 'Wedding Photography', 'Wedding Premium Package', 35000.00, 15000.00, 0.00, CURDATE() - INTERVAL 59 DAY, 'Maya', '769060302089', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 59 DAY, '10:58:00')),
('BP-10045', 'INV-02016', CURDATE() - INTERVAL 77 DAY, 'Bea Navarro', '09914925555', 'bea.navarro@example.com', 'Birthday and Event Coverage', '', 6000.00, 3500.00, 0.00, CURDATE() - INTERVAL 59 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 59 DAY, '11:24:00')),
('BP-10046', 'INV-02038', CURDATE() - INTERVAL 59 DAY, 'Mylene Cortez', '09099889757', '', 'Portrait Photography', '', 1500.00, 1500.00, 0.00, CURDATE() - INTERVAL 59 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 59 DAY, '17:38:00')),
('BP-10047', 'INV-02039', CURDATE() - INTERVAL 58 DAY, 'Camille Siddayao', '09617874764', '', 'Photo Printing and Framing', '', 480.00, 480.00, 0.00, CURDATE() - INTERVAL 58 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 58 DAY, '09:28:00')),
('BP-10048', 'INV-02040', CURDATE() - INTERVAL 58 DAY, 'Ryan Taguinod', '09899951148', 'ryan.taguinod@example.com', 'Birthday and Event Coverage', '', 7500.00, 3000.00, 4500.00, CURDATE() - INTERVAL 58 DAY, 'GCash', '1002231337310', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 58 DAY, '11:15:00')),
('BP-10049', 'INV-02041', CURDATE() - INTERVAL 58 DAY, 'Vincent Soriano', '09677165422', 'vincent.soriano@example.com', 'Photo Printing and Framing', '', 650.00, 650.00, 0.00, CURDATE() - INTERVAL 58 DAY, 'GCash', '1005331259811', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 58 DAY, '15:49:00')),
('BP-10050', 'INV-02042', CURDATE() - INTERVAL 57 DAY, 'Mark Anthony Garcia', '09148051573', 'mark.anthony.garcia@example.com', 'Prenup Photoshoot', '', 8000.00, 3000.00, 5000.00, CURDATE() - INTERVAL 57 DAY, 'Maya', '129095886212', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 57 DAY, '09:25:00')),
('BP-10051', 'INV-02025', CURDATE() - INTERVAL 70 DAY, 'Kimberly Valdez', '09981729603', 'kimberly.valdez@example.com', 'Wedding Photography', 'Wedding Basic Package', 18000.00, 11000.00, 0.00, CURDATE() - INTERVAL 57 DAY, 'Bank Transfer', 'BT4549503317', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 57 DAY, '11:59:00')),
('BP-10052', 'INV-02029', CURDATE() - INTERVAL 68 DAY, 'Ramon Villanueva', '09018189770', 'ramon.villanueva@example.com', 'Prenup Photoshoot', '', 8000.00, 5000.00, 0.00, CURDATE() - INTERVAL 57 DAY, 'GCash', '1006595709569', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 57 DAY, '12:02:00')),
('BP-10053', 'INV-02043', CURDATE() - INTERVAL 56 DAY, 'Nicole Saquing', '09180473426', 'nicole.saquing@example.com', 'Graduation Photoshoot', 'Graduation Package', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 56 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 56 DAY, '17:23:00')),
('BP-10054', 'INV-02044', CURDATE() - INTERVAL 55 DAY, 'Harold Rapanut', '09838087745', 'harold.rapanut@example.com', 'Photo Printing and Framing', '', 480.00, 480.00, 0.00, CURDATE() - INTERVAL 55 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 55 DAY, '11:55:00')),
('BP-10055', 'INV-02045', CURDATE() - INTERVAL 55 DAY, 'Ramon Villanueva', '09018189770', 'ramon.villanueva@example.com', 'Birthday and Event Coverage', '', 6000.00, 2500.00, 3500.00, CURDATE() - INTERVAL 55 DAY, 'Cash', '', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 55 DAY, '12:38:00')),
('BP-10056', 'INV-02046', CURDATE() - INTERVAL 54 DAY, 'Bea Navarro', '09914925555', 'bea.navarro@example.com', 'Portrait Photography', '', 1500.00, 1500.00, 0.00, CURDATE() - INTERVAL 54 DAY, 'Maya', '993179385907', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 54 DAY, '10:02:00')),
('BP-10057', 'INV-02040', CURDATE() - INTERVAL 58 DAY, 'Ryan Taguinod', '09899951148', 'ryan.taguinod@example.com', 'Birthday and Event Coverage', '', 7500.00, 4500.00, 0.00, CURDATE() - INTERVAL 53 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 53 DAY, '10:25:00')),
('BP-10058', 'INV-02047', CURDATE() - INTERVAL 53 DAY, 'Angelica Torres', '09289757149', 'angelica.torres@example.com', 'Family Portrait', '', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 53 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 53 DAY, '12:32:00')),
('BP-10059', 'INV-02048', CURDATE() - INTERVAL 53 DAY, 'Noel Agbayani', '09348287404', '', 'Graduation Photoshoot', 'Graduation Package', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 53 DAY, 'GCash', '1093618272872', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 53 DAY, '13:07:00')),
('BP-10060', 'INV-02050', CURDATE() - INTERVAL 51 DAY, 'Dennis Cabalza', '09138194911', '', 'ID and Passport Photos', '', 250.00, 250.00, 0.00, CURDATE() - INTERVAL 51 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 51 DAY, '13:09:00')),
('BP-10061', 'INV-02049', CURDATE() - INTERVAL 51 DAY, 'Christian Baggay', '09461384679', 'christian.baggay@example.com', 'Portrait Photography', '', 1500.00, 1500.00, 0.00, CURDATE() - INTERVAL 51 DAY, 'GCash', '1069486518690', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 51 DAY, '17:57:00')),
('BP-10062', 'INV-02033', CURDATE() - INTERVAL 64 DAY, 'Jerome Pascual', '09341442899', '', 'Christening Photography', 'Christening Package', 7000.00, 4000.00, 0.00, CURDATE() - INTERVAL 50 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 50 DAY, '12:58:00')),
('BP-10063', 'INV-02052', CURDATE() - INTERVAL 50 DAY, 'Vincent Soriano', '09677165422', 'vincent.soriano@example.com', 'Christening Photography', 'Christening Package', 7000.00, 3000.00, 4000.00, CURDATE() - INTERVAL 50 DAY, 'Cash', '', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 50 DAY, '15:37:00')),
('BP-10064', 'INV-02051', CURDATE() - INTERVAL 50 DAY, 'Francis Mallillin', '09389652825', '', 'ID and Passport Photos', '', 250.00, 250.00, 0.00, CURDATE() - INTERVAL 50 DAY, 'GCash', '1086208233141', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 50 DAY, '16:41:00')),
('BP-10065', 'INV-02053', CURDATE() - INTERVAL 49 DAY, 'Harold Rapanut', '09838087745', 'harold.rapanut@example.com', 'Photo Printing and Framing', '', 650.00, 650.00, 0.00, CURDATE() - INTERVAL 49 DAY, 'GCash', '1079368319076', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 49 DAY, '14:42:00')),
('BP-10066', 'INV-02054', CURDATE() - INTERVAL 49 DAY, 'Nicole Saquing', '09180473426', 'nicole.saquing@example.com', 'Birthday and Event Coverage', '', 6000.00, 2500.00, 3500.00, CURDATE() - INTERVAL 49 DAY, 'Cash', '', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 49 DAY, '16:49:00')),
('BP-10067', 'INV-02055', CURDATE() - INTERVAL 48 DAY, 'Noel Agbayani', '09348287404', '', 'ID and Passport Photos', '', 200.00, 200.00, 0.00, CURDATE() - INTERVAL 48 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 48 DAY, '13:31:00')),
('BP-10068', 'INV-02032', CURDATE() - INTERVAL 65 DAY, 'Edwin Talosig', '09482429006', 'edwin.talosig@example.com', 'Wedding Photography', 'Wedding Basic Package', 18000.00, 11000.00, 0.00, CURDATE() - INTERVAL 47 DAY, 'Bank Transfer', 'BT8847080540', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 47 DAY, '11:11:00')),
('BP-10069', 'INV-02056', CURDATE() - INTERVAL 47 DAY, 'Edwin Talosig', '09482429006', 'edwin.talosig@example.com', 'Prenup Photoshoot', '', 8000.00, 3000.00, 5000.00, CURDATE() - INTERVAL 47 DAY, 'Cash', '', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 47 DAY, '13:08:00')),
('BP-10070', 'INV-02045', CURDATE() - INTERVAL 55 DAY, 'Ramon Villanueva', '09018189770', 'ramon.villanueva@example.com', 'Birthday and Event Coverage', '', 6000.00, 3500.00, 0.00, CURDATE() - INTERVAL 47 DAY, 'GCash', '1071045494773', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 47 DAY, '16:39:00')),
('BP-10071', 'INV-02057', CURDATE() - INTERVAL 46 DAY, 'Gilbert Tumaneng', '09549500710', '', 'Photo Printing and Framing', '', 900.00, 900.00, 0.00, CURDATE() - INTERVAL 46 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 46 DAY, '10:36:00')),
('BP-10072', 'INV-02060', CURDATE() - INTERVAL 45 DAY, 'Jasmine Aquino', '09014021890', 'jasmine.aquino@example.com', 'Portrait Photography', '', 1500.00, 1500.00, 0.00, CURDATE() - INTERVAL 45 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 45 DAY, '09:26:00')),
('BP-10073', 'INV-02059', CURDATE() - INTERVAL 45 DAY, 'Jose Mendoza', '09569614203', 'jose.mendoza@example.com', 'Photo Printing and Framing', '', 1200.00, 1200.00, 0.00, CURDATE() - INTERVAL 45 DAY, 'GCash', '1089599778727', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 45 DAY, '10:07:00')),
('BP-10074', 'INV-02058', CURDATE() - INTERVAL 45 DAY, 'Harold Rapanut', '09838087745', 'harold.rapanut@example.com', 'Graduation Photoshoot', 'Graduation Package', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 45 DAY, 'GCash', '1084789330540', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 45 DAY, '11:21:00')),
('BP-10075', 'INV-02052', CURDATE() - INTERVAL 50 DAY, 'Vincent Soriano', '09677165422', 'vincent.soriano@example.com', 'Christening Photography', 'Christening Package', 7000.00, 2000.00, 2000.00, CURDATE() - INTERVAL 45 DAY, 'Cash', '', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 45 DAY, '14:29:00')),
('BP-10076', 'INV-02061', CURDATE() - INTERVAL 44 DAY, 'Shiela Domingo', '09517351854', 'shiela.domingo@example.com', 'Product Photography', '', 4500.00, 4500.00, 0.00, CURDATE() - INTERVAL 44 DAY, 'Maya', '300086605524', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 44 DAY, '10:06:00')),
('BP-10077', 'INV-02062', CURDATE() - INTERVAL 44 DAY, 'Shiela Domingo', '09517351854', 'shiela.domingo@example.com', 'Family Portrait', '', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 44 DAY, 'GCash', '1017816626255', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 44 DAY, '10:55:00')),
('BP-10078', 'INV-02034', CURDATE() - INTERVAL 63 DAY, 'Joyce Baquiran', '09558612952', '', 'Birthday and Event Coverage', '', 6000.00, 3500.00, 0.00, CURDATE() - INTERVAL 43 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 43 DAY, '16:31:00')),
('BP-10079', 'INV-02063', CURDATE() - INTERVAL 43 DAY, 'Joyce Baquiran', '09558612952', '', 'Portrait Photography', '', 1500.00, 1500.00, 0.00, CURDATE() - INTERVAL 43 DAY, 'GCash', '1055998026628', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 43 DAY, '17:45:00')),
('BP-10080', 'INV-02064', CURDATE() - INTERVAL 41 DAY, 'Ana Reyes', '09488303312', '', 'ID and Passport Photos', '', 150.00, 150.00, 0.00, CURDATE() - INTERVAL 41 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 41 DAY, '14:49:00')),
('BP-10081', 'INV-02065', CURDATE() - INTERVAL 39 DAY, 'Rachelle Tumaliuan', '09690015607', 'rachelle.tumaliuan@example.com', 'Birthday and Event Coverage', '', 7500.00, 3000.00, 4500.00, CURDATE() - INTERVAL 39 DAY, 'GCash', '1050080176298', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 39 DAY, '09:27:00')),
('BP-10082', 'INV-02066', CURDATE() - INTERVAL 39 DAY, 'Mylene Cortez', '09099889757', '', 'Debut Photography', 'Debut Package', 15000.00, 6000.00, 9000.00, CURDATE() - INTERVAL 39 DAY, 'Bank Transfer', 'BT0153018600', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 39 DAY, '11:23:00')),
('BP-10083', 'INV-02067', CURDATE() - INTERVAL 38 DAY, 'Irene Mangabat', '09724338836', 'irene.mangabat@example.com', 'ID and Passport Photos', '', 200.00, 200.00, 0.00, CURDATE() - INTERVAL 38 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 38 DAY, '15:20:00')),
('BP-10084', 'INV-02042', CURDATE() - INTERVAL 57 DAY, 'Mark Anthony Garcia', '09148051573', 'mark.anthony.garcia@example.com', 'Prenup Photoshoot', '', 8000.00, 5000.00, 0.00, CURDATE() - INTERVAL 37 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 37 DAY, '10:03:00')),
('BP-10085', 'INV-02068', CURDATE() - INTERVAL 36 DAY, 'Jerome Pascual', '09341442899', '', 'Family Portrait', 'Family Portrait Package', 3500.00, 3500.00, 0.00, CURDATE() - INTERVAL 36 DAY, 'GCash', '1075199107929', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 36 DAY, '14:52:00')),
('BP-10086', 'INV-02069', CURDATE() - INTERVAL 35 DAY, 'Jerome Pascual', '09341442899', '', 'Family Portrait', 'Family Portrait Package', 3500.00, 3500.00, 0.00, CURDATE() - INTERVAL 35 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 35 DAY, '13:51:00')),
('BP-10087', 'INV-02056', CURDATE() - INTERVAL 47 DAY, 'Edwin Talosig', '09482429006', 'edwin.talosig@example.com', 'Prenup Photoshoot', '', 8000.00, 2500.00, 2500.00, CURDATE() - INTERVAL 34 DAY, 'Cash', '', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 34 DAY, '10:00:00')),
('BP-10088', 'INV-02070', CURDATE() - INTERVAL 34 DAY, 'Jose Mendoza', '09569614203', 'jose.mendoza@example.com', 'Debut Photography', 'Debut Package', 15000.00, 6000.00, 9000.00, CURDATE() - INTERVAL 34 DAY, 'Cash', '', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 34 DAY, '15:38:00')),
('BP-10089', 'INV-02071', CURDATE() - INTERVAL 33 DAY, 'Jose Mendoza', '09569614203', 'jose.mendoza@example.com', 'Graduation Photoshoot', 'Graduation Package', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 33 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 33 DAY, '12:09:00')),
('BP-10090', 'INV-02072', CURDATE() - INTERVAL 32 DAY, 'Jerome Pascual', '09341442899', '', 'Birthday and Event Coverage', '', 7500.00, 3000.00, 4500.00, CURDATE() - INTERVAL 32 DAY, 'Cash', '', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 32 DAY, '09:45:00')),
('BP-10091', 'INV-02054', CURDATE() - INTERVAL 49 DAY, 'Nicole Saquing', '09180473426', 'nicole.saquing@example.com', 'Birthday and Event Coverage', '', 6000.00, 3500.00, 0.00, CURDATE() - INTERVAL 32 DAY, 'GCash', '1072030084014', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 32 DAY, '11:48:00')),
('BP-10092', 'INV-02074', CURDATE() - INTERVAL 32 DAY, 'Shiela Domingo', '09517351854', 'shiela.domingo@example.com', 'ID and Passport Photos', '', 200.00, 200.00, 0.00, CURDATE() - INTERVAL 32 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 32 DAY, '17:29:00')),
('BP-10093', 'INV-02073', CURDATE() - INTERVAL 32 DAY, 'Joyce Baquiran', '09558612952', '', 'Wedding Photography', 'Wedding Premium Package', 35000.00, 10000.00, 25000.00, CURDATE() - INTERVAL 32 DAY, 'GCash', '1022565013620', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 32 DAY, '17:46:00')),
('BP-10094', 'INV-02075', CURDATE() - INTERVAL 31 DAY, 'Noel Agbayani', '09348287404', '', 'Graduation Photoshoot', 'Graduation Package', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 31 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 31 DAY, '10:21:00')),
('BP-10095', 'INV-02078', CURDATE() - INTERVAL 30 DAY, 'Carlo Ramos', '09956360625', '', 'Prenup Photoshoot', '', 8000.00, 0.00, 8000.00, NULL, '', '', 'Unpaid', TIMESTAMP(CURDATE() - INTERVAL 30 DAY, '15:03:00')),
('BP-10096', 'INV-02077', CURDATE() - INTERVAL 30 DAY, 'Rachelle Tumaliuan', '09690015607', 'rachelle.tumaliuan@example.com', 'ID and Passport Photos', '', 150.00, 150.00, 0.00, CURDATE() - INTERVAL 30 DAY, 'GCash', '1093281052425', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 30 DAY, '17:54:00')),
('BP-10097', 'INV-02076', CURDATE() - INTERVAL 30 DAY, 'Ana Reyes', '09488303312', '', 'Product Photography', '', 3500.00, 3500.00, 0.00, CURDATE() - INTERVAL 30 DAY, 'GCash', '1001714962780', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 30 DAY, '18:18:00')),
('BP-10098', 'INV-02079', CURDATE() - INTERVAL 29 DAY, 'Juan Dela Cruz', '09300063220', 'juan.dela.cruz@example.com', 'Portrait Photography', '', 1500.00, 1500.00, 0.00, CURDATE() - INTERVAL 29 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 29 DAY, '17:23:00')),
('BP-10099', 'INV-02081', CURDATE() - INTERVAL 27 DAY, 'Grace Manalo', '09401329626', '', 'Portrait Photography', '', 1500.00, 1500.00, 0.00, CURDATE() - INTERVAL 27 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 27 DAY, '09:25:00')),
('BP-10100', 'INV-02072', CURDATE() - INTERVAL 32 DAY, 'Jerome Pascual', '09341442899', '', 'Birthday and Event Coverage', '', 7500.00, 4500.00, 0.00, CURDATE() - INTERVAL 27 DAY, 'GCash', '1054496387138', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 27 DAY, '12:34:00')),
('BP-10101', 'INV-02080', CURDATE() - INTERVAL 27 DAY, 'Ryan Taguinod', '09899951148', 'ryan.taguinod@example.com', 'ID and Passport Photos', '', 150.00, 150.00, 0.00, CURDATE() - INTERVAL 27 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 27 DAY, '13:42:00')),
('BP-10102', 'INV-02082', CURDATE() - INTERVAL 26 DAY, 'Rogelio Castillo', '09477191385', '', 'Christening Photography', 'Christening Package', 7000.00, 0.00, 7000.00, NULL, '', '', 'Unpaid', TIMESTAMP(CURDATE() - INTERVAL 26 DAY, '14:59:00')),
('BP-10103', 'INV-02083', CURDATE() - INTERVAL 25 DAY, 'Angelica Torres', '09289757149', 'angelica.torres@example.com', 'Birthday and Event Coverage', '', 6000.00, 2500.00, 3500.00, CURDATE() - INTERVAL 25 DAY, 'GCash', '1054737004540', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 25 DAY, '10:03:00')),
('BP-10104', 'INV-02084', CURDATE() - INTERVAL 24 DAY, 'Jericho Abad', '09252201761', '', 'Christening Photography', 'Christening Package', 7000.00, 3000.00, 4000.00, CURDATE() - INTERVAL 24 DAY, 'Bank Transfer', 'BT7056163885', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 24 DAY, '17:32:00')),
('BP-10105', 'INV-02085', CURDATE() - INTERVAL 22 DAY, 'Hazel Ventura', '09652812485', 'hazel.ventura@example.com', 'Product Photography', '', 4500.00, 4500.00, 0.00, CURDATE() - INTERVAL 22 DAY, 'GCash', '1021349172726', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 22 DAY, '15:27:00')),
('BP-10106', 'INV-02073', CURDATE() - INTERVAL 32 DAY, 'Joyce Baquiran', '09558612952', '', 'Wedding Photography', 'Wedding Premium Package', 35000.00, 10000.00, 15000.00, CURDATE() - INTERVAL 22 DAY, 'Maya', '893856315447', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 22 DAY, '17:29:00')),
('BP-10107', 'INV-02087', CURDATE() - INTERVAL 20 DAY, 'Vincent Soriano', '09677165422', 'vincent.soriano@example.com', 'Prenup Photoshoot', '', 8000.00, 3000.00, 5000.00, CURDATE() - INTERVAL 20 DAY, 'Maya', '623168126140', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 20 DAY, '10:22:00')),
('BP-10108', 'INV-02086', CURDATE() - INTERVAL 20 DAY, 'Jerome Pascual', '09341442899', '', 'ID and Passport Photos', '', 300.00, 300.00, 0.00, CURDATE() - INTERVAL 20 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 20 DAY, '10:44:00')),
('BP-10109', 'INV-02083', CURDATE() - INTERVAL 25 DAY, 'Angelica Torres', '09289757149', 'angelica.torres@example.com', 'Birthday and Event Coverage', '', 6000.00, 3500.00, 0.00, CURDATE() - INTERVAL 20 DAY, 'GCash', '1089810410437', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 20 DAY, '13:12:00')),
('BP-10110', 'INV-02088', CURDATE() - INTERVAL 19 DAY, 'Bea Navarro', '09914925555', 'bea.navarro@example.com', 'Wedding Photography', 'Wedding Basic Package', 18000.00, 7000.00, 11000.00, CURDATE() - INTERVAL 19 DAY, 'GCash', '1076865903002', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 19 DAY, '10:03:00')),
('BP-10111', 'INV-02090', CURDATE() - INTERVAL 18 DAY, 'Edwin Talosig', '09482429006', 'edwin.talosig@example.com', 'ID and Passport Photos', '', 200.00, 200.00, 0.00, CURDATE() - INTERVAL 18 DAY, 'Maya', '187687263464', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 18 DAY, '13:55:00')),
('BP-10112', 'INV-02089', CURDATE() - INTERVAL 18 DAY, 'Jose Mendoza', '09569614203', 'jose.mendoza@example.com', 'Photo Printing and Framing', '', 1200.00, 1200.00, 0.00, CURDATE() - INTERVAL 18 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 18 DAY, '18:26:00')),
('BP-10113', 'INV-02091', CURDATE() - INTERVAL 17 DAY, 'Harold Rapanut', '09838087745', 'harold.rapanut@example.com', 'Portrait Photography', '', 1500.00, 1500.00, 0.00, CURDATE() - INTERVAL 17 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 17 DAY, '13:05:00')),
('BP-10114', 'INV-02065', CURDATE() - INTERVAL 39 DAY, 'Rachelle Tumaliuan', '09690015607', 'rachelle.tumaliuan@example.com', 'Birthday and Event Coverage', '', 7500.00, 4500.00, 0.00, CURDATE() - INTERVAL 17 DAY, 'GCash', '1064044712314', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 17 DAY, '17:51:00')),
('BP-10115', 'INV-02066', CURDATE() - INTERVAL 39 DAY, 'Mylene Cortez', '09099889757', '', 'Debut Photography', 'Debut Package', 15000.00, 9000.00, 0.00, CURDATE() - INTERVAL 16 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 16 DAY, '09:07:00')),
('BP-10116', 'INV-02092', CURDATE() - INTERVAL 16 DAY, 'Diane Lorenzo', '09481960879', 'diane.lorenzo@example.com', 'Graduation Photoshoot', 'Graduation Package', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 16 DAY, 'GCash', '1010590761267', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 16 DAY, '10:43:00')),
('BP-10117', 'INV-02092', CURDATE() - INTERVAL 16 DAY, 'Diane Lorenzo', '09481960879', 'diane.lorenzo@example.com', 'Graduation Photoshoot', 'Graduation Package', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 16 DAY, 'GCash', '1010590761267', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 16 DAY, '10:46:00')),
('BP-10118', 'INV-02093', CURDATE() - INTERVAL 16 DAY, 'Shiela Domingo', '09517351854', 'shiela.domingo@example.com', 'Product Photography', '', 3500.00, 3500.00, 0.00, CURDATE() - INTERVAL 16 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 16 DAY, '17:17:00')),
('BP-10119', 'INV-02094', CURDATE() - INTERVAL 15 DAY, 'Jericho Abad', '09252201761', '', 'Graduation Photoshoot', 'Graduation Package', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 15 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 15 DAY, '16:22:00')),
('BP-10120', 'INV-02087', CURDATE() - INTERVAL 20 DAY, 'Vincent Soriano', '09677165422', 'vincent.soriano@example.com', 'Prenup Photoshoot', '', 8000.00, 5000.00, 0.00, CURDATE() - INTERVAL 14 DAY, 'GCash', '1001443616866', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 14 DAY, '12:11:00')),
('BP-10121', 'INV-02095', CURDATE() - INTERVAL 14 DAY, 'Joyce Baquiran', '09558612952', '', 'Portrait Photography', '', 1500.00, 1500.00, 0.00, CURDATE() - INTERVAL 14 DAY, 'Maya', '264369582255', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 14 DAY, '17:15:00')),
('BP-10122', 'INV-02096', CURDATE() - INTERVAL 13 DAY, 'Leah Benitez', '09371636252', '', 'ID and Passport Photos', '', 300.00, 300.00, 0.00, CURDATE() - INTERVAL 13 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 13 DAY, '11:45:00')),
('BP-10123', 'INV-02097', CURDATE() - INTERVAL 12 DAY, 'Christian Baggay', '09461384679', 'christian.baggay@example.com', 'ID and Passport Photos', '', 300.00, 300.00, 0.00, CURDATE() - INTERVAL 12 DAY, 'Maya', '257720554696', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 12 DAY, '11:10:00')),
('BP-10124', 'INV-02098', CURDATE() - INTERVAL 11 DAY, 'Jericho Abad', '09252201761', '', 'Graduation Photoshoot', 'Graduation Package', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 11 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 11 DAY, '11:21:00')),
('BP-10125', 'INV-02088', CURDATE() - INTERVAL 19 DAY, 'Bea Navarro', '09914925555', 'bea.navarro@example.com', 'Wedding Photography', 'Wedding Basic Package', 18000.00, 11000.00, 0.00, CURDATE() - INTERVAL 11 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 11 DAY, '15:33:00')),
('BP-10126', 'INV-02099', CURDATE() - INTERVAL 10 DAY, 'Christian Baggay', '09461384679', 'christian.baggay@example.com', 'ID and Passport Photos', '', 300.00, 300.00, 0.00, CURDATE() - INTERVAL 10 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 10 DAY, '11:29:00')),
('BP-10127', 'INV-02073', CURDATE() - INTERVAL 32 DAY, 'Joyce Baquiran', '09558612952', '', 'Wedding Photography', 'Wedding Premium Package', 35000.00, 15000.00, 0.00, CURDATE() - INTERVAL 10 DAY, 'GCash', '1099202785205', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 10 DAY, '11:59:00')),
('BP-10128', 'INV-02070', CURDATE() - INTERVAL 34 DAY, 'Jose Mendoza', '09569614203', 'jose.mendoza@example.com', 'Debut Photography', 'Debut Package', 15000.00, 9000.00, 0.00, CURDATE() - INTERVAL 10 DAY, 'Maya', '207902410812', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 10 DAY, '16:31:00')),
('BP-10129', 'INV-02101', CURDATE() - INTERVAL 9 DAY, 'Kimberly Valdez', '09981729603', 'kimberly.valdez@example.com', 'ID and Passport Photos', '', 200.00, 200.00, 0.00, CURDATE() - INTERVAL 9 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 9 DAY, '10:30:00')),
('BP-10130', 'INV-02102', CURDATE() - INTERVAL 9 DAY, 'Francis Mallillin', '09389652825', '', 'ID and Passport Photos', '', 250.00, 250.00, 0.00, CURDATE() - INTERVAL 9 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 9 DAY, '15:23:00')),
('BP-10131', 'INV-02100', CURDATE() - INTERVAL 9 DAY, 'Mark Anthony Garcia', '09148051573', 'mark.anthony.garcia@example.com', 'Birthday and Event Coverage', '', 6000.00, 0.00, 6000.00, NULL, '', '', 'Unpaid', TIMESTAMP(CURDATE() - INTERVAL 9 DAY, '17:49:00')),
('BP-10132', 'INV-02105', CURDATE() - INTERVAL 8 DAY, 'Carlo Ramos', '09956360625', '', 'Birthday and Event Coverage', '', 7500.00, 3000.00, 4500.00, CURDATE() - INTERVAL 8 DAY, 'GCash', '1014334337787', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 8 DAY, '12:41:00')),
('BP-10133', 'INV-02103', CURDATE() - INTERVAL 8 DAY, 'Jasmine Aquino', '09014021890', 'jasmine.aquino@example.com', 'ID and Passport Photos', '', 200.00, 200.00, 0.00, CURDATE() - INTERVAL 8 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 8 DAY, '15:01:00')),
('BP-10134', 'INV-02104', CURDATE() - INTERVAL 8 DAY, 'Paul Andres', '09017521897', '', 'Photo Printing and Framing', '', 900.00, 900.00, 0.00, CURDATE() - INTERVAL 8 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 8 DAY, '16:06:00')),
('BP-10135', 'INV-02106', CURDATE() - INTERVAL 7 DAY, 'Hazel Ventura', '09652812485', 'hazel.ventura@example.com', 'Wedding Photography', 'Wedding Basic Package', 18000.00, 7000.00, 11000.00, CURDATE() - INTERVAL 7 DAY, 'Cash', '', 'Partially Paid', TIMESTAMP(CURDATE() - INTERVAL 7 DAY, '17:10:00')),
('BP-10136', 'INV-02108', CURDATE() - INTERVAL 5 DAY, 'Mylene Cortez', '09099889757', '', 'Family Portrait', 'Family Portrait Package', 3500.00, 3500.00, 0.00, CURDATE() - INTERVAL 5 DAY, 'GCash', '1058931506284', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 5 DAY, '09:52:00')),
('BP-10137', 'INV-02107', CURDATE() - INTERVAL 5 DAY, 'Vincent Soriano', '09677165422', 'vincent.soriano@example.com', 'Photo Printing and Framing', '', 480.00, 480.00, 0.00, CURDATE() - INTERVAL 5 DAY, 'GCash', '1051555740328', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 5 DAY, '11:04:00')),
('BP-10138', 'INV-02084', CURDATE() - INTERVAL 24 DAY, 'Jericho Abad', '09252201761', '', 'Christening Photography', 'Christening Package', 7000.00, 4000.00, 0.00, CURDATE() - INTERVAL 4 DAY, 'GCash', '1051683269333', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 4 DAY, '18:27:00')),
('BP-10139', 'INV-02110', CURDATE() - INTERVAL 3 DAY, 'Mark Anthony Garcia', '09148051573', 'mark.anthony.garcia@example.com', 'Portrait Photography', '', 1500.00, 1500.00, 0.00, CURDATE() - INTERVAL 3 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 3 DAY, '10:48:00')),
('BP-10140', 'INV-02109', CURDATE() - INTERVAL 3 DAY, 'Nicole Saquing', '09180473426', 'nicole.saquing@example.com', 'ID and Passport Photos', '', 150.00, 150.00, 0.00, CURDATE() - INTERVAL 3 DAY, 'GCash', '1085231684532', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 3 DAY, '15:51:00')),
('BP-10141', 'INV-02111', CURDATE() - INTERVAL 2 DAY, 'Maria Santos', '09931446911', 'maria.santos@example.com', 'Portrait Photography', '', 1500.00, 1500.00, 0.00, CURDATE() - INTERVAL 2 DAY, 'Maya', '082623872918', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 2 DAY, '17:07:00')),
('BP-10142', 'INV-02112', CURDATE() - INTERVAL 1 DAY, 'Jasmine Aquino', '09014021890', 'jasmine.aquino@example.com', 'Graduation Photoshoot', 'Graduation Package', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 1 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 1 DAY, '13:37:00')),
('BP-10143', 'INV-02114', CURDATE() - INTERVAL 1 DAY, 'Bea Navarro', '09914925555', 'bea.navarro@example.com', 'Graduation Photoshoot', 'Graduation Package', 2500.00, 2500.00, 0.00, CURDATE() - INTERVAL 1 DAY, 'GCash', '1046402843153', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 1 DAY, '13:54:00')),
('BP-10144', 'INV-02113', CURDATE() - INTERVAL 1 DAY, 'Irene Mangabat', '09724338836', 'irene.mangabat@example.com', 'Product Photography', '', 4500.00, 4500.00, 0.00, CURDATE() - INTERVAL 1 DAY, 'Cash', '', 'Paid', TIMESTAMP(CURDATE() - INTERVAL 1 DAY, '14:24:00'));

-- Credit terms Billing sends with an invoice: weddings n/15, ID photos due on receipt. The other services have
-- none (NULL), so the import uses the default terms from Settings (n/30).
UPDATE billing_payments
SET credit_terms_days = CASE service_name WHEN 'Wedding Photography' THEN 15 WHEN 'ID and Passport Photos' THEN 0 END;

-- -----------------------------------------------------------------------------------------------------
-- 8. STAGING: what the Inventory System has recorded (last ~92 days)
-- -----------------------------------------------------------------------------------------------------
INSERT INTO inventory_purchases (source_ref, purchase_ref_no, supplier_name, item_description, category_name,
    purchase_date, quantity, unit_price, total_amount, amount_paid, payment_method, payment_status, due_date, recorded_at) VALUES
('IP-05000', 'PO-3100', 'North Luzon Camera Center', 'Mirrorless camera body with 24-70mm lens', 'Equipment', CAST(DATE_FORMAT(CURDATE() - INTERVAL 3 MONTH, '%Y-%m-05') AS DATE), 1.00, 68000.00, 68000.00, 68000.00, 'Bank Transfer', 'Paid', NULL, TIMESTAMP(CAST(DATE_FORMAT(CURDATE() - INTERVAL 3 MONTH, '%Y-%m-05') AS DATE), '10:30:00')),
('IP-05001', 'PO-3101', 'Aparri Photo Supply', 'Glossy photo paper 4R, 100 sheets/pack', 'Photography Supplies', CURDATE() - INTERVAL 88 DAY, 15.00, 320.00, 4800.00, 4800.00, 'Cash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 88 DAY, '13:30:00')),
('IP-05002', 'PO-3102', 'North Luzon Camera Center', 'Heavy-duty tripod with fluid head', 'Equipment', CURDATE() - INTERVAL 85 DAY, 1.00, 4850.00, 4850.00, 4850.00, 'GCash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 85 DAY, '15:12:00')),
('IP-05003', 'PO-3103', 'Valley Office Supplies', 'Bond paper A4, 500 sheets/ream', 'Office Supplies', CURDATE() - INTERVAL 80 DAY, 5.00, 245.00, 1225.00, 1225.00, 'Cash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 80 DAY, '10:44:00')),
('IP-05004', 'PO-3104', 'Aparri Photo Supply', 'Photo printer ink set, 6 colors', 'Photography Supplies', CURDATE() - INTERVAL 76 DAY, 2.00, 2150.00, 4300.00, 4300.00, 'GCash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 76 DAY, '11:54:00')),
('IP-05005', 'PO-3105', 'Cagayan Paper and Print Trading', 'Wooden photo frame 8x10', 'Photography Supplies', CURDATE() - INTERVAL 70 DAY, 20.00, 135.00, 2700.00, 2700.00, 'Cash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 70 DAY, '13:24:00')),
('IP-05006', 'PO-3106', 'North Luzon Camera Center', 'SD card 128GB', 'Equipment', CURDATE() - INTERVAL 66 DAY, 4.00, 1150.00, 4600.00, 4600.00, 'Bank Transfer', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 66 DAY, '13:10:00')),
('IP-05007', 'PO-3107', 'Aparri Photo Supply', 'ID photo paper, 100 sheets/pack', 'Photography Supplies', CURDATE() - INTERVAL 61 DAY, 10.00, 300.00, 3000.00, 3000.00, 'Cash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 61 DAY, '11:42:00')),
('IP-05008', 'PO-3108', 'Lensworks Equipment Trading', 'LED continuous light 60W with softbox', 'Equipment', CURDATE() - INTERVAL 57 DAY, 2.00, 3950.00, 7900.00, 4000.00, 'Bank Transfer', 'Partially Paid', CURDATE() - INTERVAL 57 DAY + INTERVAL 45 DAY, TIMESTAMP(CURDATE() - INTERVAL 57 DAY, '10:59:00')),
('IP-05009', 'PO-3109', 'Valley Office Supplies', 'Folders, pens and envelopes', 'Office Supplies', CURDATE() - INTERVAL 52 DAY, 1.00, 860.00, 860.00, 860.00, 'Cash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 52 DAY, '14:37:00')),
('IP-05010', 'PO-3110', 'Cagayan Paper and Print Trading', 'Photo paper A4 glossy, 50 sheets/pack', 'Photography Supplies', CURDATE() - INTERVAL 48 DAY, 12.00, 410.00, 4920.00, 4920.00, 'GCash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 48 DAY, '15:48:00')),
('IP-05011', 'PO-3111', 'Aparri Photo Supply', 'Matte photo paper A4, 50 sheets/pack', 'Office Supplies', CURDATE() - INTERVAL 44 DAY, 5.00, 250.00, 1250.00, 1250.00, 'Cash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 44 DAY, '14:12:00')),
('IP-05012', 'PO-3112', 'North Luzon Camera Center', 'Spare camera battery, high capacity', 'Equipment', CURDATE() - INTERVAL 39 DAY, 2.00, 2450.00, 4900.00, 4900.00, 'GCash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 39 DAY, '10:46:00')),
('IP-05013', 'PO-3113', 'Aparri Photo Supply', 'Photo printer ink set, 6 colors', 'Photography Supplies', CURDATE() - INTERVAL 35 DAY, 2.00, 2150.00, 4300.00, 4300.00, 'GCash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 35 DAY, '13:08:00')),
('IP-05014', 'PO-3114', 'Lensworks Equipment Trading', 'Backdrop stand with muslin backdrop', 'Equipment', CURDATE() - INTERVAL 31 DAY, 1.00, 3600.00, 3600.00, 3600.00, 'Cash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 31 DAY, '15:03:00')),
('IP-05015', 'PO-3115', 'Cagayan Paper and Print Trading', 'Assorted photo frames 5x7 and 8x10', 'Photography Supplies', CURDATE() - INTERVAL 27 DAY, 30.00, 115.00, 3450.00, 0.00, '', 'Unpaid', CURDATE() - INTERVAL 27 DAY + INTERVAL 30 DAY, TIMESTAMP(CURDATE() - INTERVAL 27 DAY, '10:06:00')),
('IP-05016', 'PO-3116', 'Valley Office Supplies', 'Receipt booklets and bond paper', 'Office Supplies', CURDATE() - INTERVAL 24 DAY, 1.00, 720.00, 720.00, 720.00, 'Cash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 24 DAY, '12:06:00')),
('IP-05017', 'PO-3117', 'Aparri Photo Supply', 'Glossy photo paper 4R, 100 sheets/pack', 'Photography Supplies', CURDATE() - INTERVAL 20 DAY, 15.00, 320.00, 4800.00, 4800.00, 'GCash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 20 DAY, '12:56:00')),
('IP-05018', 'PO-3118', 'Northpoint Electronics', 'Extension cords and surge protector', 'Equipment', CURDATE() - INTERVAL 16 DAY, 1.00, 1350.00, 1350.00, 1350.00, 'Cash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 16 DAY, '14:03:00')),
('IP-05019', 'PO-3119', 'Cagayan Paper and Print Trading', 'Laminating pouches, ID size', 'Photography Supplies', CURDATE() - INTERVAL 13 DAY, 5.00, 180.00, 900.00, 900.00, 'Cash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 13 DAY, '11:14:00')),
('IP-05020', 'PO-3120', 'Cagayan Paper and Print Trading', 'Laminating pouches, ID size', 'Photography Supplies', CURDATE() - INTERVAL 13 DAY, 5.00, 180.00, 900.00, 900.00, 'Cash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 13 DAY, '11:19:00')),
('IP-05021', 'PO-3121', 'North Luzon Camera Center', 'Speedlight flash with wireless trigger', 'Equipment', CURDATE() - INTERVAL 9 DAY, 1.00, 6800.00, 6800.00, 3000.00, 'Bank Transfer', 'Partially Paid', CURDATE() - INTERVAL 9 DAY + INTERVAL 30 DAY, TIMESTAMP(CURDATE() - INTERVAL 9 DAY, '12:21:00')),
('IP-05022', 'PO-3122', 'Aparri Photo Supply', 'Photo printer ink set, 6 colors', 'Photography Supplies', CURDATE() - INTERVAL 6 DAY, 1.00, 2150.00, 2150.00, 2150.00, 'GCash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 6 DAY, '10:19:00')),
('IP-05023', 'PO-3123', 'Valley Office Supplies', 'Printer paper and staples', 'Office Supplies', CURDATE() - INTERVAL 4 DAY, 1.00, 540.00, 540.00, 540.00, 'Cash', 'Paid', NULL, TIMESTAMP(CURDATE() - INTERVAL 4 DAY, '11:20:00')),
('IP-05024', 'PO-3124', 'Cagayan Paper and Print Trading', 'Photo album 8x10, 20 pages', 'Photography Supplies', CURDATE() - INTERVAL 2 DAY, 10.00, 380.00, 3800.00, 0.00, '', 'Unpaid', CURDATE() - INTERVAL 2 DAY + INTERVAL 30 DAY, TIMESTAMP(CURDATE() - INTERVAL 2 DAY, '13:28:00'));

-- -----------------------------------------------------------------------------------------------------
-- 9. Earlier "Refresh" from Billing: customers + revenue older than 2 days
-- -----------------------------------------------------------------------------------------------------
INSERT INTO customers (full_name, contact_no, email, source, created_at)
SELECT bp.customer_name, MAX(bp.customer_contact), MAX(bp.customer_email), 'Billing', MIN(bp.recorded_at)
FROM billing_payments bp
WHERE bp.recorded_at < CURDATE() - INTERVAL 2 DAY
GROUP BY bp.customer_name;

INSERT INTO revenue_transactions
    (transaction_no, source_system, source_ref, billing_payment_id, invoice_no, invoice_date, credit_terms_days, due_date,
     customer_id, customer_name, service_id, package_id, service_name, package_name, revenue_category_id,
     invoice_total, amount_paid, balance_after, payment_date, payment_method_id, reference_no, payment_status,
     is_verified, verified_by, verified_at, imported_by, imported_at)
SELECT CONCAT('REV-', LPAD(ROW_NUMBER() OVER (ORDER BY bp.recorded_at, bp.id), 6, '0')),
       'Billing', bp.source_ref, bp.id, bp.invoice_no, bp.invoice_date,
       COALESCE(bp.credit_terms_days, st.default_credit_terms_days),
       bp.invoice_date + INTERVAL COALESCE(bp.credit_terms_days, st.default_credit_terms_days) DAY,
       c.id, bp.customer_name, s.id, p.id, bp.service_name, bp.package_name,
       COALESCE(p.revenue_category_id, s.revenue_category_id,
                (SELECT id FROM revenue_categories WHERE name = 'Other Income')),
       bp.invoice_total, bp.amount_paid, bp.balance_after, bp.payment_date, pm.id, bp.reference_no, bp.payment_status,
       IF((bp.recorded_at < CURDATE() - INTERVAL 21 DAY OR bp.recorded_at >= CURDATE() - INTERVAL 6 DAY), 1, 0),
       IF((bp.recorded_at < CURDATE() - INTERVAL 21 DAY OR bp.recorded_at >= CURDATE() - INTERVAL 6 DAY), @staff1, NULL),
       IF((bp.recorded_at < CURDATE() - INTERVAL 21 DAY OR bp.recorded_at >= CURDATE() - INTERVAL 6 DAY), LEAST(bp.recorded_at + INTERVAL 2 DAY, NOW()), NULL),
       @admin, bp.recorded_at + INTERVAL 2 HOUR
FROM billing_payments bp
JOIN studio_settings      st ON st.id = 1
LEFT JOIN customers       c  ON c.full_name = bp.customer_name
LEFT JOIN services        s  ON s.name = bp.service_name
LEFT JOIN packages        p  ON p.name = bp.package_name
LEFT JOIN payment_methods pm ON pm.name = bp.payment_method
WHERE bp.recorded_at < CURDATE() - INTERVAL 2 DAY;

-- Likely duplicate: same invoice, amount and payment date as an earlier row but a different source_ref.
UPDATE revenue_transactions r
JOIN revenue_transactions o
  ON o.invoice_no = r.invoice_no AND o.amount_paid = r.amount_paid AND o.payment_date = r.payment_date
 AND o.id < r.id AND o.source_ref <> r.source_ref
SET r.is_duplicate = 1,
    r.duplicate_of_id = o.id,
    r.duplicate_note = CONCAT('Same invoice, amount and payment date as ', o.transaction_no),
    r.is_verified = 0, r.verified_by = NULL, r.verified_at = NULL;

-- -----------------------------------------------------------------------------------------------------
-- 10. Earlier "Refresh" from Inventory: purchases older than 2 days
-- -----------------------------------------------------------------------------------------------------
INSERT INTO expense_transactions
    (transaction_no, source, source_ref, inventory_purchase_id, reference_no, expense_name,
     supplier_id, supplier_name, expense_category_id, expense_date, credit_terms_days, due_date,
     quantity, unit_price, total_amount,
     is_verified, verified_by, verified_at, created_by, created_at)
SELECT CONCAT('TMP-', ip.source_ref), 'Inventory', ip.source_ref, ip.id, ip.purchase_ref_no, ip.item_description,
       s.id, ip.supplier_name, ec.id, ip.purchase_date, DATEDIFF(ip.due_date, ip.purchase_date), ip.due_date,
       ip.quantity, ip.unit_price, ip.total_amount,
       IF((ip.recorded_at < CURDATE() - INTERVAL 21 DAY OR ip.recorded_at >= CURDATE() - INTERVAL 6 DAY), 1, 0),
       IF((ip.recorded_at < CURDATE() - INTERVAL 21 DAY OR ip.recorded_at >= CURDATE() - INTERVAL 6 DAY), @staff1, NULL),
       IF((ip.recorded_at < CURDATE() - INTERVAL 21 DAY OR ip.recorded_at >= CURDATE() - INTERVAL 6 DAY), LEAST(ip.recorded_at + INTERVAL 2 DAY, NOW()), NULL),
       @admin, ip.recorded_at + INTERVAL 2 HOUR
FROM inventory_purchases ip
JOIN expense_categories   ec ON ec.name = ip.category_name
LEFT JOIN suppliers       s  ON s.name = ip.supplier_name
WHERE ip.recorded_at < CURDATE() - INTERVAL 2 DAY;

-- The amount paid in the Inventory feed is the bill's first payment (as Refresh imports it): dated the
-- purchase date, verified together with the purchase. Payments are collected here and saved in 11b, numbered
-- in date order (a saved payment is never changed, not even its number).
CREATE TEMPORARY TABLE tmp_payments (
    id INT AUTO_INCREMENT PRIMARY KEY, payment_no VARCHAR(20), expense_transaction_id INT, payment_date DATE,
    amount DECIMAL(12,2), payment_method_id INT NULL, reference_no VARCHAR(50) NULL, notes VARCHAR(255) NULL,
    source VARCHAR(10), source_ref VARCHAR(40) NULL, is_initial TINYINT, recorded_by INT NULL, recorded_at DATETIME,
    is_verified TINYINT, verified_by INT NULL, verified_at DATETIME NULL);

INSERT INTO tmp_payments
    (payment_no, expense_transaction_id, payment_date, amount, payment_method_id, source, source_ref, is_initial,
     recorded_by, recorded_at, is_verified, verified_by, verified_at)
SELECT CONCAT('TMP-', ip.source_ref), e.id, ip.purchase_date, ip.amount_paid, pm.id, 'Inventory', ip.source_ref, 1,
       e.created_by, e.created_at, e.is_verified, e.verified_by, e.verified_at
FROM inventory_purchases ip
JOIN expense_transactions e ON e.source = 'Inventory' AND e.source_ref = ip.source_ref
LEFT JOIN payment_methods pm ON pm.name = ip.payment_method
WHERE ip.amount_paid > 0;

-- -----------------------------------------------------------------------------------------------------
-- 11. Operating expenses typed in with Add Operating Expense
--     months_ago 0 = this month; day_no 0 = last day of the month. Future dates are skipped.
-- -----------------------------------------------------------------------------------------------------
CREATE TEMPORARY TABLE tmp_operating (
    id            INT AUTO_INCREMENT PRIMARY KEY,
    months_ago    TINYINT       NOT NULL,
    day_no        TINYINT       NOT NULL,
    expense_name  VARCHAR(150)  NOT NULL,
    category      VARCHAR(100)  NOT NULL,
    payee         VARCHAR(150)  NULL,
    amount        DECIMAL(12,2) NOT NULL,
    method        VARCHAR(30)   NULL,
    status        VARCHAR(20)   NOT NULL,
    paid          DECIMAL(12,2) NOT NULL,
    due_day       TINYINT       NULL,
    entered_by    VARCHAR(50)   NOT NULL,
    receipt_no    VARCHAR(50)   NULL,
    description   VARCHAR(255)  NULL
);

INSERT INTO tmp_operating (months_ago, day_no, expense_name, category, payee, amount, method, status, paid, due_day, entered_by, receipt_no, description) VALUES
-- every month
(3, 1,  'Studio rent',               'Rent',               'Studio landlord',      10000.00, 'Bank Transfer', 'Paid', 10000.00, NULL, 'admin',  'AR-RENT-1', 'Monthly studio rental'),
(2, 1,  'Studio rent',               'Rent',               'Studio landlord',      10000.00, 'Bank Transfer', 'Paid', 10000.00, NULL, 'admin',  'AR-RENT-2', 'Monthly studio rental'),
(1, 1,  'Studio rent',               'Rent',               'Studio landlord',      10000.00, 'Bank Transfer', 'Paid', 10000.00, NULL, 'admin',  'AR-RENT-3', 'Monthly studio rental'),
(0, 1,  'Studio rent',               'Rent',               'Studio landlord',      10000.00, 'Bank Transfer', 'Paid', 10000.00, NULL, 'admin',  'AR-RENT-4', 'Monthly studio rental'),
(3, 8,  'Internet subscription',     'Internet',           'Internet provider',     1699.00, 'GCash',         'Paid',  1699.00, NULL, 'staff1', NULL,        'Fiber plan'),
(2, 8,  'Internet subscription',     'Internet',           'Internet provider',     1699.00, 'GCash',         'Paid',  1699.00, NULL, 'staff1', NULL,        'Fiber plan'),
(1, 8,  'Internet subscription',     'Internet',           'Internet provider',     1699.00, 'GCash',         'Paid',  1699.00, NULL, 'staff1', NULL,        'Fiber plan'),
(0, 8,  'Internet subscription',     'Internet',           'Internet provider',     1699.00, 'GCash',         'Paid',  1699.00, NULL, 'staff1', NULL,        'Fiber plan'),
(3, 12, 'Electricity bill',          'Electricity',        'Electric cooperative',  4180.00, 'Cash',          'Paid',  4180.00, 26,   'staff1', 'OR-E-1',    NULL),
(2, 12, 'Electricity bill',          'Electricity',        'Electric cooperative',  4420.00, 'Cash',          'Paid',  4420.00, 26,   'staff1', 'OR-E-2',    NULL),
(1, 12, 'Electricity bill',          'Electricity',        'Electric cooperative',  4350.00, NULL,            'Unpaid',   0.00, 26,   'staff1', 'SOA-E-3',   'Bill received, not yet paid'),
(0, 12, 'Electricity bill',          'Electricity',        'Electric cooperative',  4050.00, 'Cash',          'Paid',  4050.00, 26,   'staff1', 'OR-E-4',    NULL),
(3, 12, 'Water bill',                'Water',              'Water district',         420.00, 'Cash',          'Paid',   420.00, 26,   'staff1', 'OR-W-1',    NULL),
(2, 12, 'Water bill',                'Water',              'Water district',         455.00, 'Cash',          'Paid',   455.00, 26,   'staff1', 'OR-W-2',    NULL),
(1, 12, 'Water bill',                'Water',              'Water district',         438.00, 'Cash',          'Paid',   438.00, 26,   'staff1', 'OR-W-3',    NULL),
(0, 12, 'Water bill',                'Water',              'Water district',         445.00, 'Cash',          'Paid',   445.00, 26,   'staff1', 'OR-W-4',    NULL),
(3, 15, 'Staff salaries, 1st half',  'Salaries',           NULL,                   12500.00, 'Cash',          'Paid', 12500.00, NULL, 'admin',  NULL,        '2 staff, semi-monthly'),
(3, 0,  'Staff salaries, 2nd half',  'Salaries',           NULL,                   12500.00, 'Cash',          'Paid', 12500.00, NULL, 'admin',  NULL,        '2 staff, semi-monthly'),
(2, 15, 'Staff salaries, 1st half',  'Salaries',           NULL,                   12500.00, 'Cash',          'Paid', 12500.00, NULL, 'admin',  NULL,        '2 staff, semi-monthly'),
(2, 0,  'Staff salaries, 2nd half',  'Salaries',           NULL,                   12500.00, 'Cash',          'Paid', 12500.00, NULL, 'admin',  NULL,        '2 staff, semi-monthly'),
(1, 15, 'Staff salaries, 1st half',  'Salaries',           NULL,                   12500.00, 'Cash',          'Paid', 12500.00, NULL, 'admin',  NULL,        '2 staff, semi-monthly'),
(1, 0,  'Staff salaries, 2nd half',  'Salaries',           NULL,                   12500.00, 'Cash',          'Paid', 12500.00, NULL, 'admin',  NULL,        '2 staff, semi-monthly'),
(0, 15, 'Staff salaries, 1st half',  'Salaries',           NULL,                   12500.00, 'Cash',          'Paid', 12500.00, NULL, 'admin',  NULL,        '2 staff, semi-monthly'),
(0, 0,  'Staff salaries, 2nd half',  'Salaries',           NULL,                   12500.00, 'Cash',          'Paid', 12500.00, NULL, 'admin',  NULL,        '2 staff, semi-monthly'),
(3, 18, 'Fuel and delivery trips',   'Transportation',     NULL,                     650.00, 'Cash',          'Paid',   650.00, NULL, 'staff2', NULL,        'Client deliveries and on-site shoots'),
(2, 18, 'Fuel and delivery trips',   'Transportation',     NULL,                     820.00, 'Cash',          'Paid',   820.00, NULL, 'staff2', NULL,        'Client deliveries and on-site shoots'),
(1, 18, 'Fuel and delivery trips',   'Transportation',     NULL,                     740.00, 'Cash',          'Paid',   740.00, NULL, 'staff2', NULL,        'Client deliveries and on-site shoots'),
(0, 18, 'Fuel and delivery trips',   'Transportation',     NULL,                     590.00, 'Cash',          'Paid',   590.00, NULL, 'staff2', NULL,        'Client deliveries and on-site shoots'),
-- one-off
(2, 5,  'Facebook page boost',       'Marketing and Advertising', 'Online ads',     1500.00, 'GCash',         'Paid',  1500.00, NULL, 'admin',  NULL,        'Graduation season promo'),
(1, 22, 'Tarpaulin banner for promo','Marketing and Advertising', 'Local print shop', 850.00, 'Cash',         'Paid',   850.00, NULL, 'staff1', 'OR-TP-1',   '3x6 ft tarpaulin'),
(2, 9,  'Camera sensor cleaning and lens calibration', 'Equipment Maintenance', 'Camera repair shop', 2500.00, 'Cash', 'Paid', 2500.00, NULL, 'admin', 'OR-CR-1', NULL),
(3, 25, 'Studio cleaning supplies',  'Other Operating Expenses', NULL,               480.00, 'Cash',          'Paid',   480.00, NULL, 'staff2', NULL,        NULL),
-- recorded under the wrong category on purpose: JE-000002 (Draft) moves it to Transportation
(1, 25, 'Delivery of prints to client', 'Other Operating Expenses', NULL,            350.00, 'Cash',          'Paid',   350.00, NULL, 'staff2', NULL,        'Tricycle and van fare');

INSERT INTO expense_transactions
    (transaction_no, source, source_ref, reference_no, expense_name, description,
     supplier_id, supplier_name, expense_category_id, expense_date, credit_terms_days, due_date,
     quantity, unit_price, total_amount,
     is_verified, verified_by, verified_at, created_by, created_at)
SELECT CONCAT('TMP-OP-', x.id), 'Operating', NULL, x.receipt_no, x.expense_name, x.description,
       NULL, x.payee, ec.id, x.exp_date,
       CASE WHEN x.due_day IS NULL THEN NULL ELSE DATEDIFF(x.month_start + INTERVAL (x.due_day - 1) DAY, x.exp_date) END,
       CASE WHEN x.due_day IS NULL THEN NULL ELSE x.month_start + INTERVAL (x.due_day - 1) DAY END,
       1, x.amount, x.amount,
       IF((x.exp_date < CURDATE() - INTERVAL 21 DAY OR x.exp_date BETWEEN CURDATE() - INTERVAL 6 DAY AND CURDATE() - INTERVAL 3 DAY), 1, 0),
       IF((x.exp_date < CURDATE() - INTERVAL 21 DAY OR x.exp_date BETWEEN CURDATE() - INTERVAL 6 DAY AND CURDATE() - INTERVAL 3 DAY), @admin, NULL),
       IF((x.exp_date < CURDATE() - INTERVAL 21 DAY OR x.exp_date BETWEEN CURDATE() - INTERVAL 6 DAY AND CURDATE() - INTERVAL 3 DAY), LEAST(TIMESTAMP(x.exp_date + INTERVAL 3 DAY, '09:30:00'), NOW()), NULL),
       u.id, LEAST(TIMESTAMP(x.exp_date, '16:30:00'), NOW())
FROM (SELECT t.*, m.month_start,
             CASE WHEN t.day_no = 0 THEN LAST_DAY(m.month_start)
                  ELSE m.month_start + INTERVAL (t.day_no - 1) DAY END AS exp_date
      FROM tmp_operating t
      JOIN (SELECT 0 AS months_ago, CAST(DATE_FORMAT(CURDATE(), '%Y-%m-01') AS DATE) AS month_start
            UNION ALL SELECT 1, CAST(DATE_FORMAT(CURDATE() - INTERVAL 1 MONTH, '%Y-%m-01') AS DATE)
            UNION ALL SELECT 2, CAST(DATE_FORMAT(CURDATE() - INTERVAL 2 MONTH, '%Y-%m-01') AS DATE)
            UNION ALL SELECT 3, CAST(DATE_FORMAT(CURDATE() - INTERVAL 3 MONTH, '%Y-%m-01') AS DATE)) m
        ON m.months_ago = t.months_ago) x
JOIN expense_categories   ec ON ec.name = x.category
JOIN users                u  ON u.username = x.entered_by
WHERE x.exp_date <= CURDATE();

-- What was paid when each operating expense was entered is its first payment (dated the expense date).
INSERT INTO tmp_payments
    (payment_no, expense_transaction_id, payment_date, amount, payment_method_id, reference_no, source, is_initial,
     recorded_by, recorded_at, is_verified, verified_by, verified_at)
SELECT CONCAT('TMP-', e.transaction_no), e.id, e.expense_date, x.paid, pm.id, x.receipt_no, 'LenSync', 1,
       e.created_by, e.created_at, e.is_verified, e.verified_by, e.verified_at
FROM tmp_operating x
JOIN expense_transactions e ON e.transaction_no = CONCAT('TMP-OP-', x.id)
LEFT JOIN payment_methods pm ON pm.name = x.method
WHERE x.paid > 0;

DROP TEMPORARY TABLE tmp_operating;

-- Give every expense its final EXP- number in date order.
CREATE TEMPORARY TABLE tmp_expense_no AS
SELECT id, ROW_NUMBER() OVER (ORDER BY expense_date, created_at, id) AS rn FROM expense_transactions;
UPDATE expense_transactions e
JOIN tmp_expense_no n ON n.id = e.id
SET e.transaction_no = CONCAT('EXP-', LPAD(n.rn, 6, '0'));
DROP TEMPORARY TABLE tmp_expense_no;

-- Likely duplicate purchase: same supplier, amount and date as an earlier one, different source_ref.
UPDATE expense_transactions e
JOIN expense_transactions o
  ON o.source = 'Inventory' AND e.source = 'Inventory'
 AND o.supplier_name = e.supplier_name AND o.total_amount = e.total_amount
 AND o.expense_date = e.expense_date AND o.id < e.id
SET e.is_duplicate = 1,
    e.duplicate_of_id = o.id,
    e.duplicate_note = CONCAT('Same supplier, amount and date as ', o.transaction_no),
    e.is_verified = 0, e.verified_by = NULL, e.verified_at = NULL;

-- Rejected (Phase 11.1): staff1 typed it without a receipt; the administrator sent it back with a reason.
INSERT INTO expense_transactions
    (transaction_no, source, expense_name, description, supplier_name, expense_category_id, expense_date,
     quantity, unit_price, total_amount, is_rejected, rejected_by, rejected_at, rejection_reason, created_by, created_at)
SELECT CONCAT('EXP-', LPAD((SELECT COUNT(*) FROM expense_transactions x) + 1, 6, '0')), 'Operating', 'Prop flowers and ribbons',
       'Studio backdrop props', 'Local flower shop', ec.id, CURDATE() - INTERVAL 1 DAY, 1, 380.00, 380.00,
       1, @admin, NOW(), 'No receipt attached. Attach the receipt and save it again.', @staff1, TIMESTAMP(CURDATE() - INTERVAL 1 DAY, '16:30:00')
FROM expense_categories ec WHERE ec.name = 'Other Operating Expenses';
SET @exp_rejected = LAST_INSERT_ID();
INSERT INTO audit_log (user_id, username, action, table_name, record_id, old_values, new_values, description, machine_name)
VALUES (@admin, 'admin', 'Reject', 'expense_transactions', @exp_rejected, '{"status":"Pending"}',
        '{"status":"Rejected","rejection_reason":"No receipt attached. Attach the receipt and save it again."}',
        'Rejected: No receipt attached. Attach the receipt and save it again.', 'OWNER-LAPTOP');

-- -----------------------------------------------------------------------------------------------------
-- 11b. Payments recorded later in LenSync (Record payment), both verified
-- -----------------------------------------------------------------------------------------------------
-- Partial payment on last month's Electric cooperative bill (₱4,350.00 recorded Unpaid): ₱2,000.00 paid.
INSERT INTO tmp_payments
    (payment_no, expense_transaction_id, payment_date, amount, payment_method_id, reference_no, notes, source, is_initial,
     recorded_by, recorded_at, is_verified, verified_by, verified_at)
SELECT 'TMP-LATER-1', e.id, CURDATE() - INTERVAL 5 DAY, 2000.00, pm.id, 'OR-E-3A', 'Partial payment at the cooperative office',
       'LenSync', 0, @staff1, TIMESTAMP(CURDATE() - INTERVAL 5 DAY, '15:10:00'),
       1, @admin, LEAST(TIMESTAMP(CURDATE() - INTERVAL 4 DAY, '09:00:00'), NOW())
FROM expense_transactions e JOIN payment_methods pm ON pm.name = 'Cash'
WHERE e.source = 'Operating' AND e.supplier_name = 'Electric cooperative' AND e.total_amount = 4350.00;

-- The LED lights bill (₱7,900.00, ₱4,000.00 paid when bought) is paid off: now fully paid.
INSERT INTO tmp_payments
    (payment_no, expense_transaction_id, payment_date, amount, payment_method_id, reference_no, notes, source, is_initial,
     recorded_by, recorded_at, is_verified, verified_by, verified_at)
SELECT 'TMP-LATER-2', e.id, CURDATE() - INTERVAL 12 DAY, 3900.00, pm.id, 'BT-778120', 'Balance paid by bank transfer',
       'LenSync', 0, @admin, TIMESTAMP(CURDATE() - INTERVAL 12 DAY, '11:40:00'),
       1, @admin, TIMESTAMP(CURDATE() - INTERVAL 12 DAY, '11:45:00')
FROM expense_transactions e JOIN payment_methods pm ON pm.name = 'Bank Transfer'
WHERE e.source = 'Inventory' AND e.source_ref = 'IP-05008';

-- Save every payment with its PAY- number in date order. A payment of a likely duplicate isn't verified
-- (the purchase it pays isn't in the books).
INSERT INTO expense_payments
    (payment_no, expense_transaction_id, payment_date, amount, payment_method_id, reference_no, notes, source, source_ref,
     is_initial, recorded_by, recorded_at, is_verified, verified_by, verified_at)
SELECT CONCAT('PAY-', LPAD(ROW_NUMBER() OVER (ORDER BY t.payment_date, t.recorded_at, t.id), 6, '0')),
       t.expense_transaction_id, t.payment_date, t.amount, t.payment_method_id, t.reference_no, t.notes, t.source, t.source_ref,
       t.is_initial, t.recorded_by, t.recorded_at,
       IF(e.is_duplicate = 1, 0, t.is_verified), IF(e.is_duplicate = 1, NULL, t.verified_by), IF(e.is_duplicate = 1, NULL, t.verified_at)
FROM tmp_payments t JOIN expense_transactions e ON e.id = t.expense_transaction_id
ORDER BY t.payment_date, t.recorded_at, t.id;
DROP TEMPORARY TABLE tmp_payments;

-- -----------------------------------------------------------------------------------------------------
-- 12. Journal entries (adjustments go through these so history is never overwritten)
-- -----------------------------------------------------------------------------------------------------
-- JE-000001, Posted: matte photo paper that Inventory filed under Office Supplies -> Photography Supplies.
SET @exp_paper = (SELECT id FROM expense_transactions
                  WHERE source = 'Inventory' AND expense_name = 'Matte photo paper A4, 50 sheets/pack');

INSERT INTO journal_entries (entry_no, entry_date, reference, description, entry_type,
                             related_expense_id, status, created_by, created_at)
SELECT 'JE-000001', CURDATE() - INTERVAL 30 DAY, e.transaction_no,
       CONCAT('Reclassify ', e.transaction_no, ': matte photo paper is a printing material, not an office supply'),
       'Adjustment', e.id, 'Draft', @admin, TIMESTAMP(CURDATE() - INTERVAL 30 DAY, '10:05:00')
FROM expense_transactions e WHERE e.id = @exp_paper;
SET @je1 = LAST_INSERT_ID();

INSERT INTO journal_entry_lines (journal_entry_id, line_no, account_id, description, debit, credit)
SELECT @je1, 1, a.id, 'Move to Photography Supplies', e.total_amount, 0.00
FROM expense_transactions e JOIN ledger_accounts a ON a.code = '5000' WHERE e.id = @exp_paper
UNION ALL
SELECT @je1, 2, a.id, 'Remove from Office Supplies', 0.00, e.total_amount
FROM expense_transactions e JOIN ledger_accounts a ON a.code = '6080' WHERE e.id = @exp_paper;

-- Posting goes through the trigger's balance check (debits = credits).
UPDATE journal_entries
SET status = 'Posted', approved_by = @admin, posted_at = TIMESTAMP(CURDATE() - INTERVAL 30 DAY, '15:40:00')
WHERE id = @je1;

INSERT INTO expense_adjustments (expense_transaction_id, journal_entry_id, adjustment_type,
                                 old_category_id, new_category_id, reason, requested_by, created_at)
SELECT @exp_paper, @je1, 'Reclassification',
       (SELECT id FROM expense_categories WHERE name = 'Office Supplies'),
       (SELECT id FROM expense_categories WHERE name = 'Photography Supplies'),
       'Inventory filed photo paper under Office Supplies; it is used for client prints (cost of services).',
       @admin, TIMESTAMP(CURDATE() - INTERVAL 30 DAY, '10:05:00');

-- JE-000002, Draft (awaiting posting): delivery fare recorded under Other Operating Expenses -> Transportation.
SET @exp_fare = (SELECT id FROM expense_transactions
                 WHERE source = 'Operating' AND expense_name = 'Delivery of prints to client');

INSERT INTO journal_entries (entry_no, entry_date, reference, description, entry_type,
                             related_expense_id, status, created_by, created_at)
SELECT 'JE-000002', CURDATE() - INTERVAL 4 DAY, e.transaction_no,
       CONCAT('Reclassify ', e.transaction_no, ': delivery fare belongs under Transportation'),
       'Adjustment', e.id, 'Draft', @admin, TIMESTAMP(CURDATE() - INTERVAL 4 DAY, '11:20:00')
FROM expense_transactions e WHERE e.id = @exp_fare;
SET @je2 = LAST_INSERT_ID();

INSERT INTO journal_entry_lines (journal_entry_id, line_no, account_id, description, debit, credit)
SELECT @je2, 1, a.id, 'Move to Transportation', e.total_amount, 0.00
FROM expense_transactions e JOIN ledger_accounts a ON a.code = '6050' WHERE e.id = @exp_fare
UNION ALL
SELECT @je2, 2, a.id, 'Remove from Other Operating Expenses', 0.00, e.total_amount
FROM expense_transactions e JOIN ledger_accounts a ON a.code = '6990' WHERE e.id = @exp_fare;

INSERT INTO expense_adjustments (expense_transaction_id, journal_entry_id, adjustment_type,
                                 old_category_id, new_category_id, reason, requested_by, created_at)
SELECT @exp_fare, @je2, 'Reclassification',
       (SELECT id FROM expense_categories WHERE name = 'Other Operating Expenses'),
       (SELECT id FROM expense_categories WHERE name = 'Transportation'),
       'Fare for delivering prints is a transportation expense.',
       @admin, TIMESTAMP(CURDATE() - INTERVAL 4 DAY, '11:20:00');

-- -----------------------------------------------------------------------------------------------------
-- 12b. Fixed asset: the camera bought 3 months ago (₱68,000.00, at or above the ₱10,000.00 threshold) was
--      capitalised: it is out of the Income Statement and depreciated straight-line instead
--      (cost ₱68,000.00, salvage ₱8,000.00, 36 months: ₱1,666.67 a month, the last cent evened out).
--      Depreciation was run and posted for the two months since (JE-000003, JE-000004).
-- -----------------------------------------------------------------------------------------------------
SET @exp_camera = (SELECT id FROM expense_transactions WHERE source = 'Inventory' AND source_ref = 'IP-05000');
SET @acc_asset  = (SELECT id FROM ledger_accounts WHERE code = '1500');
SET @acc_accum  = (SELECT id FROM ledger_accounts WHERE code = '1510');
SET @acc_dep    = (SELECT id FROM ledger_accounts WHERE code = '6095');

INSERT INTO fixed_assets (asset_no, asset_name, asset_category, expense_transaction_id, purchase_date, cost, salvage_value,
                          useful_life_months, depreciation_start, asset_account_id, accumulated_account_id, expense_account_id,
                          notes, created_by, created_at)
SELECT 'FA-000001', e.expense_name, 'Camera', e.id, e.expense_date, e.total_amount, 8000.00, 36,
       CAST(DATE_FORMAT(e.expense_date + INTERVAL 1 MONTH, '%Y-%m-01') AS DATE), @acc_asset, @acc_accum, @acc_dep,
       'Main studio camera', @admin, TIMESTAMP(e.expense_date + INTERVAL 2 DAY, '09:00:00')
FROM expense_transactions e WHERE e.id = @exp_camera;
SET @fa1 = LAST_INSERT_ID();

-- Month 1 (two months ago): 60,000.00 x 1/36 = 1,666.67
SET @m = CAST(DATE_FORMAT(CURDATE() - INTERVAL 2 MONTH, '%Y-%m-01') AS DATE);
SET @amt = 1666.67;
INSERT INTO journal_entries (entry_no, entry_date, reference, description, entry_type, status, created_by, created_at)
VALUES ('JE-000003', LAST_DAY(@m), CONCAT('DEP-', DATE_FORMAT(@m, '%Y-%m')),
        CONCAT('Depreciation for ', DATE_FORMAT(@m, '%M %Y'), ' (1 asset, straight-line)'), 'Depreciation', 'Draft',
        @admin, TIMESTAMP(LAST_DAY(@m) + INTERVAL 2 DAY, '09:00:00'));
SET @je = LAST_INSERT_ID();
INSERT INTO journal_entry_lines (journal_entry_id, line_no, account_id, description, debit, credit) VALUES
(@je, 1, @acc_dep,   CONCAT('FA-000001 Mirrorless camera body with 24-70mm lens: ', DATE_FORMAT(@m, '%b %Y')), @amt, 0.00),
(@je, 2, @acc_accum, CONCAT('Accumulated depreciation, ', DATE_FORMAT(@m, '%M %Y')), 0.00, @amt);
INSERT INTO depreciation_runs (period_month, journal_entry_id, total_amount, created_by, created_at)
VALUES (@m, @je, @amt, @admin, TIMESTAMP(LAST_DAY(@m) + INTERVAL 2 DAY, '09:00:00'));
INSERT INTO depreciation_run_lines (run_id, fixed_asset_id, months_covered, amount) VALUES (LAST_INSERT_ID(), @fa1, 1, @amt);
UPDATE journal_entries SET status = 'Posted', approved_by = @admin,
       posted_at = TIMESTAMP(LAST_DAY(@m) + INTERVAL 3 DAY, '16:00:00') WHERE id = @je;

-- Month 2 (last month): 60,000.00 x 2/36 = 3,333.33, less 1,666.67 already = 1,666.66
SET @m = CAST(DATE_FORMAT(CURDATE() - INTERVAL 1 MONTH, '%Y-%m-01') AS DATE);
SET @amt = 1666.66;
INSERT INTO journal_entries (entry_no, entry_date, reference, description, entry_type, status, created_by, created_at)
VALUES ('JE-000004', LAST_DAY(@m), CONCAT('DEP-', DATE_FORMAT(@m, '%Y-%m')),
        CONCAT('Depreciation for ', DATE_FORMAT(@m, '%M %Y'), ' (1 asset, straight-line)'), 'Depreciation', 'Draft',
        @admin, LEAST(TIMESTAMP(LAST_DAY(@m) + INTERVAL 1 DAY, '09:00:00'), NOW()));
SET @je = LAST_INSERT_ID();
INSERT INTO journal_entry_lines (journal_entry_id, line_no, account_id, description, debit, credit) VALUES
(@je, 1, @acc_dep,   CONCAT('FA-000001 Mirrorless camera body with 24-70mm lens: ', DATE_FORMAT(@m, '%b %Y')), @amt, 0.00),
(@je, 2, @acc_accum, CONCAT('Accumulated depreciation, ', DATE_FORMAT(@m, '%M %Y')), 0.00, @amt);
INSERT INTO depreciation_runs (period_month, journal_entry_id, total_amount, created_by, created_at)
VALUES (@m, @je, @amt, @admin, LEAST(TIMESTAMP(LAST_DAY(@m) + INTERVAL 1 DAY, '09:00:00'), NOW()));
INSERT INTO depreciation_run_lines (run_id, fixed_asset_id, months_covered, amount) VALUES (LAST_INSERT_ID(), @fa1, 1, @amt);
UPDATE journal_entries SET status = 'Posted', approved_by = @admin,
       posted_at = LEAST(TIMESTAMP(LAST_DAY(@m) + INTERVAL 1 DAY, '16:00:00'), NOW()) WHERE id = @je;

-- -----------------------------------------------------------------------------------------------------
-- 13. Number sequences (next REV- / EXP- / JE- to hand out)
-- -----------------------------------------------------------------------------------------------------
INSERT INTO document_sequences (doc_type, prefix, next_no, pad_length)
SELECT 'REV', 'REV-', COUNT(*) + 1, 6 FROM revenue_transactions
UNION ALL SELECT 'EXP', 'EXP-', COUNT(*) + 1, 6 FROM expense_transactions
UNION ALL SELECT 'JE',  'JE-',  COUNT(*) + 1, 6 FROM journal_entries
UNION ALL SELECT 'PAY', 'PAY-', COUNT(*) + 1, 6 FROM expense_payments
UNION ALL SELECT 'FA',  'FA-',  COUNT(*) + 1, 6 FROM fixed_assets
UNION ALL SELECT 'RPT', 'RPT-', COUNT(*) + 1, 6 FROM report_history;

-- -----------------------------------------------------------------------------------------------------
-- 14. Accounting periods: this month and the 3 before it. The oldest is Closed (read-only),
--     so the closed-period rule can be tested. Done last: rows can't be added to a closed period.
-- -----------------------------------------------------------------------------------------------------
INSERT INTO accounting_periods (period_name, start_date, end_date, status)
SELECT DATE_FORMAT(m.month_start, '%M %Y'), m.month_start, LAST_DAY(m.month_start), 'Open'
FROM (SELECT CAST(DATE_FORMAT(CURDATE() - INTERVAL k.n MONTH, '%Y-%m-01') AS DATE) AS month_start
      FROM (SELECT 0 AS n UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3) k) m
ORDER BY m.month_start;

UPDATE accounting_periods
SET status = 'Closed', closed_by = @admin,
    closed_at = TIMESTAMP(LAST_DAY(start_date) + INTERVAL 5 DAY, '17:00:00'),
    notes = 'Closed after month-end review (sample data)'
WHERE start_date = CAST(DATE_FORMAT(CURDATE() - INTERVAL 3 MONTH, '%Y-%m-01') AS DATE);

-- -----------------------------------------------------------------------------------------------------
-- 14b. User Management samples (Phase 8): a sign-up waiting for approval (with its notification and
--      audit row), a week of log-in history (two wrong passwords for staff2, an unknown username) and
--      one session still open on the front-desk PC.
-- -----------------------------------------------------------------------------------------------------
INSERT INTO users (id, full_name, username, email, contact_no, password_hash, role, status,
                   must_change_password, password_changed_at, terms_accepted_at, created_by, created_at) VALUES
(4, 'Andrea Cruz', 'staff3', 'staff3@example.com', '09171230003',
    '$2a$11$xV4Hw/DN6GuDUOTbSjr/.u/YpkL9MOI0BaEdFsRtJXmLs/delizVu',
    'Staff', 'Pending', 0, NOW() - INTERVAL 2 DAY, NOW() - INTERVAL 2 DAY, NULL, NOW() - INTERVAL 2 DAY);

INSERT INTO audit_log (user_id, username, action, table_name, record_id, new_values, description, machine_name, created_at)
VALUES (4, 'staff3', 'Sign Up', 'users', 4,
        '{"full_name":"Andrea Cruz","username":"staff3","email":"staff3@example.com","role":"Staff","status":"Pending"}',
        'Self sign-up, waiting for approval', 'FRONT-DESK-PC', NOW() - INTERVAL 2 DAY);

INSERT INTO notifications (notification_type, title, message, related_table, related_id, target_role, dedupe_key, created_at)
VALUES ('System', 'New account waiting for approval', 'Andrea Cruz (staff3) signed up and needs an administrator''s approval.',
        'users', 4, 'Administrator', 'signup:4', NOW() - INTERVAL 2 DAY);

INSERT INTO user_sessions (id, user_id, session_token, machine_name, started_at, last_activity_at, ended_at, end_reason) VALUES
(1, @admin,  SHA2('seed-session-1', 256), 'OWNER-LAPTOP',  NOW() - INTERVAL 6 DAY - INTERVAL 3 HOUR, NOW() - INTERVAL 6 DAY - INTERVAL 1 HOUR, NOW() - INTERVAL 6 DAY - INTERVAL 1 HOUR, 'Logout'),
(2, @staff1, SHA2('seed-session-2', 256), 'FRONT-DESK-PC', NOW() - INTERVAL 3 DAY - INTERVAL 8 HOUR, NOW() - INTERVAL 3 DAY - INTERVAL 2 HOUR, NOW() - INTERVAL 3 DAY - INTERVAL 2 HOUR, 'Auto Logout'),
(3, @staff2, SHA2('seed-session-3', 256), 'EDITING-PC',    NOW() - INTERVAL 1 DAY - INTERVAL 5 HOUR, NOW() - INTERVAL 1 DAY - INTERVAL 1 HOUR, NOW() - INTERVAL 1 DAY - INTERVAL 1 HOUR, 'Logout'),
(4, @staff1, SHA2('seed-session-4', 256), 'FRONT-DESK-PC', NOW() - INTERVAL 2 HOUR,                    NOW() - INTERVAL 5 MINUTE,              NULL, NULL);

INSERT INTO login_history (user_id, username, event_type, session_id, machine_name, details, occurred_at) VALUES
(@admin,  'admin',   'Login',        1, 'OWNER-LAPTOP',  NULL,                      NOW() - INTERVAL 6 DAY - INTERVAL 3 HOUR),
(@admin,  'admin',   'Logout',       1, 'OWNER-LAPTOP',  NULL,                      NOW() - INTERVAL 6 DAY - INTERVAL 1 HOUR),
(@staff1, 'staff1',  'Login',        2, 'FRONT-DESK-PC', NULL,                      NOW() - INTERVAL 3 DAY - INTERVAL 8 HOUR),
(@staff1, 'staff1',  'Auto Logout',  2, 'FRONT-DESK-PC', NULL,                      NOW() - INTERVAL 3 DAY - INTERVAL 2 HOUR),
(NULL,    'staf2',   'Failed Login', NULL, 'EDITING-PC', 'Unknown username',        NOW() - INTERVAL 1 DAY - INTERVAL 6 HOUR),
(@staff2, 'staff2',  'Failed Login', NULL, 'EDITING-PC', 'Wrong password (1 of 5)', NOW() - INTERVAL 1 DAY - INTERVAL 6 HOUR + INTERVAL 1 MINUTE),
(@staff2, 'staff2',  'Login',        3, 'EDITING-PC',    NULL,                      NOW() - INTERVAL 1 DAY - INTERVAL 5 HOUR),
(@staff2, 'staff2',  'Logout',       3, 'EDITING-PC',    NULL,                      NOW() - INTERVAL 1 DAY - INTERVAL 1 HOUR),
(@staff2, 'staff2',  'Failed Login', NULL, 'EDITING-PC', 'Wrong password (1 of 5)', NOW() - INTERVAL 3 HOUR),
(@staff1, 'staff1',  'Login',        4, 'FRONT-DESK-PC', NULL,                      NOW() - INTERVAL 2 HOUR);

UPDATE users SET last_login_at = NOW() - INTERVAL 6 DAY - INTERVAL 3 HOUR WHERE id = @admin;
UPDATE users SET last_login_at = NOW() - INTERVAL 2 HOUR WHERE id = @staff1;
UPDATE users SET last_login_at = NOW() - INTERVAL 1 DAY - INTERVAL 5 HOUR, failed_login_attempts = 1 WHERE id = @staff2;

-- -----------------------------------------------------------------------------------------------------
-- 15. Audit trail entry for the seed itself
-- -----------------------------------------------------------------------------------------------------
INSERT INTO audit_log (user_id, username, action, table_name, record_id, description, machine_name)
VALUES (NULL, 'system', 'Seed', NULL, NULL, 'Default settings, logins and sample data loaded by database/seed.sql', @@hostname);

-- -----------------------------------------------------------------------------------------------------
-- Summary (shown after running)
-- -----------------------------------------------------------------------------------------------------
SELECT 'users' AS table_name, COUNT(*) AS row_count FROM users
UNION ALL SELECT 'billing_payments (staging)',     COUNT(*) FROM billing_payments
UNION ALL SELECT 'inventory_purchases (staging)',  COUNT(*) FROM inventory_purchases
UNION ALL SELECT 'revenue_transactions',           COUNT(*) FROM revenue_transactions
UNION ALL SELECT 'expense_transactions',           COUNT(*) FROM expense_transactions
UNION ALL SELECT 'expense_payments',               COUNT(*) FROM expense_payments
UNION ALL SELECT 'fixed_assets',                   COUNT(*) FROM fixed_assets
UNION ALL SELECT 'journal_entries',                COUNT(*) FROM journal_entries
UNION ALL SELECT 'customers',                      COUNT(*) FROM customers
UNION ALL SELECT 'accounting_periods',             COUNT(*) FROM accounting_periods;
