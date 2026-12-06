# 06 — Aria Cloud Platform Architecture (Online Menu, Ordering & Vendor Panel)

Aria Cloud is a **separate, vendor-hosted multi-tenant platform** serving two purposes:
1. **Digital QR Menu & Online Ordering** for restaurants that subscribe to the online service (connected optionally to their local `Aria.Server`).
2. **Vendor Licensing & Tenant Management Panel** for the software vendor to create restaurant accounts, issue/revoke modular licenses, and monitor sync health.

---

## 1. Tech Stack

- **Backend (`cloud/api`):** Python 3.12, **FastAPI**, SQLAlchemy 2.0 (async) + `asyncpg`, Alembic migrations, Pydantic v2, PostgreSQL 16, Redis (OTP codes, rate limiting, public menu cache).
- **Frontend (`cloud/web`):** **Next.js 14+ (App Router)**, React 18, TypeScript, Tailwind CSS, shadcn/ui, RTL Persian (`dir="rtl"`, Vazirmatn font), TanStack Query.
- **Media Storage:** S3-compatible object storage (e.g., ArvanCloud Object Storage / MinIO) for restaurant logos and menu item photos.
- **Deployment (`cloud/deploy`):** Docker Compose + Nginx reverse proxy with wildcard SSL (`*.ariarestaurant.ir` or path-based `ariarestaurant.ir/<slug>`).

---

## 2. Multi-Tenancy Model

**Shared Database, Shared Schema with strict `tenant_id` isolation:**
- Every tenant-owned table has `tenant_id uuid NOT NULL` with composite indexes `(tenant_id, ...)`.
- Tenant resolution:
  - **Public Menu / Ordering:** resolved by subdomain (`<slug>.ariarestaurant.ir`) or path (`/<slug>`).
  - **Desktop Sync API:** resolved from the authenticated `sync_api_key` (each tenant has a rotated secret key).
  - **Restaurant Cloud Admin:** resolved from JWT `tenant_id` claim.
  - **Vendor Super-Admin (`/vendor`):** authenticated via separate vendor admin role; bypasses single-tenant filter explicitly.
- A FastAPI dependency `get_current_tenant()` injects `tenant_id` into every repository query to prevent cross-tenant data leakage.

---

## 3. Cloud Database Schema (Summary)

### Vendor & Licensing Tables
- `tenants`: `id (uuid)`, `slug (unique)`, `name`, `phone`, `address`, `logo_url`, `theme_config (jsonb)`, `online_ordering_enabled`, `is_active`, `sync_api_key_hash`, `last_sync_at`, `created_at`.
- `licenses`: `id (uuid)`, `tenant_id (nullable)`, `customer_name`, `hardware_fingerprint`, `enabled_modules (jsonb)`, `issued_at`, `expires_at (nullable)`, `status (ACTIVE, REVOKED, EXPIRED)`, `signed_blob (text)`, `notes`.
- `vendor_users`: `id`, `email`, `password_hash`, `full_name`, `role (SUPER_ADMIN, SUPPORT)`, `is_active`.

### Tenant Catalog Tables (Mirrored from Desktop or Edited in Cloud)
- `cloud_categories`: `id (uuid)`, `tenant_id`, `local_id (bigint, nullable)`, `name`, `description`, `image_url`, `available_from_time (time, nullable)`, `available_to_time (time, nullable)`, `available_days_mask (smallint)`, `sort_order`, `is_active`, `updated_at`.
- `cloud_menu_items`: `id (uuid)`, `tenant_id`, `category_id`, `local_id (bigint, nullable)`, `name`, `description`, `price (bigint)`, `is_combo`, `is_taxable`, `tax_rate`, `image_url`, `available_from_time (time, nullable)`, `available_to_time (time, nullable)`, `available_days_mask (smallint)`, `is_available`, `is_active`, `sort_order`, `updated_at`.
- `cloud_addon_groups` & `cloud_addons`: mirrored from desktop with `local_id` mapping.

### Public Customer, Online Orders & Payment Gateway Tables
- `cloud_customers`: `id (uuid)`, `phone (unique)`, `full_name`, `created_at`. (OTP login via Kavenegar.)
- `cloud_customer_addresses`: `id`, `customer_id`, `tenant_id`, `label`, `address_text`, `lat`, `lng`.
- `cloud_orders`: `id (uuid)`, `tenant_id`, `order_code`, `customer_id`, `order_type (DINE_IN_QR, TAKEAWAY, DELIVERY)`, `table_number (nullable)`, `delivery_address`, `delivery_fee`, `subtotal`, `discount_amount`, `tax_amount`, `total_amount`, `payment_method (ONLINE_GATEWAY, PAY_AT_COUNTER, CASH_ON_DELIVERY)`, `payment_status (UNPAID, PENDING, PAID, FAILED, REFUNDED)`, `status (PENDING_PAYMENT, PENDING_ACCEPTANCE, ACCEPTED, PREPARING, READY, OUT_FOR_DELIVERY, COMPLETED, REJECTED, CANCELLED)`, `local_order_id (bigint, nullable)`, `note`, `created_at`, `updated_at`.
- `cloud_order_items` & `cloud_order_item_addons`.
- `cloud_payment_transactions`: `id (uuid)`, `tenant_id`, `cloud_order_id`, `provider (ZARINPAL, ZIBAL, BEHPARDAKHT, MOCK)`, `amount (bigint)`, `authority (varchar)`, `ref_id (varchar, nullable)`, `card_pan (varchar, nullable)`, `status (INITIATED, VERIFIED, FAILED, EXPIRED)`, `raw_callback (jsonb)`, `created_at`, `verified_at`.
- `sync_events`: append-only event log per tenant for desktop polling (`sequence_id bigserial`, `tenant_id`, `event_type`, `payload_json`, `created_at`).

### Online Payment Gateway Abstraction (`IPaymentGateway`)
- Each tenant configures their own payment gateway credentials (merchant ID / API key, encrypted at rest) in `/portal` (or uses `MOCK` in staging).
- Flow: `POST /api/v1/public/{slug}/orders` with `ONLINE_GATEWAY` creates the order in `PENDING_PAYMENT` (NOT yet pushed to desktop), initiates gateway session, and returns `payment_url`. On gateway callback (`GET /api/v1/public/payments/callback/{provider}`), FastAPI verifies the transaction server-to-server, marks `payment_status = PAID` & `status = PENDING_ACCEPTANCE`, and **only then** appends `ONLINE_ORDER_CREATED` to `sync_events` so the desktop receives verified paid orders.

---

## 4. FastAPI Module Structure (`cloud/api`)

```
cloud/api/
├─ app/
│  ├─ main.py
│  ├─ core/           config.py, database.py, redis.py, security.py, licensing_crypto.py (Ed25519 signing)
│  ├─ models/         tenant.py, license.py, catalog.py, order.py, sync.py
│  ├─ schemas/        Pydantic v2 DTOs
│  ├─ api/v1/
│  │  ├─ public/      menu.py, auth_otp.py, orders.py
│  │  ├─ sync/        catalog_push.py, orders_pull.py, order_status.py, heartbeat.py
│  │  ├─ licensing/   activate.py, verify.py
│  │  └─ vendor/      tenants.py, licenses.py, dashboard.py
│  └─ services/       kavenegar.py, s3_storage.py, license_issuer.py, order_service.py
└─ alembic/
```

---

## 5. Next.js Web App Surfaces (`cloud/web`)

1. **Public Digital Menu & Ordering (`/[slug]`):**
   - Fast SSR/ISR mobile-first Persian menu with category sticky tabs, item search, item detail sheet with addon selection, cart drawer, OTP phone login, checkout (Dine-in QR with `?table=5`, Takeaway, or Delivery), live order tracking page.
   - If the restaurant only wants a **view-only QR menu** (`online_ordering_enabled = false`), cart and checkout buttons are hidden cleanly.
2. **Restaurant Cloud Portal (`/portal`):**
   - Allows the restaurant owner to customize QR menu branding (logo, colors, working hours, QR code poster generator for tables) and view online orders status.
3. **Vendor Admin Panel (`/vendor`):**
   - Manage restaurant tenants, issue/renew/revoke Ed25519 licenses (both online activation keys and offline request-code → activation-code generator), toggle optional modules per customer, monitor desktop sync heartbeats.
