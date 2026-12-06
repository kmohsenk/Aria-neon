# 00 — System Overview

> Product: **Aria Restaurant Management Software** (نرم‌افزار مدیریت رستوران آریا)
> Audience of this document: the engineer / LLM implementing the system.
> Language rule: architecture, standards and tasks are in English. Product documents (`docs/product`) are in Persian and are the source of truth for *behaviour*. This folder is the source of truth for *how it is built*.

## 1. Product family

Aria is a family of four deployable units. Only the first is mandatory for a customer.

| # | Unit | Code name | Runs on | Tech | Mandatory |
|---|------|-----------|---------|------|-----------|
| 1 | Desktop suite (server service + WPF client + local web) | `Aria.Desktop` / `Aria.Server` | Customer's single Windows PC | .NET 8, WPF, ASP.NET Core, PostgreSQL 16 | Yes |
| 2 | Waiter & Kitchen web app (PWA) | `aria-local-web` | Served by unit 1 over LAN, opened in tablets/phones/TV browsers | React 18 + Vite + TypeScript | Comes with unit 1 (enabled by license) |
| 3 | Aria Cloud — online menu & online ordering | `aria-cloud-api` + `aria-cloud-web` | Vendor-hosted, multi-tenant | FastAPI (Python 3.12) + Next.js 14 (React, TS) + PostgreSQL | No (subscription) |
| 4 | License & vendor admin panel | part of unit 3 (`/vendor` area + `licensing` API module) | Vendor-hosted | same as unit 3 | Vendor only |

## 2. Context diagram

```mermaid
flowchart LR
  subgraph Restaurant["Restaurant LAN (single Windows PC + devices)"]
    WPF["Aria Desktop (WPF client)"]
    SRV["Aria Server (Windows Service, ASP.NET Core)"]
    DB[("PostgreSQL 16 (local)")]
    WEB["Local Web: Waiter PWA + KDS"]
    PRN["Network / USB thermal printers"]
    POS["Bank card terminals (PSP SDKs)"]
    SCL["Barcode scanner / scale"]
    TAB["Waiter tablets / phones"]
    TV["Kitchen screen (browser)"]
    WPF -- "HTTP + SignalR (localhost)" --> SRV
    SRV --> DB
    SRV -- "serves static + API" --> WEB
    TAB -- "HTTP + SignalR over Wi-Fi" --> SRV
    TV -- "HTTP + SignalR" --> SRV
    SRV -- "ESC/POS raw TCP 9100 / Windows spooler" --> PRN
    SRV -- "Adapter (vendor DLL)" --> POS
    WPF -- "HID / serial" --> SCL
  end

  subgraph Cloud["Aria Cloud (vendor hosted)"]
    API["aria-cloud-api (FastAPI)"]
    CWEB["aria-cloud-web (Next.js)"]
    CDB[("PostgreSQL")]
    API --> CDB
    CWEB --> API
  end

  CUST["Restaurant customers (mobile browser)"] --> CWEB
  SRV -- "HTTPS sync (outbox/inbox), optional" --> API
  SRV -- "License activation / heartbeat (optional online)" --> API
  SRV -- "SMS REST" --> KAV["Kavenegar SMS"]
  VENDOR["Vendor staff"] --> CWEB
```

## 3. Key architectural decisions (ADR summary)

| ID | Decision | Rationale |
|----|----------|-----------|
| ADR-01 | **Local-first.** All restaurant operations run without internet. The cloud is an optional add-on. | Iranian internet reliability; customer requirement. |
| ADR-02 | **Single PC, but client/server internally.** Business logic lives in `Aria.Server` (a Windows Service hosting ASP.NET Core on `0.0.0.0:5080`). The WPF app is a thin client that calls the server over `http://localhost:5080`. | Waiter tablets, KDS and background jobs (printing, sync, SMS, backup) must keep running even when the WPF window is closed. Also leaves the door open to multi-PC later without rewrite. |
| ADR-03 | **PostgreSQL 16** installed silently by the installer as a Windows service on port **5488** (non-default to avoid clashes), database `aria`. | User decision; robust, free for commercial use. |
| ADR-04 | **Modular monolith** in .NET: one server process, modules separated by folders/namespaces and by license feature flags. No microservices. | Simplicity for a single-PC product. |
| ADR-05 | **Money is `long` in Rial** everywhere (DB `bigint`). UI shows Toman or Rial according to a setting. Never use floating point for money. | Correctness; Iranian amounts exceed `int`. |
| ADR-06 | **All timestamps stored as UTC `timestamptz`**, displayed in Jalali (Persian) calendar, Asia/Tehran timezone. A **business day** has a configurable cut-off hour (default 05:00) so midnight sales belong to the previous day. | Reports must match how restaurants think. |
| ADR-07 | **One central Calculation Engine** (`Aria.Domain.Pricing`) computes line totals, discounts, service charge, VAT, rounding and bill splits. Server, WPF preview and PWA preview all use the server result; no UI recomputes money independently. | The old Aria web app computed totals in both client and server, which caused drift. |
| ADR-08 | **Optional modules are license-gated feature flags**: `Inventory`, `Purchasing`, `HR`, `WaiterApp`, `KDS`, `CloudConnector`, `Sms`, `Loyalty`. Core is always on. When a module is off, its menus are hidden, its APIs return `403 module_disabled`, and core flows skip its side effects (e.g. no stock deduction). | Customer requirement: inventory / purchasing / HR are optional. |
| ADR-09 | **Cloud sync uses the transactional outbox + idempotent inbox pattern** over HTTPS. Desktop is the source of truth for catalog (menu, prices, availability); cloud is the source of truth for online orders until the desktop accepts them. | Works over unreliable links; no double orders. |
| ADR-10 | **Licensing uses Ed25519-signed license documents** bound to a hardware fingerprint, activatable online or offline (request code → activation code). | Commercial product sold per-site. |
| ADR-11 | **Tax-system (Moadian) readiness**: invoices have immutable numbering, per-line tax data and item tax codes, and an `ITaxInvoiceSubmitter` port with a no-op implementation. | Will be added later without schema rework. |
| ADR-12 | **Persian-only RTL UI** (`FlowDirection=RightToLeft`), Vazirmatn font, Persian digits in UI, Latin digits in storage. | User decision. |

## 4. Repository layout (monorepo)

```
/                          repo root ("Restrunt App")
├─ docs/                   product (fa), architecture (en), standards (en), tasks (en)
├─ desktop/
│  ├─ Aria.sln
│  ├─ src/
│  │  ├─ Aria.Domain/            entities, value objects, domain services, Calculation Engine
│  │  ├─ Aria.Application/       use cases (commands/queries), validators, ports (interfaces)
│  │  ├─ Aria.Infrastructure/    EF Core, repositories, printing, SMS, POS adapters, licensing, sync client
│  │  ├─ Aria.Contracts/         DTOs + API route constants shared by Server and Desktop client
│  │  ├─ Aria.Server/            ASP.NET Core host (Windows Service): REST API, SignalR hubs, static local-web, background jobs
│  │  ├─ Aria.Desktop/           WPF app (MVVM)
│  │  ├─ Aria.Desktop.Client/    typed HTTP + SignalR client used by WPF
│  │  └─ Aria.Licensing/         license model, signature verification, fingerprint (shared with tools)
│  ├─ tools/
│  │  ├─ Aria.Installer/         WiX v4 bundle (PostgreSQL + Server service + Desktop)
│  │  └─ Aria.PrintAgent?        (not needed; printing is in Server)
│  └─ tests/
│     ├─ Aria.Domain.Tests/
│     ├─ Aria.Application.Tests/
│     ├─ Aria.Server.IntegrationTests/   (Testcontainers PostgreSQL)
│     └─ Aria.Desktop.Tests/
├─ local-web/              React + Vite PWA (waiter app + KDS), built output copied into Aria.Server/wwwroot
└─ cloud/
   ├─ api/                 FastAPI (aria-cloud-api)
   ├─ web/                 Next.js (aria-cloud-web): public menu, ordering, restaurant cloud panel, vendor panel
   └─ deploy/              docker-compose, nginx, CI
```

## 5. Runtime processes on the restaurant PC

| Process | Start | Responsibility |
|---------|-------|----------------|
| `postgresql-aria` (Windows service) | Auto | Database |
| `AriaServer` (Windows service, `Aria.Server.exe`) | Auto, delayed | API, SignalR, local web, print queue, sync worker, SMS worker, scheduled backup, license guard |
| `Aria.Desktop.exe` | User | Cashier/manager UI; connects to `http://localhost:5080` |
| Tray helper (inside Aria.Desktop) | With desktop | Shows server status, new online order toast |

The server binds `0.0.0.0:5080` (configurable) so LAN devices can reach the local web. Windows Firewall rule is added by the installer for the private profile only.

## 6. Document map

| File | Topic |
|------|-------|
| [01-desktop-solution.md](01-desktop-solution.md) | Layers, projects, patterns, module flags |
| [02-domain-model.md](02-domain-model.md) | Entities, relations, states |
| [03-calculation-engine.md](03-calculation-engine.md) | Pricing, discount, service charge, VAT, rounding, **bill split (دونگی)** |
| [04-local-web-and-realtime.md](04-local-web-and-realtime.md) | Waiter PWA, KDS, SignalR, device pairing |
| [05-printing-and-hardware.md](05-printing-and-hardware.md) | ESC/POS, printer routing, card terminals, scanner, scale, cash drawer |
| [06-cloud-platform.md](06-cloud-platform.md) | FastAPI + Next.js multi-tenant design & online payment gateway |
| [07-sync-protocol.md](07-sync-protocol.md) | Desktop ⇄ Cloud protocol |
| [08-licensing.md](08-licensing.md) | License format, activation, enforcement |
| [09-security-and-audit.md](09-security-and-audit.md) | Auth, permissions, audit log, data protection |
| [10-data-backup-migrations.md](10-data-backup-migrations.md) | DB, migrations, backup/restore, Kavenegar SMS, Moadian port, Windows installer |
