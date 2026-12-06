# 07 — Desktop ⇄ Cloud Sync Protocol

This protocol connects a restaurant's local `Aria.Server` (Windows) with `aria-cloud-api` (FastAPI) when the `CloudSync` module is licensed and enabled by the restaurant.

## 1. Core Principles

1. **Desktop is Offline-First:** Every POS/kitchen/accounting operation succeeds locally even when the internet is down for days.
2. **Clear Source of Truth:**
   - **Catalog (Menu categories, items, prices, addons, availability):** `Aria.Server` (Desktop) is the source of truth. Edits made in `Aria.Desktop` push to Cloud automatically.
   - **Online Orders:** `aria-cloud-api` creates them (`PENDING_ACCEPTANCE`), `Aria.Server` pulls them, cashier accepts/rejects (or auto-accepts if configured), and `Aria.Server` pushes status transitions (`ACCEPTED` → `PREPARING` → `READY` → `COMPLETED` / `REJECTED`) back to Cloud.
3. **Idempotency Everywhere:** Every message carries a deterministic `idempotency_key` (`uuid`). Retrying the same request never duplicates items or orders.
4. **HTTPS + Per-Tenant API Key + HMAC:** Requests use `Authorization: Bearer <tenant_sync_key>` over TLS 1.2+.

---

## 2. Outbox Pattern (Desktop → Cloud)

When the user edits a menu item, toggles availability, uploads an image, or updates an online order's status in `Aria.Desktop`:
1. In the **same PostgreSQL transaction** as the domain change, `Aria.Server` inserts a row into `sync_outbox` (`id`, `event_type`, `aggregate_id`, `payload_json`, `status = PENDING`).
2. `CloudSyncWorker` wakes up every 5–10 seconds, reads up to 50 `PENDING` outbox rows in order, and sends them in a batch to `POST /api/v1/sync/push`.
3. Cloud processes each event idempotently using `outbox_id`, upserting by `(tenant_id, local_id)`, and returns per-event acks (`APPLIED` / `IGNORED` / `ERROR`).
4. Desktop marks acknowledged rows as `SENT`. Failed rows retry with exponential backoff (10s, 30s, 1m, 5m, capped at 15m).

### Outbox Event Types
- `CATALOG_FULL_SNAPSHOT`: Sent on initial pairing or manual "همگام‌سازی کامل منو" button. Replaces/reconciles all `show_online = true` categories, items, and addon groups.
- `CATEGORY_UPSERTED` / `CATEGORY_DELETED`
- `MENU_ITEM_UPSERTED` / `MENU_ITEM_AVAILABILITY_CHANGED` / `MENU_ITEM_DELETED`
- `ADDON_GROUP_UPSERTED`
- `ORDER_STATUS_UPDATED`: `{ cloudOrderId, status, estimatedMinutes, rejectionReason }`

### Image Sync
When a menu item image is changed locally, `CloudSyncWorker` requests a pre-signed upload URL via `POST /api/v1/sync/media/upload-url`, uploads the WebP-compressed image directly to S3, and includes the resulting `image_url` in the `MENU_ITEM_UPSERTED` payload.

---

## 3. Inbox Polling (Cloud → Desktop)

1. `CloudSyncWorker` polls `GET /api/v1/sync/pull?after_seq=<last_cloud_seq>&limit=50` every 10 seconds (or 3 seconds when active).
2. Cloud returns new `sync_events` (primarily `ONLINE_ORDER_CREATED` and `ONLINE_ORDER_CANCELLED_BY_CUSTOMER`) ordered by `sequence_id`.
3. For each event, `Aria.Server` checks `sync_inbox` by `cloud_event_id`. If already processed, skips it.
4. Otherwise, inside a DB transaction:
   - Inserts into `sync_inbox`.
   - Creates a local `Order` with `source = ONLINE_CLOUD`, `cloud_order_id`, matching local `menu_item_id`s (falling back to snapshot name/price if an item was just deleted locally).
   - If `auto_accept_online_orders = true`, immediately transitions to `IN_KITCHEN` and enqueues kitchen print tickets + KDS event + `ORDER_STATUS_UPDATED(ACCEPTED)` outbox event.
   - Otherwise keeps it in `OPEN` / pending banner and pushes `OnlineOrderArrived` via SignalR to `Aria.Desktop` (which plays an alert sound until acknowledged).
5. Advances `last_cloud_seq` in `settings`.

---

## 4. Pairing Flow (Connecting Desktop to Cloud)

1. Vendor creates a tenant in `/vendor` and generates a one-time **Pairing Code** (or Tenant Slug + Sync API Key).
2. Restaurant manager opens `Aria.Desktop` → **تنظیمات ← منوی آنلاین و اتصال ابری**, enters the cloud URL + pairing code, and clicks **"اتصال"**.
3. `Aria.Server` exchanges the pairing code for the permanent `sync_api_key` (stored encrypted via Windows DPAPI), triggers `CATALOG_FULL_SNAPSHOT`, and starts the `CloudSyncWorker`.
4. Status indicator in WPF header shows: 🟢 متصل (آخرین همگام‌سازی: ۵ ثانیه پیش) / 🟡 آفلاین (۳ مورد در صف) / ⚪ غیرفعال.
