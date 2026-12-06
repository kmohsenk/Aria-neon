# 03 — Calculation Engine (Pricing, VAT & Split Bill / فروش دونگی)

All monetary calculations live in a single pure domain library: `Aria.Domain.Pricing`.
**Golden Rule:** Neither WPF nor Local Web nor Cloud Web ever invents its own tax/split math. The backend computes and returns the authoritative breakdown.

All inputs and outputs are **`long` in Rial** (integers). No `double`/`float` anywhere; use `decimal` only for intermediate multiplication/division before explicit rounding.

---

## 1. Order Total Calculation Pipeline

Given an order's active (non-voided) lines and order-level settings:

### Step 1 — Line Totals
For each `OrderItem`:
```text
effective_unit_price = unit_price + sum(addon.price_delta)
line_gross           = RoundHalfUp(effective_unit_price * quantity)
line_discount        = min(item.discount_amount, line_gross)
line_net             = line_gross - line_discount
```
Order `subtotal = sum(line_net)`.

### Step 2 — Order-Level Discount
```text
if order_discount_type == PERCENT:
    order_discount = RoundHalfUp(subtotal * discount_percent / 100)
else: // FIXED or COUPON
    order_discount = min(input_discount_amount, subtotal)

after_discount = subtotal - order_discount
```
To calculate per-item VAT accurately when an order has both taxable and tax-exempt items, `order_discount` is distributed proportionally across lines by `line_net` (with any 1-Rial rounding remainder absorbed by the largest line).
```text
line_taxable_base = line_net - line_order_discount_share
```

### Step 3 — Service Charge (حق سرویس)
Optional, configurable default rate (e.g., 0% or 10% for dine-in only):
```text
service_charge_amount = RoundHalfUp(after_discount * service_charge_rate / 100)
```
Setting `tax_on_service_charge` (boolean, default `false`, configurable per restaurant accounting practice) determines whether service charge is included in the VAT base.

### Step 4 — Value Added Tax / VAT (مالیات بر ارزش افزوده)
Supports Iranian VAT rules cleanly:
- **Global VAT Rate:** Configurable in Settings (default `10%` per current Iranian VAT law, editable by manager if law changes).
- **Per-Item Taxability:** Each `MenuItem` has `is_taxable` (default `true`) and optional `tax_rate_override` (e.g., `0%` for exempt items like bottled water/bread, or custom rate).
- **Order-level Toggle:** `tax_enabled` (default from settings; disabling on a specific order requires `pos:toggle_tax` permission and is audit-logged).
- **Two Tax Modes (configurable globally in Settings):**
  1. **`EXCLUSIVE` (مالیات به قیمت اضافه می‌شود — standard in Aria):**
     ```text
     for each taxable line:
         line_tax = RoundHalfUp(line_taxable_base * effective_line_tax_rate / 100)
     if tax_on_service_charge and service_charge_amount > 0:
         service_tax = RoundHalfUp(service_charge_amount * global_tax_rate / 100)
     tax_amount = sum(line_tax) + service_tax
     pre_tip_total = after_discount + service_charge_amount + tax_amount
     ```
  2. **`INCLUSIVE` (قیمت منو شامل مالیات است):**
     ```text
     for each taxable line:
         line_tax = RoundHalfUp(line_taxable_base * rate / (100 + rate))
     tax_amount = sum(line_tax)
     pre_tip_total = after_discount + service_charge_amount
     ```
     (VAT is extracted and recorded for VAT reports and official invoices without inflating the customer's total.)

### Step 5 — Delivery Fee, Tip & Rounding
```text
raw_total = pre_tip_total + delivery_fee + tip_amount
```
Optional rounding rule (configurable in Settings: `NONE`, `NEAREST_1000_RIAL`, `NEAREST_5000_RIAL`, `NEAREST_10000_RIAL` — i.e. 100, 500, or 1,000 Toman):
```text
final_total        = ApplyRounding(raw_total, rounding_mode)
rounding_adjustment = final_total - raw_total
```

---

## 2. Split Bill Engine — فروش دونگی (Based on Aria's `SplitOrderPanel` + Improvements)

In the previous Aria web app (`split-order-panel.tsx` and `settlement-dialog.tsx`), split billing worked by:
1. Creating dynamic named groups (`نفر ۱`, `نفر ۲`, ...).
2. Assigning individual item quantities (1 unit, or "all remaining") from the order's item pool to a specific person.
3. Marking any item (e.g., salad, appetizer, hookah, pitcher) as **Shared (مشترک)**, which divides its price equally across all groups.
4. Applying order-level discount, service charge, tip, and VAT **proportionally** to each group based on `group.subtotal / order.subtotal`.
5. Pre-creating one payment row per person (defaulting to POS card) and printing separate **split invoices (`splitInvoiceReceipt`)** per person.

### Improvements in Aria Desktop (fixing edge cases from the old web app)
The old web app had two subtle bugs that we **must** fix in `Aria.Domain.Pricing.SplitBillCalculator`:
1. **Penny/Rial Rounding Drift:** Rounding each group independently could cause `sum(group.final_total) != order.total_amount` by ±1 to ±N Rials, causing `isBalanced` to fail on settlement.
   - **Fix (Largest-Remainder Distribution):** For every proportional component (`shared_item`, `discount_share`, `service_charge_share`, `tax_share`, `tip_share`, `rounding_share`), compute exact values, round down/half-up, and distribute the exact integer remainder `delta = total - sum(shares)` (+1 or -1 Rial at a time) to groups with the largest fractional remainders (or the last group). **Invariant:** `sum(group.final_total) === order.total_amount` ALWAYS holds with 0 Rial error.
2. **Persistence & Partial Settlement:** In the old web app, split groups only lived in React state and were lost after settlement.
   - **Fix:** Persist `order_split_groups` and `order_split_assignments` in PostgreSQL. This enables:
     - Re-printing any individual person's split receipt later.
     - **Progressive / Partial Dongi Settlement:** Person 1 can pay their share and leave while Person 2 & 3 finish their meal; the table stays `OCCUPIED` until all split groups are `PAID` (and the order transitions to `SETTLED` once `sum(paid) == total_amount`).

### Supported Split Modes
1. **By-Item + Shared Items (دونگی آیتمی + اقلام مشترک — primary mode from Aria):**
   - Cashier creates N groups (`نفر ۱`..`نفر N`, editable names).
   - Assigns item quantities (1, custom qty, or "همه") to the active group.
   - Can mark any remaining item quantity as **Shared across all groups** OR **Shared across a selected subset of groups** (e.g., only Person 1 & Person 2 shared a pizza).
   - Validation before finalizing: `remaining_quantity == 0` for every order item, and no group has `subtotal == 0`.
2. **Equal Split (تقسیم مساوی بین N نفر):**
   - Quick shortcut: divides `order.total_amount` equally among `N` persons (`N >= 2`), applying largest-remainder so the sum is exact.
3. **Custom Amount Split (تقسیم مبلغی دلخواه):**
   - Cashier enters exact amounts per person; system validates `sum == order.total_amount`.

### Multi-Order Table Settlement + Split
Just like Aria's `settlement-dialog.tsx`, if a table has multiple open orders (e.g., two separate rounds), the cashier can select all of them into a single settlement session, flatten their items into the split pool, and settle them atomically in one DB transaction.

---

## 3. Tax / VAT Reporting & Return Rules

- **Sales Return (مرجوعی فروش):**
  - Partial or full return of a settled order creates a `SalesReturn` record.
  - Refunded VAT is computed proportionally from the original item's `tax_amount` (never recalculated with a newer tax rate if the global rate changed later).
- **Periodic VAT Report (`vat_reports`):**
  - `sales_vat_collected` = sum of `orders.tax_amount` for `SETTLED` orders in `[from_date, to_date]`.
  - `returns_vat_deducted` = sum of `sales_returns.tax_refunded` in `[from_date, to_date]`.
  - `purchase_vat_credit` = sum of `purchase_orders.tax_amount` (received) + `expenses.tax_amount` minus `purchase_returns.tax_amount` in `[from_date, to_date]`.
  - `net_vat_payable = (sales_vat_collected - returns_vat_deducted) - purchase_vat_credit`.
- **Moadian Readiness (`ITaxInvoiceSubmitter`):**
  - Every settled order gets a sequential immutable `invoice_number` and stores per-line `is_taxable`, `tax_rate`, `tax_amount`, and `moadian_commodity_id`.
  - `ITaxInvoiceSubmitter` interface is registered with a `NoOpTaxInvoiceSubmitter` now, so adding Iranian Tax System (سامانه مؤدیان) JSON signing & submission later requires zero schema changes.

---

## 4. Mandatory Unit Test Matrix (`Aria.Domain.Tests`)

The implementing LLM MUST write unit tests verifying:
1. Exclusive VAT with mixed taxable & exempt items + order-level discount.
2. Inclusive VAT extraction accuracy.
3. Rounding modes (`NONE`, `NEAREST_1000_RIAL`, `NEAREST_10000_RIAL`).
4. Split by item + shared items across 3 and 7 people (prime denominator!) verifying `sum(group.final_total) == order.total_amount` with zero drift.
5. Split with proportional discount + service charge + VAT + tip.
6. Equal split of indivisible amount (e.g., 1,000,000 Rial / 3 = 333,334 + 333,333 + 333,333).
7. Partial sales return preserving historical tax rate.
