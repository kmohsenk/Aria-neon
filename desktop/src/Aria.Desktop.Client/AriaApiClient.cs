using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aria.Contracts.Auth;
using Aria.Contracts.Business;
using Aria.Contracts.Common;
using Aria.Contracts.Hardware;
using Aria.Contracts.Pos;
using Aria.Contracts.System;

namespace Aria.Desktop.Client;

public sealed class AriaApiException(string code, string message, int statusCode) : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public sealed class AriaApiClient(HttpClient http)
{
    public string? AccessToken { get; private set; }
    public string? RefreshToken { get; private set; }

    public void SetTokens(string accessToken, string refreshToken)
    {
        AccessToken = accessToken;
        RefreshToken = refreshToken;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public void ClearTokens()
    {
        AccessToken = null;
        RefreshToken = null;
        http.DefaultRequestHeaders.Authorization = null;
    }

    // Auth & System
    public Task<LicenseStatusDto> GetLicenseStatusAsync(CancellationToken ct = default) => GetAsync<LicenseStatusDto>("/api/licensing/status", ct);
    public Task<LicenseRequestCodeDto> GetLicenseRequestCodeAsync(CancellationToken ct = default) => GetAsync<LicenseRequestCodeDto>("/api/licensing/request-code", ct);
    public Task<LicenseStatusDto> ActivateOfflineAsync(string signedBlob, CancellationToken ct = default) => PostAsync<LicenseStatusDto>("/api/licensing/activate-offline", new ActivateOfflineLicenseRequest(signedBlob), ct);
    public Task<LicenseStatusDto> ActivateOnlineAsync(string licenseKey, string? cloudUrl = null, CancellationToken ct = default) => PostAsync<LicenseStatusDto>("/api/licensing/activate-online", new ActivateOnlineLicenseRequest(licenseKey, cloudUrl), ct);

    public async Task<AuthResponse> LoginAsync(string username, string password, CancellationToken ct = default)
    {
        var res = await PostAsync<AuthResponse>("/api/auth/login", new LoginRequest(username, password), ct);
        SetTokens(res.AccessToken, res.RefreshToken);
        return res;
    }

    public async Task<AuthResponse> PinLoginAsync(string pin, CancellationToken ct = default)
    {
        var res = await PostAsync<AuthResponse>("/api/auth/pin-login", new PinLoginRequest(pin), ct);
        SetTokens(res.AccessToken, res.RefreshToken);
        return res;
    }

    public Task<SystemCapabilitiesDto> GetCapabilitiesAsync(CancellationToken ct = default) => GetAsync<SystemCapabilitiesDto>("/api/system/capabilities", ct);
    public Task<IReadOnlyList<SettingItemDto>> GetSettingsAsync(string? group = null, CancellationToken ct = default) => GetAsync<IReadOnlyList<SettingItemDto>>(group is null ? "/api/settings" : $"/api/settings?group={Uri.EscapeDataString(group)}", ct);
    public Task UpdateSettingsAsync(IReadOnlyList<SettingItemDto> settings, CancellationToken ct = default) => PutNoContentAsync("/api/settings", new UpdateSettingsRequest(settings), ct);
    public Task ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default) => PostNoContentAsync("/api/auth/change-password", new ChangePasswordRequest(currentPassword, newPassword), ct);
    public Task<IReadOnlyList<UserSummaryDto>> GetUsersAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<UserSummaryDto>>("/api/users", ct);
    public Task<IReadOnlyList<RoleDto>> GetRolesAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<RoleDto>>("/api/roles", ct);
    public Task<PagedResult<AuditLogDto>> GetAuditLogsAsync(int page = 1, int pageSize = 50, CancellationToken ct = default) => GetAsync<PagedResult<AuditLogDto>>($"/api/audit-logs?page={page}&pageSize={pageSize}", ct);

    // Menu, Tables, Shifts, Orders, Split Bill & Settlement
    public Task<IReadOnlyList<MenuCategoryDto>> GetCategoriesAsync(bool activeNow = false, CancellationToken ct = default) => GetAsync<IReadOnlyList<MenuCategoryDto>>($"/api/menu/categories?activeNow={activeNow}", ct);
    public Task<MenuCategoryDto> CreateCategoryAsync(UpsertMenuCategoryRequest req, CancellationToken ct = default) => PostAsync<MenuCategoryDto>("/api/menu/categories", req, ct);
    public Task<IReadOnlyList<MenuItemDto>> GetMenuItemsAsync(long? categoryId = null, bool activeNow = false, CancellationToken ct = default) => GetAsync<IReadOnlyList<MenuItemDto>>($"/api/menu/items?activeNow={activeNow}" + (categoryId.HasValue ? $"&categoryId={categoryId}" : ""), ct);
    public Task<MenuItemDto> CreateMenuItemAsync(UpsertMenuItemRequest req, CancellationToken ct = default) => PostAsync<MenuItemDto>("/api/menu/items", req, ct);
    public Task<IReadOnlyList<DiningSectionDto>> GetSectionsAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<DiningSectionDto>>("/api/tables/sections", ct);
    public Task<IReadOnlyList<DiningTableDto>> GetTablesAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<DiningTableDto>>("/api/tables", ct);
    public Task TransferTableAsync(long fromTableId, long toTableId, CancellationToken ct = default) => PostNoContentAsync("/api/tables/transfer", new TransferTableRequest(fromTableId, toTableId), ct);

    public async Task<CashShiftDto?> GetCurrentShiftAsync(CancellationToken ct = default)
    {
        var resp = await http.GetAsync("/api/shifts/current", ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NoContent) return null;
        await EnsureSuccessAsync(resp, ct);
        return await resp.Content.ReadFromJsonAsync<CashShiftDto>(ct);
    }

    public Task<CashShiftDto> OpenShiftAsync(long openingCash, string? note = null, CancellationToken ct = default) => PostAsync<CashShiftDto>("/api/shifts/open", new OpenShiftRequest(openingCash, note), ct);
    public Task<CashShiftDto> CloseShiftAsync(long actualCash, long actualPosTotal, string? note = null, CancellationToken ct = default) => PostAsync<CashShiftDto>("/api/shifts/close", new CloseShiftRequest(actualCash, actualPosTotal, note), ct);

    public Task<IReadOnlyList<OrderDto>> GetActiveOrdersAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<OrderDto>>("/api/orders/active", ct);
    public Task<OrderDto> CreateOrderAsync(CreateOrderRequest req, CancellationToken ct = default) => PostAsync<OrderDto>("/api/orders", req, ct);
    public Task<OrderDto> AddOrderItemAsync(long orderId, AddOrderItemRequest req, CancellationToken ct = default) => PostAsync<OrderDto>($"/api/orders/{orderId}/items", req, ct);
    public Task<SendToKitchenResponse> SendToKitchenAsync(long orderId, CancellationToken ct = default) => PostAsync<SendToKitchenResponse>($"/api/orders/{orderId}/send-to-kitchen", new { }, ct);
    public Task<OrderDto> ApplySplitAsync(long orderId, SplitOrderRequest req, CancellationToken ct = default) => PostAsync<OrderDto>($"/api/orders/{orderId}/split", req, ct);
    public Task<IReadOnlyList<OrderDto>> SettleOrderAsync(SettleOrderRequest req, CancellationToken ct = default) => PostAsync<IReadOnlyList<OrderDto>>("/api/orders/settle", req, ct);

    // Hardware, Printers, 15 Iranian POS Terminals & Devices
    public Task<IReadOnlyList<PrinterDto>> GetPrintersAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<PrinterDto>>("/api/printers", ct);
    public Task<PrinterDto> CreatePrinterAsync(UpsertPrinterRequest req, CancellationToken ct = default) => PostAsync<PrinterDto>("/api/printers", req, ct);
    public Task<IReadOnlyList<PosProviderInfoDto>> GetPosProvidersAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<PosProviderInfoDto>>("/api/pos-terminals/providers", ct);
    public Task<IReadOnlyList<PosTerminalDto>> GetPosTerminalsAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<PosTerminalDto>>("/api/pos-terminals", ct);
    public Task<PosTerminalPaymentResponse> SendToPosTerminalAsync(SendPosTerminalPaymentRequest req, CancellationToken ct = default) => PostAsync<PosTerminalPaymentResponse>("/api/payments/pos-terminal/send", req, ct);
    public Task<PairingCodeResponse> CreatePairingCodeAsync(CreatePairingCodeRequest req, CancellationToken ct = default) => PostAsync<PairingCodeResponse>("/api/devices/pairing-code", req, ct);
    public Task<IReadOnlyList<PairedDeviceDto>> GetPairedDevicesAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<PairedDeviceDto>>("/api/devices", ct);

    // Customers, Accounting, Reports, Optional Modules, Backups & Cloud
    public Task<IReadOnlyList<CustomerDto>> SearchCustomersAsync(string? q = null, CancellationToken ct = default) => GetAsync<IReadOnlyList<CustomerDto>>(string.IsNullOrWhiteSpace(q) ? "/api/customers" : $"/api/customers?q={Uri.EscapeDataString(q)}", ct);
    public Task<CustomerDto> CreateCustomerAsync(UpsertCustomerRequest req, CancellationToken ct = default) => PostAsync<CustomerDto>("/api/customers", req, ct);
    public Task<IReadOnlyList<BankAccountDto>> GetBankAccountsAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<BankAccountDto>>("/api/accounting/bank-accounts", ct);
    public Task<IReadOnlyList<ExpenseDto>> GetExpensesAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<ExpenseDto>>("/api/accounting/expenses", ct);
    public Task<VatReportDto> CreateVatReportAsync(CreateVatReportRequest req, CancellationToken ct = default) => PostAsync<VatReportDto>("/api/accounting/vat-reports", req, ct);
    public Task<DashboardDto> GetDashboardAsync(CancellationToken ct = default) => GetAsync<DashboardDto>("/api/reports/dashboard", ct);
    public Task<ExecutiveDashboardDto> GetExecutiveDashboardAsync(int days = 7, CancellationToken ct = default) => GetAsync<ExecutiveDashboardDto>($"/api/reports/executive-dashboard?days={days}", ct);
    public Task<IReadOnlyList<InventoryItemDto>> GetInventoryItemsAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<InventoryItemDto>>("/api/inventory/items", ct);
    public Task<IReadOnlyList<SupplierDto>> GetSuppliersAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<SupplierDto>>("/api/purchasing/suppliers", ct);
    public Task<IReadOnlyList<EmployeeDto>> GetEmployeesAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<EmployeeDto>>("/api/hr/employees", ct);
    public Task<IReadOnlyList<BackupFileDto>> GetBackupsAsync(CancellationToken ct = default) => GetAsync<IReadOnlyList<BackupFileDto>>("/api/backups", ct);
    public Task<BackupFileDto> CreateBackupNowAsync(CancellationToken ct = default) => PostAsync<BackupFileDto>("/api/backups/now", new { }, ct);
    public Task<CloudSyncStatusDto> GetCloudSyncStatusAsync(CancellationToken ct = default) => GetAsync<CloudSyncStatusDto>("/api/cloud/status", ct);

    public async Task<byte[]> ExportSalesExcelAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var resp = await http.GetAsync($"/api/reports/sales/export?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}", ct);
        await EnsureSuccessAsync(resp, ct);
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken ct)
    {
        var resp = await http.GetAsync(path, ct);
        await EnsureSuccessAsync(resp, ct);
        return (await resp.Content.ReadFromJsonAsync<T>(ct))!;
    }

    private async Task<T> PostAsync<T>(string path, object body, CancellationToken ct)
    {
        var resp = await http.PostAsJsonAsync(path, body, ct);
        await EnsureSuccessAsync(resp, ct);
        return (await resp.Content.ReadFromJsonAsync<T>(ct))!;
    }

    private async Task PostNoContentAsync(string path, object body, CancellationToken ct)
    {
        var resp = await http.PostAsJsonAsync(path, body, ct);
        await EnsureSuccessAsync(resp, ct);
    }

    private async Task PutNoContentAsync(string path, object body, CancellationToken ct)
    {
        var resp = await http.PutAsJsonAsync(path, body, ct);
        await EnsureSuccessAsync(resp, ct);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode) return;
        ApiErrorEnvelope? err = null;
        try { err = await resp.Content.ReadFromJsonAsync<ApiErrorEnvelope>(ct); } catch { }
        throw new AriaApiException(err?.Code ?? "HTTP_ERROR", err?.Message ?? $"خطای ارتباط با سرور ({(int)resp.StatusCode})", (int)resp.StatusCode);
    }
}
