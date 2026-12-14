# Revision 4 decisions

Decided 2026-12-14. The client accepted every recommended answer in `REVISION_4_AUDIT.md` (section 4).
This file says **what** was decided; the audit has the reasons and the affected files, and `PHASES.md` › Phase 11 has
the work. Where this file and `SPEC.md` disagree, this file wins.

Item numbers are the client's own: S1–S3, then 1–17.

## Words used

| Word | Meaning |
|---|---|
| **Pending** | Waiting for the admin. Doesn't count in any total. |
| **Approved** | Checked by the admin. Counts from now on. (Called "Verified" before this revision.) |
| **Rejected** | Sent back by the admin with a reason. Doesn't count. |
| **Posted** | Journal entries only. They keep Draft / Posted / Void. |

---

## S1. Staff dashboard

- Staff get their own layout: Today's Overview, My Recent Transactions (with status), Notifications and two Today charts.
- **Revenue Today** shows the approved total, with the pending amount under it, for example "₱0.00 · ₱3,500.00 pending".
  Pending is never added to the total.
- "My Journal Entries" becomes **"My expenses waiting for approval"**, because staff can't create journal entries.
- "My" means operating expenses the person typed and bill payments they recorded, not automatic imports.
- The Today revenue and expenses chart has two bars. LenSync stores the date of a payment, not the hour.
- Net Income is not shown to staff, and not loaded for them.

## S2. The admin verifies

- Only the admin approves or rejects, for **everything**: revenue, expenses (operating and Inventory) and bill payments.
  Staff can't verify anything.
- Rejecting needs a reason, and staff can see it.
- The statuses are Pending, Approved and Rejected.
- Records that staff verified before this revision stay Approved.

## S3. Staff editing and deleting

- Staff may edit only **their own** operating expense, and only while it is Pending or Rejected.
- Editing a Rejected expense sends it back to Pending.
- Deleting stays admin-only.
- Staff can't flag an Approved record as a duplicate. They can still flag a Pending one.
- There is no separate "request a change" form.

## 1. Credit terms

- Each record keeps its credit terms in days, shown as "n/30".
- **Due date = transaction date + terms.** For revenue, the transaction date is the invoice date.
- **Revenue:** Billing sends the terms. If it sends none, LenSync uses the default from Settings (30 days).
- **Expenses:** the person adding an operating expense types the days, and LenSync fills in the due date.
- Older records get the default terms. A due date is filled in only where there was none, and records in closed months
  stay as they are. _(Changed by the user for Phase 11.3; the first answer was "older records stay without terms".)_
- Terms affect only due dates and overdue amounts, never report totals.

## 2. Receivables and Payables screens

- The Revenue (Income) screen becomes **Receivables**. The Expenses screen becomes **Payables**.
- Each opens on an **Outstanding** tab (unpaid only, with due dates). An **All transactions** tab is beside it.
- Financial reports keep the accounting words Revenue and Expenses.

## 3. "Salaries" category

- "Salaries and Wages" becomes **"Salaries"**, both as the expense category and as ledger account 6040.
- No amounts change. Reports already saved keep the old name.

## 4. Clear and Cancel

- Remove **Clear** from input forms only. The only one is on Add Operating Expense ("Reset" when editing).
- Clear stays on search and filters.
- Ask **"Are you sure you want to cancel?"** only when something was typed or changed, on Cancel **and** on closing with X.

## 5. Second report and dashboard click

- Add a detailed **Revenue vs Expenses** report beside the Income Statement.
- Its totals must equal the Income Statement and the dashboard for the same dates.
- Clicking the dashboard's revenue and expenses chart opens it, for the admin only. For staff the chart isn't a link.
- Opening it by a click only shows it. It is saved to the report history only with Generate.

## 6. Security column in Users

- Remove the **Security** column from the users list.
- Locked accounts and failed tries stay visible in View user, the Locked tile and the Locked filter.
- The "Login & security" tab stays.

## 7. Settings > Accounting

- Remove the section. Two smaller ones replace it: **Categories** and **Accounting periods**.
- The fiscal year moves to General, and the equipment threshold moves to Fixed Assets.
- The Cash/Accrual choice and the tax fields are hidden. Reports always use Cash, and nothing uses the tax fields yet.

## 8. System information: delete or keep

- **Keep it.** It shows things that change, such as database status, last backup and the time.
- Fixed details, such as the .NET version, are removed.

## 9. Camera icon

- Remove it from the sidebar (above the user's initials), the login screen and the logo preview in Settings.
- A studio logo, once uploaded, still shows in those places.
- The small camera icons beside Fixed Assets change to a different icon.

## 10. "Open items" label

- Remove the label from the Needs attention tile.
- The message "Alerts are off (Settings > Notifications)" stays.

## 11. Top services

- The dashboard shows at most **3** services, titled "Top 3 services".
- The breakdowns on the Receivables screen don't change.

## 12. Quick actions

- Remove the tile. Needs attention takes the free space.
- Every action is still available from its own screen.

## 13. Auto-logout

- Remove it **completely**: the setting and the feature.
- Old "Auto Logout" rows stay in the login history.
- An admin can still end someone's session.
- Staff should log out on a shared PC. Otherwise records are saved under the wrong person's name.

## 14. Activity under Users

- Add a filter above the activity log: **Add / Edit / Delete / Other**.
- Settings > Audit Trail uses the same screen, so it gets the filter too.

## 15. System information: auto update

- The section refreshes by itself when it opens and every minute while it is open. The Refresh button is removed.
- This doesn't mean LenSync installs its own updates.

## 16. Backup and restore

- A backup is **one `.lensync` file** that still contains the database **and** the receipts and attachments.
- Old `.zip` backups can still be restored.

## 17. "Remember me"

- Remove the switch from the login screen, along with any username it saved earlier.

---

## Follow-up decisions

Not covered by the client's answers; the proposed answers were accepted on 2026-12-14.

- **A.** Staff may still remove a duplicate flag. The record goes back to Pending, so the admin still decides.
- **B.** A rejected import stays Rejected and out of the totals. The admin can approve it later.
- **C.** A rejected bill payment is final. It stays as a record and stops counting, so the correct payment can be recorded.
- **D.** An Inventory purchase keeps the due date Inventory sends. If there is none, it has no terms.
  (New imports. Purchases already in LenSync got the default terms in migration 007, like every older record.)

## Still open

- **E.** The new staff dashboard mockup isn't in `docs/mockups/` yet. It is needed before 11.7.
