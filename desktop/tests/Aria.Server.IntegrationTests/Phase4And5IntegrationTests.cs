using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aria.Contracts.Auth;
using Aria.Contracts.Business;
using Aria.Contracts.System;
using Aria.Licensing;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Aria.Server.IntegrationTests;

public sealed class Phase4And5IntegrationTests(AriaServerFactory factory) : IClassFixture<AriaServerFactory>
{
    [Fact]
    public async Task Phase4And5_CustomersAccountingVatAndOptionalLicenseGatedModules()
    {
        using var client = factory.CreateClient();
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Admin@1234"));
        loginResp.EnsureSuccessStatusCode();
        var auth = (await loginResp.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        // 1. Activate Core-only license -> Optional HR & Purchasing return 403 MODULE_DISABLED
        await factory.ActivateLicenseAsync(client, [LicenseFeature.Core]);
        (await client.GetAsync("/api/hr/employees")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync("/api/purchasing/suppliers")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. Activate full commercial license with all optional modules
        using var scope = factory.Services.CreateScope();
        var hw = scope.ServiceProvider.GetRequiredService<IHardwareFingerprintProvider>();
        var fullBlob = LicenseVerifier.SignPayload(
            new LicensePayload(
                Guid.NewGuid().ToString(), "رستوران کامل آریا", "COMMERCIAL",
                hw.GetComponents().AsList(), LicenseFeature.All, DateTimeOffset.UtcNow, null, 10),
            factory.TestLicenseKeyPair.PrivateKey);

        var actResp = await client.PostAsJsonAsync("/api/licensing/activate-offline", new ActivateOfflineLicenseRequest(fullBlob));
        actResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Customer & Expense with Input VAT
        var customerResp = await client.PostAsJsonAsync("/api/customers", new UpsertCustomerRequest("علی رضایی", "09123334455", CreditLimit: 5_000_000));
        customerResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var expResp = await client.PostAsJsonAsync("/api/accounting/expenses",
            new CreateExpenseRequest(1, today, 1_000_000, TaxAmount: 100_000, VendorName: "بسته‌بندی پارس"));
        expResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // 4. Inventory item + Purchasing PO receipt updates stock & adds input VAT credit
        var invResp = await client.PostAsJsonAsync("/api/inventory/items",
            new CreateInventoryItemRequest("MEAT01", "گوشت گوساله", "کیلوگرم", MinStock: 5m, AverageCost: 6_000_000, InitialQuantity: 10m));
        invResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var invItem = (await invResp.Content.ReadFromJsonAsync<InventoryItemDto>())!;

        var supResp = await client.PostAsJsonAsync("/api/purchasing/suppliers", new CreateSupplierRequest("پروتئین آریا"));
        supResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var supplier = (await supResp.Content.ReadFromJsonAsync<SupplierDto>())!;

        var poResp = await client.PostAsJsonAsync("/api/purchasing/orders",
            new CreatePurchaseOrderRequest(supplier.Id, null, today,
                [new PurchaseOrderItemInput(invItem.Id, "گوشت تازه", 10m, 7_000_000)], TaxAmount: 700_000));
        poResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var po = (await poResp.Content.ReadFromJsonAsync<PurchaseOrderDto>())!;

        var recResp = await client.PostAsJsonAsync($"/api/purchasing/orders/{po.Id}/receive", new { });
        recResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var invList = await client.GetFromJsonAsync<List<InventoryItemDto>>("/api/inventory/items");
        invList!.Single(i => i.Id == invItem.Id).CurrentStock.Should().Be(20m); // 10 initial + 10 received

        // 5. Periodic VAT Report picks up Expense VAT (100,000) + PO VAT (700,000) = 800,000 input credit
        var vatResp = await client.PostAsJsonAsync("/api/accounting/vat-reports",
            new CreateVatReportRequest("بهار ۱۴۰۵", today.AddDays(-1), today.AddDays(1)));
        vatResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var vat = (await vatResp.Content.ReadFromJsonAsync<VatReportDto>())!;
        vat.PurchaseVatCredit.Should().Be(800_000);

        // 6. HR: Create employee, record overtime, generate payroll run & mark paid
        var empResp = await client.PostAsJsonAsync("/api/hr/employees",
            new CreateEmployeeRequest("سارا محمدی", "0012345678", "09120001122", "سرآشپز", BaseSalary: 200_000_000));
        empResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var emp = (await empResp.Content.ReadFromJsonAsync<EmployeeDto>())!;

        (await client.PostAsJsonAsync("/api/hr/attendance",
            new RecordAttendanceRequest(emp.Id, today, DateTimeOffset.UtcNow.AddHours(-8), DateTimeOffset.UtcNow, "Present", OvertimeMinutes: 120)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var payResp = await client.PostAsJsonAsync("/api/hr/payroll",
            new CreatePayrollRunRequest("فروردین ۱۴۰۵", today.AddDays(-1), today.AddDays(1), OvertimeHourlyRate: 2_000_000));
        payResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var run = (await payResp.Content.ReadFromJsonAsync<PayrollRunDto>())!;
        run.TotalNetPay.Should().Be(204_000_000); // 200M base + 2h * 2M overtime

        // 7. Backup creation works
        var bkResp = await client.PostAsJsonAsync("/api/backups/now", new { });
        bkResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
