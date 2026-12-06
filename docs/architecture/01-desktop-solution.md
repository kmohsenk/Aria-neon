# 01 — Desktop Solution Architecture

## 1. Runtime Split: `Aria.Server` + `Aria.Desktop`

Although Aria runs on a **single Windows PC**, the desktop product is split into two executables sharing a single `.NET 8` solution:

1. **`Aria.Server` (ASP.NET Core 8 Web API + Windows Service)**
   - Runs continuously as a Windows Service (`AriaServer`), listening on `http://0.0.0.0:5080` (configurable).
   - Owns the PostgreSQL connection (EF Core 8 + Npgsql), all business rules, SignalR real-time hubs, print queue worker, Kavenegar SMS worker, cloud sync worker, scheduled backup worker, and static file hosting for `local-web` (Waiter PWA + KDS).
2. **`Aria.Desktop` (WPF .NET 8 Client)**
   - Thin, fast, RTL Persian UI for cashiers, managers, and accountants.
   - Communicates exclusively with `Aria.Server` via `Aria.Desktop.Client` (typed `HttpClient` + `HubConnection` over `localhost:5080`).
   - Also owns local HID/Serial peripherals attached to the cashier workstation (USB barcode scanner keyboard wedge, COM-port scale) and sends scanned codes/weights into active ViewModels.

**Why this split?**
- Waiter tablets and KDS displays keep working even if the cashier closes or restarts the WPF app.
- Background jobs (cloud order polling, SMS queue, scheduled backups, print retries) run reliably in a Windows Service.
- Only one process accesses PostgreSQL, eliminating cross-process cache/locking bugs.

## 2. Project Dependency Graph

```mermaid
flowchart TD
  Desktop["Aria.Desktop (WPF)"] --> Client["Aria.Desktop.Client"]
  Desktop --> Contracts["Aria.Contracts"]
  Client --> Contracts
  Server["Aria.Server (ASP.NET Core Host)"] --> App["Aria.Application"]
  Server --> Infra["Aria.Infrastructure"]
  Server --> Contracts
  Infra --> App
  Infra --> Domain["Aria.Domain"]
  Infra --> Lic["Aria.Licensing"]
  App --> Domain
  App --> Contracts
  App --> Lic
```

### Project Responsibilities

| Project | Contents | Allowed Dependencies |
|---|---|---|
| `Aria.Domain` | Entities, value objects (`Money`, `JalaliDate`, `PhoneNumber`), domain enums, **Calculation Engine** (`Aria.Domain.Pricing`), domain exceptions. Zero I/O. | None (pure .NET 8 BCL) |
| `Aria.Licensing` | License payload model, Ed25519 signature verifier, hardware fingerprint generator, offline activation code codec. | `NSec.Cryptography` (or `BouncyCastle`) |
| `Aria.Contracts` | Request/Response DTOs, SignalR event payloads, error code constants, API route constants. | None |
| `Aria.Application` | Use cases organized by vertical feature slice (e.g., `Orders/SettleOrder`, `Menu/UpsertMenuItem`), FluentValidation validators, port interfaces (`IPrintSpooler`, `IPosTerminalAdapter`, `ISmsSender`, `ITaxInvoiceSubmitter`, `IClock`, `ILicenseGuard`). | `Aria.Domain`, `Aria.Contracts`, `Aria.Licensing`, `FluentValidation` |
| `Aria.Infrastructure` | `AriaDbContext` (EF Core 8 + Npgsql), migrations, ESC/POS printer driver, Kavenegar SMS client, POS terminal adapter registry, Cloud HTTP sync client, PostgreSQL `pg_dump` backup runner, DPAPI secret store. | `Aria.Application`, `Aria.Domain`, `Aria.Licensing`, EF Core, Npgsql |
| `Aria.Server` | Minimal API / Controllers, SignalR hubs, auth middleware, license-module endpoint filter, hosted background services, static file server for `wwwroot` (`local-web`). | `Aria.Application`, `Aria.Infrastructure`, `Aria.Contracts` |
| `Aria.Desktop.Client` | Typed HTTP client wrappers and SignalR client manager with auto-reconnect. | `Aria.Contracts` |
| `Aria.Desktop` | WPF views, `CommunityToolkit.Mvvm` ViewModels, RTL resource dictionaries, Vazirmatn font, Persian DatePicker, numeric Toman/Rial input controls, hardware scanner/scale listeners. | `Aria.Desktop.Client`, `Aria.Contracts` |

## 3. Modular Monolith & License Feature Gating

Every optional module is isolated in its own folder under `Aria.Application/Modules/<ModuleName>` and `Aria.Server/Endpoints/<ModuleName>`:

| Feature Key | Module | Default |
|---|---|---|
| `Core` | POS, Menu, Tables, Orders, Split Bill, Basic Customers, Operational Accounting, Printing, Reports, Settings | Always enabled |
| `Inventory` | Warehouses, Ingredients, Recipes (BOM), Auto Stock Deduction, Stock Count, Waste | License-gated |
| `Purchasing` | Suppliers, Purchase Orders, Goods Receipt, Purchase Returns, Supplier Ledger | License-gated |
| `HR` | Employees, Work Shifts, Attendance, Leave, Overtime, Simple Payroll | License-gated |
| `WaiterApp` | Local Waiter PWA & Device Pairing | License-gated |
| `KDS` | Kitchen Display System (local web screen) | License-gated |
| `Loyalty` | Customer Club Tiers, Points, Coupons, Gift Cards, Campaigns | License-gated |
| `Sms` | Kavenegar SMS notifications & templates | License-gated |
| `CloudSync` | Connector to Aria Cloud (Online Menu & Online Orders) | License-gated |

### Enforcement Points
1. **API Layer:** Every endpoint group for an optional module applies `.AddEndpointFilter(new RequireLicenseModuleFilter(LicenseFeature.Inventory))`. If disabled, returns `HTTP 403` with `{ "code": "MODULE_DISABLED", "module": "Inventory" }`.
2. **Domain / Event Hooks:** Core operations (e.g., `SettleOrder`) publish in-process domain notifications (`OrderSettledEvent`). Optional handlers (e.g., `DeductRecipeStockHandler`, `AwardLoyaltyPointsHandler`, `SendReceiptSmsHandler`) check `ILicenseGuard.IsEnabled(...)` at the top of `HandleAsync()` and no-op cleanly if disabled.
3. **WPF & Local Web UI:** On startup/login, the client fetches `GET /api/system/capabilities` returning enabled modules and user permissions. Disabled modules are completely hidden from navigation, settings tabs, and action buttons.

## 4. WPF Client Architecture (`Aria.Desktop`)

- **Pattern:** MVVM using `CommunityToolkit.Mvvm` (`ObservableObject`, `[ObservableProperty]`, `[RelayCommand]`).
- **UI Toolkit:** `WPF-UI` (or `HandyControl` / `MaterialDesignInXaml` — choose **WPF-UI** for clean Windows 11 look + full `FlowDirection="RightToLeft"` support) + custom Persian controls (`JalaliDatePicker`, `MoneyTextBox` with live thousand-separator and Toman/Rial formatting).
- **Navigation:** Left-aligned (in RTL: right-side) collapsible sidebar grouped by module, with keyboard shortcuts for cashier speed (`F1` New Order, `F2` Search Item, `F4` Tables, `F8` Settle, `F9` Split Bill, `Esc` Cancel).
- **Touch & POS ergonomics:** The POS screen supports both mouse/keyboard and touchscreen (minimum 44×44px buttons, large category/item tiles, quick quantity +/- buttons, numeric keypad overlay).
- **Error Handling:** Global `ApiException` handler shows Persian toast notifications (snackbar) and never crashes the app on network/validation errors.
- **Offline/Server-Down Guard:** If `Aria.Server` is unreachable, WPF displays a non-blocking reconnect banner with a one-click "راه‌اندازی مجدد سرویس" (Restart Service) button.
- **First-Run Onboarding Wizard:** Immediately after the first valid license activation (when `onboarding_completed = false`), WPF launches a 4-step guided setup: (1) Restaurant profile (name, phone, address, logo), (2) Tax/VAT rate, tax mode & Toman/Rial display, (3) First thermal printer setup & test print, (4) Mandatory default `admin` password change.

## 5. Background Workers in `Aria.Server`

| Hosted Service | Cadence | Responsibility |
|---|---|---|
| `PrintQueueWorker` | Continuous (Channel + 2s DB poll) | Sends pending `PrintJob`s to ESC/POS printers with exponential retry (max 5 attempts) and notifies WPF on failure. |
| `CloudSyncWorker` | Every 10s (when `CloudSync` enabled & configured) | Pushes outbox events (menu, availability, order status) to Aria Cloud and pulls new online orders into inbox. |
| `SmsDispatchWorker` | Every 5s (when `Sms` enabled) | Sends queued `NotificationDelivery` rows via Kavenegar REST API. |
| `ScheduledBackupWorker` | Daily at configured hour (default 04:30) | Runs `pg_dump` custom format, rotates backups, optionally copies to secondary path. |
| `LicenseHeartbeatWorker` | Every 24h (if online) | Validates license revocation/expiry with Aria Cloud; never blocks offline operation during grace period. |
