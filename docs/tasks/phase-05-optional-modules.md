# Phase 5 — Optional License-Gated Modules (Inventory, Purchasing, HR)

**Goal:** Implement the three optional commercial modules strictly behind their respective license feature flags (`Inventory`, `Purchasing`, `HR`) so restaurants that don't license them experience zero UI clutter and zero runtime overhead.

---

### `P5-01` — Inventory, Recipes (BOM), Auto Stock Deduction & Stock Count (API)
- **Depends on:** `P2-07`, `P1-06`
- **References:** `architecture/02-domain-model.md`, `architecture/01-desktop-solution.md`, `product/02-features-optional-modules.md`
- **Deliverables:**
  - EF Core entities & migration for `warehouses`, `units`, `inventory_items`, `warehouse_stocks`, `menu_item_recipes`, `stock_movements`, `stock_counts`, `stock_count_items`.
  - All endpoints gated by `LicenseFeature.Inventory`.
  - `OrderSettledEvent` handler (`DeductRecipeStockHandler`): checks `ILicenseGuard.IsEnabled(Inventory)`; if enabled, deducts each sold item's recipe ingredients (including `waste_percent`, expanding combo items into their component recipes) from the default warehouse and writes `SALE_OUT` movements. `SalesReturnCreatedEvent` reverses stock (`RETURN_IN`).
  - Manual stock movement endpoints (`WASTE`, `ADJUSTMENT`, `TRANSFER`), low-stock alert query, physical `StockCount` session workflow (start → enter counted qty → finalize variance adjustment), Kardex report, and Menu Item Profitability (COGS vs Price) report.
- **Acceptance Criteria:** Integration tests verify: (a) `403 MODULE_DISABLED` when `Inventory` is off and zero stock movements on `SettleOrder`, (b) accurate unit conversion + waste-percent deduction when `Inventory` is on, (c) stock count variance adjustment.

---

### `P5-02` — Purchasing & Suppliers (API)
- **Depends on:** `P4-04`, `P4-05`, `P5-01`
- **References:** `architecture/02-domain-model.md`, `product/02-features-optional-modules.md`
- **Deliverables:**
  - EF Core entities & migration for `suppliers`, `purchase_orders`, `purchase_order_items`, `purchase_returns`, `purchase_return_items`.
  - All endpoints gated by `LicenseFeature.Purchasing`.
  - PO lifecycle (`DRAFT` → `CONFIRMED` → `RECEIVED` / `CANCELLED`):
    - On `RECEIVED`: updates supplier balance; if `Inventory` is ALSO enabled, posts `PURCHASE_IN` stock movements and recalculates weighted `average_cost`; records `tax_amount` so `vat_reports` automatically includes it as `purchase_vat_credit`.
  - Supplier payment endpoint (links to `cash_bank_transactions` and reduces supplier balance).
  - Purchase returns endpoint (reverses supplier balance, stock if `Inventory` enabled, and VAT credit).
- **Acceptance Criteria:** Integration tests verify Purchasing works both WITH `Inventory` enabled (updates stock + weighted average cost) and WITHOUT `Inventory` enabled (updates supplier balance + VAT credit only).

---

### `P5-03` — HR: Employees, Work Shifts, Attendance, Leave & Simple Payroll (API)
- **Depends on:** `P4-04`, `P1-06`
- **References:** `architecture/02-domain-model.md`, `product/02-features-optional-modules.md`
- **Deliverables:**
  - EF Core entities & migration for `employees`, `work_shifts`, `attendance_records`, `leave_requests`, `payroll_runs`, `payroll_items`.
  - All endpoints gated by `LicenseFeature.HR`.
  - Employee CRUD + Work Shift CRUD + PIN-based or manual Check-In / Check-Out (auto-calculating late minutes and overtime minutes).
  - Leave request workflow (`PENDING` → `APPROVED` / `REJECTED`).
  - Monthly Jalali Payroll Run: computes gross (`base_salary` or `worked_hours * hourly_rate` + `overtime` + `bonus` - `deductions` - `advances`), finalizes run, and posts payout to `cash_bank_transactions`.
- **Acceptance Criteria:** Integration tests verify `403 MODULE_DISABLED` when `HR` is off, attendance check-in/out calculations, and payroll payout posting to accounting ledger.

---

### `P5-04` — WPF Views: Inventory, Recipes & Stock Count
- **Depends on:** `P5-01`, `P2-08`
- **Deliverables:**
  - Inventory module (visible only when `Inventory` licensed): Warehouses & Units, Ingredients list with low-stock badges, Recipe builder tab inside Menu Item editor (showing live estimated food cost & margin %), Stock Movements / Waste / Transfer dialog, Stock Count wizard, Kardex & Profitability reports.
- **Acceptance Criteria:** Full Inventory flow works in WPF; module is completely hidden when license lacks `Inventory`.

---

### `P5-05` — WPF Views: Purchasing & Suppliers
- **Depends on:** `P5-02`, `P4-08`
- **Deliverables:**
  - Purchasing module (visible only when `Purchasing` licensed): Suppliers list & ledger profile, Purchase Order create/receive view (with VAT input), Supplier Payment dialog, Purchase Return dialog.
- **Acceptance Criteria:** Manager can create and receive a PO, pay supplier from bank account, and see the input VAT reflected in the Accounting VAT Report.

---

### `P5-06` — WPF Views: HR, Attendance & Simple Payroll
- **Depends on:** `P5-03`, `P4-08`
- **Deliverables:**
  - HR module (visible only when `HR` licensed): Employees directory, Work Shifts, Daily Attendance board + Quick PIN Check-in/out screen, Leave Requests approval tab, Monthly Payroll calculator & printable payslip.
- **Acceptance Criteria:** Manager can register an employee, record attendance, generate a monthly payroll run, and mark it paid.
