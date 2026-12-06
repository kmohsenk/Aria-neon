# Phase 3 — Printing, Hardware, SignalR Real-Time, Waiter PWA & KDS

**Goal:** Production-grade Persian thermal printing, hardware adapters (card terminal interface, scanner, scale, cash drawer), SignalR real-time hub, and the local Waiter PWA + Kitchen Display System.

---

### `P3-01` — Persian Bitmap ESC/POS Print Engine & Print Queue Worker
- **Depends on:** `P2-06`
- **References:** `architecture/05-printing-and-hardware.md`
- **Deliverables:**
  - EF Core entities & migration for `printers`, `print_jobs`.
  - `SkiaSharp` + HarfBuzz RTL receipt renderer using embedded `Vazirmatn` font (58mm = 384px, 80mm = 576px, 1-bit monochrome raster `GS v 0` ESC/POS encoder + cut + cash drawer kick command).
  - Templates: `CUSTOMER_INVOICE` (with automatic `*** المثنی / چاپ مجدد ***` stamp on reprints + audit log), `SPLIT_INVOICE`, `KITCHEN_NEW` (delta-only for newly added rounds + combo component expansion), `KITCHEN_CHANGE`, `KITCHEN_VOID`, `SHIFT_REPORT` (including cash & POS terminal reconciliation).
  - Transport drivers: `TcpRawPrinterTransport` (port 9100, 5s timeout) and `WindowsSpoolerRawTransport` (Win32 `WritePrinter`).
  - `PrintQueueWorker` hosted service with retry (max 5) + `PrintJobFailed` SignalR alert.
  - Endpoints: CRUD `/api/printers`, `POST /api/printers/{id}/test`, `GET /api/print-jobs`, `POST /api/print-jobs/{id}/retry`, `POST /api/orders/{id}/print-invoice`, `POST /api/orders/{id}/print-split/{groupId}`.
- **Acceptance Criteria:** Unit tests verify ESC/POS byte stream generation (header, raster width, cut bytes) and render sample Persian receipts to PNG artifacts for visual verification; integration tests verify station-based kitchen routing and change/void ticket enqueueing.

---

### `P3-02` — Bank POS Card Terminal Adapter Interface & Mock Driver
- **Depends on:** `P2-07`
- **References:** `architecture/05-printing-and-hardware.md`
- **Deliverables:**
  - `IPosTerminalAdapter` interface + `PosTerminalRegistry` in `Aria.Application` / `Aria.Infrastructure`.
  - `MockPosTerminalAdapter` (configurable success/fail/timeout for dev & QA).
  - EF Core entity & endpoints for `pos_terminals` (linked to `bank_accounts` or placeholder bank id).
  - Endpoint `POST /api/payments/pos-terminal/send` with cancellation support + WPF Settlement Dialog **"ارسال به کارتخوان"** button that auto-fills `reference_number` and `trace_number`.
- **Acceptance Criteria:** Integration test exercises `MockPosTerminalAdapter` success & timeout paths; manual reference fallback works when terminal is offline.

---

### `P3-03` — Barcode Scanner, Weighing Scale & Cash Drawer Integration (WPF)
- **Depends on:** `P2-09`, `P3-01`
- **References:** `architecture/05-printing-and-hardware.md`
- **Deliverables:**
  - `BarcodeScannerService` in `Aria.Desktop`: detects HID wedge scan bursts, parses standard barcodes and weighted scale barcodes (`2X CCCCC WWWWW C`), adds item/weight directly to active POS cart.
  - `ScaleReaderService` in `Aria.Desktop`: reads weight over `System.IO.Ports.SerialPort` with configurable COM port, baud rate, and regex pattern; populates `WEIGHT_KG` items.
  - Cash drawer kick on cash settlement + manual **"باز کردن کشو"** button gated by `pos:open_drawer` + audit log.
- **Acceptance Criteria:** Unit tests verify EAN-13 and weighted barcode parsing and scale frame regex parsing.

---

### `P3-04` — SignalR Real-Time Hub & Device Pairing API
- **Depends on:** `P2-06`, `P1-06`
- **References:** `architecture/04-local-web-and-realtime.md`
- **Deliverables:**
  - SignalR hub `/hubs/pos` with group membership (`cashiers`, `waiters`, `kds:all`, `kds:station:{id}`).
  - Broadcast events on order create/update, table status change, kitchen ticket send, kitchen item status change, order ready, print job failed.
  - Device pairing endpoints: `POST /api/devices/pairing-code` (generates 6-digit code valid 5m + LAN URL for QR), `POST /api/devices/pair` (exchanges code for `device_token`), `GET /api/devices`, `DELETE /api/devices/{id}` (revokes token immediately).
  - Enforce `WaiterApp` / `KDS` license module flags and `max_waiter_devices` limit.
- **Acceptance Criteria:** Integration tests verify QR pairing, device revocation, license limit enforcement, and SignalR event delivery.

---

### `P3-05` — Scaffold `local-web` (React + Vite + Tailwind RTL PWA) & Static Hosting
- **Depends on:** `P3-04`
- **References:** `architecture/04-local-web-and-realtime.md`, `standards/00-coding-standards.md`
- **Deliverables:**
  - Initialize `local-web/` with React 18, Vite, TypeScript (`strict`), Tailwind CSS, Vazirmatn font, `dir="rtl"`, PWA manifest + service worker (app shell caching).
  - Shared API client (device token + waiter JWT), SignalR hook with auto-reconnect + refetch-on-reconnect.
  - Build script copying `local-web/dist` into `Aria.Server/wwwroot` and SPA fallback routing in `Aria.Server` for `/waiter/*` and `/kds/*`.
- **Acceptance Criteria:** `npm run build` succeeds; `Aria.Server` serves `/waiter` and `/kds` over LAN IP.

---

### `P3-06` — Waiter PWA (`/waiter`)
- **Depends on:** `P3-05`
- **References:** `architecture/04-local-web-and-realtime.md`, `product/03-features-online-and-licensing.md`
- **Deliverables:**
  - Device Pairing screen (reads `?code=` from QR or manual entry) + Waiter PIN keypad login.
  - Section & Table grid with live SignalR status badges.
  - Mobile-friendly Order Entry screen (categories, search, addon modal, item notes, send to kitchen, view existing table order, add new round, request bill button).
  - Ready-for-pickup toast & optional chime when kitchen bumps an order.
- **Acceptance Criteria:** Waiter can pair a browser, log in with PIN, place a dine-in order, see it immediately on WPF Floor Map, and receive ready notification.

---

### `P3-07` — Kitchen Display System (`/kds`)
- **Depends on:** `P3-05`
- **References:** `architecture/04-local-web-and-realtime.md`, `product/03-features-online-and-licensing.md`
- **Deliverables:**
  - High-contrast dark-theme KDS grid showing active kitchen tickets filtered by paired `kitchen_station_id` (or All).
  - Color-coded elapsed timer (green/amber/red), change/void flashing badges, one-tap item status toggle (`PREPARING` → `READY`), full-card **"آماده شد (Bump)"**, audio chime on new ticket, and **Recall** drawer for last 10 bumped tickets.
  - API endpoint `PATCH /api/kds/items/{orderItemId}/status` & `POST /api/kds/orders/{orderId}/bump`.
- **Acceptance Criteria:** Sending an order from WPF or Waiter PWA appears on `/kds` within 1 second; bumping marks items `READY` and pushes `OrderReadyForPickup` to Waiter PWA and WPF.

---

### `P3-08` — WPF Views: Printer Settings, Print Queue & Paired Devices
- **Depends on:** `P3-01`, `P3-02`, `P3-04`
- **References:** `architecture/04-local-web-and-realtime.md`, `architecture/05-printing-and-hardware.md`
- **Deliverables:**
  - Printer setup view (Network TCP / Windows Spooler, 58mm/80mm, Test Print button, Station mapping).
  - Print Queue monitor (filter failed jobs, Retry / Reroute button, top-bar failure badge).
  - Hardware Settings view (POS Terminals list, Barcode/Scale COM config).
  - Local Devices view (QR code generator dialog for Waiter PWA & KDS, active devices list, Revoke button).
- **Acceptance Criteria:** Manager can configure a printer, test print, pair a Waiter tablet via QR, and revoke it from WPF.
