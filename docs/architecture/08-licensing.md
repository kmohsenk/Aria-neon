# 08 — Licensing & Hardware Binding Architecture

Aria is a commercial Windows software sold with **modular licensing** bound to the customer's machine, supporting **both online and offline activation**.

---

## 1. Cryptographic Design

- **Algorithm:** **Ed25519** asymmetric digital signatures.
  - **Private Key:** Kept ONLY on the vendor's `aria-cloud-api` server (environment secret / KMS). Never ships with the desktop app.
  - **Public Key:** Embedded as a compile-time constant inside `Aria.Licensing` (verified on every server startup and periodically).
- Because verification uses asymmetric cryptography, a customer cannot forge or alter enabled modules or expiry dates even with full access to the local PC and database.

---

## 2. Hardware Fingerprint (`HardwareFingerprint`)

Generated deterministically by `Aria.Licensing.HardwareFingerprintProvider` on Windows:
- Collects 5 strict machine identifiers via WMI/CIM + Windows Registry:
  1. Motherboard serial / UUID (`Win32_ComputerSystemProduct.UUID`)
  2. BIOS SerialNumber (`Win32_BIOS.SerialNumber`)
  3. CPU ProcessorId (`Win32_Processor.ProcessorId`)
  4. Primary OS disk volume serial (`Win32_DiskDrive.SerialNumber`)
  5. Windows `MachineGuid` (`HKLM\SOFTWARE\Microsoft\Cryptography\MachineGuid`)
- **Strict Anti-Copy Rule (5-of-5 Exact Match):** ALL 5 hardware hashes MUST match the current machine — zero tolerance for copying the software, cloning a VM, or restoring the database onto another PC.
- **DPAPI Machine-Bound Storage:** The signed license blob is additionally encrypted with Windows DPAPI (`DataProtectionScope.LocalMachine`) inside `license_state` so copying the PostgreSQL database to another PC fails decryption immediately.
- **Global API Gate (`LicenseEnforcementMiddleware`):** Every `/api/*` business endpoint is blocked with `HTTP 402` unless a valid, machine-matched, non-tampered license is active. In Production builds, the Ed25519 public key is strictly compiled-in and cannot be overridden via `appsettings.json`.

---

## 3. License Document Payload (JSON before Ed25519 signing)

```json
{
  "license_id": "7f3b9a10-...",
  "customer_name": "رستوران سنتی آریا",
  "edition": "COMMERCIAL",
  "hw_hashes": ["sha256_mb", "sha256_cpu", "sha256_disk"],
  "modules": ["Core", "Inventory", "Purchasing", "WaiterApp", "KDS", "Sms"],
  "issued_at": "2026-12-07T00:00:00Z",
  "expires_at": null,
  "max_waiter_devices": 5,
  "signature_version": 1
}
```

Wire/file format (`.arialic` or pasted activation string):
`ARIA1.<base64url(payload_json)>.<base64url(ed25519_signature)>`

---

## 4. Activation Flows

### Flow A — Online Activation (1-Click)
1. Customer buys a license and receives a **License Key** (e.g., `ARIA-XXXX-XXXX-XXXX`).
2. In `Aria.Desktop` activation wizard, user enters the License Key and clicks **"فعال‌سازی آنلاین"**.
3. `Aria.Server` calls `POST https://cloud.ariarestaurant.ir/api/v1/licensing/activate` with `{ license_key, hw_hashes, app_version }`.
4. Cloud validates the key is unused (or bound to same hardware), signs the license payload with Ed25519, records the binding in `licenses`, and returns the signed blob.
5. `Aria.Server` verifies the signature locally, stores the blob in `license_state` (and a backup copy encrypted with DPAPI), and immediately activates the licensed modules.

### Flow B — Offline Activation (Zero Internet Required)
1. Activation wizard displays the machine's **Request Code** (compact Base32 encoding of `hw_hashes` + checksum) and a QR code.
2. Customer sends the Request Code to vendor support (WhatsApp/phone/SMS).
3. Vendor enters the Request Code in the `/vendor` License Panel, selects the customer's purchased modules & expiry, and generates a signed **Activation File (`.arialic`)** or copy-pasteable **Activation Code**.
4. Customer imports the `.arialic` file or pastes the code into `Aria.Desktop` → verified locally via embedded Ed25519 public key → activated immediately.

---

## 5. Runtime Enforcement & Grace Period

- **Startup:** `Aria.Server` loads and verifies the license. If missing/invalid, the API enters `UNLICENSED` mode (only `/api/licensing/*` and `/api/system/health` respond; WPF opens directly to the Activation Wizard).
- **Expiry (for subscription/trial licenses):**
  - 14 days before expiry: yellow banner in WPF.
  - After expiry: 7-day read-only grace period (can view reports & export data, cannot create new orders).
- **Clock Tampering Guard:** `Aria.Server` updates `last_seen_utc` in `license_state` every hour. If the system clock jumps backwards by more than 24 hours relative to `last_seen_utc`, a warning is logged and flagged.
- **License Upgrade:** Buying an extra module (e.g. adding `Inventory` or `HR` later) simply replaces the signed blob with a newly signed one containing the extra module — zero reinstallation or data loss.
