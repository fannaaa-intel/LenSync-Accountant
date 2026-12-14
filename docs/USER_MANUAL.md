# LenSync user manual

LenSync is the accounting system for your photo studio. It keeps track of the money that comes in
(payments from your Billing System), the money that goes out (purchases from your Inventory System and
the studio's running costs such as rent, electricity and salaries), and turns them into reports you can
print or send.

This manual is for the **studio owner** (the *Administrator*) and the **staff**. Each section says who
can use that part of LenSync.

**Contents**

1. [Getting started](#1-getting-started)
2. [Logging in, and a forgotten password](#2-logging-in-and-a-forgotten-password)
3. [Finding your way around](#3-finding-your-way-around)
4. [Dashboard](#4-dashboard)
5. [Receivables](#5-receivables)
6. [Payables](#6-payables)
7. [Financial Reports](#7-financial-reports)
8. [User Management](#8-user-management)
9. [Settings](#9-settings)
10. [My Account](#10-my-account)
11. [Troubleshooting](#11-troubleshooting)
12. [Glossary](#12-glossary)

---

## 1. Getting started

*Done once, by the owner or whoever installs LenSync.*

LenSync keeps its records in a **MySQL database** on the studio's computer. The database runs inside
**XAMPP**, a free program.

### 1.1 Start MySQL

1. Open the **XAMPP Control Panel**.
2. Click **Start** next to **MySQL**. The word *MySQL* turns green.
3. Leave XAMPP running whenever you use LenSync. (In XAMPP's settings you can make MySQL start by itself
   when Windows starts.)

### 1.2 Create the LenSync database

LenSync comes with two files for this. Open the `database` folder, then `full_install`, then the folder with the
newest date:

| File | What it does |
|---|---|
| `schema.sql` | Creates the empty database `lensync_accounting_db` and its tables. |
| `seed.sql` | Fills it with the starting setup **and example data** (see 1.3). |

1. In the XAMPP Control Panel, click **Admin** next to MySQL. phpMyAdmin opens in your browser.
2. Click **Import**, choose `schema.sql`, and click **Import** (at the bottom of the page).
3. Do the same with `seed.sql`.

> Running these files again **replaces everything** in the database with the starting data. Don't run
> them again once the studio is using LenSync; use a backup instead (section 9.7).

### 1.3 What the example data contains

So that you can try every screen straight away, a new LenSync starts with about three months of example
records, dated up to the day you created the database:

- **Logins** (change the passwords when you start, see 1.4):

  | Username | Password | Role | Notes |
  |---|---|---|---|
  | `admin` | `Admin@123` | Administrator (owner) | Asked to choose a new password at the first login |
  | `staff1` | `Staff@123` | Staff | |
  | `staff2` | `Staff@123` | Staff | |
  | `staff3` | `Staff@123` | Staff | A sign-up still waiting for the owner's approval: can't log in yet |

- **Studio details**: the placeholder name *My Photo Studio*, Aparri, Cagayan. Put your own in
  Settings > General.
- **Categories**: income categories (photography services, photo packages, prints and photo products…),
  expense categories (rent, electricity, water, internet, salaries, photography supplies…), services and
  packages with prices, payment methods (cash, GCash, bank transfer…) and suppliers.
- **Billing and Inventory examples**: about 140 customer payments and 25 supplier purchases, as if they
  came from your Billing and Inventory Systems. The last two days' worth are left waiting, so you can see
  LenSync bring them in.
- **Monthly running costs**: rent, utilities, salaries and others, some paid and some still owed.
- **Examples of every situation**: payments still to approve, a rejected expense, a likely duplicate payment and purchase, two
  journal entries (one posted, one waiting), bill payments made later, a camera recorded as equipment and
  depreciated, and four monthly accounting periods (the oldest one already closed).
- **User examples**: a week of log-in history and a sign-up waiting for approval.

When you are ready to use LenSync for real, ask whoever set it up to connect it to your Billing and
Inventory Systems and to start from a clean database.

### 1.4 First login

1. Start LenSync and log in as `admin` / `Admin@123`.
2. LenSync asks for a **new password** straight away. Choose one only you know.
3. Go to **Settings > General** and enter your studio's name, address, contact details and logo
   (section 9.1). They appear on the login screen, at the top of every screen, and on every report and
   printout.
4. Ask each staff member to log in and change their password in **My Account** (section 10), or set up
   their own accounts in **User Management** (section 8).

---

## 2. Logging in, and a forgotten password

*Everyone.*

![The login screen](manual/images/login.png)

1. Type your **username** and **password**, and click **Log in**.
2. Too many wrong passwords lock the account for a while; the owner can unlock it in User Management.

**New staff member?** Click **Create an account**, fill in the form and wait: the owner has to approve the
account in User Management before you can log in.

### Forgot your password?

1. On the login screen, click **Forgot password?**
2. Enter your **username or email**. LenSync emails you a **6-digit code**.
3. Type the code. It works **once** and only for **10 minutes**; click **Resend code** for a new one.
4. Choose a new password.

> If the studio hasn't set up email yet (Settings > Email), LenSync shows the code on screen instead and
> says so in a yellow note. Ask the owner to set up email before the studio relies on this.

The owner can also give you a temporary password from User Management (section 8).

---

## 3. Finding your way around

The **navy bar on the left** (the sidebar) takes you to each screen:

| Button | Administrator | Staff |
|---|:-:|:-:|
| Dashboard | ✓ | ✓ |
| Receivables | ✓ | ✓ |
| Payables | ✓ | ✓ |
| Reports | ✓ | — |
| Users | ✓ | — |
| Settings | ✓ | — |
| My Account | (inside Settings) | ✓ |
| Logout | ✓ | ✓ |

Staff don't see Reports, Users or Settings. If a staff member reaches one of them some other way, LenSync
says *"Administrators only"* and stays on the dashboard.

> LenSync doesn't log you out by itself. On a shared computer, click **Logout** when you leave: whatever is
> entered next is saved under the name that is logged in.

Every list can be **exported** to Excel or PDF, or printed, with the **Export** button. Staff can export
Receivables and Payables; the other exports are for the owner.

If you typed something in a form and then click **Cancel** or close it, LenSync asks *"Are you sure you want to
cancel?"* so nothing is lost by accident.

### 3.1 Pending, Approved, Rejected

Every payment, expense and bill payment has one of these statuses. Only the **owner** can approve or reject.
Staff can see the status and, for a rejected record, the reason.

| Status | What it means | Counts in totals? |
|---|---|:-:|
| **Pending** | Waiting for the owner to check it. Every new record starts here. | No |
| **Approved** | The owner checked it against the receipt or bank record. | **Yes** |
| **Rejected** | The owner sent it back, with a reason. | No |

---

## 4. Dashboard

*Administrator and Staff. Each has their own dashboard.*

The dashboard is the first screen after you log in. **Search** (at the top) finds any transaction by number,
invoice, customer or supplier.

### 4.1 The owner's dashboard

![The owner's dashboard](manual/images/dashboard.png)

It shows how the studio is doing for the period you choose at the top: **Today, Week, Month** or **Year**.

- **Net Income** (the big navy tile): income minus expenses for the period, compared with the same days of
  the previous period, and a small chart of earlier periods.
- **Total Revenue** and **Total Expenses**: click a tile to open the records behind it.
- **Receivables**: money customers still owe on their invoices. **Payables**: money the studio still owes
  suppliers and for bills. Overdue amounts are shown separately on both.
- **Needs attention**: receivables and payables due, records waiting for approval, likely duplicates,
  journal entries to post and depreciation to record. Click a line to go straight there.
- **Revenue vs Expenses**: the last six months. Click the chart to open the detailed report for the period
  you chose (section 7.2).
- **Top 3 services** and the **latest transactions**.

Only **approved** records count in the totals.

### 4.2 The staff dashboard

![The staff dashboard](manual/images/dashboard_staff.png)

It is about **today** and about **your own** work:

- **Revenue Today** and **Expenses Today**: the approved total, with the amount still pending under it.
- **Pending transactions**: everything waiting for the owner. **My expenses waiting for approval**: only
  the ones you entered.
- **My recent transactions**: the expenses you added and the payments you recorded, with their status. Click a
  row to open it.
- **Revenue vs Expenses** and **Top 3 services**, for today.
- **Notifications**: what the owner approved or rejected. Click a rejected one to correct it.

---

## 5. Receivables

*Administrator and Staff. Only the owner can approve, reject or resolve a duplicate.*

Receivables is about the money customers pay and still owe. It comes from your **Billing System**: each customer
payment there becomes an income record in LenSync.

The screen has three tabs:

- **Outstanding** (opens first): one row per invoice that isn't fully paid, with its due date, what is still owed
  and how many days it is overdue. The ones due soonest are at the top.
- **All transactions**: every payment, with all filters.
- **Breakdowns**: income by service, package and payment method.

![Receivables: what customers still owe](manual/images/receivables.png)

### 5.1 Bring in new payments

LenSync checks the Billing System by itself when you open Receivables (the label at the top says *Syncing with
Billing…*, then *Updated*). New payments are added as **Pending**; payments already brought in are skipped, and
a payment that looks like one already recorded (same invoice, amount and date) is marked as a
**likely duplicate**.

### 5.2 Credit terms and due dates

**Credit terms** are the days a customer has to pay. They are shown as **n/30**: pay within 30 days. n/0 means
due on receipt.

- **Due date = invoice date + credit terms.** An invoice of November 1 with n/30 is due on December 1.
- The terms come from the Billing System. If it sends none, LenSync uses the default in **Settings > General**
  (30 days).
- An invoice is *overdue* from the day after its due date.

Terms only decide due dates and overdue amounts. They never change the totals in a report.

### 5.3 Approve or reject payments (owner)

A payment only counts in totals and reports once the owner has approved it.

1. Open the **All transactions** tab and choose the payments to check (the **Review** filter shows the Pending ones).
2. Compare them with the receipts or bank record.
3. Click **Approve**. If something is wrong, click **Reject…** and type the reason. A rejected payment doesn't
   count anywhere; the owner can still approve it later.

### 5.4 Look things up

![Receivables: all transactions](manual/images/receivables_all.png)

- Choose the dates at the top (This month, This year, a custom range…), and narrow the list with the
  filters (service, payment method, review status) or the search box.
- **Details** (or double-click) opens a payment: its invoice, credit terms and due date, every payment made on
  that invoice, and its history (who brought it in, who approved or rejected it).

### 5.5 Likely duplicates

A payment marked as a likely duplicate doesn't count anywhere. Open it with **Details** and compare it with the
original it points to:

- Not a duplicate after all: select it and click **More > Remove duplicate flag**. It is Pending again, and the owner can
  approve it.
- Really the same payment: the **owner** clicks **More > Resolve duplicate…** and gives a reason. It is kept in
  the history but never counts.
- You spot a duplicate LenSync missed: **More > Flag as duplicate…** and write a short note. Staff can do this
  for Pending payments only.

### 5.6 Export

**Export** saves the list as Excel or PDF, or prints it, with the studio's name and logo at the top.

---

## 6. Payables

*Administrator and Staff. Only the owner can approve, reject, delete or adjust an expense, or void a payment.*

Payables is about the money the studio spends and still owes. It has two tabs:

- **Outstanding** (opens first): the bills that still have something to pay, with the due date and days overdue.
  Bills that are still Pending are listed in gold and left out of the total until they are approved.
- **All transactions**: every expense, with all filters.

![Payables: what the studio still owes](manual/images/payables.png)

Expenses come from two places:

- **Inventory purchases** (supplies, equipment) from your **Inventory System**: LenSync brings them in when
  you open Payables, the same way as income. They keep the due date the Inventory System sends.
- **Operating expenses** (rent, electricity, water, internet, salaries…), which you type in with
  **Add Operating Expense**.

### 6.1 Add an operating expense

![Add Operating Expense](manual/images/add_expense.png)

1. Click **Add Operating Expense**.
2. Fill in the date, the expense name (e.g. *Electric bill - November*), the category and the amount.
3. If the bill can be paid later, type the **credit terms** in days (30 means n/30). LenSync fills in the
   **due date**. Without terms you can pick the due date yourself, or leave it empty.
4. Choose the **payment status**: *Paid*, *Partially Paid* or *Unpaid*. For a bill you haven't paid in full,
   enter what was paid now.
5. Choose the payment method and enter the receipt or reference number. You can attach a photo or PDF of the
   receipt.
6. Click **Save Expense**. It is **Pending** until the owner approves it.

### 6.2 Approve or reject (owner)

1. In **All transactions**, choose the Pending expenses (the **Review** filter shows them).
2. Click **Approve**, or **Reject…** and type the reason.

The reason is shown to the staff member on the expense and on their dashboard.

### 6.3 Correct an expense that isn't approved yet

- **Staff** can correct only the expenses **they** added, and only while they are Pending or Rejected: select it
  and click **More > Edit…**.
- Saving a **Rejected** expense sends it back to the owner as **Pending**.
- The **owner** can correct any operating expense that isn't approved yet, and can delete it with
  **More > Delete…**.

An approved expense isn't edited. The owner corrects it with **Adjust** (6.6).

### 6.4 Pay a bill (bill payments)

When you pay a bill later, record the payment instead of changing the bill:

![Record payment](manual/images/record_payment.png)

1. Select the bill and click **More > Record payment…** (or open it with **Details** and use its **Payments** tab).
2. Enter the payment date, amount, method and reference. LenSync shows what is still owed.
3. Click **Record Payment**. The payment is Pending until the owner approves it in the bill's **Payments** tab;
   the bill shows *Paid* once approved payments cover all of it.

A payment the owner **rejects** stays in the list with its reason and can't be approved later: record the correct
payment instead. An approved payment entered by mistake is **voided** by the owner (with a reason). Payments are never
deleted.

### 6.5 Look up, duplicates, export

These work as on the Receivables screen: the date presets, filters, **Details**, **Export**, and
**More > Flag as duplicate…** or **Remove duplicate flag** (the owner deletes a real duplicate). In **All transactions** you can also
choose all expenses, only Inventory purchases or only operating expenses.

### 6.6 Corrections and equipment (owner)

Approved amounts are never overwritten. To correct an approved expense (wrong category, wrong amount), the owner
selects it and clicks **More > Adjust…**. LenSync prepares a **journal entry** (nothing changes yet), which the
owner then posts:

- **Journal Entries** (button at the top of Payables, owner only): lists the entries. **Post** a waiting
  (*Draft*) entry to make it count, **Reverse** a posted entry to undo it, or **Void** a draft that isn't needed.

![Journal Entries](manual/images/journal.png)

- **Fixed Assets** (button at the top of Payables, owner only): equipment worth more than the studio's threshold
  (₱10,000.00 by default; change it with **Threshold…** on that screen) can be recorded as an asset instead of a
  one-time expense: select the purchase in Payables and click **More > Capitalise as fixed asset…**. Its cost is
  then spread over its useful life: once a month click **Post depreciation…**. **Dispose…** records an asset
  sold or thrown away.

---

## 7. Financial Reports

*Administrator only.*

Choose one of two reports under **Report Type**. Both are worked out from the same approved records and
posted journal entries, so their totals always agree.

### 7.1 Income Statement

![The Income Statement](manual/images/reports.png)

It shows, for any period: revenue, minus cost of services = **gross profit**, minus operating expenses =
**net income** (or net loss).

1. Choose the period: **Daily, Monthly, Quarterly, Annual** or **Custom** dates.
2. Click **Generate**. LenSync works the report out and saves a copy in the report history.
3. Double-click a line to see the records behind it, and open any of them.
4. The yellow note lists what was **not included** (Pending payments and expenses, likely duplicates, draft
   journal entries). Click **Show items** to see them.
5. **Export PDF**, **Export Excel**, **Preview** or **Print**. The studio's name, address and logo are at
   the top.

### 7.2 Revenue vs Expenses

![The Revenue vs Expenses report](manual/images/report_comparison.png)

It puts all revenue and all expenses side by side, with the details of each and a chart. The **difference** at the end is
the same as the net income of the Income Statement.

Use it the same way as the Income Statement. You can also open it by clicking the chart on your dashboard. Opened like
that it is only shown; click **Generate** to save it in the report history.

### 7.3 Report history

**View Report History** reopens any report generated before, exactly as it was. **Regenerate with current
data** makes a new one for the same period.

---

## 8. User Management

*Administrator only.*

![User Management](manual/images/users.png)

- **Registered users** tab: everyone who can log in, with their role and status.
  - **Add User**: name, username, email, role (Administrator or Staff) and a temporary password; they
    choose their own at the first login.
  - **Approve** a sign-up that is waiting.
  - **Edit**, or the **Actions** menu: suspend or reactivate, **unlock** an account locked by wrong
    passwords, **reset the password** (gives a temporary one), delete.
  - The **Locked accounts** tile and filter show who is locked; **View** shows the wrong tries.
- **Login & security** tab: who is logged in now (you can **End session** for someone), the log-in history and
  password reset requests.
- **Activity log** tab: every change made in LenSync (who, what, when, old and new values). Use
  **Add / Edit / Delete / Other** above the list to see one kind of change. Nothing in it can be changed or deleted.

There is always at least one active Administrator: LenSync won't let you suspend or delete the last one.

---

## 9. Settings

*Administrator only.* Choose a section on the left.

![Settings > General](manual/images/settings_general.png)

### 9.1 General

- The studio's **name, owner, description, address, contact number, email and TIN**, the **logo**
  (**Upload logo…**, an image up to 1 MB) and the **date and time format**. They are used on the login screen,
  in the window title, at the top of every screen and on every report, export and printout.
- **Credit terms**: the days customers have to pay when the Billing System doesn't say (section 5.2). A change is
  used for new invoices only.
- **Fiscal year**: the first day of the studio's year.

### 9.2 Categories

The income and expense categories. Each one is a line in the Income Statement. **Add**, **Edit**, or
**Deactivate** one you no longer use (categories already used are kept for old records).

### 9.3 Accounting Periods

![Accounting periods](manual/images/settings_periods.png)

Closing a month locks it: nobody can add, change or approve anything dated in it, so its reports stay as
they are.

1. Wait until the month is over, approve or reject its records and post its journal entries.
2. In **Settings > Accounting Periods**, select the month and click **Close period**. LenSync
   first lists anything still waiting (Pending records, draft entries) so you can finish them.
3. Months close in order: an earlier month must be closed first.

To change something in a closed month, select it and click **Reopen…**. You must give a reason; it is
recorded in the audit log. Reopen the latest closed month first.

### 9.4 User & Access

Password rules (minimum length, capital letters, numbers, symbols), how many wrong passwords lock an account, and how long a
reset code works.

### 9.5 Notifications

Which lines appear under *Needs attention* on the owner's dashboard: balances to collect, bills to pay, records to
approve and likely duplicates.

### 9.6 Email (SMTP)

The email account LenSync sends password-reset codes from: server, port, account and app password (stored
encrypted). Click **Send test email** to check it.

### 9.7 Backup & Restore

![Backup & Restore](manual/images/settings_backup.png)

**Back up regularly.** A backup is **one file** ending in `.lensync`. It holds all of LenSync's records **and** the
attached receipts. Keep a copy on a USB drive or in a cloud folder too.

**Back up now**

1. Choose the **backup folder** (**Browse…**). An external drive or a cloud-synced folder is best.
2. Click **Back up now**. The backup appears in the history below.

**Scheduled backups**: choose *Daily, Weekly* or *Monthly* and a time, then **Save changes**. LenSync makes the
backup by itself while it is open.

**Restore**

1. Click **Restore from file…** and choose a `.lensync` file, or select a backup in the history and click
   **Restore selected**.
2. Check the details shown (date, who made it), type the word **RESTORE** and confirm.
3. LenSync first saves a safety backup of the current data, then puts the backup's data back, and logs
   everyone out. Log in again.

> Restoring replaces **everything** in LenSync with the backup's contents. Anything entered after that
> backup was made is lost (except in the safety backup).

**Older backups** ending in `.zip` still work: in the window where you choose the file, change the file type to
*All LenSync backups*. LenSync updates the older data by itself.

### 9.8 Audit Trail

The same activity log and login history as in User Management (section 8), with the same filter and with export.

### 9.9 System Information

The database status, the last backup and the schedule, the email setup, the folders LenSync uses and the **About** and
**Help** notes. It refreshes by itself every minute. Look here first when something doesn't work.

### 9.10 My Account (owner)

The owner's own profile and password (section 10).

---

## 10. My Account

*Everyone. Staff find it in the sidebar; the owner finds it in Settings.*

![My Account](manual/images/my_account.png)

- **Profile**: your full name, email and contact number. Click **Save changes**. (Your username and role are
  changed by the owner.)
- **Change password**: your current password, the new one twice, then **Change password**. The meter shows
  how strong the new password is and the studio's password rules are listed.
- Below: your account details, last login and open sessions.

---

## 11. Troubleshooting

| What you see | What to do |
|---|---|
| **"Cannot reach the MySQL server. Open the XAMPP Control Panel and click Start next to MySQL, then try again."** | MySQL isn't running. Start it in XAMPP (section 1.1), then try again (press **F5** on a list to reload it). Nothing you saved before is lost. |
| ![Database not running](manual/images/offline_login.png) | The same message on the login screen. |
| "The LenSync database does not exist yet" | The database wasn't created. Import `schema.sql` and `seed.sql` (section 1.2). |
| "MySQL refused the user name or password…" | The database login in LenSync's settings file doesn't match MySQL. Ask whoever installed LenSync. |
| "Administrators only" | That screen is for the owner. Ask the owner. |
| "…is in a closed accounting period" | The month is closed. The owner can reopen it (section 9.3) if the change is really needed. |
| Your account is locked | Wait for the lock time to pass, or ask the owner to unlock it (section 8). |
| The reset code never arrives | Check the spam folder. Ask the owner to check Settings > Email and send a test email. |
| A payment or expense doesn't appear in the report | It is still Pending, was Rejected, or is marked as a likely duplicate. The report's *Not included* note lists these. |
| The export won't save | The file is open in Excel or another program, or the folder can't be written to. Close the file or choose another folder. |
| Something else went wrong | LenSync shows *Something went wrong* and stops only that action. Note what you were doing and tell whoever supports your LenSync. Settings > System Information shows the version and the database status. |

---

## 12. Glossary

| Word | Meaning |
|---|---|
| **Pending** | Waiting for the owner to check it. It doesn't count in any total yet. |
| **Approved** | The owner checked the record against the receipt or bank record. Only approved records count in totals and reports. |
| **Rejected** | The owner sent the record back with a reason. It doesn't count. |
| **Credit terms (n/30)** | The days allowed for paying. n/30 means within 30 days of the invoice or expense date. |
| **Posted** | A journal entry that the owner has posted: it now counts in the books. A *Draft* entry doesn't count yet; a posted one can't be edited, only reversed. |
| **Closed period** | A month that has been closed in Settings > Accounting Periods. Nothing dated in it can be added or changed, so its reports stay as they are. Only the owner can reopen it, with a reason. |
| **Receivable** | Money a customer still owes: the invoice total minus what they have paid. *Overdue* means its due date has passed. |
| **Payable** | Money the studio still owes a supplier or on a bill: the bill minus what has been paid. *Overdue* means its due date has passed. |
| **Likely duplicate** | A payment or purchase that looks the same as one already recorded. It doesn't count until someone checks it. |
| **Journal entry** | A correction or adjustment written as debits and credits, so the original record is never overwritten. |
| **Depreciation** | Spreading the cost of equipment over the months it is used, instead of counting it all at once. |
| **Audit log** | The permanent list of every change made in LenSync: who, what, when, before and after. |
| **Net income / net loss** | Revenue minus all expenses for a period. A loss is shown in red in brackets, e.g. (₱1,250.00). |
