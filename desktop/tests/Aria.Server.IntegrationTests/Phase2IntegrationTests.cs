using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aria.Contracts.Auth;
using Aria.Contracts.Pos;
using FluentAssertions;
using Xunit;

namespace Aria.Server.IntegrationTests;

public sealed class Phase2IntegrationTests(AriaServerFactory factory) : IClassFixture<AriaServerFactory>
{
    [Fact]
    public async Task FullPhase2PosFlow_CombosDeltaKitchenDongiProgressiveSettleAndShiftReconcile()
    {
        using var client = factory.CreateClient();
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Admin@1234"));
        loginResp.EnsureSuccessStatusCode();
        var auth = (await loginResp.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        await factory.ActivateLicenseAsync(client, [Aria.Licensing.LicenseFeature.Core]);

        // 1. Setup kitchen stations, category, items & combo
        var kitchenStation = await PostAndRead<KitchenStationDto>(client, "/api/menu/stations", new UpsertKitchenStationRequest("آشپزخانه", null, 1));
        var barStation = await PostAndRead<KitchenStationDto>(client, "/api/menu/stations", new UpsertKitchenStationRequest("بار سرد", null, 2));
        var cat = await PostAndRead<MenuCategoryDto>(client, "/api/menu/categories", new UpsertMenuCategoryRequest(null, "غذای اصلی", null, null, 1));

        var kebab = await PostAndRead<MenuItemDto>(client, "/api/menu/items",
            new UpsertMenuItemRequest(cat.Id, kitchenStation.Id, "KB01", "چلوکباب", null, 2_000_000, IsTaxable: true));
        var salad = await PostAndRead<MenuItemDto>(client, "/api/menu/items",
            new UpsertMenuItemRequest(cat.Id, barStation.Id, "SL01", "سالاد سزار", null, 1_000_000, IsTaxable: true));
        var water = await PostAndRead<MenuItemDto>(client, "/api/menu/items",
            new UpsertMenuItemRequest(cat.Id, barStation.Id, "WT01", "آب معدنی", null, 100_000, IsTaxable: false));
        var combo = await PostAndRead<MenuItemDto>(client, "/api/menu/items",
            new UpsertMenuItemRequest(cat.Id, kitchenStation.Id, "CB01", "پک کباب و آب", null, 2_050_000, IsCombo: true, IsTaxable: true,
                ComboComponents: [new ComboComponentInput(kebab.Id, 1), new ComboComponentInput(water.Id, 1)]));

        // 2. Setup section & table
        var section = await PostAndRead<DiningSectionDto>(client, "/api/tables/sections", new UpsertDiningSectionRequest("سالن اصلی", 1));
        var table1 = await PostAndRead<DiningTableDto>(client, "/api/tables", new UpsertDiningTableRequest(section.Id, "1", "میز ۱", 4));

        // 3. Open Cash Shift
        var shift = await PostAndRead<CashShiftDto>(client, "/api/shifts/open", new OpenShiftRequest(5_000_000, "شروع شیفت"));
        shift.Status.Should().Be("Open");

        // 4. Create Dine-In order & add Round 1 (2 Kebabs + 1 Salad + 1 Combo)
        var order = await PostAndRead<OrderDto>(client, "/api/orders", new CreateOrderRequest("DineIn", table1.Id));
        order = await PostAndRead<OrderDto>(client, $"/api/orders/{order.Id}/items", new AddOrderItemRequest(kebab.Id, 2));
        order = await PostAndRead<OrderDto>(client, $"/api/orders/{order.Id}/items", new AddOrderItemRequest(salad.Id, 1));
        order = await PostAndRead<OrderDto>(client, $"/api/orders/{order.Id}/items", new AddOrderItemRequest(combo.Id, 1));

        // Send Round 1 to kitchen: combo expands into 2 station components -> total 4 dispatched entries
        var round1 = await PostAndRead<SendToKitchenResponse>(client, $"/api/orders/{order.Id}/send-to-kitchen", new { });
        round1.IsAdditionalRound.Should().BeFalse();
        round1.DispatchedItems.Should().HaveCount(4);
        round1.DispatchedItems.Should().Contain(d => d.KitchenStationId == kitchenStation.Id && d.ItemName.Contains("پک"));
        round1.DispatchedItems.Should().Contain(d => d.KitchenStationId == barStation.Id && d.ItemName.Contains("پک"));

        // 5. Add Round 2 (1 Water, tax-exempt) -> Delta kitchen send dispatches ONLY Water!
        order = await PostAndRead<OrderDto>(client, $"/api/orders/{order.Id}/items", new AddOrderItemRequest(water.Id, 1));
        var round2 = await PostAndRead<SendToKitchenResponse>(client, $"/api/orders/{order.Id}/send-to-kitchen", new { });
        round2.IsAdditionalRound.Should().BeTrue();
        round2.DispatchedItems.Should().HaveCount(1);
        round2.DispatchedItems[0].ItemName.Should().Be("آب معدنی");

        // 6. Apply Split Bill (فروش دونگی): Person 1 takes 1 Kebab + Combo; Person 2 takes 1 Kebab + Water; Salad is Shared
        var kebabLine = order.Items.Single(i => i.MenuItemId == kebab.Id);
        var saladLine = order.Items.Single(i => i.MenuItemId == salad.Id);
        var comboLine = order.Items.Single(i => i.MenuItemId == combo.Id);
        var waterLine = order.Items.Single(i => i.MenuItemId == water.Id);

        var splitOrder = await PostAndRead<OrderDto>(client, $"/api/orders/{order.Id}/split", new SplitOrderRequest(
            "ByItemAndShared",
            Groups:
            [
                new SplitGroupInputDto("نفر ۱", [new(kebabLine.Id, 1), new(comboLine.Id, 1)]),
                new SplitGroupInputDto("نفر ۲", [new(kebabLine.Id, 1), new(waterLine.Id, 1)])
            ],
            SharedItems: [new SplitSharedInputDto(saladLine.Id, 1)]));

        splitOrder.IsSplit.Should().BeTrue();
        splitOrder.SplitGroups.Should().HaveCount(2);
        splitOrder.SplitGroups.Sum(g => g.FinalTotal).Should().Be(splitOrder.TotalAmount);

        var person1 = splitOrder.SplitGroups[0];
        var person2 = splitOrder.SplitGroups[1];

        // 7. Progressive Dongi Settlement: Person 1 pays Cash -> table stays Occupied!
        var settle1 = await PostAndRead<List<OrderDto>>(client, "/api/orders/settle", new SettleOrderRequest(
            [order.Id],
            SplitGroupId: person1.Id,
            Payments: [new SettlementPaymentInput("Cash", person1.FinalTotal)]));
        settle1[0].Status.Should().NotBe("Settled");
        settle1[0].SplitGroups[0].Status.Should().Be("Paid");
        settle1[0].SplitGroups[1].Status.Should().Be("Unpaid");

        var tablesAfterP1 = await client.GetFromJsonAsync<List<DiningTableDto>>("/api/tables");
        tablesAfterP1!.Single(t => t.Id == table1.Id).Status.Should().Be("Occupied");

        // Person 2 pays POS_CARD -> Order becomes Settled with InvoiceNumber, Table becomes Free!
        var settle2 = await PostAndRead<List<OrderDto>>(client, "/api/orders/settle", new SettleOrderRequest(
            [order.Id],
            SplitGroupId: person2.Id,
            Payments: [new SettlementPaymentInput("PosCard", person2.FinalTotal, ReferenceNumber: "RRN-998877")]));
        settle2[0].Status.Should().Be("Settled");
        settle2[0].InvoiceNumber.Should().NotBeNullOrWhiteSpace();

        var tablesAfterP2 = await client.GetFromJsonAsync<List<DiningTableDto>>("/api/tables");
        tablesAfterP2!.Single(t => t.Id == table1.Id).Status.Should().Be("Free");

        // 8. Close Shift with Cash + POS Terminal Reconciliation
        var expectedCash = 5_000_000 + person1.FinalTotal;
        var expectedPos = person2.FinalTotal;
        var closedShift = await PostAndRead<CashShiftDto>(client, "/api/shifts/close",
            new CloseShiftRequest(expectedCash, expectedPos, "بستن شیفت با تراز کامل"));

        closedShift.Status.Should().Be("Closed");
        closedShift.ExpectedCash.Should().Be(expectedCash);
        closedShift.CashVariance.Should().Be(0);
        closedShift.ExpectedPosTotal.Should().Be(expectedPos);
        closedShift.PosVariance.Should().Be(0);

        // 9. Executive Analytics Dashboard returns all 7 chart datasets
        var execDash = await client.GetFromJsonAsync<Aria.Contracts.Business.ExecutiveDashboardDto>("/api/reports/executive-dashboard?days=7");
        execDash.Should().NotBeNull();
        execDash!.NetSales.Should().Be(splitOrder.TotalAmount);
        execDash.DailySalesTrend.Should().HaveCount(7);
        execDash.HourlyPeakSales.Should().HaveCount(24);
        execDash.PaymentMethodMix.Should().HaveCountGreaterThanOrEqualTo(2);
        execDash.TopSellingItems.Should().NotBeEmpty();
        execDash.SalesByCategory.Should().NotBeEmpty();
        execDash.RevenueVsExpenses.Should().HaveCount(7);
    }

    private static async Task<T> PostAndRead<T>(HttpClient client, string url, object body)
    {
        var resp = await client.PostAsJsonAsync(url, body);
        var content = await resp.Content.ReadAsStringAsync();
        resp.StatusCode.Should().BeOneOf([HttpStatusCode.OK, HttpStatusCode.Created], $"POST {url} failed: {content}");
        return (await resp.Content.ReadFromJsonAsync<T>())!;
    }
}
