using Aria.Application.Abstractions;
using Aria.Contracts.Hardware;
using Aria.Domain.Entities;
using Aria.Domain.Exceptions;
using Aria.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aria.Infrastructure.Services;

public sealed class MockPosTerminalAdapter : IPosTerminalAdapter
{
    public string ProviderCode => "MOCK";

    public Task<PosTerminalPaymentResponse> SendAmountAsync(
        PosTerminalDto terminal,
        SendPosTerminalPaymentRequest request,
        CancellationToken ct = default)
    {
        var rrn = $"MOCK{Random.Shared.Next(100000, 999999)}";
        var trace = Random.Shared.Next(10000, 99999).ToString();
        return Task.FromResult(new PosTerminalPaymentResponse(
            true, rrn, trace, "6037-99**-****-1234", null));
    }

    public Task<bool> PingAsync(PosTerminalDto terminal, CancellationToken ct = default) =>
        Task.FromResult(true);
}

public sealed class PosTerminalService(
    AriaDbContext db,
    IEnumerable<IPosTerminalAdapter> adapters) : IPosTerminalService
{
    public async Task<IReadOnlyList<PosTerminalDto>> GetTerminalsAsync(CancellationToken ct = default) =>
        await db.PosTerminals.AsNoTracking()
            .OrderBy(t => t.Id)
            .Select(t => new PosTerminalDto(
                t.Id, t.Name, t.Provider, t.ConnectionType, t.Endpoint,
                t.TerminalId, t.BankAccountId, t.IsDefault, t.IsActive))
            .ToListAsync(ct);

    public async Task<PosTerminalDto> UpsertTerminalAsync(long? id, UpsertPosTerminalRequest req, long actorId, CancellationToken ct = default)
    {
        PosTerminal entity;
        if (id.HasValue)
        {
            entity = await db.PosTerminals.FirstOrDefaultAsync(t => t.Id == id.Value, ct)
                ?? throw new AriaDomainException("TERMINAL_NOT_FOUND", "دستگاه کارتخوان یافت نشد.", 404);
        }
        else
        {
            entity = new PosTerminal();
            db.PosTerminals.Add(entity);
        }

        entity.Name = req.Name.Trim();
        entity.Provider = req.Provider.Trim().ToUpperInvariant();
        entity.ConnectionType = req.ConnectionType.Trim().ToUpperInvariant();
        entity.Endpoint = req.Endpoint.Trim();
        entity.TerminalId = req.TerminalId;
        entity.BankAccountId = req.BankAccountId;
        entity.IsDefault = req.IsDefault;
        entity.IsActive = req.IsActive;
        await db.SaveChangesAsync(ct);

        return new PosTerminalDto(
            entity.Id, entity.Name, entity.Provider, entity.ConnectionType, entity.Endpoint,
            entity.TerminalId, entity.BankAccountId, entity.IsDefault, entity.IsActive);
    }

    public async Task<PosTerminalPaymentResponse> SendPaymentAsync(SendPosTerminalPaymentRequest req, CancellationToken ct = default)
    {
        var terminal = await db.PosTerminals.AsNoTracking()
            .Where(t => t.Id == req.TerminalId && t.IsActive)
            .Select(t => new PosTerminalDto(
                t.Id, t.Name, t.Provider, t.ConnectionType, t.Endpoint,
                t.TerminalId, t.BankAccountId, t.IsDefault, t.IsActive))
            .FirstOrDefaultAsync(ct)
            ?? throw new AriaDomainException("TERMINAL_NOT_FOUND", "دستگاه کارتخوان فعال یافت نشد.", 404);

        var adapter = adapters.FirstOrDefault(a => string.Equals(a.ProviderCode, terminal.Provider, StringComparison.OrdinalIgnoreCase))
            ?? throw new AriaDomainException(
                "TERMINAL_ADAPTER_MISSING",
                $"آداپتور کارتخوان برای ارائه‌دهنده «{terminal.Provider}» نصب نشده است.",
                501);

        return await adapter.SendAmountAsync(terminal, req, ct);
    }
}
