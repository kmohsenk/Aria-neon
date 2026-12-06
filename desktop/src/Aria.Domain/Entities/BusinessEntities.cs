namespace Aria.Domain.Entities;

// ── CRM, Loyalty & SMS ─────────────────────────────────────────
public enum LoyaltyTier { Bronze = 1, Silver = 2, Gold = 3, Platinum = 4 }
public enum LoyaltyTxType { Earn = 1, Redeem = 2, Adjust = 3, Birthday = 4 }
public enum CouponType { Percent = 1, Fixed = 2 }
public enum GiftCardStatus { Active = 1, Used = 2, Expired = 3, Cancelled = 4 }
public enum SmsStatus { Pending = 1, Sent = 2, Failed = 3 }

public sealed class Customer
{
    public long Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public DateOnly? BirthDate { get; set; }
    public string? NationalId { get; set; }
    public string? EconomicCode { get; set; }
    public LoyaltyTier LoyaltyTier { get; set; } = LoyaltyTier.Bronze;
    public int PointsBalance { get; set; }
    public long WalletBalance { get; set; }
    public long CreditLimit { get; set; }
    public long CreditBalance { get; set; } // Amount owed by customer
    public string? Note { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<CustomerAddress> Addresses { get; set; } = new List<CustomerAddress>();
}

public sealed class CustomerAddress
{
    public long Id { get; set; }
    public long CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public string Label { get; set; } = string.Empty;
    public string AddressText { get; set; } = string.Empty;
    public string? PostalCode { get; set; }
    public bool IsDefault { get; set; }
}

public sealed class LoyaltyTransaction
{
    public long Id { get; set; }
    public long CustomerId { get; set; }
    public long? OrderId { get; set; }
    public LoyaltyTxType Type { get; set; }
    public int PointsDelta { get; set; }
    public int BalanceAfter { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class Coupon
{
    public long Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public CouponType Type { get; set; } = CouponType.Percent;
    public long Value { get; set; }
    public long MinOrderAmount { get; set; }
    public long? MaxDiscountAmount { get; set; }
    public int? UsageLimit { get; set; }
    public int UsageCount { get; set; }
    public DateTimeOffset? ValidFrom { get; set; }
    public DateTimeOffset? ValidTo { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class GiftCard
{
    public long Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public long InitialBalance { get; set; }
    public long CurrentBalance { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public GiftCardStatus Status { get; set; } = GiftCardStatus.Active;
    public long? CustomerId { get; set; }
}

public sealed class SmsDelivery
{
    public long Id { get; set; }
    public string RecipientPhone { get; set; } = string.Empty;
    public string TemplateOrEvent { get; set; } = string.Empty;
    public string MessageText { get; set; } = string.Empty;
    public string? ProviderMessageId { get; set; }
    public SmsStatus Status { get; set; } = SmsStatus.Pending;
    public string? ErrorMessage { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SentAt { get; set; }
}

// ── Operational Accounting & VAT ───────────────────────────────
public enum LedgerAccountType { CashRegister = 1, Bank = 2 }
public enum LedgerDirection { In = 1, Out = 2 }
public enum ChequeDirection { Receivable = 1, Payable = 2 }
public enum ChequeStatus { Pending = 1, Deposited = 2, Cleared = 3, Bounced = 4, Cancelled = 5 }
public enum VatReportStatus { Draft = 1, Finalized = 2, Paid = 3 }

public sealed class BankAccount
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string BankName { get; set; } = string.Empty;
    public string? AccountNumber { get; set; }
    public string? Sheba { get; set; }
    public string? CardNumber { get; set; }
    public long CurrentBalance { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class CashBankTransaction
{
    public long Id { get; set; }
    public DateTimeOffset TransactionDate { get; set; } = DateTimeOffset.UtcNow;
    public DateOnly BusinessDate { get; set; }
    public LedgerAccountType AccountType { get; set; }
    public long? BankAccountId { get; set; }
    public LedgerDirection Direction { get; set; }
    public string Category { get; set; } = "OTHER";
    public long Amount { get; set; }
    public string? ReferenceType { get; set; }
    public long? ReferenceId { get; set; }
    public string? Description { get; set; }
    public long CreatedBy { get; set; }
}

public sealed class ExpenseCategory
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

public sealed class Expense
{
    public long Id { get; set; }
    public long CategoryId { get; set; }
    public ExpenseCategory Category { get; set; } = null!;
    public DateOnly ExpenseDate { get; set; }
    public long Amount { get; set; }
    public long TaxAmount { get; set; } // Input VAT credit
    public string PaymentMethod { get; set; } = "CASH";
    public long? BankAccountId { get; set; }
    public string? VendorName { get; set; }
    public string? InvoiceRef { get; set; }
    public string? Description { get; set; }
    public long CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class Cheque
{
    public long Id { get; set; }
    public ChequeDirection Direction { get; set; }
    public string ChequeNumber { get; set; } = string.Empty;
    public string? SayadId { get; set; }
    public string BankName { get; set; } = string.Empty;
    public long Amount { get; set; }
    public DateOnly DueDate { get; set; }
    public string CounterpartyName { get; set; } = string.Empty;
    public long? BankAccountId { get; set; }
    public ChequeStatus Status { get; set; } = ChequeStatus.Pending;
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SalesReturn
{
    public long Id { get; set; }
    public long OrderId { get; set; }
    public DateOnly ReturnDate { get; set; }
    public long SubtotalRefunded { get; set; }
    public long TaxRefunded { get; set; }
    public long TotalRefunded { get; set; }
    public string RefundMethod { get; set; } = "CASH";
    public string Reason { get; set; } = string.Empty;
    public long CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<SalesReturnItem> Items { get; set; } = new List<SalesReturnItem>();
}

public sealed class SalesReturnItem
{
    public long Id { get; set; }
    public long SalesReturnId { get; set; }
    public SalesReturn SalesReturn { get; set; } = null!;
    public long OrderItemId { get; set; }
    public decimal Quantity { get; set; }
    public long Amount { get; set; }
    public long TaxAmount { get; set; }
}

public sealed class VatReport
{
    public long Id { get; set; }
    public string PeriodName { get; set; } = string.Empty;
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public long GrossSales { get; set; }
    public long TaxableSales { get; set; }
    public long ExemptSales { get; set; }
    public long SalesVatCollected { get; set; }
    public long ReturnsVatDeducted { get; set; }
    public long PurchaseVatCredit { get; set; }
    public long NetVatPayable { get; set; }
    public VatReportStatus Status { get; set; } = VatReportStatus.Draft;
    public DateTimeOffset? PaidAt { get; set; }
    public long? PaymentTransactionId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

// ── Optional Module 1: Inventory & Recipes ─────────────────────
public enum StockMovementType { PurchaseIn = 1, SaleOut = 2, Waste = 3, Adjustment = 4, TransferIn = 5, TransferOut = 6, ReturnIn = 7 }

public sealed class Warehouse
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class InventoryItem
{
    public long Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string UnitName { get; set; } = "گرم";
    public decimal MinStock { get; set; }
    public long AverageCost { get; set; } // Rial per unit
    public bool IsActive { get; set; } = true;
}

public sealed class WarehouseStock
{
    public long WarehouseId { get; set; }
    public long InventoryItemId { get; set; }
    public decimal Quantity { get; set; }
    public int RowVersion { get; set; } = 1;
}

public sealed class MenuItemRecipe
{
    public long Id { get; set; }
    public long MenuItemId { get; set; }
    public long InventoryItemId { get; set; }
    public decimal QuantityPerUnit { get; set; }
    public decimal WastePercent { get; set; }
}

public sealed class StockMovement
{
    public long Id { get; set; }
    public long WarehouseId { get; set; }
    public long InventoryItemId { get; set; }
    public StockMovementType Type { get; set; }
    public decimal QuantityDelta { get; set; }
    public long UnitCost { get; set; }
    public string? ReferenceType { get; set; }
    public long? ReferenceId { get; set; }
    public string? Note { get; set; }
    public long CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

// ── Optional Module 2: Purchasing & Suppliers ──────────────────
public enum PurchaseOrderStatus { Draft = 1, Confirmed = 2, Received = 3, Cancelled = 4 }

public sealed class Supplier
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ContactPerson { get; set; }
    public string? Phone { get; set; }
    public string? TaxId { get; set; }
    public long Balance { get; set; } // Amount owed to supplier
    public bool IsActive { get; set; } = true;
}

public sealed class PurchaseOrder
{
    public long Id { get; set; }
    public string PoNumber { get; set; } = string.Empty;
    public long SupplierId { get; set; }
    public Supplier Supplier { get; set; } = null!;
    public long? WarehouseId { get; set; }
    public DateOnly OrderDate { get; set; }
    public PurchaseOrderStatus Status { get; set; } = PurchaseOrderStatus.Draft;
    public long Subtotal { get; set; }
    public long DiscountAmount { get; set; }
    public long TaxAmount { get; set; } // Input VAT credit
    public long TotalAmount { get; set; }
    public long PaidAmount { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<PurchaseOrderItem> Items { get; set; } = new List<PurchaseOrderItem>();
}

public sealed class PurchaseOrderItem
{
    public long Id { get; set; }
    public long PurchaseOrderId { get; set; }
    public PurchaseOrder PurchaseOrder { get; set; } = null!;
    public long? InventoryItemId { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public long UnitCost { get; set; }
    public long LineTotal { get; set; }
}

// ── Optional Module 3: HR, Attendance & Simple Payroll ─────────
public enum EmploymentType { FullTime = 1, PartTime = 2, Hourly = 3 }
public enum AttendanceStatus { Present = 1, Late = 2, Absent = 3, Leave = 4 }
public enum LeaveStatus { Pending = 1, Approved = 2, Rejected = 3 }

public sealed class Employee
{
    public long Id { get; set; }
    public long? UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? NationalId { get; set; }
    public string? Phone { get; set; }
    public string PositionTitle { get; set; } = string.Empty;
    public EmploymentType EmploymentType { get; set; } = EmploymentType.FullTime;
    public long BaseSalary { get; set; }
    public long HourlyRate { get; set; }
    public DateOnly HireDate { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class AttendanceRecord
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public DateOnly WorkDate { get; set; }
    public DateTimeOffset? CheckIn { get; set; }
    public DateTimeOffset? CheckOut { get; set; }
    public AttendanceStatus Status { get; set; } = AttendanceStatus.Present;
    public int OvertimeMinutes { get; set; }
    public string? Note { get; set; }
}

public sealed class PayrollRun
{
    public long Id { get; set; }
    public string PeriodName { get; set; } = string.Empty; // e.g. "فروردین ۱۴۰۵"
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public long TotalNetPay { get; set; }
    public bool IsPaid { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<PayrollItem> Items { get; set; } = new List<PayrollItem>();
}

public sealed class PayrollItem
{
    public long Id { get; set; }
    public long PayrollRunId { get; set; }
    public PayrollRun PayrollRun { get; set; } = null!;
    public long EmployeeId { get; set; }
    public long BasePay { get; set; }
    public long OvertimePay { get; set; }
    public long Bonus { get; set; }
    public long Deductions { get; set; }
    public long NetPay { get; set; }
}

// ── Cloud Sync Outbox / Inbox ──────────────────────────────────
public sealed class SyncOutboxEvent
{
    public long Id { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string AggregateId { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public string Status { get; set; } = "PENDING"; // PENDING, SENT, FAILED
    public int RetryCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SentAt { get; set; }
}

public sealed class SyncInboxEvent
{
    public Guid CloudEventId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public DateTimeOffset ReceivedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ProcessedAt { get; set; }
}
