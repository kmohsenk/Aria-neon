# 04 — Local Web (Waiter PWA & KDS) and Real-Time Architecture

## 1. Hosting Model

The `local-web/` project (React 18 + Vite + TypeScript + Tailwind CSS + RTL Vazirmatn) compiles to static assets (`dist/`) that are packaged into `Aria.Server/wwwroot/`.
`Aria.Server` serves:
- `/waiter/*` → Waiter Tablet/Mobile PWA (requires `WaiterApp` license feature)
- `/kds/*` → Kitchen Display System (requires `KDS` license feature)
- `/api/*` → REST API
- `/hubs/pos` → SignalR hub for real-time updates

Because it is served over the restaurant's Wi-Fi LAN (`http://<PC-LAN-IP>:5080/waiter`), **no app store installation and no internet connection** are required. Waiters can "Add to Home Screen" on any Android/iOS tablet or phone.

## 2. Device Pairing & Authentication

To keep LAN access simple yet secure:
1. Manager opens **تنظیمات ← دستگاه‌های محلی** in `Aria.Desktop` and clicks **"افزودن دستگاه جدید"**.
2. `Aria.Server` generates a 6-digit one-time pairing code (valid 5 minutes) and displays a **QR Code** containing `http://<LAN-IP>:5080/waiter/pair?code=XXXXXX` (or `/kds/pair?code=XXXXXX`).
3. Waiter scans the QR code (or types the URL + code). The server exchanges the code for a long-lived `device_token` stored in `localStorage` and records the device in `paired_devices`.
4. **Waiter login:** After device pairing, waiters sign in quickly with their personal 4–6 digit **PIN** (getting a short-lived user JWT), so multiple waiters can share a tablet while keeping full user attribution in orders and audit logs.
5. **KDS screen:** Paired once and bound to a specific `kitchen_station_id` (or "All Stations"); no per-user login needed on the kitchen TV.
6. Manager can revoke any paired device immediately from `Aria.Desktop`.

## 3. SignalR Real-Time Hub (`/hubs/pos`)

Clients join SignalR groups upon connection:
- `cashiers` (WPF Desktop)
- `waiters` (Waiter PWAs)
- `kds:all` and `kds:station:{stationId}` (KDS screens)

### Events Pushed by Server

| Event Name | Payload | Target Groups |
|---|---|---|
| `TableStatusChanged` | `{ tableId, status, activeOrderId }` | `cashiers`, `waiters` |
| `OrderCreated` | `{ orderId, orderNumber, source, tableId, status }` | `cashiers`, `waiters` |
| `OrderUpdated` | `{ orderId, version, totalAmount, status }` | `cashiers`, `waiters` |
| `KitchenTicketReceived` | `{ orderId, orderNumber, tableName, orderType, items[], isChange, createdAt }` | `kds:station:{id}`, `kds:all` |
| `KitchenItemStatusChanged` | `{ orderId, orderItemId, kitchenStatus }` | `cashiers`, `waiters`, `kds:all` |
| `OrderReadyForPickup` | `{ orderId, orderNumber, tableName, waiterId }` | `waiters`, `cashiers` |
| `OnlineOrderArrived` | `{ orderId, orderNumber, customerName, totalAmount, orderType }` | `cashiers` |
| `PrintJobFailed` | `{ printJobId, printerName, error }` | `cashiers` |

**Resilience:** SignalR uses automatic reconnect (`0s, 2s, 5s, 10s`). On reconnect, clients immediately refetch active orders/tables so no state is missed during a brief Wi-Fi drop.

## 4. Waiter PWA Capabilities (`/waiter`)

- **Floor & Table View:** Color-coded tables by dining section (آزاد، اشغال، در حال نظافت) with live occupied duration and total.
- **Fast Order Entry:** Category tabs, item search, required/optional addon modal, item notes (e.g. «بدون پیاز», «کم‌نمک»), quantity +/-.
- **Send to Kitchen:** Commits items to `Aria.Server`, which immediately routes **only newly added (`PENDING`) items** to kitchen printers and pushes `KitchenTicketReceived` to KDS.
- **Add Round / Modify:** Add new items to an existing open table order; voiding an already-sent item requires permission (or manager PIN) and triggers a kitchen void ticket.
- **Ready Notification:** Visual + optional audio alert when the kitchen marks the waiter's table order as `READY`.
- **Request Bill (درخواست صورتحساب):** Marks the table as requesting bill on the cashier's WPF screen.

## 5. Kitchen Display System (`/kds`)

- Designed for landscape tablets or TVs mounted in the kitchen (dark high-contrast theme for kitchen visibility, large Persian typography).
- **Ticket Cards:** Shows order number, order type badge (سالن + شماره میز / بیرون‌بر / آنلاین), elapsed timer (green < 10m, amber 10–20m, red > 20m), items with addons & special notes.
- **Change / Void Highlighting:** Newly added items or voided items on an existing order flash with a clear badge (`تغییر` / `حذف شده`).
- **One-Tap Bump:** Tap an item to mark `PREPARING` → `READY`, or tap **"آماده شد (Bump)"** on the card to mark all station items ready.
- **Recall:** Button to view/recall the last 10 bumped tickets in case of accidental tap.
- **Audio Chime:** Plays a distinct chime on new ticket arrival.
