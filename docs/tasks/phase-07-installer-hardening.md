# Phase 7 — Backup/Restore, Windows Installer, Hardening & E2E Verification

**Goal:** Production-ready commercial packaging: automated backup & safe restore, single-click Windows installer bundle, security hardening, and full end-to-end release verification.

---

### `P7-01` — Automated PostgreSQL Backup & Safe Restore Engine
- **Depends on:** `P1-07`
- **References:** `architecture/10-data-backup-migrations.md`
- **Deliverables:**
  - `BackupService` invoking `pg_dump --format=custom --compress=6` and `pg_restore --list` integrity check.
  - `ScheduledBackupWorker` running daily at configured hour (default 04:30) + optional on-shift-close trigger + secondary path copy + 30-day retention rotation.
  - Endpoints (`system:backup_license` permission): `GET /api/backups`, `POST /api/backups/now`, `POST /api/backups/restore` (requires `ADMIN` password re-verification, takes emergency pre-restore snapshot, terminates active DB sessions, restores, restarts service).
  - WPF Backup & Restore settings view.
- **Acceptance Criteria:** Integration test creates a backup, mutates data, restores from the backup, and verifies exact pre-mutation state is recovered.

---

### `P7-02` — Windows Service Packaging & WiX v4 Commercial Installer (`AriaSetup.exe`)
- **Depends on:** `P3-05`, `P7-01`
- **References:** `architecture/10-data-backup-migrations.md`, `architecture/00-system-overview.md`
- **Deliverables:**
  - Configure `Aria.Server` with `UseWindowsService()` and health endpoint `/api/system/health`.
  - Create `desktop/tools/Aria.Installer` (WiX Toolset v4 bundle) that:
    1. Installs `.NET 8 Desktop` & `ASP.NET Core 8` runtimes if absent.
    2. Silently installs PostgreSQL 16 as service `postgresql-aria` on port `5488`, initializes DB `aria` and `aria_app` user with generated random password stored via DPAPI.
    3. Installs and starts `AriaServer` Windows Service + adds Private-profile Windows Firewall inbound rule for TCP `5080`.
    4. Installs `Aria.Desktop` + Desktop/Start Menu shortcuts.
    5. Supports clean in-place upgrades (stop service → update files → start service → auto pre-migration backup + EF Core migrate).
- **Acceptance Criteria:** Fresh install on a clean Windows 10/11 VM completes unattended, starts both services, passes `/api/system/health`, and launches `Aria.Desktop` to the Activation Wizard.

---

### `P7-03` — Cloud Deployment Stack (`cloud/deploy`)
- **Depends on:** `P6-07`
- **References:** `architecture/06-cloud-platform.md`
- **Deliverables:**
  - Production `Dockerfile`s for `cloud/api` and `cloud/web`.
  - `cloud/deploy/docker-compose.prod.yml` (FastAPI, Next.js, PostgreSQL 16, Redis, Nginx reverse proxy with SSL config template).
  - Automated DB backup cron script for Cloud PostgreSQL and `.env.example` documenting all required secrets (including Ed25519 private key, Kavenegar API key, S3 credentials).
- **Acceptance Criteria:** `docker compose up --build` brings up the entire cloud stack cleanly with passing health checks.

---

### `P7-04` — Security Hardening & End-to-End Release Checklist
- **Depends on:** `P5-06`, `P6-08`, `P7-01`, `P7-02`, `P7-03`
- **References:** `architecture/09-security-and-audit.md`, `standards/00-coding-standards.md`
- **Deliverables:**
  - Verify zero secrets in logs or git; verify DPAPI protection of DB password, Kavenegar key, and Cloud Sync key.
  - Execute full E2E verification script covering:
    1. Fresh install → Offline `.arialic` activation (Core only) → verify Inventory/Purchasing/HR hidden and return `403 MODULE_DISABLED`.
    2. Upgrade license to enable all modules → verify immediate unlock without restart/reinstall.
    3. Full restaurant day: open shift → Waiter PWA order → KDS bump + kitchen print → post-send void with Manager PIN → Split Bill (Dongi with shared item + VAT + discount) → progressive multi-payment settle → partial sales return → quarterly VAT report → close shift Z-report.
    4. Disconnect internet → edit menu price → place online order from `cloud/web` → reconnect internet → verify menu pushes and online order arrives without duplicates.
    5. Backup & restore round-trip.
- **Acceptance Criteria:** All automated test suites (`dotnet test`, `pytest`, `npm run build`) and all 5 E2E scenarios pass 100%.
