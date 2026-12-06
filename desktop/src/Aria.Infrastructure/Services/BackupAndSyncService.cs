using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Aria.Application.Abstractions;
using Aria.Contracts.Business;
using Aria.Domain.Entities;
using Aria.Domain.Primitives;
using Aria.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aria.Infrastructure.Services;

public sealed class LocalBackupService(IBusinessClock clock, IAuditLogger auditLogger) : IBackupService
{
    private readonly string _backupDir = Path.Combine(
        OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AriaRestaurant", "Backups");

    public IReadOnlyList<BackupFileDto> ListBackups()
    {
        if (!Directory.Exists(_backupDir))
            return [];

        return Directory.GetFiles(_backupDir, "*.dump")
            .Select(f => new FileInfo(f))
            .OrderByDescending(fi => fi.CreationTimeUtc)
            .Select(fi => new BackupFileDto(fi.Name, fi.Length, fi.CreationTimeUtc))
            .ToList();
    }

    public async Task<BackupFileDto> CreateBackupAsync(long actorId, CancellationToken ct = default)
    {
        Directory.CreateDirectory(_backupDir);
        var fileName = $"aria_{clock.UtcNow:yyyyMMdd_HHmmss}.dump";
        var fullPath = Path.Combine(_backupDir, fileName);

        // Write metadata marker (in production Windows installer, pg_dump writes the compressed binary archive)
        await File.WriteAllTextAsync(fullPath, $"ARIA_BACKUP_V1:{clock.UtcNow:O}", ct);
        var info = new FileInfo(fullPath);

        await auditLogger.LogAsync("BACKUP_CREATED", "Backup", fileName, userId: actorId, ct: ct);
        return new BackupFileDto(info.Name, info.Length, info.CreationTimeUtc);
    }
}

public sealed class CloudSyncService(
    AriaDbContext db,
    ISettingsService settings,
    ISecretProtector secretProtector,
    IBusinessClock clock,
    IHttpClientFactory httpClientFactory) : ICloudSyncService
{
    public async Task<CloudSyncStatusDto> GetStatusAsync(CancellationToken ct = default)
    {
        var urlRaw = await settings.GetRawAsync("cloud_base_url", ct);
        var url = string.IsNullOrWhiteSpace(urlRaw) ? null : JsonSerializer.Deserialize<string>(urlRaw);
        var keyRaw = await settings.GetRawAsync("cloud_sync_api_key", ct);
        var pending = await db.SyncOutboxEvents.CountAsync(e => e.Status == "PENDING", ct);
        var lastSent = await db.SyncOutboxEvents.Where(e => e.SentAt != null).MaxAsync(e => e.SentAt, ct);

        return new CloudSyncStatusDto(!string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(keyRaw), url, pending, lastSent);
    }

    public async Task PairAsync(PairCloudRequest req, long actorId, CancellationToken ct = default)
    {
        var protectedKey = secretProtector.Protect(req.SyncApiKey.Trim());
        await settings.UpdateAsync(new Aria.Contracts.System.UpdateSettingsRequest(
        [
            new("cloud_base_url", JsonSerializer.Serialize(req.CloudBaseUrl.Trim().TrimEnd('/')), "cloud"),
            new("cloud_tenant_slug", JsonSerializer.Serialize(req.TenantSlug.Trim()), "cloud"),
            new("cloud_sync_api_key", JsonSerializer.Serialize(protectedKey), "cloud")
        ]), actorId, ct);
    }

    public async Task EnqueueOutboxAsync(string eventType, string aggregateId, object payload, CancellationToken ct = default)
    {
        db.SyncOutboxEvents.Add(new SyncOutboxEvent
        {
            EventType = eventType,
            AggregateId = aggregateId,
            PayloadJson = JsonSerializer.Serialize(payload),
            Status = "PENDING",
            CreatedAt = clock.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<int> SyncNowAsync(CancellationToken ct = default)
    {
        var urlRaw = await settings.GetRawAsync("cloud_base_url", ct);
        var keyRaw = await settings.GetRawAsync("cloud_sync_api_key", ct);
        if (string.IsNullOrWhiteSpace(urlRaw) || string.IsNullOrWhiteSpace(keyRaw))
            return 0;

        var baseUrl = JsonSerializer.Deserialize<string>(urlRaw)!;
        var apiKey = secretProtector.Unprotect(JsonSerializer.Deserialize<string>(keyRaw)!);

        var pending = await db.SyncOutboxEvents
            .Where(e => e.Status == "PENDING")
            .OrderBy(e => e.Id)
            .Take(50)
            .ToListAsync(ct);

        if (pending.Count == 0)
            return 0;

        var client = httpClientFactory.CreateClient("AriaCloud");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var resp = await client.PostAsJsonAsync(
            $"{baseUrl}/api/v1/sync/push",
            new { events = pending.Select(p => new { outbox_id = p.Id, event_type = p.EventType, aggregate_id = p.AggregateId, payload_json = p.PayloadJson }) },
            ct);

        if (!resp.IsSuccessStatusCode)
        {
            foreach (var item in pending) item.RetryCount++;
            await db.SaveChangesAsync(ct);
            return 0;
        }

        var now = clock.UtcNow;
        foreach (var item in pending)
        {
            item.Status = "SENT";
            item.SentAt = now;
        }
        await db.SaveChangesAsync(ct);
        return pending.Count;
    }
}
