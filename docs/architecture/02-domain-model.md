# 02 — Domain Model & Database Schema

Database: **PostgreSQL 16** (local database `aria`, port `5488`).
Conventions:
- Table and column names: `snake_case`.
- Primary keys: `bigint GENERATED ALWAYS AS IDENTITY` (except lookup/settings where string key is natural).
- Money fields: `bigint` in **Rial** (never `float`/`double`).
- Percentages/rates: `numeric(6,3)` (e.g., `10.000` for 10% VAT).
- Quantities (inventory/recipes/scale items): `numeric(14,4)`.
- Timestamps: `timestamptz` stored in UTC.
- Soft delete where audit/history matters: `deleted_at timestamptz NULL`.
- Optimistic concurrency on mutable aggregates (`orders`, `tables`, `inventory_stocks`): `row_version integer NOT NULL DEFAULT 1`.

---

## 1. Core Identity, RBAC & Settings

### `users`
- `id`, `username` (unique), `full_name`, `phone`, `password_hash` (Argon2id), `pin_hash` (optional 4–6 digit PIN for fast POS/waiter login), `role_id` (FK -> `roles`), `is_active`, `last_login_at`, `created_at`, `updated_at`.

### `roles` & `role_permissions`
- `roles`: `id`, `code` (unique, e.g. `ADMIN`, `MANAGER`, `CASHIER`, `WAITER`, `CHEF`, `ACCOUNTANT`), `name_fa`, `is_system`, `created_at`.
- `role_permissions`: `role_id`, `permission_key` (`varchar(80)`, composite PK). Examples: `pos:create_order`, `pos:apply_discount`, `pos:void_item`, `pos:settle`, `pos:split_bill`, `accounting:manage`, `reports:view_profit`.

### `paired_devices`
- For local Waiter PWA and KDS screens.
- `id`, `name`, `device_type` (`WAITER_TABLET`, `KDS_SCREEN`), `token_hash`, `kitchen_station_id` (nullable, for KDS), `is_active`, `last_seen_at`, `created_at`.

### `settings`
- `key` (PK, `varchar(100)`), `value_json` (`jsonb`), `group` (`general`, `tax`, `pos`, `print`, `sms`, `cloud`, `backup`), `updated_at`, `updated_by`.

### `audit_logs`
- Append-only table.
- `id`, `user_id`, `action` (`varchar(80)`), `entity_type`, `entity_id`, `before_json` (`jsonb`), `after_json` (`jsonb`), `ip_address`, `reason`, `created_at`.

---

## 2. Menu & Kitchen Stations

### `kitchen_stations`
- `id`, `name` (e.g., `آشپزخانه اصلی`, `بار سرد`, `قلیان`, `پیتزا`), `printer_id` (FK -> `printers`, nullable), `sort_order`, `is_active`.

### `menu_categories`
- `id`, `parent_id` (self FK, nullable), `name`, `description`, `image_path`, `sort_order`, `available_from_time` (`time`, nullable — e.g. `07:00` for Breakfast), `available_to_time` (`time`, nullable — e.g. `12:00`), `available_days_mask` (`smallint`, default `127` bitmask Sat–Fri), `is_active`, `show_online`, `cloud_id` (`uuid`, nullable), `updated_at`.

### `menu_items`
- `id`, `category_id` (FK), `kitchen_station_id` (FK, nullable), `code` (SKU/barcode, unique nullable), `name`, `description`, `base_price` (`bigint`, Rial), `unit_type` (`PIECE`, `WEIGHT_KG`), `is_combo` (`boolean`, default `false`), `is_taxable` (`boolean`, default `true`), `tax_rate_override` (`numeric(6,3)`, nullable — if null uses global VAT rate), `moadian_commodity_id` (`varchar(30)`, nullable — future Moadian readiness), `prep_time_minutes`, `image_path`, `available_from_time` (`time`, nullable), `available_to_time` (`time`, nullable), `available_days_mask` (`smallint`, default `127`), `is_available`, `is_active`, `show_online`, `online_price` (`bigint`, nullable — defaults to `base_price`), `sort_order`, `cloud_id` (`uuid`, nullable), `updated_at`, `deleted_at`.

### `menu_item_combos` (Combo / Pack Components)
- `id`, `combo_menu_item_id` (FK -> `menu_items` where `is_combo = true`), `component_menu_item_id` (FK -> `menu_items`), `quantity` (`numeric(14,4)`).
- When a combo item is sold: priced at the combo's `base_price`, kitchen tickets expand/route each component to its own `kitchen_station_id`, and Inventory (`DeductRecipeStockHandler`) deducts recipes for each component × quantity.

### `addon_groups` & `addons` & `menu_item_addon_groups`
- `addon_groups`: `id`, `name` (e.g. `سایز`, `سس اضافه`), `is_required`, `min_select`, `max_select`, `sort_order`, `is_active`.
- `addons`: `id`, `group_id` (FK), `name`, `price_delta` (`bigint`, Rial), `is_available`, `sort_order`.
- `menu_item_addon_groups`: `menu_item_id`, `addon_group_id`, `sort_order` (composite PK).

---

## 3. Dining Hall & Tables

### `dining_sections`
- `id`, `name` (e.g., `سالن اصلی`, `حیاط`, `VIP`), `sort_order`, `is_active`.

### `tables`
- `id`, `section_id` (FK), `number` (`varchar(20)`), `name`, `capacity`, `shape` (`RECT`, `CIRCLE`, `SQUARE`), `pos_x`, `pos_y`, `width`, `height`, `status` (`FREE`, `OCCUPIED`, `CLEANING`, `DISABLED`), `active_order_id` (nullable), `is_active`, `row_version`.

---

## 4. POS, Shifts, Orders & Split Bill (فروش دونگی)

### `cash_shifts`
- `id`, `opened_by` (FK -> `users`), `closed_by` (nullable), `business_date` (`date`), `opened_at`, `closed_at`, `opening_cash` (`bigint`), `expected_cash` (`bigint`), `actual_cash` (`bigint`, nullable), `cash_variance` (`bigint`, nullable), `expected_pos_total` (`bigint`), `actual_pos_total` (`bigint`, nullable — cashier enters end-of-day POS terminal slip total), `pos_variance` (`bigint`, nullable), `status` (`OPEN`, `CLOSED`), `note`.

### `orders`
- `id`, `order_number` (daily sequential int per business_date), `invoice_number` (`varchar(30)`, unique nullable — assigned immutably on settlement for tax/Moadian compliance), `business_date` (`date`), `shift_id` (FK -> `cash_shifts`), `source` (`POS`, `WAITER_APP`, `ONLINE_CLOUD`), `cloud_order_id` (`uuid`, unique nullable), `order_type` (`DINE_IN`, `TAKEAWAY`, `DELIVERY`), `status` (`DRAFT`, `OPEN`, `IN_KITCHEN`, `READY`, `SERVED`, `SETTLED`, `CANCELLED`), `table_id` (nullable), `customer_id` (nullable), `waiter_id` (nullable), `delivery_address`, `delivery_fee` (`bigint`, default 0).
- **Monetary breakdown (all `bigint` Rial, computed by Calculation Engine):**
  - `subtotal`
  - `item_discount_total`
  - `order_discount_amount`, `order_discount_type` (`FIXED`, `PERCENT`, `COUPON`), `order_discount_reason`, `coupon_id` (nullable)
  - `service_charge_rate` (`numeric(6,3)`), `service_charge_amount`
  - `tax_enabled` (`boolean`), `tax_mode` (`EXCLUSIVE`, `INCLUSIVE`), `tax_rate` (`numeric(6,3)`), `tax_amount`
  - `tip_amount`
  - `rounding_adjustment` (can be negative or positive)
  - `total_amount`
  - `paid_amount`
- `is_split` (`boolean`, default `false`), `note`, `created_by`, `settled_by`, `settled_at`, `cancelled_at`, `cancel_reason`, `created_at`, `updated_at`, `row_version`.

### `order_items` & `order_item_addons`
- `order_items`: `id`, `order_id` (FK), `menu_item_id` (FK), `item_name_snapshot`, `kitchen_station_id` (nullable), `quantity` (`numeric(14,4)` — supports piece & weight), `unit_price` (`bigint`), `addons_unit_total` (`bigint`), `discount_amount` (`bigint`), `is_taxable` (`boolean`), `tax_rate` (`numeric(6,3)`), `tax_amount` (`bigint`), `line_total` (`bigint`), `kitchen_status` (`PENDING`, `SENT`, `PREPARING`, `READY`, `SERVED`, `VOIDED`), `note`, `sent_to_kitchen_at`, `voided_at`, `void_reason`, `voided_by`.
- `order_item_addons`: `id`, `order_item_id` (FK), `addon_id` (FK), `addon_name_snapshot`, `price_delta` (`bigint`).

### `order_split_groups` & `order_split_assignments` (Persisted Dongi / Split Bill)
- `order_split_groups`: `id`, `order_id` (FK), `group_index` (int), `label` (`varchar(60)`, e.g. `نفر ۱`), `subtotal` (`bigint`), `discount_share` (`bigint`), `service_charge_share` (`bigint`), `tax_share` (`bigint`), `tip_share` (`bigint`), `rounding_share` (`bigint`), `final_total` (`bigint`), `paid_amount` (`bigint`), `status` (`UNPAID`, `PAID`).
- `order_split_assignments`: `id`, `split_group_id` (FK), `order_item_id` (FK), `assigned_quantity` (`numeric(14,4)`), `is_shared` (`boolean`), `share_denominator` (`int`, default 1), `amount` (`bigint`).

### `payments`
- `id`, `order_id` (FK), `split_group_id` (FK, nullable — links payment to a specific person in split mode), `shift_id` (FK), `method` (`CASH`, `POS_CARD`, `CARD_TRANSFER`, `CREDIT`, `WALLET`, `GIFT_CARD`, `ONLINE`), `amount` (`bigint`), `bank_account_id` (FK, nullable), `pos_terminal_id` (FK, nullable), `reference_number` (`varchar(80)`), `trace_number` (`varchar(40)`), `status` (`COMPLETED`, `VOIDED`, `REFUNDED`), `paid_at`, `created_by`.

---

## 5. Customers, Loyalty & Promotions

### `customers` & `customer_addresses`
- `customers`: `id`, `full_name`, `phone` (unique, normalized `09xxxxxxxxx`), `birth_date` (`date`, nullable), `national_id` (`varchar(20)`, nullable — for official invoices), `economic_code` (`varchar(30)`, nullable), `loyalty_tier` (`BRONZE`, `SILVER`, `GOLD`, `PLATINUM`), `points_balance` (`int`), `wallet_balance` (`bigint`), `credit_limit` (`bigint`), `credit_balance` (`bigint`, amount owed by customer), `note`, `is_active`, `created_at`.
- `customer_addresses`: `id`, `customer_id` (FK), `label`, `address_text`, `postal_code`, `lat`, `lng`, `is_default`.

### `loyalty_transactions`, `coupons`, `coupon_usages`, `gift_cards`, `gift_card_transactions`
- `loyalty_transactions`: `id`, `customer_id`, `order_id` (nullable), `type` (`EARN`, `REDEEM`, `ADJUST`, `BIRTHDAY`), `points_delta`, `balance_after`, `note`, `created_at`.
- `coupons`: `id`, `code` (unique), `type` (`PERCENT`, `FIXED`), `value` (`bigint` or percent), `min_order_amount`, `max_discount_amount`, `usage_limit`, `usage_count`, `valid_from`, `valid_to`, `is_active`.
- `gift_cards`: `id`, `code` (unique), `initial_balance`, `current_balance`, `expires_at`, `status` (`ACTIVE`, `USED`, `EXPIRED`, `CANCELLED`), `customer_id` (nullable).

---

## 6. Operational Accounting & VAT Reporting

Designed for **operational simplicity** (no mandatory manual double-entry journal vouchers), while keeping clean ledgers for cash, bank, persons, expenses, returns, and periodic VAT.

### `bank_accounts` & `pos_terminals`
- `bank_accounts`: `id`, `name`, `bank_name`, `account_number`, `sheba`, `card_number`, `current_balance` (`bigint`), `is_active`.
- `pos_terminals`: `id`, `name`, `provider` (`SEP`, `BEHPARDAKHT`, `PASARGAD`, `SADAD`, `MOCK`), `connection_type` (`TCP`, `SERIAL`, `LOCAL_BRIDGE`), `endpoint` (IP:Port or COM), `terminal_id`, `bank_account_id` (FK), `is_default`, `is_active`.

### `cash_bank_transactions`
- Unified ledger for cash register & bank movements.
- `id`, `transaction_date`, `business_date`, `account_type` (`CASH_REGISTER`, `BANK`), `bank_account_id` (nullable), `direction` (`IN`, `OUT`), `category` (`SALE`, `SALE_RETURN`, `EXPENSE`, `PURCHASE_PAYMENT`, `SUPPLIER_PAYMENT`, `CUSTOMER_SETTLEMENT`, `TRANSFER`, `TAX_PAYMENT`, `PAYROLL`, `OTHER`), `amount` (`bigint`), `reference_type`, `reference_id`, `counterparty_type` (`CUSTOMER`, `SUPPLIER`, `EMPLOYEE`, `OTHER`), `counterparty_id` (nullable), `description`, `created_by`, `created_at`.

### `expenses` & `expense_categories`
- `expense_categories`: `id`, `name` (e.g. `اجاره`, `آب و برق`, `تعمیرات`, `بسته‌بندی`), `is_active`.
- `expenses`: `id`, `category_id`, `expense_date`, `amount` (`bigint`), `tax_amount` (`bigint`, default 0 — input VAT credit if official invoice), `payment_method` (`CASH`, `BANK`, `CHEQUE`), `bank_account_id` (nullable), `vendor_name`, `invoice_ref`, `description`, `created_by`, `created_at`.

### `cheques`
- `id`, `direction` (`RECEIVABLE`, `PAYABLE`), `cheque_number`, `sayad_id` (`varchar(20)`), `bank_name`, `amount` (`bigint`), `due_date` (`date`), `counterparty_name`, `bank_account_id` (nullable), `status` (`PENDING`, `DEPOSITED`, `CLEARED`, `BOUNCED`, `CANCELLED`), `note`, `created_at`.

### `sales_returns` & `sales_return_items`
- `sales_returns`: `id`, `order_id` (FK), `return_date`, `subtotal_refunded`, `tax_refunded`, `total_refunded`, `refund_method`, `reason`, `created_by`, `created_at`.
- `sales_return_items`: `id`, `sales_return_id`, `order_item_id`, `quantity`, `amount`, `tax_amount`.

### `vat_reports`
- Periodic VAT summary (e.g., quarterly / فصل بهار ۱۴۰۵).
- `id`, `period_name`, `from_date`, `to_date`, `gross_sales`, `taxable_sales`, `exempt_sales`, `sales_vat_collected`, `returns_vat_deducted`, `purchase_vat_credit`, `net_vat_payable`, `status` (`DRAFT`, `FINALIZED`, `PAID`), `paid_at`, `payment_transaction_id`, `created_at`.

---

## 7. Optional Modules (License-Gated)

### 7.1 Inventory & Recipes (`Inventory`)
- `warehouses`: `id`, `name`, `is_default`, `is_active`.
- `units`: `id`, `name` (`گرم`, `کیلوگرم`, `لیتر`, `عدد`), `base_unit_id`, `conversion_factor`.
- `inventory_items`: `id`, `code`, `name`, `category_name`, `unit_id`, `min_stock`, `max_stock`, `average_cost` (`bigint` per base unit), `is_active`.
- `warehouse_stocks`: `warehouse_id`, `inventory_item_id`, `quantity` (`numeric(14,4)`), `row_version` (composite PK).
- `menu_item_recipes`: `id`, `menu_item_id`, `inventory_item_id`, `quantity_per_unit` (`numeric(14,4)`), `unit_id`, `waste_percent` (`numeric(5,2)`).
- `stock_movements`: `id`, `warehouse_id`, `inventory_item_id`, `type` (`PURCHASE_IN`, `SALE_OUT`, `WASTE`, `ADJUSTMENT`, `TRANSFER_IN`, `TRANSFER_OUT`, `RETURN_IN`), `quantity_delta`, `unit_cost`, `reference_type`, `reference_id`, `note`, `created_by`, `created_at`.
- `stock_counts` & `stock_count_items`: physical inventory count sessions with expected vs counted variance.

### 7.2 Purchasing & Suppliers (`Purchasing`)
- `suppliers`: `id`, `name`, `contact_person`, `phone`, `address`, `tax_id`, `balance` (`bigint`, amount owed to supplier), `is_active`.
- `purchase_orders` & `purchase_order_items`: `id`, `po_number`, `supplier_id`, `warehouse_id`, `order_date`, `status` (`DRAFT`, `CONFIRMED`, `RECEIVED`, `CANCELLED`), `subtotal`, `discount_amount`, `tax_amount` (input VAT), `total_amount`, `paid_amount`, `note`.
- `purchase_returns` & `purchase_return_items`: returns to supplier with VAT reversal and stock deduction.

### 7.3 HR, Shifts & Attendance (`HR`)
- `employees`: `id`, `user_id` (nullable FK), `full_name`, `national_id`, `phone`, `position_title`, `employment_type` (`FULL_TIME`, `PART_TIME`, `HOURLY`), `base_salary` (`bigint`), `hourly_rate` (`bigint`), `hire_date`, `status` (`ACTIVE`, `ON_LEAVE`, `TERMINATED`).
- `work_shifts`: `id`, `name`, `start_time`, `end_time`.
- `attendance_records`: `id`, `employee_id`, `work_date`, `shift_id`, `check_in`, `check_out`, `status` (`PRESENT`, `LATE`, `ABSENT`, `LEAVE`), `overtime_minutes`, `note`.
- `leave_requests`: `id`, `employee_id`, `leave_type`, `from_date`, `to_date`, `status` (`PENDING`, `APPROVED`, `REJECTED`), `approved_by`.
- `payroll_runs` & `payroll_items`: monthly simple payroll calculation (base + overtime + bonus - deductions - advances) with payout transaction link.

---

## 8. Printing, Notifications & Sync Infrastructure

- `printers`: `id`, `name`, `role` (`CUSTOMER_RECEIPT`, `KITCHEN`), `connection_type` (`NETWORK_TCP`, `WINDOWS_SPOOLER`), `ip_address`, `port` (default 9100), `windows_printer_name`, `paper_width_mm` (`58` or `80`), `is_default`, `is_active`.
- `print_jobs`: `id`, `printer_id`, `job_type` (`CUSTOMER_INVOICE`, `SPLIT_INVOICE`, `KITCHEN_NEW`, `KITCHEN_CHANGE`, `KITCHEN_VOID`, `SHIFT_REPORT`), `payload_json`, `status` (`PENDING`, `SENT`, `FAILED`), `retry_count`, `last_error`, `created_at`, `sent_at`.
- `sms_templates` & `sms_deliveries`: Kavenegar template mapping, recipient phone, rendered text, provider message id, status (`PENDING`, `SENT`, `FAILED`).
- `sync_outbox`: `id`, `event_type`, `aggregate_id`, `payload_json`, `status` (`PENDING`, `SENT`, `FAILED`), `retry_count`, `created_at`, `sent_at`.
- `sync_inbox`: `cloud_event_id` (PK, `uuid`), `event_type`, `payload_json`, `received_at`, `processed_at`.
- `license_state`: singleton table storing the active signed license blob, hardware fingerprint, last verified timestamp.

---

## 9. Order State Machine

```mermaid
stateDiagram-v2
  [*] --> OPEN : Create POS / Waiter / Accepted Online
  OPEN --> IN_KITCHEN : Send to Kitchen
  IN_KITCHEN --> READY : All kitchen items ready
  READY --> SERVED : Served to table / handed to customer
  OPEN --> SETTLED : Quick POS settle (fast-food)
  IN_KITCHEN --> SETTLED : Pre-pay settle
  READY --> SETTLED : Settle
  SERVED --> SETTLED : Settle
  OPEN --> CANCELLED : Cancel (permission required)
  IN_KITCHEN --> CANCELLED : Cancel + Kitchen Void Ticket
  SETTLED --> [*] : Immutable (post-settlement changes via SalesReturn)
```
