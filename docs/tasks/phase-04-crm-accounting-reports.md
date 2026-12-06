# Phase 4 — Customers, Loyalty, Kavenegar SMS, Operational Accounting & Reports

**Goal:** Complete CRM, loyalty/coupons/gift cards, Kavenegar SMS notifications, operational accounting (cash, bank, cheques, expenses, returns, periodic VAT reports, simple P&L), and management dashboards/reports with Excel export.

---

### `P4-01` — Customers & Credit/Debt Ledger (Core)
- **Depends on:** `P2-07`
- **References:** `architecture/02-domain-model.md`, `product/01-features-core.md`
- **Deliverables:**
  - EF Core entities & migration for `customers`, `customer_addresses`.
  - Endpoints: CRUD customers (phone search/normalization `09xxxxxxxxx`), manage addresses, view order history, enforce `credit_limit` on `CREDIT` payment during `SettleOrder`, record customer debt settlement (`POST /api/customers/{id}/settle-credit`).
  - Include `national_id` and `economic_code` fields for official/Moadian invoices.
- **Acceptance Criteria:** Integration tests verify phone uniqueness, credit limit enforcement (`400 INSUFFICIENT_CREDIT_LIMIT`), and credit balance reduction upon debt settlement.

---

### `P4-02` — Customer Club: Loyalty Points, Coupons & Gift Cards (License-Gated `Loyalty`)
- **Depends on:** `P4-01`, `P1-06`
- **References:** `architecture/02-domain-model.md`, `product/01-features-core.md`
- **Deliverables:**
  - EF Core entities & migration for `loyalty_transactions`, `coupons`, `coupon_usages`, `gift_cards`, `gift_card_transactions`.
  - All endpoints gated by `LicenseFeature.Loyalty`.
  - `OrderSettledEvent` handler awarding points based on configurable Rial-per-point rule and upgrading loyalty tier (`BRONZE` → `PLATINUM`).
  - Coupon validation & redemption inside `OrderPriceCalculator` / `SettleOrder` (validity dates, min order, max discount, usage limit).
  - Gift card issue, balance check, and redemption as `GIFT_CARD` payment method.
- **Acceptance Criteria:** Integration tests verify `403 MODULE_DISABLED` when `Loyalty` is off, automatic point accrual, coupon limit enforcement, and gift card partial/full redemption.

---

### `P4-03` — Kavenegar SMS Service & Notification Queue (License-Gated `Sms`)
- **Depends on:** `P4-01`, `P1-07`
- **References:** `architecture/10-data-backup-migrations.md`
- **Deliverables:**
  - EF Core entities & migration for `sms_templates`, `sms_deliveries`.
  - `KavenegarSmsSender` implementing `ISmsSender` (`verify/lookup.json`, `sms/send.json`, `account/info.json` credit check).
  - `SmsDispatchWorker` processing queued deliveries with retry.
  - Event hooks for: order receipt summary, credit settlement confirmation, customer birthday, loyalty welcome.
  - Endpoints (gated by `LicenseFeature.Sms`): configure Kavenegar API key (DPAPI), manage templates, view delivery log, send test SMS, check credit balance.
- **Acceptance Criteria:** Unit tests with mocked `HttpMessageHandler` verify Kavenegar request payloads, error handling, and queue retry behavior.

---

### `P4-04` — Operational Accounting: Bank Accounts, Cash/Bank Ledger, Expenses & Cheques
- **Depends on:** `P2-07`
- **References:** `architecture/02-domain-model.md`, `product/01-features-core.md`
- **Deliverables:**
  - EF Core entities & migration for `bank_accounts`, `cash_bank_transactions`, `expense_categories`, `expenses`, `cheques`.
  - Automatic ledger posting inside `OrderSettledEvent` (cash payments → `CASH_REGISTER IN`; POS/card payments → linked `BANK IN`).
  - Endpoints: CRUD bank accounts, manual cash/bank receipt/payment/transfer, CRUD expenses (including `tax_amount` for input VAT credit), CRUD cheques with status transitions (`PENDING` → `DEPOSITED` → `CLEARED` / `BOUNCED`) and due-date reminders.
- **Acceptance Criteria:** Integration tests verify bank balance updates on POS settlement, expense creation, internal cash-to-bank transfer, and cheque clearance.

---

### `P4-05` — Sales Returns & Periodic VAT Reports + Moadian Port
- **Depends on:** `P4-04`, `P2-07`
- **References:** `architecture/03-calculation-engine.md`, `architecture/10-data-backup-migrations.md`
- **Deliverables:**
  - EF Core entities & migration for `sales_returns`, `sales_return_items`, `vat_reports`.
  - `POST /api/sales-returns`: partial/full return against a `SETTLED` order, validates returned qty <= sold qty, refunds historical proportional VAT, posts refund outflow to `cash_bank_transactions`, publishes `SalesReturnCreatedEvent`.
  - `POST /api/accounting/vat-reports` & `POST /api/accounting/vat-reports/{id}/pay`: aggregates `sales_vat_collected`, `returns_vat_deducted`, `purchase_vat_credit` (from `expenses.tax_amount` + `purchase_orders.tax_amount` if Purchasing enabled), computes `net_vat_payable`, and records tax payment transaction.
  - Register `ITaxInvoiceSubmitter` with `NoOpTaxInvoiceSubmitter` (Moadian extensibility hook).
- **Acceptance Criteria:** Integration tests verify partial sales return preserves original tax rate even after global `tax_rate` setting changes, and periodic VAT report equals exact `(sales VAT - return VAT - input VAT)`.

---

### `P4-06` — Management Dashboard & Analytical Reports API + Excel Export
- **Depends on:** `P4-05`
- **References:** `product/01-features-core.md`
- **Deliverables:**
  - Reporting endpoints (all supporting Jalali date range converted to `business_date` bounds):
    - `GET /api/reports/dashboard` (today's sales, order count, avg ticket, payment breakdown, hourly chart, active tables).
    - `GET /api/reports/sales` (group by day / order type / cashier / waiter / shift).
    - `GET /api/reports/items` (top/bottom selling items & categories by qty and revenue).
    - `GET /api/reports/discounts-voids` (discounts, voids, cancellations, returns with user & reason).
    - `GET /api/reports/customers` (top customers & receivables/debtors list).
    - `GET /api/reports/profit-loss` (operational P&L: net sales - COGS if Inventory active - expenses).
  - Generic Excel exporter (`ClosedXML`) producing RTL Persian `.xlsx` sheets for every report.
- **Acceptance Criteria:** Integration tests verify report totals match seeded orders/returns/expenses and `.xlsx` export returns valid non-empty spreadsheet bytes.

---

### `P4-07` — WPF Views: Customers, Loyalty & SMS Settings
- **Depends on:** `P4-01`, `P4-02`, `P4-03`
- **Deliverables:**
  - Customers list & profile view (addresses, order history, credit balance & debt settlement dialog).
  - Loyalty & Promotions views (Coupons, Gift Cards, Loyalty settings — hidden if `Loyalty` disabled).
  - Kavenegar SMS Settings & Delivery Log view (hidden if `Sms` disabled).
- **Acceptance Criteria:** Cashier can select/create customer in POS, apply a coupon or gift card in Settlement, and settle customer credit from Customer Profile.

---

### `P4-08` — WPF Views: Operational Accounting & VAT Reports
- **Depends on:** `P4-04`, `P4-05`
- **Deliverables:**
  - Accounting module tabs: Cash & Bank Ledger (with Transfer dialog), Bank Accounts, Expenses, Cheques (with upcoming due alerts), Sales Returns wizard, and Periodic VAT Report tab (generate quarterly report + mark paid).
- **Acceptance Criteria:** Accountant can record an expense with VAT, clear a cheque, issue a partial sales return, and generate/pay a quarterly VAT report.

---

### `P4-09` — WPF Views: Dashboard & Reports Suite
- **Depends on:** `P4-06`
- **Deliverables:**
  - Executive Dashboard view (KPI cards, hourly sales chart using `LiveChartsCore`, payment breakdown pie, low-stock/cheque alerts).
  - Reports hub with Jalali date-range picker, interactive tables, print button, and **"خروجی اکسل"** button for all report types.
- **Acceptance Criteria:** All reports render cleanly in RTL with Persian numerals and export `.xlsx` files without UI freeze.
