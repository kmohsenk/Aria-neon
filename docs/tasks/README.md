# Aria Restaurant Management Software — LLM Implementation Task Backlog

This folder contains the complete, phase-by-phase engineering task backlog in **English**, structured for direct execution by a coding LLM or engineering team.

## Instructions for the Implementing LLM

1. **Always read first:**
   - [docs/standards/00-coding-standards.md](../standards/00-coding-standards.md)
   - [docs/architecture/00-system-overview.md](../architecture/00-system-overview.md)
   - The specific architecture documents listed in each task's `References` field.
2. **Execute sequentially:** Respect `Depends on` task IDs. Do not start a task until its dependencies build and pass all tests.
3. **Zero shortcuts:**
   - All money is `long` (Rial) in code and `bigint` in PostgreSQL.
   - All UI text and validation errors are in Persian (`fa-IR`, RTL, Vazirmatn).
   - Every task must include the unit/integration tests listed in its `Acceptance Criteria`.
4. **Verification gate per task:** Run `dotnet test` (for `.NET`), `npm run build` (for `local-web` / `cloud/web`), or `pytest` (for `cloud/api`) and confirm zero errors/warnings before marking a task complete.

## Phase Overview

| Phase | File | Scope | Tasks |
|---|---|---|---|
| Phase 1 | [phase-01-foundation.md](phase-01-foundation.md) | Solution setup, DB, Auth, RBAC, Audit, Settings, Licensing Engine, WPF Shell | `P1-01` .. `P1-08` |
| Phase 2 | [phase-02-menu-tables-pos.md](phase-02-menu-tables-pos.md) | Menu (Combos & Schedules) & Addons, Tables & Floor Map, Calculation Engine (VAT + Split Bill / Dongi), POS, Settlement, Cash Shifts & POS Reconciliation | `P2-01` .. `P2-09` |
| Phase 3 | [phase-03-printing-hardware-kds.md](phase-03-printing-hardware-kds.md) | ESC/POS Thermal Printing, Kitchen Routing, Card Terminal Adapter, Scanner/Scale, SignalR, Waiter PWA, KDS | `P3-01` .. `P3-08` |
| Phase 4 | [phase-04-crm-accounting-reports.md](phase-04-crm-accounting-reports.md) | Customers, Loyalty/Coupons/Gift Cards, Kavenegar SMS, Operational Accounting, VAT Reports, Dashboards & Reports | `P4-01` .. `P4-09` |
| Phase 5 | [phase-05-optional-modules.md](phase-05-optional-modules.md) | License-gated Inventory & Recipes (BOM), Purchasing & Suppliers, HR/Attendance/Simple Payroll | `P5-01` .. `P5-06` |
| Phase 6 | [phase-06-cloud-and-sync.md](phase-06-cloud-and-sync.md) | FastAPI Multi-Tenant Cloud, Next.js Online Menu & Ordering, Vendor License Panel, Desktop-Cloud Sync Worker | `P6-01` .. `P6-08` |
| Phase 7 | [phase-07-installer-hardening.md](phase-07-installer-hardening.md) | Backup/Restore, WiX Windows Installer, Security Hardening, E2E Verification | `P7-01` .. `P7-04` |
