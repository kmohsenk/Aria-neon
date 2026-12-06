# 05 — Printing & Hardware Integrations

All hardware integrations sit behind clean ports in `Aria.Application` so they can be mocked in tests and swapped per restaurant without touching business logic.

---

## 1. Thermal Receipt & Kitchen Printing

### Architecture
Printing runs inside `Aria.Server` (`PrintQueueWorker`) so orders placed from **WPF**, **Waiter PWA**, or **Aria Cloud** all print reliably to the exact same printers.

### Connection Modes
1. **Network Thermal Printer (`NETWORK_TCP`) — Recommended:**
   - Connects directly via raw TCP socket to `<printer_ip>:9100` (configurable port) with a 5-second connect/write timeout.
2. **USB / Shared Windows Printer (`WINDOWS_SPOOLER`):**
   - Sends raw bytes directly to the Windows print spooler via Win32 `OpenPrinter` / `WritePrinter` (`RAW` datatype).

### Persian / RTL Rendering Strategy (CRITICAL)
Most thermal printers sold in Iran have inconsistent hardware Persian codepages (CP1256 / IranSystem / broken Arabic shaping).
**Standard Solution:** Render receipts as a **high-contrast 1-bit monochrome bitmap** using `SkiaSharp` (with embedded `Vazirmatn` font, native RTL shaping via HarfBuzz/SkiaSharp, crisp logo, QR code, and clean borders), then convert the bitmap to standard **ESC/POS `GS v 0` raster image commands** + feed + paper cut (`GS V 66 0`) + optional cash drawer kick (`ESC p 0 25 250`).
- Paper widths supported: **80mm** (576 dots @ 203 DPI) and **58mm** (384 dots @ 203 DPI).
- Benefit: 100% identical, razor-sharp Persian typography on **every** thermal printer brand (Bixolon, Epson, Oscar, Rongta, Xprinter, etc.) with zero garbled characters.

### Printer Routing Rules
- **Customer Receipt Printer:** Default printer with `role = CUSTOMER_RECEIPT` (used for final invoice, split invoices, shift Z-report).
- **Kitchen Station Routing & Delta Printing (چاپ فقط اقلام جدید):** Each `MenuItem` maps to a `KitchenStation` (e.g., `آشپزخانه`, `بار`, `قلیان`), and each `KitchenStation` maps to a `Printer`. When `send-to-kitchen` is called:
  - **Only items with `kitchen_status == PENDING`** are selected (already-sent items from earlier rounds on an open table are NEVER re-printed).
  - Combo items (`is_combo = true`) expand into their component items so each component routes to its own station printer.
  - Selected items are grouped by `printer_id`; one ticket per distinct printer is enqueued into `print_jobs`.
  - **Change / Void Tickets:** If an already-sent order item's quantity is changed or voided, a highlighted **فیش تغییرات / ابطال آشپزخانه** is sent only to the affected station's printer.

### Receipt Templates
1. **Customer Invoice (`CUSTOMER_INVOICE`):** Logo (optional), restaurant name, phone, address, invoice number, order number, Jalali date/time, order type / table, customer name, item table (name, qty, unit price, total), subtotal, discount (with reason), service charge, VAT (with rate), delivery fee, tip, rounding, grand total, payment methods breakdown, footer note / QR code to online menu. Reprints automatically stamp **`*** المثنی / چاپ مجدد ***`** at the top and log to `audit_logs`.
2. **Split Invoice (`SPLIT_INVOICE` — فاکتور دونگی):** Header showing `فاکتور تقسیمی — نفر X از Y (نام گروه)`, items assigned to this person (shared items marked `(مشترک)`), proportional discount/service/tax/tip, person's payable total.
3. **Kitchen Ticket (`KITCHEN_NEW` / `KITCHEN_CHANGE` / `KITCHEN_VOID`):** Extra-large font for order number, table/type, time, station name, items with bold quantity, indented addons, and highlighted special notes. No prices printed. For subsequent rounds on an open table, displays badge **`افزودن به سفارش باز`**.
4. **Shift Close Report (`SHIFT_REPORT`):** Shift open/close times, cashier, sales by payment method, discounts, VAT, returns, expected vs actual **cash** + cash variance, and expected vs actual **POS card terminal total** + POS variance.

### Print Queue & Reliability
- Every print request is persisted in `print_jobs` (`PENDING` → `SENT` / `FAILED`).
- Failed jobs retry up to 5 times with backoff; if still failing, `PrintJobFailed` is pushed via SignalR to WPF where the cashier sees a red badge and can click **"چاپ مجدد"** (Reprint) or reroute to a backup printer.

---

## 2. Bank Card Terminal (POS / کارتخوان)

Per user requirement, vendor SDK libraries (DLLs) will be supplied later. We define a strict, vendor-agnostic adapter interface now:

```csharp
public interface IPosTerminalAdapter
{
    string ProviderCode { get; } // e.g., "SEP", "BEHPARDAKHT", "PASARGAD", "SADAD", "MOCK"
    Task<PosPaymentResult> SendAmountAsync(PosTerminalConfig config, PosPaymentRequest request, CancellationToken ct);
    Task<bool> PingAsync(PosTerminalConfig config, CancellationToken ct);
}

public record PosPaymentRequest(long AmountRial, string InvoiceNumber, string? Description, TimeSpan Timeout);
public record PosPaymentResult(bool Success, string? ReferenceNumber, string? TraceNumber, string? CardMask, string? ErrorMessage);
```

- Multiple terminals can be configured in Settings, each bound to a `BankAccount` (so POS settlements automatically credit the right bank account).
- `MockPosTerminalAdapter` is shipped for development and testing (simulates 1.5s delay and returns a mock `RRN`/`TraceNumber`).
- During settlement, clicking **"ارسال به کارتخوان"** calls `POST /api/payments/pos-terminal/send`, locks the UI with a cancelable wait spinner, and auto-fills `reference_number` on success. Manual entry of `reference_number` remains allowed as fallback if the cable/network to the terminal fails.

---

## 3. Barcode Scanner & Weighing Scale

Handled in `Aria.Desktop` (cashier workstation):
- **Barcode Scanner (USB HID Keyboard Wedge):**
  - `BarcodeScannerService` monitors rapid keystroke bursts ending in `Enter` (inter-key latency < 40ms, length >= 4) on the POS screen.
  - Looks up `menu_items.code` (supports standard EAN-13, Code128, and **weighted scale barcodes** `2X CCCCC WWWWW C` where `CCCCC` is item code and `WWWWW` is weight in grams).
  - Instantly adds the item to the active order cart.
- **Digital Weighing Scale (RS-232 / Virtual COM Port):**
  - `ScaleReaderService` reads continuous/on-demand weight frames from a configured `COMx` port (configurable baud rate & regex parser for common Iranian scales like Mahak, Pand, Tozin Sadr).
  - When a `WEIGHT_KG` menu item is selected in POS, the live weight from the scale auto-populates the quantity field (with manual override option).

---

## 4. Cash Drawer

- Connected via RJ-11 to the customer thermal printer.
- Triggered automatically on `CASH` settlement (if `open_drawer_on_cash_sale = true`) or via manual **"باز کردن کشو"** button (requires `pos:open_drawer` permission, logged in `audit_logs`).
