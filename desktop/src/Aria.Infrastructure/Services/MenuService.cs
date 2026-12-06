using Aria.Application.Abstractions;
using Aria.Contracts.Pos;
using Aria.Domain.Entities;
using Aria.Domain.Exceptions;
using Aria.Domain.Primitives;
using Aria.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aria.Infrastructure.Services;

public sealed class MenuService(AriaDbContext db, IBusinessClock clock, IAuditLogger auditLogger) : IMenuService
{
    public async Task<IReadOnlyList<KitchenStationDto>> GetStationsAsync(CancellationToken ct = default) =>
        await db.KitchenStations.AsNoTracking()
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
            .Select(s => new KitchenStationDto(s.Id, s.Name, s.PrinterId, s.SortOrder, s.IsActive))
            .ToListAsync(ct);

    public async Task<KitchenStationDto> UpsertStationAsync(long? id, UpsertKitchenStationRequest req, long actorId, CancellationToken ct = default)
    {
        KitchenStation entity;
        if (id.HasValue)
        {
            entity = await db.KitchenStations.FirstOrDefaultAsync(x => x.Id == id.Value, ct)
                ?? throw new AriaDomainException("STATION_NOT_FOUND", "ایستگاه آشپزخانه یافت نشد.", 404);
        }
        else
        {
            entity = new KitchenStation();
            db.KitchenStations.Add(entity);
        }

        entity.Name = req.Name.Trim();
        entity.PrinterId = req.PrinterId;
        entity.SortOrder = req.SortOrder;
        entity.IsActive = req.IsActive;
        await db.SaveChangesAsync(ct);

        return new KitchenStationDto(entity.Id, entity.Name, entity.PrinterId, entity.SortOrder, entity.IsActive);
    }

    public async Task<IReadOnlyList<MenuCategoryDto>> GetCategoriesAsync(bool activeOnlyAtCurrentTime = false, CancellationToken ct = default)
    {
        var list = await db.MenuCategories.AsNoTracking()
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .ToListAsync(ct);

        if (activeOnlyAtCurrentTime)
        {
            var now = clock.TehranNow;
            list = list.Where(c => c.IsActive && IsWithinSchedule(now, c.AvailableFromTime, c.AvailableToTime, c.AvailableDaysMask)).ToList();
        }

        return list.Select(c => new MenuCategoryDto(
            c.Id, c.ParentId, c.Name, c.Description, c.ImagePath, c.SortOrder,
            c.AvailableFromTime, c.AvailableToTime, c.AvailableDaysMask, c.IsActive, c.ShowOnline)).ToList();
    }

    public async Task<MenuCategoryDto> UpsertCategoryAsync(long? id, UpsertMenuCategoryRequest req, long actorId, CancellationToken ct = default)
    {
        MenuCategory entity;
        if (id.HasValue)
        {
            entity = await db.MenuCategories.FirstOrDefaultAsync(x => x.Id == id.Value, ct)
                ?? throw new AriaDomainException("CATEGORY_NOT_FOUND", "دسته‌بندی یافت نشد.", 404);
        }
        else
        {
            entity = new MenuCategory();
            db.MenuCategories.Add(entity);
        }

        entity.ParentId = req.ParentId;
        entity.Name = req.Name.Trim();
        entity.Description = req.Description;
        entity.ImagePath = req.ImagePath;
        entity.SortOrder = req.SortOrder;
        entity.AvailableFromTime = req.AvailableFromTime;
        entity.AvailableToTime = req.AvailableToTime;
        entity.AvailableDaysMask = req.AvailableDaysMask;
        entity.IsActive = req.IsActive;
        entity.ShowOnline = req.ShowOnline;
        entity.UpdatedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);

        return new MenuCategoryDto(
            entity.Id, entity.ParentId, entity.Name, entity.Description, entity.ImagePath, entity.SortOrder,
            entity.AvailableFromTime, entity.AvailableToTime, entity.AvailableDaysMask, entity.IsActive, entity.ShowOnline);
    }

    public async Task<IReadOnlyList<AddonGroupDto>> GetAddonGroupsAsync(CancellationToken ct = default)
    {
        var groups = await db.AddonGroups.AsNoTracking()
            .Include(g => g.Addons)
            .OrderBy(g => g.SortOrder).ThenBy(g => g.Id)
            .ToListAsync(ct);

        return groups.Select(MapAddonGroup).ToList();
    }

    public async Task<AddonGroupDto> UpsertAddonGroupAsync(long? id, UpsertAddonGroupRequest req, long actorId, CancellationToken ct = default)
    {
        AddonGroup entity;
        if (id.HasValue)
        {
            entity = await db.AddonGroups.Include(g => g.Addons).FirstOrDefaultAsync(x => x.Id == id.Value, ct)
                ?? throw new AriaDomainException("ADDON_GROUP_NOT_FOUND", "گروه افزودنی یافت نشد.", 404);
            db.Addons.RemoveRange(entity.Addons);
            entity.Addons.Clear();
        }
        else
        {
            entity = new AddonGroup();
            db.AddonGroups.Add(entity);
        }

        entity.Name = req.Name.Trim();
        entity.IsRequired = req.IsRequired;
        entity.MinSelect = req.MinSelect;
        entity.MaxSelect = Math.Max(1, req.MaxSelect);
        entity.SortOrder = req.SortOrder;
        entity.IsActive = req.IsActive;

        foreach (var a in req.Addons)
        {
            entity.Addons.Add(new Addon
            {
                Name = a.Name.Trim(),
                PriceDelta = a.PriceDelta,
                IsAvailable = a.IsAvailable,
                SortOrder = a.SortOrder
            });
        }

        await db.SaveChangesAsync(ct);
        return MapAddonGroup(entity);
    }

    public async Task<IReadOnlyList<MenuItemDto>> GetMenuItemsAsync(
        long? categoryId = null,
        bool activeOnlyAtCurrentTime = false,
        CancellationToken ct = default)
    {
        var query = db.MenuItems.AsNoTracking()
            .Where(m => m.DeletedAt == null)
            .Include(m => m.Category)
            .Include(m => m.AddonGroups)
            .Include(m => m.ComboComponents)
            .ThenInclude(c => c.ComponentMenuItem)
            .AsQueryable();

        if (categoryId.HasValue)
            query = query.Where(m => m.CategoryId == categoryId.Value);

        var items = await query.OrderBy(m => m.SortOrder).ThenBy(m => m.Id).ToListAsync(ct);

        if (activeOnlyAtCurrentTime)
        {
            var now = clock.TehranNow;
            items = items.Where(m =>
                m.IsActive &&
                m.Category.IsActive &&
                IsWithinSchedule(now, m.Category.AvailableFromTime, m.Category.AvailableToTime, m.Category.AvailableDaysMask) &&
                IsWithinSchedule(now, m.AvailableFromTime, m.AvailableToTime, m.AvailableDaysMask)).ToList();
        }

        return items.Select(MapMenuItem).ToList();
    }

    public async Task<MenuItemDto> UpsertMenuItemAsync(long? id, UpsertMenuItemRequest req, long actorId, CancellationToken ct = default)
    {
        MenuItem entity;
        long? oldPrice = null;

        if (id.HasValue)
        {
            entity = await db.MenuItems
                .Include(m => m.AddonGroups)
                .Include(m => m.ComboComponents)
                .FirstOrDefaultAsync(m => m.Id == id.Value && m.DeletedAt == null, ct)
                ?? throw new AriaDomainException("MENU_ITEM_NOT_FOUND", "آیتم منو یافت نشد.", 404);
            oldPrice = entity.BasePrice;
        }
        else
        {
            entity = new MenuItem();
            db.MenuItems.Add(entity);
        }

        entity.CategoryId = req.CategoryId;
        entity.KitchenStationId = req.KitchenStationId;
        entity.Code = string.IsNullOrWhiteSpace(req.Code) ? null : req.Code.Trim();
        entity.Name = req.Name.Trim();
        entity.Description = req.Description;
        entity.BasePrice = req.BasePrice;
        entity.UnitType = Enum.TryParse<MenuUnitType>(req.UnitType, true, out var ut) ? ut : MenuUnitType.Piece;
        entity.IsCombo = req.IsCombo;
        entity.IsTaxable = req.IsTaxable;
        entity.TaxRateOverride = req.TaxRateOverride;
        entity.MoadianCommodityId = req.MoadianCommodityId;
        entity.PrepTimeMinutes = req.PrepTimeMinutes;
        entity.ImagePath = req.ImagePath;
        entity.AvailableFromTime = req.AvailableFromTime;
        entity.AvailableToTime = req.AvailableToTime;
        entity.AvailableDaysMask = req.AvailableDaysMask;
        entity.IsAvailable = req.IsAvailable;
        entity.IsActive = req.IsActive;
        entity.ShowOnline = req.ShowOnline;
        entity.OnlinePrice = req.OnlinePrice;
        entity.SortOrder = req.SortOrder;
        entity.UpdatedAt = clock.UtcNow;

        if (req.AddonGroupIds is not null)
        {
            db.MenuItemAddonGroups.RemoveRange(entity.AddonGroups);
            entity.AddonGroups.Clear();
            var idx = 0;
            foreach (var agId in req.AddonGroupIds.Distinct())
            {
                entity.AddonGroups.Add(new MenuItemAddonGroup { AddonGroupId = agId, SortOrder = idx++ });
            }
        }

        if (req.ComboComponents is not null)
        {
            db.MenuItemCombos.RemoveRange(entity.ComboComponents);
            entity.ComboComponents.Clear();
            if (entity.IsCombo)
            {
                foreach (var comp in req.ComboComponents)
                {
                    entity.ComboComponents.Add(new MenuItemCombo
                    {
                        ComponentMenuItemId = comp.ComponentMenuItemId,
                        Quantity = comp.Quantity
                    });
                }
            }
        }

        await db.SaveChangesAsync(ct);

        if (oldPrice.HasValue && oldPrice.Value != entity.BasePrice)
        {
            await auditLogger.LogAsync(
                "MENU_PRICE_CHANGED", "MenuItem", entity.Id.ToString(),
                new { basePrice = oldPrice.Value }, new { basePrice = entity.BasePrice },
                userId: actorId, ct: ct);
        }

        var reloaded = await db.MenuItems.AsNoTracking()
            .Include(m => m.AddonGroups)
            .Include(m => m.ComboComponents)
            .ThenInclude(c => c.ComponentMenuItem)
            .SingleAsync(m => m.Id == entity.Id, ct);

        return MapMenuItem(reloaded);
    }

    public async Task ToggleAvailabilityAsync(long itemId, bool isAvailable, long actorId, CancellationToken ct = default)
    {
        var item = await db.MenuItems.FirstOrDefaultAsync(m => m.Id == itemId && m.DeletedAt == null, ct)
            ?? throw new AriaDomainException("MENU_ITEM_NOT_FOUND", "آیتم منو یافت نشد.", 404);
        item.IsAvailable = isAvailable;
        item.UpdatedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public static bool IsWithinSchedule(DateTimeOffset tehranNow, TimeOnly? from, TimeOnly? to, short daysMask)
    {
        // Map DayOfWeek to Iranian week bitmask: Sat=0, Sun=1, Mon=2, Tue=3, Wed=4, Thu=5, Fri=6
        var bit = tehranNow.DayOfWeek switch
        {
            DayOfWeek.Saturday => 0,
            DayOfWeek.Sunday => 1,
            DayOfWeek.Monday => 2,
            DayOfWeek.Tuesday => 3,
            DayOfWeek.Wednesday => 4,
            DayOfWeek.Thursday => 5,
            DayOfWeek.Friday => 6,
            _ => 0
        };

        if ((daysMask & (1 << bit)) == 0)
            return false;

        if (!from.HasValue || !to.HasValue)
            return true;

        var time = TimeOnly.FromDateTime(tehranNow.DateTime);
        return from.Value <= to.Value
            ? time >= from.Value && time <= to.Value
            : time >= from.Value || time <= to.Value; // overnight window
    }

    private static AddonGroupDto MapAddonGroup(AddonGroup g) =>
        new(g.Id, g.Name, g.IsRequired, g.MinSelect, g.MaxSelect, g.SortOrder, g.IsActive,
            g.Addons.OrderBy(a => a.SortOrder).Select(a => new AddonDto(a.Id, a.GroupId, a.Name, a.PriceDelta, a.IsAvailable, a.SortOrder)).ToList());

    private static MenuItemDto MapMenuItem(MenuItem m) =>
        new(m.Id, m.CategoryId, m.KitchenStationId, m.Code, m.Name, m.Description,
            m.BasePrice, m.UnitType.ToString(), m.IsCombo, m.IsTaxable, m.TaxRateOverride,
            m.MoadianCommodityId, m.PrepTimeMinutes, m.ImagePath,
            m.AvailableFromTime, m.AvailableToTime, m.AvailableDaysMask,
            m.IsAvailable, m.IsActive, m.ShowOnline, m.OnlinePrice, m.SortOrder,
            m.AddonGroups.OrderBy(a => a.SortOrder).Select(a => a.AddonGroupId).ToList(),
            m.ComboComponents.Select(c => new ComboComponentDto(c.ComponentMenuItemId, c.ComponentMenuItem?.Name ?? "", c.Quantity)).ToList());
}
