# Phase 8 tests: User Management and My Account

One new suite (`tools/tests/Phase8Tests.vb`), GoalsTests §5 updated, every earlier suite re-run, and
screenshots. Everything runs on the **test** database `lensync_accounting_test` (rebuilt from `schema.sql` +
`seed.sql` before each suite); the suites refuse to run against the dev database `lensync_accounting_db`.

## How to run

| What | Command (from the repo root, in PowerShell) |
|---|---|
| All automated tests | `powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1` |
| Phase 8 only | `... tools\tests\run.ps1 -Only Phase8Tests` (add `-NoBuild` to skip the build) |
| Screenshots | `powershell -ExecutionPolicy Bypass -File tools\render\run.ps1` (all), or `-Only` with the job names below |

`Phase8Tests` was added to run.ps1's default list (and the suites now compile against `BCrypt-Net-Next.dll`
so a test can check a stored hash).

**Last run (2026-12-08):** Phase 4 50, Phase 5 76, Phase 6 44, Phase 7 105, Phase 7.5 96, **Phase 8 85**, Goals 31:
**487 checks, 0 failures**. Before Phase 8: 399 checks, 0 failures.

## What changed in the database (migration 003)

`database/migrations/2026-12-08/003_user_management_guards.sql` (also in `schema.sql` §9). No table changes, only two
triggers, the database's own safety net for the rules the app checks:

- `trg_users_bu`: refuses an update that leaves no active, non-deleted administrator (status away from
  Active, role away from Administrator, or `is_deleted = 1` on the last one); a deleted user needs
  `deleted_by` / `deleted_at`; a deleted user can't be un-deleted.
- `trg_users_bd`: users are never hard-deleted.

`seed.sql` gained sample data for the new screens (section 14b): `staff3` (Andrea Cruz) signed up and is
**Pending** (with its notification and Sign Up audit row), a week of `login_history` (two wrong passwords for
staff2, an unknown username), and one open session for staff1 on FRONT-DESK-PC. The seeded counts are
4 users: 3 Active, 1 Pending, 1 open session.

## Automated cases (`tools/tests/Phase8Tests.vb`, 85 checks)

| # | Area | What is checked |
|---|---|---|
| 1 | Role refusals | As staff, all 15 `UserManagementRepository` calls (LoadPage, GetUser, AddUser, UpdateUser making themselves admin, Approve, Deactivate admin, Unlock, ResetPassword, DeleteUser, EndSession, sessions, login history, reset requests, SearchAudit, audit options) throw `UserActionException` "…administrator…"; the users table and audit_log are unchanged afterwards. `AppScreens`: Users admin-only, My Account open to staff, both Phase 0. `ucUserManagement.IsAllowed` false for staff; the activity-log, users and login-history exports have `RequiresAdmin` and `SourceTable` = audit_log / users / login_history, and `ExportService.CheckAllowed` refuses staff |
| 2 | Add user | seed counts (4 total, 3 active, 1 pending, 1 session); generated temporary passwords meet the rules (50 of 50, 12+ characters); refused: bad email / username / contact, taken username / email, unknown role, starting Suspended, weak password, password containing the username; saved Active Staff with `must_change_password = 1`, `created_by` / `approved_by` = admin and a BCrypt hash that verifies; Add audit row without the password; the new user logs in with `MustChangePassword` and changing it clears the flag |
| 3 | Status actions | a Pending sign-up can't log in; Activate on Pending is refused (use Approve); Approve → Active, `approved_by` / `approved_at`, the `signup:` notification marked read, audit Pending → Active; approving twice refused; the user can log in; Suspend ends the open seeded session (Ended by Admin, `ended_by`, a Session Ended log-in row) and keeps the reason in the audit description; suspended / inactive accounts get the right log-in refusal; Suspend needs an Active account; Activate and Deactivate |
| 4 | Edit | only changed fields are audited (`{"full_name":"Mia Santos"}` → `{"full_name":"Mia S. Santos"}`); saving without changes writes nothing; another account's email and moving back to Pending are refused; the admin can't change their own role or status |
| 5 | Last administrator | the admin can't deactivate, suspend, delete or reset their own account; the triggers refuse direct SQL that deactivates, demotes or soft-deletes the only active administrator; with a second administrator (owner2) the first can be deactivated; the first admin's **stale** window (Session still says admin, the database says inactive) is refused ("no longer an active administrator"); owner2, now alone, can't be suspended by direct SQL and can't demote itself; after re-activating admin, admin demotes owner2 |
| 6 | Unlock / reset | staff2 locks after the configured wrong passwords and is refused while locked; the list shows Locked = 1 and the Locked filter; Unlock clears `is_locked`, `locked_at`, `failed_login_attempts` (audit is_locked true → false); unlocking again refused; staff2 logs in; Reset refuses a weak password; Reset sets `must_change_password = 1`, unlocks, stores a verifying BCrypt hash and ends staff2's open session; the audit row holds neither the password nor the hash; the old password stops working, the temporary one logs in with `MustChangePassword` |
| 7 | Sessions | a live session: the watcher's `CheckSession` says stay; it is listed as open; End session → ended (Ended by Admin) and the watcher says log out; a Session Ended log-in row and an End Session audit row; ending again refused; the watcher also logs out on a role change, a non-Active status or a deleted account; the admin can't end their own session |
| 8 | Soft delete | the row stays with `is_deleted = 1`, `deleted_by`, `deleted_at`, status Inactive; its open session is ended; its audit and log-in rows still point at it; it can't log in and the log-in lookup doesn't find it; username and email stay taken; a deleted account can't be edited, activated, reset or deleted again; hidden from All, listed under Deleted; the triggers refuse a hard DELETE and un-deleting |
| 9 | Audit and activity log | no audit row anywhere holds a BCrypt hash or `password_hash`, nor the temporary password; every kind of user change (Add, Approve, Suspend, Activate, Deactivate, Edit, Unlock, Reset Password, End Session, Delete) has an audit row on table users; SearchAudit by user + action + date = independent SQL; by text; the date range (the seeded Sign Up 2 days ago); the limit sets `Truncated`; `UserRules.ValueChanges` pairs old → new; `ParseFlatJson` reads back `ToJson` (quotes, backslash, newline, number, null); login history by event + text |
| 10 | My Account | GetMyAccount is the caller's own row; profile refuses a bad or taken email; saves name / email / contact (role, username untouched, Session updated) with an Edit audit row by staff1 holding only the changed fields; change password refuses a wrong current password, a weak one, a mismatch and the same password; saves a BCrypt hash with a Change Password audit row; the new password logs in and the old one doesn't |

## GoalsTests §5 (goal 9)

The Users placeholder check was replaced by the real screen: `ucUserManagement.IsAllowed` is false for staff,
`UserManagementRepository.LoadPage` refuses them, and staff reach My Account (`AccountService.GetMyAccount`
returns their own row). Settings is still the placeholder (Phase 9). GoalsTests goes from 28 to 31 checks.
`docs/ACCOUNTING_GOALS.md` goal 9: Users PASS with the real screen; Settings still PENDING (Phase 9).

## Screenshots (`tools/render/run.ps1`, written to `tools/render/out/`, not committed)

All at 1366 × 697 or 1920 × 1001 content (1366×768 / 1920×1080 windows less the taskbar and title bar).

| Job | What it shows |
|---|---|
| admin_1366_users, admin_1920_users | Registered users: 4 tiles (Pending highlighted), filters, grid with status pills; no clipped columns at 1366 |
| admin_1366_users_pending | the Pending sign-up selected: the Approve button appears |
| admin_1366_users_actions | the Actions menu for staff2 (Approve / Activate greyed for an Active account) |
| admin_1366_users_export | Export menu: activity log, users list, login history |
| admin_1366_users_security, admin_1920_users_security | open sessions (End session), login history with failed attempts in red |
| admin_1366_users_activity, admin_1920_users_activity | activity log with filters and the old → new grid |
| staff_1366_users_refused, staff_1920_users_refused | staff opening Users: "Administrators only" warning, the dashboard stays |
| staff_1366_account, staff_1920_account, admin_1366_account, admin_1920_account | My Account: Profile, Account (read only), Change password; fits 1366 × 697 without scrolling |
| admin_1366_settings_account | Settings placeholder with "Open My Account" (the admin's way there until Phase 9) |
| admin_dlg_user_add / _edit / _view, admin_1920_dlg_user_view | frmUserEditor in each mode (View: read-only + log-in and security details) |
| admin_dlg_resetpw | Reset password dialog with a generated temporary password and the strength meter |

## Not automated (checked by hand / by reading the code)

- The session watcher's actual log-out on a second PC (timer → `FinishLogout(EndedByAdmin)` → login screen
  message). The decision it uses (`SessionState.MustLogOut`) and the database read (`CheckSession`) are tested
  in §7; the timer itself only calls them.
- Clipboard copy of the temporary password (needs a desktop session; a busy clipboard is caught and the
  password is still shown).
