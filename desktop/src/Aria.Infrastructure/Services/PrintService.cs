using System.Text.Json;
using Aria.Application.Abstractions;
using Aria.Contracts.Hardware;
using Aria.Domain.Entities;
using Aria.Domain.Exceptions;
using Aria.Domain.Primitives;
using Aria.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aria.Infrastructure.Services;

public sealed class PrintService(
    AriaDbContext db,
    IBusinessClock clock,
    IAuditLogger auditLogger) : IPrintService
{
    public async Task<IReadOnlyList<PrinterDto>> GetPrintersAsync(CancellationToken ct = default) =>
        await db.Printers.AsNoTracking()
            .OrderBy(p => p.Id)
            .Select(p => new PrinterDto(
                p.Id, p.Name, p.Role.ToString(), p.ConnectionType.ToString(),
                p.IpAddress, p.Port, p.WindowsPrinterName, p.PaperWidthMm, p.IsDefault, p.IsActive))
            .ToListAsync(ct);

    public async Task<PrinterDto> UpsertPrinterAsync(long? id, UpsertPrinterRequest req, long actorId, CancellationToken ct = default)
    {
        Printer entity;
        if (id.HasValue)
        {
            entity = await db.Printers.FirstOrDefaultAsync(p => p.Id == id.Value, ct)
                ?? throw new AriaDomainException("PRINTER_NOT_FOUND", "پرینتر یافت نشد.", 404);
        }
        else
        {
            entity = new Printer();
            db.Printers.Add(entity);
        }

        entity.Name = req.Name.Trim();
        entity.Role = Enum.TryParse<PrinterRole>(req.Role, true, out var r) ? r : PrinterRole.CustomerReceipt;
        entity.ConnectionType = Enum.TryParse<PrinterConnectionType>(req.ConnectionType, true, out var c) ? c : PrinterConnectionType.NetworkTcp;
        entity.IpAddress = req.IpAddress;
        entity.Port = req.Port > 0 ? req.Port : 9100;
        entity.WindowsPrinterName = req.WindowsPrinterName;
        entity.PaperWidthMm = req.PaperWidthMm == 58 ? 58 : 80;
        entity.IsDefault = req.IsDefault;
        entity.IsActive = req.IsActive;

        await db.SaveChangesAsync(ct);
        return new PrinterDto(
            entity.Id, entity.Name, entity.Role.ToString(), entity.ConnectionType.ToString(),
            entity.IpAddress, entity.Port, entity.WindowsPrinterName, entity.PaperWidthMm, entity.IsDefault, entity.IsActive);
    }

    public async Task<IReadOnlyList<PrintJobDto>> GetPrintJobsAsync(int limit = 50, CancellationToken ct = default) =>
        await db.PrintJobs.AsNoTracking()
            .OrderByDescending(j => j.CreatedAt)
            .Take(Math.Clamp(limit, 1, 200))
            .Select(j => new PrintJobDto(j.Id, j.PrinterId, j.JobType.ToString(), j.Status.ToString(), j.RetryCount, j.LastError, j.CreatedAt, j.SentAt))
            .ToListAsync(ct);

    public async Task<PrintJobDto> EnqueueCustomerInvoiceAsync(long orderId, bool openDrawer, long actorId, CancellationToken ct = default)
    {
        var order = await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new AriaDomainException("ORDER_NOT_FOUND", "سفارش یافت نشد.", 404);

        var isReprint = order.PrintCount > 0;
        order.PrintCount++;

        var printer = await db.Printers.AsNoTracking()
            .Where(p => p.IsActive && p.Role == PrinterRole.CustomerReceipt)
            .OrderByDescending(p => p.IsDefault)
            .FirstOrDefaultAsync(ct);

        var lines = new List<string>();
        if (isReprint)
            lines.Add("*** المثنی / چاپ مجدد ***");
        lines.Add($"فاکتور فروش #{PersianNumberNormalizer.ToPersianDigits(order.InvoiceNumber ?? order.OrderNumber.ToString())}");
        lines.Add($"تاریخ: {JalaliDateConverter.FormatJalaliDateTime(order.SettledAt ?? order.CreatedAt)}");
        lines.Add("--------------------------------");
        foreach (var item in order.Items.Where(i => i.KitchenStatus != OrderItemKitchenStatus.Voided))
        {
            lines.Add($"{item.ItemNameSnapshot} × {PersianNumberNormalizer.ToPersianDigits(item.Quantity.ToString("0.##"))} — {PersianNumberNormalizer.FormatMoney(item.LineTotal)}");
        }
        lines.Add("--------------------------------");
        if (order.OrderDiscountAmount > 0)
            lines.Add($"تخفیف: {PersianNumberNormalizer.FormatMoney(order.OrderDiscountAmount)}");
        if (order.TaxAmount > 0)
            lines.Add($"مالیات ارزش افزوده: {PersianNumberNormalizer.FormatMoney(order.TaxAmount)}");
        lines.Add($"جمع کل: {PersianNumberNormalizer.FormatMoney(order.TotalAmount)}");

        var job = new PrintJob
        {
            PrinterId = printer?.Id,
            JobType = PrintJobType.CustomerInvoice,
            PayloadJson = JsonSerializer.Serialize(new { orderId, isReprint, lines }),
            Status = PrintJobStatus.Pending,
            OpenCashDrawer = openDrawer,
            CreatedAt = clock.UtcNow
        };
        db.PrintJobs.Add(job);
        await db.SaveChangesAsync(ct);

        if (isReprint)
        {
            await auditLogger.LogAsync("INVOICE_REPRINTED", "Order", order.Id.ToString(),
                after: new { order.PrintCount }, userId: actorId, ct: ct);
        }

        return new PrintJobDto(job.Id, job.PrinterId, job.JobType.ToString(), job.Status.ToString(), job.RetryCount, job.LastError, job.CreatedAt, job.SentAt);
    }

    public async Task<PrintJobDto> EnqueueSplitInvoiceAsync(long orderId, long splitGroupId, long actorId, CancellationToken ct = default)
    {
        var order = await db.Orders
            .Include(o => o.SplitGroups).ThenInclude(g => g.Assignments)
            .FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new AriaDomainException("ORDER_NOT_FOUND", "سفارش یافت نشد.", 404);

        var group = order.SplitGroups.FirstOrDefault(g => g.Id == splitGroupId)
            ?? throw new AriaDomainException("SPLIT_GROUP_NOT_FOUND", "گروه دونگی یافت نشد.", 404);

        var printer = await db.Printers.AsNoTracking()
            .Where(p => p.IsActive && p.Role == PrinterRole.CustomerReceipt)
            .OrderByDescending(p => p.IsDefault)
            .FirstOrDefaultAsync(ct);

        var lines = new List<string>
        {
            $"فاکتور دونگی — {group.Label} ({PersianNumberNormalizer.ToPersianDigits((group.GroupIndex + 1).ToString())} از {PersianNumberNormalizer.ToPersianDigits(order.SplitGroups.Count.ToString())})",
            $"سفارش #{PersianNumberNormalizer.ToPersianDigits(order.OrderNumber.ToString())}",
            "--------------------------------"
        };
        foreach (var a in group.Assignments)
        {
            lines.Add($"{a.DisplayName} — {PersianNumberNormalizer.FormatMoney(a.Amount)}");
        }
        lines.Add("--------------------------------");
        if (group.DiscountShare > 0) lines.Add($"سهم تخفیف: {PersianNumberNormalizer.FormatMoney(group.DiscountShare)}");
        if (group.TaxShare > 0) lines.Add($"سهم مالیات: {PersianNumberNormalizer.FormatMoney(group.TaxShare)}");
        lines.Add($"قابل پرداخت: {PersianNumberNormalizer.FormatMoney(group.FinalTotal)}");

        var job = new PrintJob
        {
            PrinterId = printer?.Id,
            JobType = PrintJobType.SplitInvoice,
            PayloadJson = JsonSerializer.Serialize(new { orderId, splitGroupId, lines }),
            Status = PrintJobStatus.Pending,
            CreatedAt = clock.UtcNow
        };
        db.PrintJobs.Add(job);
        await db.SaveChangesAsync(ct);

        return new PrintJobDto(job.Id, job.PrinterId, job.JobType.ToString(), job.Status.ToString(), job.RetryCount, job.LastError, job.CreatedAt, job.SentAt);
    }

    public async Task<PrintJobDto> EnqueueTestPrintAsync(long printerId, long actorId, CancellationToken ct = default)
    {
        var printer = await db.Printers.AsNoTracking().FirstOrDefaultAsync(p => p.Id == printerId, ct)
            ?? throw new AriaDomainException("PRINTER_NOT_FOUND", "پرینتر یافت نشد.", 404);

        var lines = new List<string>
        {
            "تست چاپ نرم‌افزار مدیریت رستوران آریا",
            $"پرینتر: {printer.Name}",
            $"زمان: {JalaliDateConverter.FormatJalaliDateTime(clock.UtcNow)}"
        };

        var job = new PrintJob
        {
            PrinterId = printer.Id,
            JobType = PrintJobType.CustomerInvoice,
            PayloadJson = JsonSerializer.Serialize(new { test = true, lines }),
            Status = PrintJobStatus.Pending,
            CreatedAt = clock.UtcNow
        };
        db.PrintJobs.Add(job);
        await db.SaveChangesAsync(ct);

        return new PrintJobDto(job.Id, job.PrinterId, job.JobType.ToString(), job.Status.ToString(), job.RetryCount, job.LastError, job.CreatedAt, job.SentAt);
    }

    public async Task RetryPrintJobAsync(long jobId, CancellationToken ct = default)
    {
        var job = await db.PrintJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct)
            ?? throw new AriaDomainException("PRINT_JOB_NOT_FOUND", "رکورد چاپ یافت نشد.", 404);
        job.Status = PrintJobStatus.Pending;
        job.LastError = null;
        await db.SaveChangesAsync(ct);
    }
}
