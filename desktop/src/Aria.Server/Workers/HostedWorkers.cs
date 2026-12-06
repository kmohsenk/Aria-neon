using System.Text.Json;
using Aria.Application.Abstractions;
using Aria.Domain.Entities;
using Aria.Infrastructure.Persistence;
using Aria.Infrastructure.Printing;
using Aria.Licensing;
using Aria.Server.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Aria.Server.Workers;

public sealed class PrintQueueWorker(
    IServiceScopeFactory scopeFactory,
    IHubContext<PosHub> hub,
    ILogger<PrintQueueWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AriaDbContext>();
                var pending = await db.PrintJobs
                    .Include(j => j.Printer)
                    .Where(j => j.Status == PrintJobStatus.Pending && j.RetryCount < 5)
                    .OrderBy(j => j.CreatedAt)
                    .Take(10)
                    .ToListAsync(stoppingToken);

                foreach (var job in pending)
                {
                    try
                    {
                        if (job.Printer is null || string.IsNullOrWhiteSpace(job.Printer.IpAddress))
                        {
                            job.Status = PrintJobStatus.Sent;
                            job.SentAt = DateTimeOffset.UtcNow;
                            continue;
                        }

                        var lines = ExtractLines(job.PayloadJson);
                        var bytes = EscPosRasterEncoder.RenderLinesToEscPos(lines, job.Printer.PaperWidthMm, job.OpenCashDrawer);
                        await EscPosRasterEncoder.SendRawTcpAsync(job.Printer.IpAddress, job.Printer.Port, bytes, stoppingToken);

                        job.Status = PrintJobStatus.Sent;
                        job.SentAt = DateTimeOffset.UtcNow;
                        job.LastError = null;
                    }
                    catch (Exception ex)
                    {
                        job.RetryCount++;
                        job.LastError = ex.Message;
                        if (job.RetryCount >= 5)
                        {
                            job.Status = PrintJobStatus.Failed;
                            await hub.Clients.Group("cashiers").SendAsync(
                                "PrintJobFailed",
                                new { printJobId = job.Id, printerName = job.Printer?.Name ?? "نامشخص", error = ex.Message },
                                stoppingToken);
                        }
                    }
                }

                if (pending.Count > 0)
                    await db.SaveChangesAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "PrintQueueWorker iteration failed");
            }

            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }

    private static List<string> ExtractLines(string payloadJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            if (doc.RootElement.TryGetProperty("lines", out var arr) && arr.ValueKind == JsonValueKind.Array)
                return arr.EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToList();
        }
        catch { }
        return ["فیش نرم‌افزار آریا"];
    }
}

public sealed class SmsDispatchWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<SmsDispatchWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var guard = scope.ServiceProvider.GetRequiredService<ILicenseGuard>();
                if (await guard.IsModuleEnabledAsync(LicenseFeature.Sms, stoppingToken))
                {
                    var db = scope.ServiceProvider.GetRequiredService<AriaDbContext>();
                    var sender = scope.ServiceProvider.GetRequiredService<ISmsSender>();
                    var queued = await db.SmsDeliveries
                        .Where(s => s.Status == SmsStatus.Pending)
                        .OrderBy(s => s.CreatedAt)
                        .Take(10)
                        .ToListAsync(stoppingToken);

                    foreach (var sms in queued)
                    {
                        var (ok, providerId, err) = await sender.SendAsync(sms.RecipientPhone, sms.MessageText, stoppingToken);
                        sms.Status = ok ? SmsStatus.Sent : SmsStatus.Failed;
                        sms.ProviderMessageId = providerId;
                        sms.ErrorMessage = err;
                        if (ok) sms.SentAt = DateTimeOffset.UtcNow;
                    }

                    if (queued.Count > 0)
                        await db.SaveChangesAsync(stoppingToken);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "SmsDispatchWorker iteration failed");
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }
}

public sealed class CloudSyncWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<CloudSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var guard = scope.ServiceProvider.GetRequiredService<ILicenseGuard>();
                if (await guard.IsModuleEnabledAsync(LicenseFeature.CloudSync, stoppingToken))
                {
                    var sync = scope.ServiceProvider.GetRequiredService<ICloudSyncService>();
                    await sync.SyncNowAsync(stoppingToken);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogDebug(ex, "CloudSyncWorker offline or sync skipped");
            }

            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }
}

public sealed class ScheduledBackupWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<ScheduledBackupWorker> logger) : BackgroundService
{
    private DateOnly _lastBackupDate;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var tehran = Aria.Domain.Primitives.JalaliDateConverter.ToTehranTime(DateTimeOffset.UtcNow);
                var today = DateOnly.FromDateTime(tehran.DateTime);
                if (tehran.Hour == 4 && tehran.Minute >= 30 && _lastBackupDate != today)
                {
                    using var scope = scopeFactory.CreateScope();
                    var backup = scope.ServiceProvider.GetRequiredService<IBackupService>();
                    await backup.CreateBackupAsync(0, stoppingToken);
                    _lastBackupDate = today;
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "ScheduledBackupWorker error");
            }

            await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken);
        }
    }
}
