# Coding Standards, Conventions & LLM Implementation Guide

This document defines mandatory engineering rules for any developer or LLM implementing **Aria Restaurant Management Software**.

---

## 1. General Rules

1. **Follow the architecture docs strictly.** Do not invent alternative databases, frameworks, or calculation formulas.
2. **Money is always `long` (Rial) in code and `bigint` in PostgreSQL.** Never use `float`, `double`, or `number` with decimals for Rial amounts.
3. **Dates & Time:**
   - Persist UTC (`DateTimeOffset` in C#, `timestamptz` in PostgreSQL, timezone-aware `datetime` in Python).
   - Display in **Jalali (Persian) calendar** (`Asia/Tehran`, UTC+03:30) using `System.Globalization.PersianCalendar` in C# and `Intl.DateTimeFormat('fa-IR-u-ca-persian')` / `date-fns-jalali` in TypeScript.
   - Always normalize Persian/Arabic digits (`۰-۹`, `٠-٩`) to Latin digits (`0-9`) on input parsing, and format numbers with Persian digits + thousand separators in UI output.
4. **UI Language:** All user-facing strings (WPF, Local Web, Cloud Web, validation messages, receipts, SMS) MUST be in natural, concise **Persian (فارسی)** with `FlowDirection="RightToLeft"` / `dir="rtl"` and the **Vazirmatn** font.
5. **Code Language:** All code identifiers, comments, commit messages, API routes, error codes, and database schemas MUST be in **English**.

---

## 2. C# / .NET 8 & WPF Conventions

- **SDK:** `.NET 8.0`, `<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` for Domain/Application.
- **Naming:** PascalCase for types/methods/properties; `_camelCase` for private fields; `Async` suffix on async methods.
- **Validation:** Use `FluentValidation` on all Application command DTOs; return Persian validation messages in standard `ProblemDetails` (`400 Bad Request`).
- **Concurrency:** Use `CancellationToken` on all async I/O methods. Use EF Core optimistic concurrency (`IsConcurrencyToken()` on `row_version`) for orders, tables, and warehouse stocks.
- **Transactions:** Multi-table financial operations (`SettleOrder`, `CreateSalesReturn`, `ReceivePurchaseOrder`, `CloseShift`) MUST execute inside an explicit `IDbContextTransaction`.
- **WPF MVVM:**
  - Zero business logic in `.xaml.cs` code-behind (only view lifecycle / focus / keyboard-shortcut forwarding).
  - Use `CommunityToolkit.Mvvm` source generators (`[ObservableProperty]`, `[RelayCommand]`).
  - Never block the UI thread (`.Result` / `.Wait()` forbidden).

---

## 3. TypeScript / React (`local-web` & `cloud/web`) Conventions

- **Strict TypeScript:** `"strict": true`, no `any`.
- **RTL First:** Use logical Tailwind classes (`ms-`, `me-`, `ps-`, `pe-`, `text-start`, `text-end`) instead of `ml-`/`mr-` so RTL layout is clean and consistent.
- **State:** Server state via `@tanstack/react-query`; local UI/cart state via `zustand`.
- **API Client:** Typed fetch wrapper with automatic token refresh and Persian error toast display.

---

## 4. Python / FastAPI (`cloud/api`) Conventions

- **Python 3.12+** with full type hints (`mypy` / `ruff` clean).
- **Async everywhere:** `SQLAlchemy 2.0` async sessions (`asyncpg`), `httpx.AsyncClient` for Kavenegar/S3.
- **Migrations:** Every schema change must have an Alembic migration script.
- **Tenant Guard:** Every query on a tenant-scoped table MUST filter by `tenant_id`.

---

## 5. Error Handling & Logging

- **API Error Envelope (both .NET and FastAPI):**
  ```json
  {
    "code": "INSUFFICIENT_CREDIT_LIMIT",
    "message": "مبلغ پرداخت اعتباری از سقف اعتبار مشتری بیشتر است.",
    "details": { "limit": 50000000, "requested": 65000000 }
  }
  ```
- **Structured Logging:** `Serilog` (rolling daily JSON/text files in `C:\ProgramData\AriaRestaurant\Logs\`) for .NET; `structlog` JSON logs for FastAPI. Never log passwords, PINs, API keys, or raw license private keys.

---

## 6. Testing Requirements

Every task is **not done** until its tests pass:
- **`Aria.Domain.Tests` (xUnit):** 100% branch coverage on `Aria.Domain.Pricing` (VAT, discounts, rounding, Split Bill / Dongi) and `Aria.Licensing` (Ed25519 verify, fingerprint tolerance).
- **`Aria.Server.IntegrationTests` (xUnit + Testcontainers PostgreSQL):** End-to-end API tests for Order lifecycle, SettleOrder, Split Bill partial/full settlement, SalesReturn, License module gating (`403 MODULE_DISABLED`), and Outbox/Inbox sync.
- **`cloud/api/tests` (pytest + pytest-asyncio):** Multi-tenant isolation tests, OTP rate-limit tests, Ed25519 license signing/activation tests, idempotent sync tests.

---

## 7. Protocol for the Implementing LLM

When executing tasks from `docs/tasks/`:
1. Execute tasks **strictly in phase and dependency order** (check `Depends on` in each task).
2. Read the referenced architecture doc section BEFORE writing code for a task.
3. Keep each task's diff focused on its acceptance criteria; do not skip unit/integration tests.
4. After completing each task, run the build and test suite (`dotnet test`, `npm run build`, `pytest`) and verify zero errors before moving to the next task.
