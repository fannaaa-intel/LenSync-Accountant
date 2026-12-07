# Accounting gaps: PaintStore POS vs LenSync

First pass of the Accounting goals check (docs/PHASES.md), 2026-12-07.
**Update 2026-12-08:** both ADD NOW gaps are done in Phase 7.5 (payments against bills; equipment as a
depreciated asset). See "Phase 7.5: done" at the end.
The POS Paint Store project was **read only**. Nothing there was changed, built or run, and none of its code was copied.

## Where the POS keeps its accounting

The POS has **no accounting tables of its own**. Its accounting is the *Accountant* role's screens in
`Dashboard/ACCOUNTANT/`. They work everything out each time from the operational tables (`sales`,
`sale_items`, `returns`, `purchase_orders`, `supplier_payments`, `cash_movements`, `shifts`,
`store_settings`):

| POS file | What it does |
|---|---|
| `AccountantDashPanelBuilder.vb` | KPI dashboard for the chosen period |
| `AccountantIncomePanelBuilder.vb` | Income & Expenses list (sales vs purchase orders, refunds netted) |
| `AccountantPayablesPanelBuilder.vb` | Payables per purchase order: Paid / Partial / Unpaid, delivery stage, **overdue** flag, record a supplier payment |
| `AccountantLedgerPanelBuilder.vb` | **Journal** and **General Ledger** tabs: double-entry lines generated on the fly from sales, returns, POs and cash movements, with running balance per account; also the **Trial Balance** |
| `AccountantReportsPanelBuilder.vb` | **Income Statement**, **Trial Balance**, **Balance Sheet** (print / PDF) |
| `AccountantSalesHistoryPanelBuilder.vb` | Sales history with Voided / Refunded badges |
| `AccountantPeriod.vb` | one From/To range shared by the Accountant screens; the one COGS rule |
| `Modules/SupplierPayments.vb`, `SupplierPaymentModal.vb` | supplier payment from the supplier's receipt: amount, method, reference, `paid_on`, variance remarks |
| `Dashboard/POS/CashPanelBuilder.vb`, `Modules/POS/OpeningCashModal.vb` | cash drawer: opening float, pay-in / pay-out / drop / refund, end-of-shift count by denomination, **variance** |
| `Modules/StoreSettings.vb` | VAT rate, VAT-inclusive prices, Senior / PWD VAT exemption |
| `Modules/ReportSignatories.vb` | Prepared / Checked / Approved names on printed reports |
| `Modules/Backup.vb` | mysqldump with `--routines --events --triggers` |

POS chart of accounts: a **fixed list in code**: Cash, Sales Revenue, Output VAT Payable, Sales Returns,
Inventory, Input VAT, Accounts Payable, COGS, Expense, Other Income, Bank.

## Feature by feature

Marks: **ADD NOW** = needed for the system to do its accounting job correctly, so add it before Phase 10.
**LATER** = useful, but outside the client's spec (Income Statement only) or waiting on another system.
**NOT NEEDED** = LenSync already covers it, or it doesn't apply to a photo studio.

| Feature | PaintStore POS | LenSync | Mark | Why |
|---|---|---|---|---|
| Chart of accounts | Fixed list of 11 names in code | `ledger_accounts` table: code, type, normal balance, system flag; every category points to one account | NOT NEEDED | LenSync already has a better one (data, not code). |
| General journal | Generated on the fly from sales / returns / POs / cash; nothing stored | Stored `journal_entries` + lines for adjustments only: Draft → Posted / Void, reversal, balanced by trigger | NOT NEEDED | LenSync's stored, immutable journal is stronger for corrections. |
| General ledger (per-account running balance) | Yes (Ledger › General Ledger tab) | No. The report drill-down shows the rows behind each P&L line. | LATER | Needs the cash / AR / AP side of each transaction posted as journal lines. Not in the spec. |
| Trial balance | Yes | No | LATER | Only meaningful once every transaction is double-entry (see above). |
| Balance sheet | Yes, simplified (cash from sales + stock value − unpaid POs) | No | LATER | Needs opening balances, cash/bank accounts and fixed assets. The spec asks only for the Income Statement. |
| Cash flow statement | No | No | LATER | Needs cash accounts. Not in the spec. |
| Income statement | Yes (gross revenue − returns − COGS − expenses) | Yes, with Cost of Services / Gross Profit, % of revenue, drill-down to every row, saved read-only history | NOT NEEDED | LenSync's is more complete. |
| AR per customer | No AR (walk-in retail, paid at the counter) | Yes: `v_invoice_balances`, receivables tile, balances due | NOT NEEDED | Already done. |
| AR aging buckets (0–30 / 31–60 / 61–90 / 90+) | No | No (balance and last payment date only) | LATER | Handy for chasing unpaid balances, but not in the spec. |
| AP per supplier + overdue | Yes, per PO, overdue = expected date passed | Yes: `v_supplier_payables` with earliest due date and overdue balance | NOT NEEDED | Already done. |
| **Payments against bills** (supplier payment with its own date) | Yes: `supplier_payments` (amount, method, reference, `paid_on`, variance remarks), stamps `paid_at` | **Done (Phase 7.5).** `expense_payments`: several partial payments per bill, each with date, amount, method, reference, who recorded / verified / voided. Paid, balance and status are computed (`v_expense_balances`); cash basis counts each verified payment on its date. | ~~ADD NOW~~ DONE | The seed's Electric cooperative ₱4,350 now has a ₱2,000 payment and shows ₱2,350 left. |
| **Equipment as a depreciated asset** | No (retail stock is inventory, not fixed assets) | **Done (Phase 7.5).** Capitalise (threshold in Settings) → `fixed_assets`; monthly straight-line depreciation as Draft journal entries (Dr 6095 / Cr 1510), one run per month, catch-up, dispose. | ~~ADD NOW~~ DONE | The seed's ₱68,000 camera costs ₱1,666.67 a month instead of ₱68,000 in September. |
| Bank / cash reconciliation | Drawer count per shift with expected vs counted variance; cash drops to bank | No cash or bank balance at all | LATER | Depends on Billing / a cash account. Note: `studio_settings.low_cash_threshold` / `notify_low_cash` (Phase 9) can't work until LenSync knows a cash balance. Decide in Phase 9 whether to drop that toggle. |
| VAT / tax | VAT-inclusive split (Output / Input VAT), configurable rate, Senior / PWD VAT exemption | Settings columns only (`tax_enabled`, `tax_type`, `tax_rate`); no code reads them | LATER | Most small Aparri studios are non-VAT (percentage tax / 8% option). Store the setting in Phase 9; a tax summary can come later. Senior / PWD discounts belong to Billing. |
| Depreciation | No | Yes (Phase 7.5): straight-line, monthly runs as journal entries | DONE | Same item as "Equipment as a depreciated asset". Disposal gain / loss is LATER. |
| Period closing | No | Yes: `accounting_periods` + triggers refuse insert / update in a Closed period, for everyone | NOT NEEDED | Already done. Phase 9 should also decide who may **re-open** a period (no rule yet). |
| Opening balances | No | Schema allows `entry_type = 'Opening Balance'`; no screen | LATER | Only needed with a balance sheet / cash balance. |
| Budgets | No | No | NOT NEEDED | Not in the spec. A one-owner studio doesn't need budget vs actual. |
| Petty cash | Pay-in / pay-out cash movements per shift | Operating expense with payment method Cash | NOT NEEDED | Small cash spends are entered as operating expenses. |
| Credit notes / refunds | Returns with refund method (cash, card reversal, e-wallet, store credit), restocking fee; refunds posted to Sales Returns | **No.** Billing sends payments only; `amount_paid >= 0`; no revenue adjustment entry exists (adjustments are expense-only) | LATER | Refunds of cancelled-shoot downpayments do happen, but the record must come from Billing. Agree a refund row in the Billing feed, then import it as a negative payment or a revenue adjustment journal entry. |
| Voids | Sales can be Voided (struck out, left out of totals) | Draft journal entries Void; transactions soft-deleted with reason; duplicates flagged / resolved | NOT NEEDED | Already covered. |
| COGS / inventory valuation | Captured unit cost or average purchase cost; stock value | Inventory is a separate system; consumables are Cost of Services when bought | NOT NEEDED | A service business: supplies are small, and stock is tracked by the Inventory system. |
| Report signatories | Prepared / Checked / Approved on every printout | "Generated by … on …" only | LATER | Cheap; add with Settings (Phase 9) if the client wants signed printouts. |
| Backup incl. triggers | mysqldump `--routines --events --triggers` | Planned in Phase 9 with the same flags + restore test | LATER | Already in Phase 9. |

### ADD NOW (2)

1. **Payments against bills**: a supplier/payee payment record (date, amount, method, reference, who) for
   Inventory bills (from the Inventory feed) and operating expenses (entered here). It lowers the balance,
   moves Paid / Partially Paid, and counts on the cash basis **on its payment date**. Audited and
   closed-period checked. This also unblocks accrual later (REPORT_RULES §3).
2. **Equipment as a depreciated asset**: Equipment category → asset account; a small fixed-asset
   register (cost, date, useful life, salvage); monthly straight-line depreciation as posted journal
   entries, so the Income Statement shows Depreciation Expense instead of the full purchase.

Both need a migration (`database/migrations/`) and schema.sql changes. Plan them as a phase in
PHASES.md before Phase 10.

### Phase 7.5: done (2026-12-08)

| Gap | What was built | Where |
|---|---|---|
| Payments against bills | `expense_payments` (migration 002); computed paid / balance / status (`v_expense_balances`); payables = verified bills with a balance; Inventory's amount paid imported as the first payment, later payments recorded in LenSync; Record payment (Admin and Staff), Payments tab, Verify, Void (admin, reason); never edited or deleted (triggers); closed periods refused; audited | REPORT_RULES §2 "Payments against bills", §3 |
| Equipment as a depreciated asset | `capitalisation_threshold`, `expense_categories.can_capitalise`, `fixed_assets`, `depreciation_runs` / `_lines`, accounts 1500 / 1510 / 6095; Capitalise (admin); Post depreciation (admin, Draft JE, one per month, catch-up, closed periods refused, capped at cost − salvage); Dispose; Fixed Assets screen with schedule and export / print | REPORT_RULES §4a |

Still LATER from this list: disposal gain / loss entries, general ledger / trial balance / balance sheet
(fixed assets now make a balance sheet easier), accrual revenue (needs an invoices feed).

## What LenSync does that the POS doesn't

- Chart of accounts as data; categories map to accounts, so report sections never depend on names.
- Stored, immutable journal: Draft → Posted / Void, reversal entries, debits = credits enforced by a DB trigger.
- Closed accounting periods enforced by DB triggers (also against direct SQL).
- Verification workflow: imports start unverified; only verified / posted rows reach reports; the report
  warns about what was left out.
- Duplicate-import protection (source reference unique) and likely-duplicate flagging.
- Append-only audit log (old → new values) and no hard deletes of financial records (triggers).
- Receivables per invoice / customer (a service business bills and takes downpayments).
- Saved report history: read-only snapshots, reopen exactly as generated, regenerate.
- Drill-down from every report line to the transactions and journal lines behind it.
- Fiscal-year quarters / years; Cost of Services vs Operating Expenses with Gross Profit.
- Parameterized SQL everywhere. The POS builds its period filter with string literals (`AccountantPeriod.SqlRange`).
