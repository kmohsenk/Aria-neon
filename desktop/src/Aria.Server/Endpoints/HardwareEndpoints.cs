using System.Security.Claims;
using Aria.Application.Abstractions;
using Aria.Contracts.Hardware;
using Aria.Contracts.Security;
using Aria.Licensing;
using Aria.Server.Hubs;
using Aria.Server.Security;
using Microsoft.AspNetCore.SignalR;

namespace Aria.Server.Endpoints;

public static class HardwareEndpoints
{
    public static void MapPhase3Endpoints(this WebApplication app)
    {
        // Printers & Print Queue
        var printers = app.MapGroup("/api/printers").RequireAuthorization();
        printers.MapGet("/", async (IPrintService svc, CancellationToken ct) => Results.Ok(await svc.GetPrintersAsync(ct)));
        printers.MapPost("/", async (UpsertPrinterRequest req, ClaimsPrincipal user, IPrintService svc, CancellationToken ct) =>
            Results.Created("/api/printers", await svc.UpsertPrinterAsync(null, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.System.SettingsManage);
        printers.MapPut("/{id:long}", async (long id, UpsertPrinterRequest req, ClaimsPrincipal user, IPrintService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertPrinterAsync(id, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.System.SettingsManage);
        printers.MapPost("/{id:long}/test", async (long id, ClaimsPrincipal user, IPrintService svc, CancellationToken ct) =>
            Results.Ok(await svc.EnqueueTestPrintAsync(id, user.GetUserId(), ct)));

        var jobs = app.MapGroup("/api/print-jobs").RequireAuthorization();
        jobs.MapGet("/", async (int? limit, IPrintService svc, CancellationToken ct) => Results.Ok(await svc.GetPrintJobsAsync(limit ?? 50, ct)));
        jobs.MapPost("/{id:long}/retry", async (long id, IPrintService svc, CancellationToken ct) =>
        {
            await svc.RetryPrintJobAsync(id, ct);
            return Results.NoContent();
        });

        app.MapPost("/api/orders/{id:long}/print-invoice", async (long id, bool? openDrawer, ClaimsPrincipal user, IPrintService svc, CancellationToken ct) =>
            Results.Ok(await svc.EnqueueCustomerInvoiceAsync(id, openDrawer ?? false, user.GetUserId(), ct)))
            .RequireAuthorization();

        app.MapPost("/api/orders/{id:long}/print-split/{groupId:long}", async (long id, long groupId, ClaimsPrincipal user, IPrintService svc, CancellationToken ct) =>
            Results.Ok(await svc.EnqueueSplitInvoiceAsync(id, groupId, user.GetUserId(), ct)))
            .RequireAuthorization();

        // POS Card Terminals
        var terminals = app.MapGroup("/api/pos-terminals").RequireAuthorization();
        terminals.MapGet("/providers", (Aria.Infrastructure.Hardware.PosDrivers.PosDriverCatalog catalog) =>
            Results.Ok(catalog.GetAllProviderInfos()));
        terminals.MapGet("/", async (IPosTerminalService svc, CancellationToken ct) => Results.Ok(await svc.GetTerminalsAsync(ct)));
        terminals.MapPost("/", async (UpsertPosTerminalRequest req, ClaimsPrincipal user, IPosTerminalService svc, CancellationToken ct) =>
            Results.Created("/api/pos-terminals", await svc.UpsertTerminalAsync(null, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.System.SettingsManage);
        terminals.MapPut("/{id:long}", async (long id, UpsertPosTerminalRequest req, ClaimsPrincipal user, IPosTerminalService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertTerminalAsync(id, req, user.GetUserId(), ct)))
            .RequireAuthorization(Permissions.System.SettingsManage);

        app.MapPost("/api/payments/pos-terminal/send", async (SendPosTerminalPaymentRequest req, IPosTerminalService svc, CancellationToken ct) =>
            Results.Ok(await svc.SendPaymentAsync(req, ct)))
            .RequireAuthorization(Permissions.Pos.Settle);

        // Local Device Pairing (Waiter PWA & KDS)
        var devices = app.MapGroup("/api/devices");
        devices.MapPost("/pairing-code", async (CreatePairingCodeRequest req, HttpContext ctx, ClaimsPrincipal user, IDevicePairingService svc, CancellationToken ct) =>
        {
            var baseUrl = $"{ctx.Request.Scheme}://{ctx.Request.Host}";
            return Results.Ok(await svc.CreatePairingCodeAsync(req, baseUrl, user.GetUserId(), ct));
        }).RequireAuthorization(Permissions.System.UsersRoles);

        devices.MapPost("/pair", async (PairDeviceRequest req, IDevicePairingService svc, CancellationToken ct) =>
            Results.Ok(await svc.PairAsync(req, ct))).AllowAnonymous();

        devices.MapGet("/", async (IDevicePairingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetDevicesAsync(ct))).RequireAuthorization(Permissions.System.UsersRoles);

        devices.MapDelete("/{id:long}", async (long id, ClaimsPrincipal user, IDevicePairingService svc, CancellationToken ct) =>
        {
            await svc.RevokeDeviceAsync(id, user.GetUserId(), ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.System.UsersRoles);

        // KDS (License-gated)
        var kds = app.MapGroup("/api/kds")
            .AddEndpointFilter(new RequireLicenseModuleFilter(LicenseFeature.Kds));
        kds.MapGet("/tickets", async (long? stationId, IKdsService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetActiveTicketsAsync(stationId, ct))).RequireAuthorization();
        kds.MapPatch("/items/{itemId:long}/status", async (long itemId, UpdateKdsItemStatusRequest req, IKdsService svc, IHubContext<PosHub> hub, CancellationToken ct) =>
        {
            await svc.UpdateItemStatusAsync(itemId, req.KitchenStatus, ct);
            await hub.Clients.All.SendAsync("KitchenItemStatusChanged", new { orderItemId = itemId, kitchenStatus = req.KitchenStatus }, ct);
            return Results.NoContent();
        }).RequireAuthorization();
        kds.MapPost("/orders/{orderId:long}/bump", async (long orderId, long? stationId, IKdsService svc, IHubContext<PosHub> hub, CancellationToken ct) =>
        {
            await svc.BumpOrderAsync(orderId, stationId, ct);
            await hub.Clients.All.SendAsync("OrderReadyForPickup", new { orderId }, ct);
            return Results.NoContent();
        }).RequireAuthorization();
    }
}
