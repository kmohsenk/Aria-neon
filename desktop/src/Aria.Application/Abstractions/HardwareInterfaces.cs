using Aria.Contracts.Hardware;

namespace Aria.Application.Abstractions;

public interface IPosTerminalAdapter
{
    string ProviderCode { get; }
    Task<PosTerminalPaymentResponse> SendAmountAsync(PosTerminalDto terminal, SendPosTerminalPaymentRequest request, CancellationToken ct = default);
    Task<bool> PingAsync(PosTerminalDto terminal, CancellationToken ct = default);
}

public interface IPrintService
{
    Task<IReadOnlyList<PrinterDto>> GetPrintersAsync(CancellationToken ct = default);
    Task<PrinterDto> UpsertPrinterAsync(long? id, UpsertPrinterRequest req, long actorId, CancellationToken ct = default);
    Task<IReadOnlyList<PrintJobDto>> GetPrintJobsAsync(int limit = 50, CancellationToken ct = default);
    Task<PrintJobDto> EnqueueCustomerInvoiceAsync(long orderId, bool openDrawer, long actorId, CancellationToken ct = default);
    Task<PrintJobDto> EnqueueSplitInvoiceAsync(long orderId, long splitGroupId, long actorId, CancellationToken ct = default);
    Task<PrintJobDto> EnqueueTestPrintAsync(long printerId, long actorId, CancellationToken ct = default);
    Task RetryPrintJobAsync(long jobId, CancellationToken ct = default);
}

public interface IPosTerminalService
{
    Task<IReadOnlyList<PosTerminalDto>> GetTerminalsAsync(CancellationToken ct = default);
    Task<PosTerminalDto> UpsertTerminalAsync(long? id, UpsertPosTerminalRequest req, long actorId, CancellationToken ct = default);
    Task<PosTerminalPaymentResponse> SendPaymentAsync(SendPosTerminalPaymentRequest req, CancellationToken ct = default);
}

public interface IDevicePairingService
{
    Task<PairingCodeResponse> CreatePairingCodeAsync(CreatePairingCodeRequest req, string serverBaseUrl, long actorId, CancellationToken ct = default);
    Task<PairDeviceResponse> PairAsync(PairDeviceRequest req, CancellationToken ct = default);
    Task<IReadOnlyList<PairedDeviceDto>> GetDevicesAsync(CancellationToken ct = default);
    Task RevokeDeviceAsync(long deviceId, long actorId, CancellationToken ct = default);
}

public interface IKdsService
{
    Task<IReadOnlyList<KdsTicketDto>> GetActiveTicketsAsync(long? stationId = null, CancellationToken ct = default);
    Task UpdateItemStatusAsync(long orderItemId, string kitchenStatus, CancellationToken ct = default);
    Task BumpOrderAsync(long orderId, long? stationId = null, CancellationToken ct = default);
}
