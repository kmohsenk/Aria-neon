using Aria.Application.Abstractions;
using Aria.Contracts.Pos;
using Aria.Domain.Entities;
using Aria.Domain.Exceptions;
using Aria.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aria.Infrastructure.Services;

public sealed class TableService(AriaDbContext db, IAuditLogger auditLogger) : ITableService
{
    public async Task<IReadOnlyList<DiningSectionDto>> GetSectionsAsync(CancellationToken ct = default) =>
        await db.DiningSections.AsNoTracking()
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
            .Select(s => new DiningSectionDto(s.Id, s.Name, s.SortOrder, s.IsActive))
            .ToListAsync(ct);

    public async Task<DiningSectionDto> UpsertSectionAsync(long? id, UpsertDiningSectionRequest req, long actorId, CancellationToken ct = default)
    {
        DiningSection entity;
        if (id.HasValue)
        {
            entity = await db.DiningSections.FirstOrDefaultAsync(x => x.Id == id.Value, ct)
                ?? throw new AriaDomainException("SECTION_NOT_FOUND", "بخش سالن یافت نشد.", 404);
        }
        else
        {
            entity = new DiningSection();
            db.DiningSections.Add(entity);
        }

        entity.Name = req.Name.Trim();
        entity.SortOrder = req.SortOrder;
        entity.IsActive = req.IsActive;
        await db.SaveChangesAsync(ct);
        return new DiningSectionDto(entity.Id, entity.Name, entity.SortOrder, entity.IsActive);
    }

    public async Task<IReadOnlyList<DiningTableDto>> GetTablesAsync(long? sectionId = null, CancellationToken ct = default)
    {
        var query = db.DiningTables.AsNoTracking().AsQueryable();
        if (sectionId.HasValue)
            query = query.Where(t => t.SectionId == sectionId.Value);

        return await query.OrderBy(t => t.SectionId).ThenBy(t => t.Number)
            .Select(t => new DiningTableDto(
                t.Id, t.SectionId, t.Number, t.Name, t.Capacity, t.Shape.ToString(),
                t.PosX, t.PosY, t.Width, t.Height, t.Status.ToString(), t.ActiveOrderId, t.BillRequested, t.IsActive))
            .ToListAsync(ct);
    }

    public async Task<DiningTableDto> UpsertTableAsync(long? id, UpsertDiningTableRequest req, long actorId, CancellationToken ct = default)
    {
        DiningTable entity;
        if (id.HasValue)
        {
            entity = await db.DiningTables.FirstOrDefaultAsync(x => x.Id == id.Value, ct)
                ?? throw new AriaDomainException("TABLE_NOT_FOUND", "میز یافت نشد.", 404);
        }
        else
        {
            entity = new DiningTable();
            db.DiningTables.Add(entity);
        }

        entity.SectionId = req.SectionId;
        entity.Number = req.Number.Trim();
        entity.Name = req.Name.Trim();
        entity.Capacity = Math.Max(1, req.Capacity);
        entity.Shape = Enum.TryParse<TableShape>(req.Shape, true, out var sh) ? sh : TableShape.Rect;
        entity.PosX = req.PosX;
        entity.PosY = req.PosY;
        entity.Width = req.Width;
        entity.Height = req.Height;
        entity.IsActive = req.IsActive;
        entity.RowVersion++;
        await db.SaveChangesAsync(ct);

        return new DiningTableDto(
            entity.Id, entity.SectionId, entity.Number, entity.Name, entity.Capacity, entity.Shape.ToString(),
            entity.PosX, entity.PosY, entity.Width, entity.Height, entity.Status.ToString(), entity.ActiveOrderId, entity.BillRequested, entity.IsActive);
    }

    public async Task SaveFloorMapAsync(SaveFloorMapRequest req, long actorId, CancellationToken ct = default)
    {
        var ids = req.Positions.Select(p => p.TableId).ToList();
        var tables = await db.DiningTables.Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        foreach (var p in req.Positions)
        {
            if (!tables.TryGetValue(p.TableId, out var t)) continue;
            t.PosX = p.PosX;
            t.PosY = p.PosY;
            t.Width = p.Width;
            t.Height = p.Height;
            if (Enum.TryParse<TableShape>(p.Shape, true, out var sh))
                t.Shape = sh;
            t.RowVersion++;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task ChangeStatusAsync(long tableId, string status, long actorId, CancellationToken ct = default)
    {
        var table = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == tableId, ct)
            ?? throw new AriaDomainException("TABLE_NOT_FOUND", "میز یافت نشد.", 404);

        if (!Enum.TryParse<TableStatus>(status, true, out var parsed))
            throw new AriaDomainException("INVALID_TABLE_STATUS", "وضعیت میز نامعتبر است.", 400);

        table.Status = parsed;
        if (parsed == TableStatus.Free)
        {
            table.ActiveOrderId = null;
            table.BillRequested = false;
        }
        table.RowVersion++;
        await db.SaveChangesAsync(ct);
    }

    public async Task TransferTableAsync(TransferTableRequest req, long actorId, CancellationToken ct = default)
    {
        if (req.FromTableId == req.ToTableId)
            throw new AriaDomainException("SAME_TABLE", "میز مبدا و مقصد یکسان است.", 400);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var from = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == req.FromTableId, ct)
            ?? throw new AriaDomainException("TABLE_NOT_FOUND", "میز مبدا یافت نشد.", 404);
        var to = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == req.ToTableId, ct)
            ?? throw new AriaDomainException("TABLE_NOT_FOUND", "میز مقصد یافت نشد.", 404);

        if (to.Status == TableStatus.Occupied)
            throw new AriaDomainException("TARGET_TABLE_OCCUPIED", "میز مقصد اشغال است؛ از عملیات ادغام میز استفاده کنید.", 409);

        var openOrders = await db.Orders
            .Where(o => o.TableId == from.Id && o.Status != OrderStatus.Settled && o.Status != OrderStatus.Cancelled)
            .ToListAsync(ct);

        if (openOrders.Count == 0)
            throw new AriaDomainException("NO_OPEN_ORDERS", "سفارش بازی روی میز مبدا وجود ندارد.", 400);

        foreach (var o in openOrders)
        {
            o.TableId = to.Id;
            o.RowVersion++;
        }

        to.Status = TableStatus.Occupied;
        to.ActiveOrderId = openOrders[0].Id;
        to.RowVersion++;

        from.Status = TableStatus.Free;
        from.ActiveOrderId = null;
        from.BillRequested = false;
        from.RowVersion++;

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await auditLogger.LogAsync("TABLE_TRANSFERRED", "DiningTable", from.Id.ToString(),
            new { fromTableId = from.Id }, new { toTableId = to.Id, movedOrders = openOrders.Count }, userId: actorId, ct: ct);
    }

    public async Task MergeTablesAsync(MergeTablesRequest req, long actorId, CancellationToken ct = default)
    {
        if (req.SourceTableId == req.TargetTableId)
            throw new AriaDomainException("SAME_TABLE", "میز مبدا و مقصد یکسان است.", 400);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var source = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == req.SourceTableId, ct)
            ?? throw new AriaDomainException("TABLE_NOT_FOUND", "میز مبدا یافت نشد.", 404);
        var target = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == req.TargetTableId, ct)
            ?? throw new AriaDomainException("TABLE_NOT_FOUND", "میز مقصد یافت نشد.", 404);

        var sourceOrders = await db.Orders
            .Where(o => o.TableId == source.Id && o.Status != OrderStatus.Settled && o.Status != OrderStatus.Cancelled)
            .ToListAsync(ct);

        if (sourceOrders.Count == 0)
            throw new AriaDomainException("NO_OPEN_ORDERS", "سفارش بازی روی میز مبدا وجود ندارد.", 400);

        foreach (var o in sourceOrders)
        {
            o.TableId = target.Id;
            o.RowVersion++;
        }

        target.Status = TableStatus.Occupied;
        target.ActiveOrderId ??= sourceOrders[0].Id;
        target.RowVersion++;

        source.Status = TableStatus.Free;
        source.ActiveOrderId = null;
        source.BillRequested = false;
        source.RowVersion++;

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await auditLogger.LogAsync("TABLES_MERGED", "DiningTable", target.Id.ToString(),
            new { sourceTableId = source.Id }, new { targetTableId = target.Id, mergedOrders = sourceOrders.Count }, userId: actorId, ct: ct);
    }
}
