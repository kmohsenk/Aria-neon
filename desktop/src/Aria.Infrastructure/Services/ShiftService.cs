using Aria.Application.Abstractions;
using Aria.Contracts.Pos;
using Aria.Domain.Entities;
using Aria.Domain.Exceptions;
using Aria.Domain.Primitives;
using Aria.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aria.Infrastructure.Services;

public sealed class ShiftService(
    AriaDbContext db,
    IBusinessClock clock,
    IAuditLogger auditLogger) : IShiftService
{
    public async Task<CashShiftDto?> GetCurrentShiftAsync(CancellationToken ct = default)
    {
        var shift = await db.CashShifts.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Status == ShiftStatus.Open, ct);
        return shift is null ? null : await BuildShiftDtoAsync(shift, ct);
    }

    public async Task<CashShiftDto> OpenShiftAsync(OpenShiftRequest req, long actorId, CancellationToken ct = default)
    {
        if (await db.CashShifts.AnyAsync(s => s.Status == ShiftStatus.Open, ct))
            throw new AriaDomainException("SHIFT_ALREADY_OPEN", "یک شیفت صندوق هم‌اکنون باز است. ابتدا شیفت فعلی را ببندید.", 409);

        var shift = new CashShift
        {
            OpenedBy = actorId,
            BusinessDate = clock.GetCurrentBusinessDate(),
            OpenedAt = clock.UtcNow,
            OpeningCash = Math.Max(0, req.OpeningCash),
            ExpectedCash = Math.Max(0, req.OpeningCash),
            Status = ShiftStatus.Open,
            Note = req.Note
        };
        db.CashShifts.Add(shift);
        await db.SaveChangesAsync(ct);

        await auditLogger.LogAsync("SHIFT_OPENED", "CashShift", shift.Id.ToString(),
            after: new { shift.OpeningCash, shift.BusinessDate }, userId: actorId, ct: ct);

        return await BuildShiftDtoAsync(shift, ct);
    }

    public async Task<CashShiftDto> RecordCashMovementAsync(ShiftCashMovementRequest req, long actorId, CancellationToken ct = default)
    {
        if (req.Amount <= 0)
            throw new AriaDomainException("INVALID_AMOUNT", "مبلغ باید بزرگ‌تر از صفر باشد.", 400);

        var shift = await db.CashShifts.FirstOrDefaultAsync(s => s.Status == ShiftStatus.Open, ct)
            ?? throw new AriaDomainException("NO_OPEN_SHIFT", "شیفت باز یافت نشد.", 400);

        if (req.IsCashIn)
            shift.CashInTotal += req.Amount;
        else
            shift.CashOutTotal += req.Amount;

        await db.SaveChangesAsync(ct);
        await auditLogger.LogAsync(
            req.IsCashIn ? "SHIFT_CASH_IN" : "SHIFT_CASH_OUT",
            "CashShift", shift.Id.ToString(),
            after: new { req.Amount, req.Reason }, userId: actorId, reason: req.Reason, ct: ct);

        return await BuildShiftDtoAsync(shift, ct);
    }

    public async Task<CashShiftDto> CloseShiftAsync(CloseShiftRequest req, long actorId, CancellationToken ct = default)
    {
        var shift = await db.CashShifts.FirstOrDefaultAsync(s => s.Status == ShiftStatus.Open, ct)
            ?? throw new AriaDomainException("NO_OPEN_SHIFT", "شیفت باز یافت نشد.", 400);

        var (cashSales, posSales) = await GetShiftPaymentTotalsAsync(shift.Id, ct);

        shift.ExpectedCash = shift.OpeningCash + cashSales + shift.CashInTotal - shift.CashOutTotal;
        shift.ActualCash = req.ActualCash;
        shift.CashVariance = req.ActualCash - shift.ExpectedCash;

        shift.ExpectedPosTotal = posSales;
        shift.ActualPosTotal = req.ActualPosTotal;
        shift.PosVariance = req.ActualPosTotal - shift.ExpectedPosTotal;

        shift.ClosedBy = actorId;
        shift.ClosedAt = clock.UtcNow;
        shift.Status = ShiftStatus.Closed;
        if (!string.IsNullOrWhiteSpace(req.Note))
            shift.Note = req.Note;

        await db.SaveChangesAsync(ct);
        await auditLogger.LogAsync("SHIFT_CLOSED", "CashShift", shift.Id.ToString(),
            after: new
            {
                shift.ExpectedCash, shift.ActualCash, shift.CashVariance,
                shift.ExpectedPosTotal, shift.ActualPosTotal, shift.PosVariance
            }, userId: actorId, ct: ct);

        return Map(shift);
    }

    public async Task<CashShiftDto> GetShiftReportAsync(long shiftId, CancellationToken ct = default)
    {
        var shift = await db.CashShifts.AsNoTracking().FirstOrDefaultAsync(s => s.Id == shiftId, ct)
            ?? throw new AriaDomainException("SHIFT_NOT_FOUND", "شیفت یافت نشد.", 404);
        return shift.Status == ShiftStatus.Open ? await BuildShiftDtoAsync(shift, ct) : Map(shift);
    }

    private async Task<CashShiftDto> BuildShiftDtoAsync(CashShift shift, CancellationToken ct)
    {
        var (cashSales, posSales) = await GetShiftPaymentTotalsAsync(shift.Id, ct);
        var expectedCash = shift.OpeningCash + cashSales + shift.CashInTotal - shift.CashOutTotal;
        return new CashShiftDto(
            shift.Id, shift.OpenedBy, shift.ClosedBy, shift.BusinessDate, shift.OpenedAt, shift.ClosedAt,
            shift.OpeningCash, shift.CashInTotal, shift.CashOutTotal,
            expectedCash, shift.ActualCash, shift.CashVariance,
            posSales, shift.ActualPosTotal, shift.PosVariance,
            shift.Status.ToString(), shift.Note);
    }

    private async Task<(long CashSales, long PosSales)> GetShiftPaymentTotalsAsync(long shiftId, CancellationToken ct)
    {
        var payments = await db.Payments.AsNoTracking()
            .Where(p => p.ShiftId == shiftId && p.Status == PaymentStatus.Completed)
            .GroupBy(p => p.Method)
            .Select(g => new { Method = g.Key, Total = g.Sum(x => x.Amount) })
            .ToListAsync(ct);

        var cash = payments.FirstOrDefault(x => x.Method == PaymentMethod.Cash)?.Total ?? 0L;
        var pos = payments.FirstOrDefault(x => x.Method == PaymentMethod.PosCard)?.Total ?? 0L;
        return (cash, pos);
    }

    private static CashShiftDto Map(CashShift s) =>
        new(s.Id, s.OpenedBy, s.ClosedBy, s.BusinessDate, s.OpenedAt, s.ClosedAt,
            s.OpeningCash, s.CashInTotal, s.CashOutTotal,
            s.ExpectedCash, s.ActualCash, s.CashVariance,
            s.ExpectedPosTotal, s.ActualPosTotal, s.PosVariance,
            s.Status.ToString(), s.Note);
}
