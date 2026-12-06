namespace Aria.Contracts.Business;

// Customers & Loyalty
public sealed record CustomerDto(
    long Id, string FullName, string Phone, DateOnly? BirthDate, string? NationalId, string? EconomicCode,
    string LoyaltyTier, int PointsBalance, long WalletBalance, long CreditLimit, long CreditBalance, bool IsActive);
public sealed record UpsertCustomerRequest(
    string FullName, string Phone, DateOnly? BirthDate = null, string? NationalId = null, string? EconomicCode = null,
    long CreditLimit = 0, string? Note = null);
public sealed record SettleCustomerCreditRequest(long Amount, string Method, long? BankAccountId = null, string? Note = null);
public sealed record CreateCouponRequest(string Code, string Type, long Value, long MinOrderAmount = 0, long? MaxDiscountAmount = null, int? UsageLimit = null, DateTimeOffset? ValidTo = null);
public sealed record CouponDto(long Id, string Code, string Type, long Value, long MinOrderAmount, long? MaxDiscountAmount, int? UsageLimit, int UsageCount, bool IsActive);
public sealed record CreateGiftCardRequest(string Code, long InitialBalance, long? CustomerId = null, DateTimeOffset? ExpiresAt = null);
public sealed record GiftCardDto(long Id, string Code, long InitialBalance, long CurrentBalance, string Status, DateTimeOffset? ExpiresAt);
public sealed record SendSmsRequest(string Phone, string EventName, string Message);
public sealed record SmsDeliveryDto(long Id, string RecipientPhone, string TemplateOrEvent, string Status, string? ErrorMessage, DateTimeOffset CreatedAt);

// Accounting, Returns, VAT & Reports
public sealed record BankAccountDto(long Id, string Name, string BankName, string? AccountNumber, string? Sheba, long CurrentBalance, bool IsActive);
public sealed record UpsertBankAccountRequest(string Name, string BankName, string? AccountNumber = null, string? Sheba = null, string? CardNumber = null, long OpeningBalance = 0);
public sealed record CreateExpenseRequest(long CategoryId, DateOnly ExpenseDate, long Amount, long TaxAmount = 0, string PaymentMethod = "CASH", long? BankAccountId = null, string? VendorName = null, string? Description = null);
public sealed record ExpenseDto(long Id, long CategoryId, string CategoryName, DateOnly ExpenseDate, long Amount, long TaxAmount, string PaymentMethod, string? VendorName, string? Description);
public sealed record CreateChequeRequest(string Direction, string ChequeNumber, string? SayadId, string BankName, long Amount, DateOnly DueDate, string CounterpartyName, long? BankAccountId = null);
public sealed record ChequeDto(long Id, string Direction, string ChequeNumber, string? SayadId, string BankName, long Amount, DateOnly DueDate, string CounterpartyName, string Status);
public sealed record SalesReturnItemInput(long OrderItemId, decimal Quantity);
public sealed record CreateSalesReturnRequest(long OrderId, IReadOnlyList<SalesReturnItemInput> Items, string RefundMethod = "CASH", string Reason = "");
public sealed record SalesReturnDto(long Id, long OrderId, DateOnly ReturnDate, long SubtotalRefunded, long TaxRefunded, long TotalRefunded, string RefundMethod, string Reason);
public sealed record CreateVatReportRequest(string PeriodName, DateOnly FromDate, DateOnly ToDate);
public sealed record VatReportDto(long Id, string PeriodName, DateOnly FromDate, DateOnly ToDate, long GrossSales, long TaxableSales, long ExemptSales, long SalesVatCollected, long ReturnsVatDeducted, long PurchaseVatCredit, long NetVatPayable, string Status, DateTimeOffset? PaidAt);
public sealed record DashboardDto(DateOnly BusinessDate, long TodaySales, int OrderCount, long AverageTicket, long CashSales, long PosSales, long OnlineSales, int OpenOrdersCount, int OccupiedTablesCount);
public sealed record ProfitLossDto(DateOnly FromDate, DateOnly ToDate, long GrossSales, long ReturnsTotal, long NetSales, long TotalExpenses, long OperatingProfit);

// Optional Modules: Inventory, Purchasing, HR
public sealed record WarehouseDto(long Id, string Name, bool IsDefault, bool IsActive);
public sealed record InventoryItemDto(long Id, string Code, string Name, string UnitName, decimal MinStock, long AverageCost, decimal CurrentStock);
public sealed record CreateInventoryItemRequest(string Code, string Name, string UnitName, decimal MinStock, long AverageCost = 0, decimal InitialQuantity = 0);
public sealed record RecipeLineInput(long InventoryItemId, decimal QuantityPerUnit, decimal WastePercent = 0);
public sealed record SaveMenuRecipeRequest(long MenuItemId, IReadOnlyList<RecipeLineInput> Lines);
public sealed record StockAdjustmentRequest(long WarehouseId, long InventoryItemId, string Type, decimal QuantityDelta, long UnitCost = 0, string? Note = null);

public sealed record SupplierDto(long Id, string Name, string? ContactPerson, string? Phone, string? TaxId, long Balance);
public sealed record CreateSupplierRequest(string Name, string? ContactPerson = null, string? Phone = null, string? TaxId = null);
public sealed record PurchaseOrderItemInput(long? InventoryItemId, string Description, decimal Quantity, long UnitCost);
public sealed record CreatePurchaseOrderRequest(long SupplierId, long? WarehouseId, DateOnly OrderDate, IReadOnlyList<PurchaseOrderItemInput> Items, long DiscountAmount = 0, long TaxAmount = 0, string? Note = null);
public sealed record PurchaseOrderDto(long Id, string PoNumber, long SupplierId, string SupplierName, DateOnly OrderDate, string Status, long Subtotal, long TaxAmount, long TotalAmount, long PaidAmount);

public sealed record EmployeeDto(long Id, string FullName, string? NationalId, string? Phone, string PositionTitle, string EmploymentType, long BaseSalary, long HourlyRate, bool IsActive);
public sealed record CreateEmployeeRequest(string FullName, string? NationalId, string? Phone, string PositionTitle, string EmploymentType = "FullTime", long BaseSalary = 0, long HourlyRate = 0);
public sealed record RecordAttendanceRequest(long EmployeeId, DateOnly WorkDate, DateTimeOffset? CheckIn, DateTimeOffset? CheckOut, string Status = "Present", int OvertimeMinutes = 0);
public sealed record CreatePayrollRunRequest(string PeriodName, DateOnly FromDate, DateOnly ToDate, long OvertimeHourlyRate = 0);
public sealed record PayrollRunDto(long Id, string PeriodName, DateOnly FromDate, DateOnly ToDate, long TotalNetPay, bool IsPaid, int EmployeeCount);

// Backup & Cloud Sync
public sealed record BackupFileDto(string FileName, long SizeBytes, DateTimeOffset CreatedAtUtc);
public sealed record CloudSyncStatusDto(bool Paired, string? CloudBaseUrl, int PendingOutboxCount, DateTimeOffset? LastSyncAt);
public sealed record PairCloudRequest(string CloudBaseUrl, string TenantSlug, string SyncApiKey);
