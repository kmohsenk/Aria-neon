# 09 — Security, Authentication & Audit Architecture

## 1. Authentication Flows

### A. Desktop Users (`Aria.Desktop` → `Aria.Server`)
- **Primary Login:** Username + Password (hashed with **Argon2id**). Returns short-lived Access JWT (8 hours) + Refresh Token (30 days, rotated on use, stored hashed in DB).
- **Fast POS Switch (PIN Login):** Cashiers/waiters can switch user on the POS screen using a 4–6 digit PIN (`POST /api/auth/pin-login`) without closing open order tabs.
- **Account Lockout:** 5 failed password/PIN attempts lock the account for 5 minutes (logged in `audit_logs`).

### B. Local Web Devices (`Waiter PWA` & `KDS`)
- Device-level bearer token issued during QR pairing (`paired_devices.token_hash`, SHA-256).
- Waiter PWA additionally requires a Waiter PIN to obtain a user JWT so every order item and void is attributed to the specific waiter.
- Network exposure: `Aria.Server` listens on LAN only; Windows Firewall rule restricts port `5080` to the **Private** network profile.

### C. Aria Cloud (`aria-cloud-api`)
- **Public Customers:** Mobile number + 5-digit OTP sent via Kavenegar (`VerifyLookup`), rate-limited via Redis (max 3 OTPs / 10 min per phone & IP).
- **Vendor Admins:** Email + Argon2id password + optional TOTP 2FA.
- **Desktop Sync:** Per-tenant high-entropy 256-bit API key stored hashed (`SHA-256`) in Cloud DB and encrypted via Windows **DPAPI** (`ProtectedData.Protect` with `DataProtectionScope.LocalMachine`) on the restaurant PC.

---

## 2. Authorization (RBAC)

Permissions are fine-grained strings `<module>:<action>` enforced on every API endpoint via `[Authorize(Policy = "...")]`.

### Core System Roles (Pre-seeded, editable permissions; custom roles allowed)
- **`ADMIN` (مدیر کل):** Full access to all licensed modules, roles, settings, backups, licensing.
- **`MANAGER` (مدیر سالن/شعبه):** POS, menu, tables, discounts, voids, reports, operational accounting, optional modules (no licensing/system danger ops).
- **`CASHIER` (صندوقدار):** POS, open/close shift, settle, split bill, reprint receipt, view own shift report. Discount/void/tax-toggle governed by specific permissions.
- **`WAITER` (گارسون):** Waiter PWA, view tables, create/add to dine-in orders, request bill. Cannot settle or void sent items without manager PIN override.
- **`CHEF` (آشپز):** KDS screen only.
- **`ACCOUNTANT` (حسابدار):** Accounting, bank/cash, cheques, expenses, VAT reports, financial reports, purchases.

### Manager PIN Override
Sensitive POS actions (e.g., voiding an item already sent to kitchen, giving a discount above the cashier's configured max %, toggling VAT off on an order, opening cash drawer without sale) can be approved on-the-spot by a manager entering their PIN in a quick modal, recording **both** `actor_user_id` and `approved_by_user_id` in `audit_logs`.

---

## 3. Immutable Audit Logging

Every critical state change writes an append-only row to `audit_logs` (no UPDATE/DELETE endpoints exist):
- Login / Logout / Failed login / PIN switch
- Order cancel, item void after kitchen print, discount applied, VAT toggled, price override
- Order settlement, split bill finalized, sales return
- Shift open / close (with cash variance)
- Cash drawer manual open
- Menu price changes
- Accounting transactions, cheque status changes, expense creation
- Stock adjustments & waste entries
- User/Role/Permission changes, License activation, Backup/Restore
