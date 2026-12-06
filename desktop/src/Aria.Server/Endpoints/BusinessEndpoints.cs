using System.Security.Claims;
using Aria.Application.Abstractions;
using Aria.Contracts.Business;
using Aria.Contracts.Security;
using Aria.Licensing;
using Aria.Server.Security;

namespace Aria.Server.Endpoints;

public static class BusinessEndpoints
{
    public static void MapPhase4And5Endpoints(this WebApplication app)
    {
        // Customers (Core)
        var customers = app.MapGroup("/api/customers").RequireAuthorization();
        customers.MapGet("/", async (string? q, ICrmService svc, CancellationToken ct) => Results.Ok(await svc.SearchCustomersAsync(q, ct)));
        customers.MapPost("/", async (UpsertCustomerRequest req, ClaimsPrincipal u, ICrmService svc, CancellationToken ct) =>
            Results.Created("/api/customers", await svc.UpsertCustomerAsync(null, req, u.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Customers.Manage);
        customers.MapPost("/{id:long}/settle-credit", async (long id, SettleCustomerCreditRequest req, ClaimsPrincipal u, ICrmService svc, CancellationToken ct) =>
            Results.Ok(await svc.SettleCreditAsync(id, req, u.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Customers.Manage);

        // Loyalty (License-gated)
        var loyalty = app.MapGroup("/api/loyalty").RequireAuthorization()
            .AddEndpointFilter(new RequireLicenseModuleFilter(LicenseFeature.Loyalty));
        loyalty.MapGet("/coupons", async (ICrmService svc, CancellationToken ct) => Results.Ok(await svc.GetCouponsAsync(ct)));
        loyalty.MapPost("/coupons", async (CreateCouponRequest req, ClaimsPrincipal u, ICrmService svc, CancellationToken ct) =>
            Results.Created("/api/loyalty/coupons", await svc.CreateCouponAsync(req, u.GetUserId(), ct)));
        loyalty.MapPost("/gift-cards", async (CreateGiftCardRequest req, ClaimsPrincipal u, ICrmService svc, CancellationToken ct) =>
            Results.Created("/api/loyalty/gift-cards", await svc.CreateGiftCardAsync(req, u.GetUserId(), ct)));

        // SMS (License-gated)
        app.MapPost("/api/sms/send", async (SendSmsRequest req, ICrmService svc, CancellationToken ct) =>
            Results.Ok(await svc.QueueSmsAsync(req, ct)))
            .RequireAuthorization(Permissions.System.SettingsManage)
            .AddEndpointFilter(new RequireLicenseModuleFilter(LicenseFeature.Sms));

        // Operational Accounting, Returns, VAT & Reports (Core)
        var acc = app.MapGroup("/api/accounting").RequireAuthorization();
        acc.MapGet("/bank-accounts", async (IAccountingService svc, CancellationToken ct) => Results.Ok(await svc.GetBankAccountsAsync(ct)));
        acc.MapPost("/bank-accounts", async (UpsertBankAccountRequest req, ClaimsPrincipal u, IAccountingService svc, CancellationToken ct) =>
            Results.Created("/api/accounting/bank-accounts", await svc.CreateBankAccountAsync(req, u.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Accounting.Manage);
        acc.MapGet("/expenses", async (DateOnly? from, DateOnly? to, IAccountingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetExpensesAsync(from, to, ct))).RequireAuthorization(Permissions.Accounting.View);
        acc.MapPost("/expenses", async (CreateExpenseRequest req, ClaimsPrincipal u, IAccountingService svc, CancellationToken ct) =>
            Results.Created("/api/accounting/expenses", await svc.CreateExpenseAsync(req, u.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Accounting.Manage);
        acc.MapPost("/cheques", async (CreateChequeRequest req, ClaimsPrincipal u, IAccountingService svc, CancellationToken ct) =>
            Results.Created("/api/accounting/cheques", await svc.CreateChequeAsync(req, u.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Accounting.Manage);
        acc.MapPatch("/cheques/{id:long}/status", async (long id, string status, ClaimsPrincipal u, IAccountingService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateChequeStatusAsync(id, status, u.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Accounting.Manage);
        acc.MapPost("/sales-returns", async (CreateSalesReturnRequest req, ClaimsPrincipal u, IAccountingService svc, CancellationToken ct) =>
            Results.Created("/api/accounting/sales-returns", await svc.CreateSalesReturnAsync(req, u.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Accounting.Manage);
        acc.MapPost("/vat-reports", async (CreateVatReportRequest req, ClaimsPrincipal u, IAccountingService svc, CancellationToken ct) =>
            Results.Created("/api/accounting/vat-reports", await svc.CreateVatReportAsync(req, u.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Accounting.VatReport);
        acc.MapPost("/vat-reports/{id:long}/pay", async (long id, long? bankAccountId, ClaimsPrincipal u, IAccountingService svc, CancellationToken ct) =>
            Results.Ok(await svc.PayVatReportAsync(id, bankAccountId, u.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Accounting.VatReport);

        // Reports + Executive Dashboard + Excel Export
        var rep = app.MapGroup("/api/reports").RequireAuthorization(Permissions.Reports.Sales);
        rep.MapGet("/dashboard", async (IAccountingService svc, CancellationToken ct) => Results.Ok(await svc.GetDashboardAsync(ct)));
        rep.MapGet("/executive-dashboard", async (int? days, IAccountingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetExecutiveDashboardAsync(days ?? 7, ct)));
        rep.MapGet("/profit-loss", async (DateOnly from, DateOnly to, IAccountingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetProfitLossAsync(from, to, ct))).RequireAuthorization(Permissions.Reports.Profit);
        rep.MapGet("/sales/export", async (DateOnly from, DateOnly to, Aria.Infrastructure.Persistence.AriaDbContext db, CancellationToken ct) =>
        {
            var orders = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                db.Orders.Where(o => o.Status == Aria.Domain.Entities.OrderStatus.Settled && o.BusinessDate >= from && o.BusinessDate <= to)
                    .OrderBy(o => o.BusinessDate).ThenBy(o => o.OrderNumber), ct);

            var rows = orders.Select(o => (IReadOnlyList<object?>)[
                o.InvoiceNumber ?? o.OrderNumber.ToString(),
                o.BusinessDate,
                o.OrderType.ToString(),
                o.Subtotal,
                o.OrderDiscountAmount,
                o.TaxAmount,
                o.TotalAmount
            ]).ToList();

            var bytes = Aria.Infrastructure.Reports.ExcelReportExporter.ExportTable(
                "گزارش فروش آریا",
                ["شماره فاکتور", "تاریخ", "نوع سفارش", "جمع اقلام (ریال)", "تخفیف (ریال)", "مالیات (ریال)", "مبلغ کل (ریال)"],
                rows);
            return Results.File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"aria-sales-{from:yyyyMMdd}-{to:yyyyMMdd}.xlsx");
        });

        // Optional Module 1: Inventory & Recipes (License-gated)
        var inv = app.MapGroup("/api/inventory").RequireAuthorization(Permissions.Optional.InventoryManage)
            .AddEndpointFilter(new RequireLicenseModuleFilter(LicenseFeature.Inventory));
        inv.MapGet("/items", async (IInventoryService svc, CancellationToken ct) => Results.Ok(await svc.GetItemsAsync(ct)));
        inv.MapPost("/items", async (CreateInventoryItemRequest req, ClaimsPrincipal u, IInventoryService svc, CancellationToken ct) =>
            Results.Created("/api/inventory/items", await svc.CreateItemAsync(req, u.GetUserId(), ct)));
        inv.MapPost("/recipes", async (SaveMenuRecipeRequest req, ClaimsPrincipal u, IInventoryService svc, CancellationToken ct) =>
        {
            await svc.SaveRecipeAsync(req, u.GetUserId(), ct);
            return Results.NoContent();
        });
        inv.MapPost("/adjust", async (StockAdjustmentRequest req, ClaimsPrincipal u, IInventoryService svc, CancellationToken ct) =>
        {
            await svc.AdjustStockAsync(req, u.GetUserId(), ct);
            return Results.NoContent();
        });
        inv.MapPost("/deduct-order/{orderId:long}", async (long orderId, ClaimsPrincipal u, IInventoryService svc, CancellationToken ct) =>
        {
            await svc.DeductStockForOrderAsync(orderId, u.GetUserId(), ct);
            return Results.NoContent();
        });

        // Optional Module 2: Purchasing & Suppliers (License-gated)
        var pur = app.MapGroup("/api/purchasing").RequireAuthorization(Permissions.Optional.PurchasingManage)
            .AddEndpointFilter(new RequireLicenseModuleFilter(LicenseFeature.Purchasing));
        pur.MapGet("/suppliers", async (IPurchasingService svc, CancellationToken ct) => Results.Ok(await svc.GetSuppliersAsync(ct)));
        pur.MapPost("/suppliers", async (CreateSupplierRequest req, ClaimsPrincipal u, IPurchasingService svc, CancellationToken ct) =>
            Results.Created("/api/purchasing/suppliers", await svc.CreateSupplierAsync(req, u.GetUserId(), ct)));
        pur.MapPost("/orders", async (CreatePurchaseOrderRequest req, ClaimsPrincipal u, IPurchasingService svc, CancellationToken ct) =>
            Results.Created("/api/purchasing/orders", await svc.CreatePurchaseOrderAsync(req, u.GetUserId(), ct)));
        pur.MapPost("/orders/{id:long}/receive", async (long id, ClaimsPrincipal u, IPurchasingService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReceivePurchaseOrderAsync(id, u.GetUserId(), ct)));

        // Optional Module 3: HR (License-gated)
        var hr = app.MapGroup("/api/hr").RequireAuthorization(Permissions.Optional.HrManage)
            .AddEndpointFilter(new RequireLicenseModuleFilter(LicenseFeature.Hr));
        hr.MapGet("/employees", async (IHrService svc, CancellationToken ct) => Results.Ok(await svc.GetEmployeesAsync(ct)));
        hr.MapPost("/employees", async (CreateEmployeeRequest req, ClaimsPrincipal u, IHrService svc, CancellationToken ct) =>
            Results.Created("/api/hr/employees", await svc.CreateEmployeeAsync(req, u.GetUserId(), ct)));
        hr.MapPost("/attendance", async (RecordAttendanceRequest req, ClaimsPrincipal u, IHrService svc, CancellationToken ct) =>
        {
            await svc.RecordAttendanceAsync(req, u.GetUserId(), ct);
            return Results.NoContent();
        });
        hr.MapPost("/payroll", async (CreatePayrollRunRequest req, ClaimsPrincipal u, IHrService svc, CancellationToken ct) =>
            Results.Created("/api/hr/payroll", await svc.CreatePayrollRunAsync(req, u.GetUserId(), ct)));
        hr.MapPost("/payroll/{id:long}/pay", async (long id, long? bankAccountId, ClaimsPrincipal u, IHrService svc, CancellationToken ct) =>
            Results.Ok(await svc.MarkPayrollPaidAsync(id, bankAccountId, u.GetUserId(), ct)));

        // Backup & Cloud Sync
        var backups = app.MapGroup("/api/backups").RequireAuthorization(Permissions.System.BackupLicense);
        backups.MapGet("/", (IBackupService svc) => Results.Ok(svc.ListBackups()));
        backups.MapPost("/now", async (ClaimsPrincipal u, IBackupService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateBackupAsync(u.GetUserId(), ct)));

        var cloud = app.MapGroup("/api/cloud").RequireAuthorization(Permissions.System.SettingsManage)
            .AddEndpointFilter(new RequireLicenseModuleFilter(LicenseFeature.CloudSync));
        cloud.MapGet("/status", async (ICloudSyncService svc, CancellationToken ct) => Results.Ok(await svc.GetStatusAsync(ct)));
        cloud.MapPost("/pair", async (PairCloudRequest req, ClaimsPrincipal u, ICloudSyncService svc, CancellationToken ct) =>
        {
            await svc.PairAsync(req, u.GetUserId(), ct);
            return Results.NoContent();
        });
        cloud.MapPost("/sync-now", async (ICloudSyncService svc, CancellationToken ct) =>
            Results.Ok(new { syncedCount = await svc.SyncNowAsync(ct) }));
    }
}
