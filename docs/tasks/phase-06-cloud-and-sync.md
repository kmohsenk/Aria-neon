# Phase 6 — Aria Cloud Platform (FastAPI + Next.js), Vendor License Panel & Desktop Sync

**Goal:** Build the independent multi-tenant cloud backend (FastAPI) and web frontend (Next.js/React) for Digital QR Menus, Online Ordering, and Vendor Licensing, plus the offline-resilient sync engine connecting `Aria.Server` to `aria-cloud-api`.

---

### `P6-01` — Scaffold `cloud/api` (FastAPI + Async SQLAlchemy + Alembic + Redis)
- **Depends on:** None (can run in parallel with desktop phases)
- **References:** `architecture/06-cloud-platform.md`, `standards/00-coding-standards.md`
- **Deliverables:**
  - Initialize `cloud/api/` with Python 3.12, FastAPI, SQLAlchemy 2.0 (`asyncpg`), Alembic, Pydantic v2, Redis client, `structlog`, and `pytest` + `httpx` test setup.
  - Create models & Alembic migration for: `tenants`, `vendor_users`, `licenses`, `cloud_categories`, `cloud_menu_items`, `cloud_addon_groups`, `cloud_addons`, `cloud_customers`, `cloud_customer_addresses`, `cloud_orders`, `cloud_order_items`, `cloud_order_item_addons`, `cloud_payment_transactions`, `sync_events`.
  - Implement strict `get_current_tenant()` dependency for tenant isolation.
- **Acceptance Criteria:** `alembic upgrade head` and `pytest` pass; tenant isolation test proves Tenant A cannot read/write Tenant B data.

---

### `P6-02` — Vendor Auth, Tenant Management & Ed25519 License Issuer API (`cloud/api`)
- **Depends on:** `P6-01`, `P1-06`
- **References:** `architecture/06-cloud-platform.md`, `architecture/08-licensing.md`
- **Deliverables:**
  - Vendor JWT auth (`/api/v1/vendor/auth/login`).
  - Vendor Tenant CRUD (`/api/v1/vendor/tenants`), pairing code generator, sync health overview.
  - Ed25519 License Issuer (`PyNaCl` / `cryptography`) producing the exact `ARIA1.<base64url(payload)>.<base64url(sig)>` format verified by `Aria.Licensing` in C#.
  - Endpoints:
    - `POST /api/v1/vendor/licenses` (create online key OR sign offline Request Code immediately).
    - `POST /api/v1/vendor/licenses/{id}/revoke` & upgrade modules.
    - `POST /api/v1/licensing/activate` (public endpoint called by `Aria.Server` for 1-click online activation).
    - `POST /api/v1/licensing/heartbeat`.
- **Acceptance Criteria:** Cross-language interoperability test: a license signed by Python (`cloud/api`) is verified as valid by C# (`Aria.Licensing` unit test) using the matching Ed25519 public key.

---

### `P6-03` — Public Digital Menu, Kavenegar OTP Auth, Online Payment Gateway & Ordering API (`cloud/api`)
- **Depends on:** `P6-01`
- **References:** `architecture/06-cloud-platform.md`, `architecture/10-data-backup-migrations.md`
- **Deliverables:**
  - Public endpoints:
    - `GET /api/v1/public/{slug}/menu` (Redis-cached, filters time-based categories/items by current Tehran time & weekday, returns restaurant branding, categories, available items & combos, addons, `online_ordering_enabled` flag).
    - `POST /api/v1/public/auth/request-otp` & `POST /api/v1/public/auth/verify-otp` (5-digit OTP stored in Redis with 2m TTL, rate-limited 3/10m, sent via Kavenegar `verify/lookup.json`).
    - `IPaymentGateway` abstraction with `ZarinpalPaymentGateway`, `ZibalPaymentGateway`, and `MockPaymentGateway` + per-tenant encrypted gateway config.
    - `POST /api/v1/public/{slug}/orders`: validates `online_ordering_enabled`, recomputes totals/VAT server-side; if `ONLINE_GATEWAY`, saves order in `PENDING_PAYMENT` and returns `payment_url`; if `PAY_AT_COUNTER` / `CASH_ON_DELIVERY`, saves in `PENDING_ACCEPTANCE` and appends `ONLINE_ORDER_CREATED` to `sync_events`.
    - `GET /api/v1/public/payments/callback/{provider}`: verifies payment server-to-server, updates `cloud_payment_transactions` & `cloud_orders` (`PAID` + `PENDING_ACCEPTANCE`), appends `ONLINE_ORDER_CREATED` to `sync_events`, and redirects browser to order tracking page.
    - `GET /api/v1/public/{slug}/orders/{orderCode}` (live order status tracking).
- **Acceptance Criteria:** `pytest` verifies OTP rate limiting, server-side price/VAT calculation, rejection when `online_ordering_enabled=false`, and `ONLINE_GATEWAY` flow (desktop receives `sync_events` ONLY after verified callback).

---

### `P6-04` — Cloud Sync Endpoints & S3 Media Upload (`cloud/api`)
- **Depends on:** `P6-01`, `P6-03`
- **References:** `architecture/07-sync-protocol.md`
- **Deliverables:**
  - `POST /api/v1/sync/pair` (exchanges one-time pairing code for permanent `sync_api_key`).
  - `POST /api/v1/sync/push` (idempotent batch ingestion of `CATALOG_FULL_SNAPSHOT`, `CATEGORY_UPSERTED`, `MENU_ITEM_UPSERTED`, `MENU_ITEM_AVAILABILITY_CHANGED`, `ADDON_GROUP_UPSERTED`, `ORDER_STATUS_UPDATED`; invalidates Redis public menu cache).
  - `GET /api/v1/sync/pull?after_seq=&limit=` (returns ordered `sync_events` for the tenant).
  - `POST /api/v1/sync/media/upload-url` (returns pre-signed S3 PUT URL for menu images).
- **Acceptance Criteria:** `pytest` verifies sending the exact same push batch twice is 100% idempotent and updates `tenants.last_sync_at`.

---

### `P6-05` — Desktop Outbox/Inbox Sync Worker & Online Order Acceptance (`Aria.Server`)
- **Depends on:** `P2-06`, `P3-04`, `P6-04`
- **References:** `architecture/07-sync-protocol.md`
- **Deliverables:**
  - EF Core entities & migration for `sync_outbox`, `sync_inbox`.
  - Transactional outbox emission on menu/category/addon edits, availability toggles, and online order status changes.
  - `CloudSyncWorker` hosted service (gated by `LicenseFeature.CloudSync`): pushes outbox batches, uploads changed images to S3, pulls `ONLINE_ORDER_CREATED` into `sync_inbox`, creates local `Order(source=ONLINE_CLOUD)`, triggers auto-accept OR pushes `OnlineOrderArrived` SignalR event.
  - Endpoints: `POST /api/cloud/pair`, `POST /api/cloud/sync-now`, `GET /api/cloud/status`, `POST /api/orders/{id}/accept-online`, `POST /api/orders/{id}/reject-online`.
- **Acceptance Criteria:** Integration tests verify offline queueing (edits made while cloud is unreachable sync automatically once reachable), duplicate inbox event deduplication, and online order accept/reject status pushback.

---

### `P6-06` — Next.js Public Digital QR Menu & Online Ordering (`cloud/web`)
- **Depends on:** `P6-03`
- **References:** `architecture/06-cloud-platform.md`, `product/03-features-online-and-licensing.md`
- **Deliverables:**
  - Initialize `cloud/web/` (Next.js 14 App Router, TypeScript, Tailwind CSS, shadcn/ui, `dir="rtl"`, Vazirmatn font).
  - Public menu page `/[slug]`: responsive mobile-first design, sticky category tabs, search, item modal with addon selection, QR table param support (`?table=5`), view-only mode when `online_ordering_enabled=false`.
  - Cart drawer, OTP phone login modal, checkout page (Dine-in QR / Takeaway / Delivery + saved addresses + online payment gateway redirect & payment result handling), and live order status tracker `/[slug]/orders/[orderCode]`.
- **Acceptance Criteria:** `npm run build` succeeds with zero TS/ESLint errors; full mobile browse → OTP → order flow works against local `cloud/api`.

---

### `P6-07` — Next.js Vendor License Panel & Restaurant Cloud Portal (`cloud/web`)
- **Depends on:** `P6-02`, `P6-06`
- **References:** `architecture/06-cloud-platform.md`, `product/03-features-online-and-licensing.md`
- **Deliverables:**
  - `/vendor`: Login, Tenants table (create tenant, toggle online ordering, generate pairing code, view last sync timestamp), Licenses table (issue online license key, **Offline Request-Code → `.arialic` Download / Copy Code Generator**, module checkboxes, upgrade/revoke).
  - `/portal`: Restaurant branding settings (logo, colors, working hours) and printable Table QR Code poster generator (PDF/SVG).
- **Acceptance Criteria:** Vendor can issue an offline `.arialic` file from `/vendor` and activate a local `Aria.Desktop` instance with it.

---

### `P6-08` — WPF Cloud Connector Settings & Incoming Online Order Banner
- **Depends on:** `P6-05`
- **References:** `architecture/07-sync-protocol.md`
- **Deliverables:**
  - WPF Settings tab **"منوی آنلاین و اتصال ابری"** (pair with cloud URL + pairing code, toggle auto-accept, manual "همگام‌سازی کامل منو" button, connection & queue status indicator in top bar).
  - Real-time incoming online order alert banner with chime + Accept (sends to kitchen) / Reject (with reason) dialog.
- **Acceptance Criteria:** Online order placed on `cloud/web` appears on `Aria.Desktop` within 15 seconds; accepting it prints the kitchen ticket and updates status on the customer's browser.
