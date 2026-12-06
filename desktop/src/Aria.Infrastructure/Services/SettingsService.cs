using Aria.Application.Abstractions;
using Aria.Contracts.System;
using Aria.Domain.Entities;
using Aria.Domain.Primitives;
using Aria.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aria.Infrastructure.Services;

public sealed class SettingsService(
    AriaDbContext db,
    IBusinessClock clock,
    IAuditLogger auditLogger) : ISettingsService
{
    public async Task<IReadOnlyList<SettingItemDto>> GetAllAsync(string? group = null, CancellationToken ct = default)
    {
        var query = db.Settings.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(group))
            query = query.Where(s => s.Group == group);

        return await query
            .OrderBy(s => s.Group)
            .ThenBy(s => s.Key)
            .Select(s => new SettingItemDto(s.Key, s.ValueJson, s.Group))
            .ToListAsync(ct);
    }

    public async Task<string?> GetRawAsync(string key, CancellationToken ct = default) =>
        await db.Settings.AsNoTracking()
            .Where(s => s.Key == key)
            .Select(s => s.ValueJson)
            .FirstOrDefaultAsync(ct);

    public async Task UpdateAsync(UpdateSettingsRequest request, long actorUserId, CancellationToken ct = default)
    {
        var keys = request.Settings.Select(s => s.Key).ToList();
        var existing = await db.Settings.Where(s => keys.Contains(s.Key)).ToDictionaryAsync(s => s.Key, ct);
        var changes = new List<object>();

        foreach (var item in request.Settings)
        {
            if (existing.TryGetValue(item.Key, out var entity))
            {
                var before = entity.ValueJson;
                entity.ValueJson = item.ValueJson;
                entity.Group = item.Group;
                entity.UpdatedAt = clock.UtcNow;
                entity.UpdatedBy = actorUserId;
                changes.Add(new { item.Key, before, after = item.ValueJson });
            }
            else
            {
                db.Settings.Add(new Setting
                {
                    Key = item.Key,
                    ValueJson = item.ValueJson,
                    Group = item.Group,
                    UpdatedAt = clock.UtcNow,
                    UpdatedBy = actorUserId
                });
                changes.Add(new { item.Key, before = (string?)null, after = item.ValueJson });
            }
        }

        await db.SaveChangesAsync(ct);
        await auditLogger.LogAsync("SETTINGS_UPDATED", "Setting", null, after: changes, userId: actorUserId, ct: ct);
    }
}
