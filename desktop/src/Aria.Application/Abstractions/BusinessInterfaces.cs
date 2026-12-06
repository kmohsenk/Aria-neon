using Aria.Contracts.Business;

namespace Aria.Application.Abstractions;

public interface ITaxInvoiceSubmitter
{
    Task<string?> SubmitInvoiceAsync(long orderId, CancellationToken ct = default);
    Task CancelInvoiceAsync(long orderId, CancellationToken ct = default);
}

public interface ISmsSender
{
    Task<(bool Success, string? ProviderId, string? Error)> SendAsync(string phone, string message, CancellationToken ct = default);
}

public interface ICrmService
{
    Task<IReadOnlyList<CustomerDto>> SearchCustomersAsync(string? query, CancellationToken ct = default);
    Task<CustomerDto> UpsertCustomerAsync(long? id, UpsertCustomerRequest req, long actorId, CancellationToken ct = default);
    Task<CustomerDto> SettleCreditAsync(long customerId, SettleCustomerCreditRequest req, long actorId, CancellationToken ct = default);
    Task<CouponDto> CreateCouponAsync(CreateCouponRequest req, long actorId, CancellationToken ct = default);
    Task<IReadOnlyList<CouponDto>> GetCouponsAsync(CancellationToken ct = default);
    Task<GiftCardDto> CreateGiftCardAsync(CreateGiftCardRequest req, long actorId, CancellationToken ct = default);
    Task<SmsDeliveryDto> QueueSmsAsync(SendSmsRequest req, CancellationToken ct = default);
}

public interface IAccountingService
{
    Task<IReadOnlyList<BankAccountDto>> GetBankAccountsAsync(CancellationToken ct = default);
    Task<BankAccountDto> CreateBankAccountAsync(UpsertBankAccountRequest req, long actorId, CancellationToken ct = default);
    Task<ExpenseDto> CreateExpenseAsync(CreateExpenseRequest req, long actorId, CancellationToken ct = default);
    Task<IReadOnlyList<ExpenseDto>> GetExpensesAsync(DateOnly? from, DateOnly? to, CancellationToken ct = default);
    Task<ChequeDto> CreateChequeAsync(CreateChequeRequest req, long actorId, CancellationToken ct = default);
    Task<ChequeDto> UpdateChequeStatusAsync(long chequeId, string status, long actorId, CancellationToken ct = default);
    Task<SalesReturnDto> CreateSalesReturnAsync(CreateSalesReturnRequest req, long actorId, CancellationToken ct = default);
    Task<VatReportDto> CreateVatReportAsync(CreateVatReportRequest req, long actorId, CancellationToken ct = default);
    Task<VatReportDto> PayVatReportAsync(long reportId, long? bankAccountId, long actorId, CancellationToken ct = default);
    Task<DashboardDto> GetDashboardAsync(CancellationToken ct = default);
    Task<ExecutiveDashboardDto> GetExecutiveDashboardAsync(int days = 7, CancellationToken ct = default);
    Task<ProfitLossDto> GetProfitLossAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
}

public interface IInventoryService
{
    Task<IReadOnlyList<InventoryItemDto>> GetItemsAsync(CancellationToken ct = default);
    Task<InventoryItemDto> CreateItemAsync(CreateInventoryItemRequest req, long actorId, CancellationToken ct = default);
    Task SaveRecipeAsync(SaveMenuRecipeRequest req, long actorId, CancellationToken ct = default);
    Task AdjustStockAsync(StockAdjustmentRequest req, long actorId, CancellationToken ct = default);
    Task DeductStockForOrderAsync(long orderId, long actorId, CancellationToken ct = default);
}

public interface IPurchasingService
{
    Task<IReadOnlyList<SupplierDto>> GetSuppliersAsync(CancellationToken ct = default);
    Task<SupplierDto> CreateSupplierAsync(CreateSupplierRequest req, long actorId, CancellationToken ct = default);
    Task<PurchaseOrderDto> CreatePurchaseOrderAsync(CreatePurchaseOrderRequest req, long actorId, CancellationToken ct = default);
    Task<PurchaseOrderDto> ReceivePurchaseOrderAsync(long poId, long actorId, CancellationToken ct = default);
}

public interface IHrService
{
    Task<IReadOnlyList<EmployeeDto>> GetEmployeesAsync(CancellationToken ct = default);
    Task<EmployeeDto> CreateEmployeeAsync(CreateEmployeeRequest req, long actorId, CancellationToken ct = default);
    Task RecordAttendanceAsync(RecordAttendanceRequest req, long actorId, CancellationToken ct = default);
    Task<PayrollRunDto> CreatePayrollRunAsync(CreatePayrollRunRequest req, long actorId, CancellationToken ct = default);
    Task<PayrollRunDto> MarkPayrollPaidAsync(long runId, long? bankAccountId, long actorId, CancellationToken ct = default);
}

public interface IBackupService
{
    IReadOnlyList<BackupFileDto> ListBackups();
    Task<BackupFileDto> CreateBackupAsync(long actorId, CancellationToken ct = default);
}

public interface ICloudSyncService
{
    Task<CloudSyncStatusDto> GetStatusAsync(CancellationToken ct = default);
    Task PairAsync(PairCloudRequest req, long actorId, CancellationToken ct = default);
    Task EnqueueOutboxAsync(string eventType, string aggregateId, object payload, CancellationToken ct = default);
    Task<int> SyncNowAsync(CancellationToken ct = default);
}
