using System.Security.Claims;
using Aria.Application.Abstractions;
using Aria.Contracts.Pos;
using Aria.Contracts.Security;
using Aria.Server.Security;

namespace Aria.Server.Endpoints;

public static class PosEndpoints
{
    public static void MapPhase2Endpoints(this WebApplication app)
    {
        // Kitchen Stations
        var stations = app.MapGroup("/api/menu/stations").RequireAuthorization();
        stations.MapGet("/", async (IMenuService svc, CancellationToken ct) => Results.Ok(await svc.GetStationsAsync(ct)));
        stations.MapPost("/", async (UpsertKitchenStationRequest req, ClaimsPrincipal user, IMenuService svc, CancellationToken ct) =>
            Results.Created("/api/menu/stations", await svc.UpsertStationAsync(null, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Menu.Manage);
        stations.MapPut("/{id:long}", async (long id, UpsertKitchenStationRequest req, ClaimsPrincipal user, IMenuService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertStationAsync(id, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Menu.Manage);

        // Categories
        var cats = app.MapGroup("/api/menu/categories").RequireAuthorization();
        cats.MapGet("/", async (bool? activeNow, IMenuService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetCategoriesAsync(activeNow ?? false, ct)));
        cats.MapPost("/", async (UpsertMenuCategoryRequest req, ClaimsPrincipal user, IMenuService svc, CancellationToken ct) =>
            Results.Created("/api/menu/categories", await svc.UpsertCategoryAsync(null, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Menu.Manage);
        cats.MapPut("/{id:long}", async (long id, UpsertMenuCategoryRequest req, ClaimsPrincipal user, IMenuService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertCategoryAsync(id, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Menu.Manage);

        // Addon Groups
        var addons = app.MapGroup("/api/menu/addon-groups").RequireAuthorization();
        addons.MapGet("/", async (IMenuService svc, CancellationToken ct) => Results.Ok(await svc.GetAddonGroupsAsync(ct)));
        addons.MapPost("/", async (UpsertAddonGroupRequest req, ClaimsPrincipal user, IMenuService svc, CancellationToken ct) =>
            Results.Created("/api/menu/addon-groups", await svc.UpsertAddonGroupAsync(null, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Menu.Manage);
        addons.MapPut("/{id:long}", async (long id, UpsertAddonGroupRequest req, ClaimsPrincipal user, IMenuService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertAddonGroupAsync(id, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Menu.Manage);

        // Menu Items
        var items = app.MapGroup("/api/menu/items").RequireAuthorization();
        items.MapGet("/", async (long? categoryId, bool? activeNow, IMenuService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetMenuItemsAsync(categoryId, activeNow ?? false, ct)));
        items.MapPost("/", async (UpsertMenuItemRequest req, ClaimsPrincipal user, IMenuService svc, CancellationToken ct) =>
            Results.Created("/api/menu/items", await svc.UpsertMenuItemAsync(null, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Menu.Manage);
        items.MapPut("/{id:long}", async (long id, UpsertMenuItemRequest req, ClaimsPrincipal user, IMenuService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertMenuItemAsync(id, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Menu.Manage);
        items.MapPatch("/{id:long}/availability", async (long id, ToggleAvailabilityRequest req, ClaimsPrincipal user, IMenuService svc, CancellationToken ct) =>
        {
            await svc.ToggleAvailabilityAsync(id, req.IsAvailable, user.GetUserId(), ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.Menu.ToggleAvailability);

        // Dining Sections & Tables
        var tables = app.MapGroup("/api/tables").RequireAuthorization();
        tables.MapGet("/sections", async (ITableService svc, CancellationToken ct) => Results.Ok(await svc.GetSectionsAsync(ct)));
        tables.MapPost("/sections", async (UpsertDiningSectionRequest req, ClaimsPrincipal user, ITableService svc, CancellationToken ct) =>
            Results.Created("/api/tables/sections", await svc.UpsertSectionAsync(null, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Tables.Manage);
        tables.MapGet("/", async (long? sectionId, ITableService svc, CancellationToken ct) => Results.Ok(await svc.GetTablesAsync(sectionId, ct)));
        tables.MapPost("/", async (UpsertDiningTableRequest req, ClaimsPrincipal user, ITableService svc, CancellationToken ct) =>
            Results.Created("/api/tables", await svc.UpsertTableAsync(null, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Tables.Manage);
        tables.MapPut("/{id:long}", async (long id, UpsertDiningTableRequest req, ClaimsPrincipal user, ITableService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertTableAsync(id, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Tables.Manage);
        tables.MapPut("/floor-map", async (SaveFloorMapRequest req, ClaimsPrincipal user, ITableService svc, CancellationToken ct) =>
        {
            await svc.SaveFloorMapAsync(req, user.GetUserId(), ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.Tables.Manage);
        tables.MapPatch("/{id:long}/status", async (long id, ChangeTableStatusRequest req, ClaimsPrincipal user, ITableService svc, CancellationToken ct) =>
        {
            await svc.ChangeStatusAsync(id, req.Status, user.GetUserId(), ct);
            return Results.NoContent();
        });
        tables.MapPost("/transfer", async (TransferTableRequest req, ClaimsPrincipal user, ITableService svc, CancellationToken ct) =>
        {
            await svc.TransferTableAsync(req, user.GetUserId(), ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.Pos.CreateOrder);
        tables.MapPost("/merge", async (MergeTablesRequest req, ClaimsPrincipal user, ITableService svc, CancellationToken ct) =>
        {
            await svc.MergeTablesAsync(req, user.GetUserId(), ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.Pos.CreateOrder);

        // Cash Shifts
        var shifts = app.MapGroup("/api/shifts").RequireAuthorization(Permissions.Pos.ManageShift);
        shifts.MapGet("/current", async (IShiftService svc, CancellationToken ct) =>
        {
            var current = await svc.GetCurrentShiftAsync(ct);
            return current is null ? Results.NoContent() : Results.Ok(current);
        });
        shifts.MapPost("/open", async (OpenShiftRequest req, ClaimsPrincipal user, IShiftService svc, CancellationToken ct) =>
            Results.Created("/api/shifts/current", await svc.OpenShiftAsync(req, user.GetUserId(), ct)));
        shifts.MapPost("/cash-movement", async (ShiftCashMovementRequest req, ClaimsPrincipal user, IShiftService svc, CancellationToken ct) =>
            Results.Ok(await svc.RecordCashMovementAsync(req, user.GetUserId(), ct)));
        shifts.MapPost("/close", async (CloseShiftRequest req, ClaimsPrincipal user, IShiftService svc, CancellationToken ct) =>
            Results.Ok(await svc.CloseShiftAsync(req, user.GetUserId(), ct)));
        shifts.MapGet("/{id:long}/report", async (long id, IShiftService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetShiftReportAsync(id, ct)));

        // Orders, Split Bill (Dongi) & Settlement
        var orders = app.MapGroup("/api/orders").RequireAuthorization();
        orders.MapGet("/active", async (IOrderService svc, CancellationToken ct) => Results.Ok(await svc.GetActiveOrdersAsync(ct)));
        orders.MapGet("/{id:long}", async (long id, IOrderService svc, CancellationToken ct) => Results.Ok(await svc.GetOrderAsync(id, ct)));
        orders.MapPost("/", async (CreateOrderRequest req, ClaimsPrincipal user, IOrderService svc, CancellationToken ct) =>
            Results.Created("/api/orders", await svc.CreateOrderAsync(req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Pos.CreateOrder);
        orders.MapPost("/{id:long}/items", async (long id, AddOrderItemRequest req, ClaimsPrincipal user, IOrderService svc, CancellationToken ct) =>
            Results.Ok(await svc.AddItemAsync(id, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Pos.CreateOrder);
        orders.MapPut("/{id:long}/items/{itemId:long}", async (long id, long itemId, UpdateOrderItemRequest req, ClaimsPrincipal user, IOrderService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateItemAsync(id, itemId, req, user.GetUserId(), user.GetRoleId(), ct)))
            .RequireAuthorization(Permissions.Pos.CreateOrder);
        orders.MapPost("/{id:long}/items/{itemId:long}/void", async (long id, long itemId, VoidOrderItemRequest req, ClaimsPrincipal user, IOrderService svc, CancellationToken ct) =>
            Results.Ok(await svc.VoidItemAsync(id, itemId, req, user.GetUserId(), user.GetRoleId(), ct)))
            .RequireAuthorization(Permissions.Pos.CreateOrder);
        orders.MapPost("/{id:long}/send-to-kitchen", async (long id, ClaimsPrincipal user, IOrderService svc, CancellationToken ct) =>
            Results.Ok(await svc.SendToKitchenAsync(id, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Pos.CreateOrder);
        orders.MapPost("/{id:long}/cancel", async (long id, CancelOrderRequest req, ClaimsPrincipal user, IOrderService svc, CancellationToken ct) =>
            Results.Ok(await svc.CancelOrderAsync(id, req, user.GetUserId(), user.GetRoleId(), ct)))
            .RequireAuthorization(Permissions.Pos.CreateOrder);
        orders.MapPost("/{id:long}/preview-totals", async (long id, OrderTotalsAdjustmentRequest req, IOrderService svc, CancellationToken ct) =>
            Results.Ok(await svc.PreviewTotalsAsync(id, req, ct)));
        orders.MapPost("/{id:long}/split", async (long id, SplitOrderRequest req, ClaimsPrincipal user, IOrderService svc, CancellationToken ct) =>
            Results.Ok(await svc.ApplySplitAsync(id, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Pos.SplitBill);
        orders.MapDelete("/{id:long}/split", async (long id, ClaimsPrincipal user, IOrderService svc, CancellationToken ct) =>
            Results.Ok(await svc.ClearSplitAsync(id, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.Pos.SplitBill);
        orders.MapPost("/settle", async (SettleOrderRequest req, ClaimsPrincipal user, IOrderService svc, CancellationToken ct) =>
            Results.Ok(await svc.SettleAsync(req, user.GetUserId(), user.GetRoleId(), ct)))
            .RequireAuthorization(Permissions.Pos.Settle);
    }
}
