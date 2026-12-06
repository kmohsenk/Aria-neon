# 10 — Data Management, Backup, Migrations & External Integrations

## 1. Database & Business Day Rollover

- **PostgreSQL 16** runs locally on port `5488`, database `aria`, dedicated least-privilege DB user `aria_app`.
- **Migrations:** Managed via EF Core Migrations (`Aria.Infrastructure/Persistence/Migrations`). On `Aria.Server` startup, `Database.MigrateAsync()` runs automatically **after** taking an automatic pre-migration safety backup if pending migrations exist.
- **Business Day Cut-off (`business_day_cutoff_hour`, default `05:00` Asia/Tehran):**
  - An order created at `01:30 AM` on 1405/03/15 belongs to `business_date = 1405/03/14`.
  - Centralized helper `IBusinessClock.GetCurrentBusinessDate()` is used everywhere (orders, shifts, cash transactions, daily reports) so late-night cafes/restaurants never split a single night's revenue across two days.

---

## 2. Backup & Restore Strategy

Restaurant data is mission-critical; PCs fail.
- **Automated Daily Backup (`ScheduledBackupWorker`):**
  - Runs `pg_dump --format=custom --compress=6` at configured hour (default 04:30) and/or on every shift close (optional setting).
  - Writes to `C:\ProgramData\AriaRestaurant\Backups\aria_YYYYMMDD_HHmmss.dump` plus an optional **secondary destination** (second drive / USB / network share).
  - Retention policy: keep last 30 daily backups automatically.
- **Manual One-Click Backup & Restore (in WPF Settings → پشتیبان‌گیری):**
  - **Backup Now:** Triggers immediate dump and lets user save a copy anywhere.
  - **Restore:** Requires `ADMIN` password re-entry, verifies `.dump` header integrity via `pg_restore --list`, takes an emergency snapshot of the current DB, drops/recreates connections, runs `pg_restore`, and restarts `Aria.Server`.

---

## 3. External Integrations

### A. Kavenegar SMS (`ISmsSender`)
Used in both `Aria.Server` (local notifications) and `aria-cloud-api` (customer OTP).
- **Endpoints used:**
  - `POST https://api.kavenegar.com/v1/{API-KEY}/verify/lookup.json` — for fast pattern/template messages (OTP, order confirmation, birthday greeting, credit settlement, digital receipt summary).
  - `POST https://api.kavenegar.com/v1/{API-KEY}/sms/send.json` — for general/campaign SMS.
- **Configuration:** API Key (DPAPI-encrypted), Sender Line number, template names mapped to events (`ORDER_RECEIPT`, `CUSTOMER_BIRTHDAY`, `LOYALTY_WELCOME`, `CREDIT_REMINDER`).
- **Reliability:** All local SMS sends go through `sms_deliveries` queue (`SmsDispatchWorker`) with retry on transient network failure and credit-balance check endpoint (`account/info.json`) shown in WPF Settings.

### B. Iranian Tax System — Moadian Readiness (`ITaxInvoiceSubmitter`)
Not active in the initial release, but architecturally wired:
- `Order` stores immutable sequential `invoice_number`, `tax_mode`, `tax_rate`, `tax_amount`, and buyer `national_id` / `economic_code` (from `Customer`).
- `OrderItem` stores `moadian_commodity_id` (شناسه کالا/خدمت ۱۳ رقمی), `is_taxable`, `tax_rate`, `tax_amount`.
- `ITaxInvoiceSubmitter` interface with `SubmitInvoiceAsync(long orderId)` and `CancelInvoiceAsync(long orderId)` is registered with `NoOpTaxInvoiceSubmitter`. Adding Moadian later only requires implementing this interface + adding a `tax_submissions` status table.

---

## 4. Windows Installer & Updates (`desktop/tools/Aria.Installer`)

- Built with **WiX Toolset v4** producing a single signed `AriaSetup-<version>.exe` bundle:
  1. Installs `.NET 8 Desktop Runtime` + `ASP.NET Core 8 Runtime` (if missing).
  2. Silently installs PostgreSQL 16 service (`postgresql-aria`) on port `5488` with random strong password stored in DPAPI-protected `appsettings.Production.json`.
  3. Installs and starts `AriaServer` Windows Service + adds Private-network Firewall rule for TCP `5080`.
  4. Installs `Aria.Desktop` WPF app + Desktop & Start Menu shortcuts.
- **Updates:** In-place MSI upgrade stops `AriaServer`, updates binaries, starts `AriaServer` (which takes a pre-migration backup and runs EF Core migrations automatically).
