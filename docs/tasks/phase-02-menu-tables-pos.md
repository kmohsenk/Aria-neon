# Phase 2 — Menu, Tables, Calculation Engine (VAT & Split Bill / فروش دونگی), POS & Cash Shifts

**Goal:** Complete end-to-end restaurant POS operations: menu (including combos & time-based schedules) & addons, dining floor map, authoritative VAT + Split Bill calculation engine, fast order entry, multi-payment settlement, and cash shift close with POS terminal reconciliation.

---

### `P2-01` — Pure Calculation Engine: Pricing, Discounts, Service Charge, VAT & Rounding
- **Depends on:** `P1-02`
- **References:** `architecture/03-calculation-engine.md`
- **Deliverables:**
  - Implement `OrderPriceCalculator` in `Aria.Domain.Pricing`.
  - Support: line addons, line discounts, order discounts (`FIXED`, `PERCENT`, `COUPON`), proportional discount distribution across taxable/exempt lines, `service_charge_rate`, `tax_on_service_charge`, **both `EXCLUSIVE` and `INCLUSIVE` VAT modes**, per-item `is_taxable` & `tax_rate_override`, `tax_enabled` toggle, delivery fee, tip, and configurable rounding (`NONE`, `NEAREST_1000_RIAL`, `NEAREST_5000_RIAL`, `NEAREST_10000_RIAL`).
- **Acceptance Criteria:** Comprehensive xUnit test suite in `Aria.Domain.Tests` covering all 7 calculation scenarios and edge cases (0-Rial items, 100% discount, mixed taxable/exempt lines, inclusive VAT extraction).

---

### `P2-02` — Pure Calculation Engine: Split Bill / Dongi Calculator (`SplitBillCalculator`)
- **Depends on:** `P2-01`
- **References:** `architecture/03-calculation-engine.md`
- **Deliverables:**
  - Implement `SplitBillCalculator` in `Aria.Domain.Pricing` supporting 3 modes:
    1. **By-Item + Shared Items:** assign item quantities to named groups (`نفر ۱`..`نفر N`), mark items as shared across all groups OR a subset of groups.
    2. **Equal Split:** divide `order.total_amount` equally across N persons.
    3. **Custom Amount Split:** validate exact sum equals `order.total_amount`.
  - Apply proportional discount, service charge, VAT, tip, and rounding per group using **Largest-Remainder integer distribution** so `sum(group.final_total) == order.total_amount` ALWAYS holds with 0 Rial drift.
  - Validation: reject unassigned remaining quantities or zero-total groups in By-Item mode.
- **Acceptance Criteria:** Unit tests verify prime denominators (3, 7, 11 people), mixed shared + individual items, proportional VAT/discount/tip, and strict invariant `sum(groups) == order.total_amount` across 100+ randomized test cases.

---

### `P2-03` — Menu, Combos, Time-Based Schedules, Kitchen Stations & Addons (DB + API)
- **Depends on:** `P1-05`
- **References:** `architecture/02-domain-model.md`, `product/01-features-core.md`
- **Deliverables:**
  - EF Core entities & migration for `kitchen_stations`, `menu_categories`, `menu_items`, `menu_item_combos`, `addon_groups`, `addons`, `menu_item_addon_groups`.
  - CRUD endpoints for stations, categories (hierarchical + `available_from_time` / `available_to_time` / `available_days_mask`), menu items (with `is_combo`, combo component links, time-window schedule, `is_taxable`, `tax_rate_override`, `unit_type`, `moadian_commodity_id`, `show_online`, `online_price`, quick `PATCH /availability` toggle), and addon groups/options.
  - Active-menu query endpoint automatically filters categories/items by current Tehran time & weekday (with an admin override flag to view all).
  - Audit logging on menu item price changes.
- **Acceptance Criteria:** Integration tests cover creating items with required/optional addon groups, creating a combo pack, time-based menu filtering (e.g. breakfast category hidden at 15:00), toggling availability, and verifying price-change audit logs.

---

### `P2-04` — Dining Sections, Tables & Floor Map (DB + API)
- **Depends on:** `P1-05`
- **References:** `architecture/02-domain-model.md`
- **Deliverables:**
  - EF Core entities & migration for `dining_sections`, `tables`.
  - Endpoints: CRUD sections/tables, bulk save floor-map coordinates (`pos_x`, `pos_y`, `width`, `height`, `shape`), change table status (`FREE`, `OCCUPIED`, `CLEANING`, `DISABLED`), transfer order between tables, merge two tables' open orders.
- **Acceptance Criteria:** Integration tests verify floor-map save, table transfer, and table merge.

---

### `P2-05` — Cash Shifts & POS Terminal Reconciliation (DB + API)
- **Depends on:** `P1-05`
- **References:** `architecture/02-domain-model.md`, `product/01-features-core.md`
- **Deliverables:**
  - EF Core entity & migration for `cash_shifts`.
  - Endpoints: `GET /api/shifts/current`, `POST /api/shifts/open` (opening cash), `POST /api/shifts/cash-movement` (mid-shift cash in/out), `POST /api/shifts/close` (computes `expected_cash` from opening + cash sales + cash-in - cash-out - cash refunds AND `expected_pos_total` from shift `POS_CARD` payments; records `actual_cash`, `cash_variance`, `actual_pos_total`, `pos_variance`; audit-logs close), `GET /api/shifts/{id}/report`.
  - Enforce at most one `OPEN` shift at a time (setting `require_open_shift_for_pos`, default `true`).
- **Acceptance Criteria:** Integration tests verify open, mid-shift movement, expected cash & expected POS card total calculations, both variances, and preventing duplicate open shifts.

---

### `P2-06` — Orders Lifecycle, Kitchen Send & Post-Send Void/Modify Rules (DB + API)
- **Depends on:** `P2-01`, `P2-03`, `P2-04`, `P2-05`
- **References:** `architecture/02-domain-model.md`, `architecture/09-security-and-audit.md`
- **Deliverables:**
  - EF Core entities & migration for `orders`, `order_items`, `order_item_addons`, `order_split_groups`, `order_split_assignments`, `payments`.
  - Endpoints:
    - `POST /api/orders` (create Dine-In / Takeaway / Delivery order, auto-assign daily `order_number` per `business_date`, mark table `OCCUPIED`).
    - `POST /api/orders/{id}/items` (add items with addon validation, recalculate via `OrderPriceCalculator`).
    - `PUT /api/orders/{id}/items/{itemId}` & `DELETE /api/orders/{id}/items/{itemId}`: free before kitchen send; **after kitchen send**, require `pos:void_sent_item` permission or valid `managerPin`, require `reason`, log to `audit_logs`, and emit domain event for kitchen change/void ticket.
    - `POST /api/orders/{id}/send-to-kitchen` (**Delta print:** selects ONLY `PENDING` items, expands combo items into station components, marks them `SENT`, emits kitchen ticket event for only the new delta).
    - `POST /api/orders/{id}/cancel` (permission/PIN + reason + frees table if no other open order).
    - `POST /api/orders/{id}/preview-totals` (authoritative calculation preview for UI when adjusting discount/service/VAT/tip).
- **Acceptance Criteria:** Integration tests cover full order lifecycle, optimistic concurrency on `row_version`, and manager-PIN requirement when voiding a sent item.

---

### `P2-07` — Split Bill (Dongi) & Multi-Order Settlement API
- **Depends on:** `P2-02`, `P2-06`
- **References:** `architecture/03-calculation-engine.md`, `architecture/02-domain-model.md`
- **Deliverables:**
  - Endpoints:
    - `POST /api/orders/{id}/split/preview` & `POST /api/orders/{id}/split` (persists `order_split_groups` & `order_split_assignments` using `SplitBillCalculator`; supports clearing/re-splitting while no split group is paid).
    - `POST /api/orders/settle`: supports **single order OR multiple orders on the same table**, optional `split_group_id` for progressive/partial Dongi payment, multiple payment lines (`CASH`, `POS_CARD`, `CARD_TRANSFER`, `CREDIT`, `WALLET`, `GIFT_CARD`).
    - Assigns immutable sequential `invoice_number` upon full settlement, validates `sum(payments) == total_amount` (or `split_group.final_total`), frees table when all orders on that table are settled, publishes `OrderSettledEvent`, and checks `pos:toggle_tax` + audit-logs if `tax_enabled == false`.
- **Acceptance Criteria:** Integration tests cover: (a) standard multi-payment settle, (b) multi-order table settle, (c) progressive Dongi settle (Person 1 pays and table stays `OCCUPIED`; Person 2 pays and order transitions to `SETTLED` and table becomes `FREE`), (d) VAT-disabled audit log.

---

### `P2-08` — WPF Views: Menu (Combos & Schedules), Addons & Floor Map
- **Depends on:** `P1-08`, `P2-03`, `P2-04`
- **References:** `architecture/01-desktop-solution.md`, `product/01-features-core.md`
- **Deliverables:**
  - Menu Management view (categories tree with time-window schedule editor, items grid with quick availability toggle, item editor dialog with combo component builder, time schedule, taxability, station, unit type, barcode, image picker, addon group links).
  - Interactive Floor Map editor (drag & drop tables, resize, shape/capacity) + live Floor Map view (color-coded table statuses, quick click to open/resume order, transfer/merge table).
- **Acceptance Criteria:** All views compile cleanly, bind via MVVM commands with zero business logic in code-behind, and pass manual smoke test against local `Aria.Server`.

---

### `P2-09` — WPF Views: POS Order Screen, Split Bill (Dongi) Panel, Settlement Dialog & Shift Close
- **Depends on:** `P2-05`, `P2-07`, `P2-08`
- **References:** `product/01-features-core.md`, `architecture/03-calculation-engine.md`
- **Deliverables:**
  - Fast POS screen (touch + keyboard shortcuts `F1/F2/F4/F8/F9`, time-filtered category bar, item & combo tiles, addon selector popup, item notes, active cart, open orders sidebar, manager PIN override modal for sent-item voids).
  - **Split Bill (فروش دونگی) Dialog:** Mode tabs (آیتمی + مشترک / مساوی / مبلغی), color-coded person chips, assign 1 / all / mark-shared (all or subset), live per-person breakdown from server preview, progressive pay-per-person button.
  - **Settlement Dialog:** Multi-order selector, discount/service/VAT toggle/tip controls, multi-payment rows, cash change calculator, settle & print action.
  - **Cash Shift Bar & Close Dialog:** Open shift, mid-shift cash movement, cash count + **POS card terminal slip total reconciliation**, and close summary displaying both cash variance and POS variance.
- **Acceptance Criteria:** Full cashier flow (open shift → dine-in order → send to kitchen → add second round & verify delta print → split Dongi with shared appetizer → settle Person 1 cash + Person 2 POS → close shift with cash & POS reconciliation) works end-to-end without errors.
