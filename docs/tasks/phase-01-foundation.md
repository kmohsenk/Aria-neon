# Phase 1 — Foundation, Auth, RBAC, Settings & Licensing

**Goal:** Bootable `Aria.Server` (Windows Service + ASP.NET Core + PostgreSQL) and `Aria.Desktop` (RTL WPF shell) with working authentication, RBAC, audit logging, settings, and Ed25519 modular licensing.

---

### `P1-01` — Scaffold `.NET 8` Solution & Core Projects
- **Depends on:** None
- **References:** `architecture/00-system-overview.md`, `architecture/01-desktop-solution.md`, `standards/00-coding-standards.md`
- **Deliverables:**
  - Create `desktop/Aria.sln` with projects: `Aria.Domain`, `Aria.Licensing`, `Aria.Contracts`, `Aria.Application`, `Aria.Infrastructure`, `Aria.Server`, `Aria.Desktop.Client`, `Aria.Desktop`, `Aria.Domain.Tests`, `Aria.Server.IntegrationTests`.
  - Enforce project reference rules (Domain has zero dependencies).
  - Configure `Directory.Build.props` (`net8.0`, `Nullable=enable`, `ImplicitUsings=enable`, `TreatWarningsAsErrors=true` for Domain/Application).
  - Add Serilog structured logging and global exception middleware returning the standard error envelope.
- **Acceptance Criteria:** `dotnet build desktop/Aria.sln` and `dotnet test desktop/Aria.sln` succeed with 0 errors.

---

### `P1-02` — Domain Primitives: Money, Jalali Date, Persian Digits & Business Clock
- **Depends on:** `P1-01`
- **References:** `standards/00-coding-standards.md`, `architecture/10-data-backup-migrations.md`
- **Deliverables:**
  - `PersianNumberNormalizer` (converts `۰-۹` and `٠-٩` to Latin digits; formats Rial/Toman with Persian digits and thousand separators).
  - `JalaliDateConverter` using `PersianCalendar` + `Asia/Tehran` timezone.
  - `IBusinessClock` & `BusinessClock` computing `CurrentBusinessDate` using configurable `business_day_cutoff_hour` (default `05:00`).
- **Acceptance Criteria:** Unit tests in `Aria.Domain.Tests` verify leap-year Jalali conversions, digit normalization, and business-day rollover at `04:59` vs `05:00` Tehran time.

---

### `P1-03` — PostgreSQL DbContext, Base Entities & Initial Migration
- **Depends on:** `P1-01`
- **References:** `architecture/02-domain-model.md`
- **Deliverables:**
  - Configure `AriaDbContext` with EF Core 8 + Npgsql (`UseSnakeCaseNamingConvention()`).
  - Add entities & configurations for Phase 1 tables: `users`, `roles`, `role_permissions`, `paired_devices`, `settings`, `audit_logs`, `license_state`.
  - Create initial EF Core migration and automatic startup migration runner + seeder (6 system roles, default `admin` user with forced password change, default settings including `tax_rate = 10`, `tax_mode = EXCLUSIVE`, `currency_display = TOMAN`, `business_day_cutoff_hour = 5`).
- **Acceptance Criteria:** Integration test using Testcontainers PostgreSQL applies migrations cleanly and verifies seeded roles/permissions/settings.

---

### `P1-04` — Authentication (Password + PIN), Refresh Tokens & Manager PIN Override
- **Depends on:** `P1-03`
- **References:** `architecture/09-security-and-audit.md`
- **Deliverables:**
  - Argon2id password & PIN hashing service.
  - Endpoints: `POST /api/auth/login`, `POST /api/auth/pin-login`, `POST /api/auth/refresh`, `POST /api/auth/logout`, `POST /api/auth/verify-manager-pin`, `GET /api/auth/me`.
  - Lockout after 5 consecutive failed attempts (5-minute window).
- **Acceptance Criteria:** Integration tests cover login, PIN switch, token refresh rotation, lockout after 5 failures, and manager PIN verification.

---

### `P1-05` — RBAC Authorization Policies & Immutable Audit Logger
- **Depends on:** `P1-04`
- **References:** `architecture/09-security-and-audit.md`, `product/04-roles-and-permissions.md`
- **Deliverables:**
  - Complete permission catalog constants (`Permissions.Pos.CreateOrder`, `Permissions.Pos.ToggleTax`, etc.).
  - Dynamic permission-based `[Authorize(Policy = ...)]` handler reading role permissions (cached in memory, invalidated on role edit).
  - `IAuditLogger` service writing append-only rows to `audit_logs`.
  - CRUD endpoints for Users and Roles (`/api/users`, `/api/roles`) + read-only `/api/audit-logs` with filters.
- **Acceptance Criteria:** Integration tests verify `403 Forbidden` when a role lacks a permission, and verify audit log entries are written on login and role updates.

---

### `P1-06` — Ed25519 Modular Licensing Engine & Hardware Fingerprinting
- **Depends on:** `P1-03`
- **References:** `architecture/08-licensing.md`, `architecture/01-desktop-solution.md`
- **Deliverables:**
  - `Aria.Licensing`: `HardwareFingerprintProvider` (WMI motherboard/CPU/disk + Base32 Request Code + 2-of-3 match validator), `LicensePayload`, `LicenseVerifier` (Ed25519 verify with embedded public key; dev test keypair for tests), `LicenseCodec` (`ARIA1.<payload>.<sig>`).
  - `ILicenseGuard` + `RequireLicenseModuleFilter` endpoint filter returning `403 MODULE_DISABLED`.
  - Endpoints: `GET /api/licensing/status`, `GET /api/licensing/request-code`, `POST /api/licensing/activate-offline`, `POST /api/licensing/activate-online` (calls configurable cloud URL), `GET /api/system/capabilities`.
  - Clock-tampering check (`last_seen_utc`) and 7-day post-expiry read-only grace mode.
- **Acceptance Criteria:** Unit tests verify valid signature acceptance, tampered payload rejection, 2-of-3 hardware match acceptance, 1-of-3 rejection, expiry grace mode, and `403 MODULE_DISABLED` on gated endpoints.

---

### `P1-07` — Settings API & DPAPI Secret Storage
- **Depends on:** `P1-05`
- **References:** `architecture/09-security-and-audit.md`, `architecture/02-domain-model.md`
- **Deliverables:**
  - `ISecretProtector` (Windows DPAPI `LocalMachine` scope on Windows; safe fallback for non-Windows CI tests).
  - Endpoints: `GET /api/settings`, `PUT /api/settings` (grouped settings with validation for `general`, `tax`, `pos`, `print`, `sms`, `cloud`, `backup`).
- **Acceptance Criteria:** Integration tests verify settings persistence, audit logging on tax/business settings change, and secret encryption round-trip.

---

### `P1-08` — WPF Desktop Shell (`Aria.Desktop`) & Typed Client (`Aria.Desktop.Client`)
- **Depends on:** `P1-04`, `P1-06`, `P1-07`
- **References:** `architecture/01-desktop-solution.md`, `standards/00-coding-standards.md`
- **Deliverables:**
  - `Aria.Desktop.Client`: typed HTTP clients for Auth, Licensing, Users/Roles, Settings, plus auto-refreshing auth handler.
  - `Aria.Desktop`: WPF-UI setup with `FlowDirection="RightToLeft"`, embedded **Vazirmatn** font, custom `MoneyTextBox` (Toman/Rial live formatting) and `JalaliDatePicker` controls.
  - Screens: Login window (Username/Password + PIN tab), License Activation Wizard (Online key + Offline Request Code & `.arialic` import), **First-Run Onboarding Wizard** (4 steps when `onboarding_completed == false`: restaurant info, VAT/currency, first printer setup, forced default admin password change), Main Shell with dynamic capability-driven sidebar, Users & Roles management view, General & Tax Settings view, Audit Log viewer.
- **Acceptance Criteria:** WPF app launches, connects to `Aria.Server`, enforces activation wizard when unlicensed, logs in, and dynamically hides disabled optional modules from the sidebar.
