using System.Text.Json;
using Aria.Application.Abstractions;
using Aria.Domain.Entities;
using Aria.Infrastructure.Persistence;

namespace Aria.Infrastructure.Services;

public sealed class AuditLogger(AriaDbContext db) : IAuditLogger
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task LogAsync(
        string action,
        string entityType,
        string? entityId = null,
        object? before = null,
        object? after = null,
        long? userId = null,
        long? approvedByUserId = null,
        string? reason = null,
        string? ipAddress = null,
        CancellationToken ct = default)
    {
        db.AuditLogs.Add(new AuditLog
        {
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before, JsonOptions),
            AfterJson = after is null ? null : JsonSerializer.Serialize(after, JsonOptions),
            UserId = userId,
            ApprovedByUserId = approvedByUserId,
            Reason = reason,
            IpAddress = ipAddress,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }
}
