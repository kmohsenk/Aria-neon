namespace Aria.Contracts.Hardware;

public sealed record PrinterDto(
    long Id, string Name, string Role, string ConnectionType,
    string? IpAddress, int Port, string? WindowsPrinterName, int PaperWidthMm, bool IsDefault, bool IsActive);

public sealed record UpsertPrinterRequest(
    string Name, string Role = "CustomerReceipt", string ConnectionType = "NetworkTcp",
    string? IpAddress = null, int Port = 9100, string? WindowsPrinterName = null,
    int PaperWidthMm = 80, bool IsDefault = false, bool IsActive = true);

public sealed record PrintJobDto(
    long Id, long? PrinterId, string JobType, string Status, int RetryCount, string? LastError, DateTimeOffset CreatedAt, DateTimeOffset? SentAt);

public sealed record PosTerminalDto(
    long Id, string Name, string Provider, string ConnectionType, string Endpoint,
    string? TerminalId, long? BankAccountId, bool IsDefault, bool IsActive);

public sealed record UpsertPosTerminalRequest(
    string Name, string Provider = "MOCK", string ConnectionType = "TCP", string Endpoint = "127.0.0.1:8080",
    string? TerminalId = null, long? BankAccountId = null, bool IsDefault = false, bool IsActive = true);

public sealed record SendPosTerminalPaymentRequest(long TerminalId, long AmountRial, string InvoiceNumber, string? Description = null);
public sealed record PosTerminalPaymentResponse(bool Success, string? ReferenceNumber, string? TraceNumber, string? CardMask, string? ErrorMessage);

public sealed record CreatePairingCodeRequest(string DeviceType, string DeviceName, long? KitchenStationId = null);
public sealed record PairingCodeResponse(string Code, string PairUrl, DateTimeOffset ExpiresAt);
public sealed record PairDeviceRequest(string Code);
public sealed record PairDeviceResponse(long DeviceId, string DeviceToken, string DeviceType, string DeviceName, long? KitchenStationId);
public sealed record PairedDeviceDto(long Id, string Name, string DeviceType, long? KitchenStationId, bool IsActive, DateTimeOffset? LastSeenAt, DateTimeOffset CreatedAt);

public sealed record KdsTicketItemDto(long OrderItemId, string ItemName, decimal Quantity, string KitchenStatus, string? Note, IReadOnlyList<string> Addons);
public sealed record KdsTicketDto(long OrderId, int OrderNumber, string OrderType, string? TableName, DateTimeOffset CreatedAt, IReadOnlyList<KdsTicketItemDto> Items);
public sealed record UpdateKdsItemStatusRequest(string KitchenStatus);
