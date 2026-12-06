using System.Security.Cryptography;
using System.Text;
using Aria.Application.Abstractions;
using Aria.Contracts.Hardware;
using Aria.Domain.Entities;
using Aria.Domain.Exceptions;
using Aria.Domain.Primitives;
using Aria.Infrastructure.Persistence;
using Aria.Licensing;
using Microsoft.EntityFrameworkCore;

namespace Aria.Infrastructure.Services;

public sealed class DevicePairingService(
    AriaDbContext db,
    IBusinessClock clock,
    ILicenseGuard licenseGuard,
    IAuditLogger auditLogger) : IDevicePairingService
{
    public async Task<PairingCodeResponse> CreatePairingCodeAsync(
        CreatePairingCodeRequest req,
        string serverBaseUrl,
        long actorId,
        CancellationToken ct = default)
    {
        var type = Enum.TryParse<PairedDeviceType>(req.DeviceType, true, out var parsed)
            ? parsed
            : PairedDeviceType.WaiterTablet;

        var requiredModule = type == PairedDeviceType.WaiterTablet ? LicenseFeature.WaiterApp : LicenseFeature.Kds;
        if (!await licenseGuard.IsModuleEnabledAsync(requiredModule, ct))
            throw new AriaDomainException("MODULE_DISABLED", $"ماژول «{requiredModule}» در لایسنس فعال نیست.", 403);

        if (type == PairedDeviceType.WaiterTablet)
        {
            var lic = await licenseGuard.GetStatusAsync(ct);
            var activeCount = await db.PairedDevices.CountAsync(d => d.IsActive && d.DeviceType == PairedDeviceType.WaiterTablet, ct);
            var max = lic.Payload?.MaxWaiterDevices ?? 0;
            if (max > 0 && activeCount >= max)
                throw new AriaDomainException("MAX_WAITER_DEVICES", $"سقف تعداد تبلت گارسون مجاز ({max} دستگاه) تکمیل شده است.", 403);
        }

        var code = Random.Shared.Next(100000, 999999).ToString();
        var expires = clock.UtcNow.AddMinutes(5);
        db.DevicePairingCodes.Add(new DevicePairingCode
        {
            Code = code,
            DeviceType = type,
            DeviceName = req.DeviceName.Trim(),
            KitchenStationId = req.KitchenStationId,
            ExpiresAt = expires
        });
        await db.SaveChangesAsync(ct);

        var path = type == PairedDeviceType.WaiterTablet ? "waiter" : "kds";
        var url = $"{serverBaseUrl.TrimEnd('/')}/{path}/pair?code={code}";
        return new PairingCodeResponse(code, url, expires);
    }

    public async Task<PairDeviceResponse> PairAsync(PairDeviceRequest req, CancellationToken ct = default)
    {
        var code = PersianNumberNormalizer.ToLatinDigits(req.Code).Trim();
        var record = await db.DevicePairingCodes
            .FirstOrDefaultAsync(c => c.Code == code && c.UsedAt == null && c.ExpiresAt > clock.UtcNow, ct)
            ?? throw new AriaDomainException("INVALID_PAIRING_CODE", "کد جفت‌سازی نامعتبر یا منقضی شده است.", 400);

        var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken))).ToLowerInvariant();

        var device = new PairedDevice
        {
            Name = record.DeviceName,
            DeviceType = record.DeviceType,
            TokenHash = tokenHash,
            KitchenStationId = record.KitchenStationId,
            IsActive = true,
            LastSeenAt = clock.UtcNow,
            CreatedAt = clock.UtcNow
        };
        record.UsedAt = clock.UtcNow;
        db.PairedDevices.Add(device);
        await db.SaveChangesAsync(ct);

        return new PairDeviceResponse(device.Id, rawToken, device.DeviceType.ToString(), device.Name, device.KitchenStationId);
    }

    public async Task<IReadOnlyList<PairedDeviceDto>> GetDevicesAsync(CancellationToken ct = default) =>
        await db.PairedDevices.AsNoTracking()
            .OrderByDescending(d => d.CreatedAt)
            .Select(d => new PairedDeviceDto(d.Id, d.Name, d.DeviceType.ToString(), d.KitchenStationId, d.IsActive, d.LastSeenAt, d.CreatedAt))
            .ToListAsync(ct);

    public async Task RevokeDeviceAsync(long deviceId, long actorId, CancellationToken ct = default)
    {
        var device = await db.PairedDevices.FirstOrDefaultAsync(d => d.Id == deviceId, ct)
            ?? throw new AriaDomainException("DEVICE_NOT_FOUND", "دستگاه یافت نشد.", 404);
        device.IsActive = false;
        await db.SaveChangesAsync(ct);
        await auditLogger.LogAsync("DEVICE_REVOKED", "PairedDevice", device.Id.ToString(), userId: actorId, ct: ct);
    }
}

public sealed class KdsService(AriaDbContext db, IBusinessClock clock) : IKdsService
{
    public async Task<IReadOnlyList<KdsTicketDto>> GetActiveTicketsAsync(long? stationId = null, CancellationToken ct = default)
    {
        var orders = await db.Orders.AsNoTracking()
            .Include(o => o.Table)
            .Include(o => o.Items).ThenInclude(i => i.Addons)
            .Where(o => o.Status == OrderStatus.InKitchen || o.Status == OrderStatus.Open)
            .OrderBy(o => o.CreatedAt)
            .ToListAsync(ct);

        var result = new List<KdsTicketDto>();
        foreach (var o in orders)
        {
            var items = o.Items
                .Where(i => i.KitchenStatus is OrderItemKitchenStatus.Sent or OrderItemKitchenStatus.Preparing)
                .Where(i => !stationId.HasValue || i.KitchenStationId == stationId.Value)
                .Select(i => new KdsTicketItemDto(
                    i.Id, i.ItemNameSnapshot, i.Quantity, i.KitchenStatus.ToString(), i.Note,
                    i.Addons.Select(a => a.AddonNameSnapshot).ToList()))
                .ToList();

            if (items.Count > 0)
            {
                result.Add(new KdsTicketDto(
                    o.Id, o.OrderNumber, o.OrderType.ToString(),
                    o.Table is null ? null : $"میز {o.Table.Number}",
                    o.CreatedAt, items));
            }
        }

        return result;
    }

    public async Task UpdateItemStatusAsync(long orderItemId, string kitchenStatus, CancellationToken ct = default)
    {
        if (!Enum.TryParse<OrderItemKitchenStatus>(kitchenStatus, true, out var status))
            throw new AriaDomainException("INVALID_STATUS", "وضعیت آشپزخانه نامعتبر است.", 400);

        var item = await db.OrderItems.Include(i => i.Order).ThenInclude(o => o.Items)
            .FirstOrDefaultAsync(i => i.Id == orderItemId, ct)
            ?? throw new AriaDomainException("ORDER_ITEM_NOT_FOUND", "آیتم یافت نشد.", 404);

        item.KitchenStatus = status;
        var allReady = item.Order.Items
            .Where(i => i.KitchenStatus != OrderItemKitchenStatus.Voided)
            .All(i => i.KitchenStatus is OrderItemKitchenStatus.Ready or OrderItemKitchenStatus.Served);
        if (allReady && item.Order.Status == OrderStatus.InKitchen)
            item.Order.Status = OrderStatus.Ready;

        item.Order.UpdatedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task BumpOrderAsync(long orderId, long? stationId = null, CancellationToken ct = default)
    {
        var order = await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new AriaDomainException("ORDER_NOT_FOUND", "سفارش یافت نشد.", 404);

        foreach (var item in order.Items.Where(i =>
            i.KitchenStatus is OrderItemKitchenStatus.Sent or OrderItemKitchenStatus.Preparing &&
            (!stationId.HasValue || i.KitchenStationId == stationId.Value)))
        {
            item.KitchenStatus = OrderItemKitchenStatus.Ready;
        }

        var allReady = order.Items
            .Where(i => i.KitchenStatus != OrderItemKitchenStatus.Voided)
            .All(i => i.KitchenStatus is OrderItemKitchenStatus.Ready or OrderItemKitchenStatus.Served);
        if (allReady && order.Status == OrderStatus.InKitchen)
            order.Status = OrderStatus.Ready;

        order.UpdatedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}
