namespace Aria.Domain.Entities;

public enum PrinterRole { CustomerReceipt = 1, Kitchen = 2 }
public enum PrinterConnectionType { NetworkTcp = 1, WindowsSpooler = 2 }
public enum PrintJobType { CustomerInvoice = 1, SplitInvoice = 2, KitchenNew = 3, KitchenChange = 4, KitchenVoid = 5, ShiftReport = 6 }
public enum PrintJobStatus { Pending = 1, Sent = 2, Failed = 3 }

public sealed class Printer
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public PrinterRole Role { get; set; } = PrinterRole.CustomerReceipt;
    public PrinterConnectionType ConnectionType { get; set; } = PrinterConnectionType.NetworkTcp;
    public string? IpAddress { get; set; }
    public int Port { get; set; } = 9100;
    public string? WindowsPrinterName { get; set; }
    public int PaperWidthMm { get; set; } = 80; // 58 or 80
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class PrintJob
{
    public long Id { get; set; }
    public long? PrinterId { get; set; }
    public Printer? Printer { get; set; }
    public PrintJobType JobType { get; set; }
    public string PayloadJson { get; set; } = "{}";
    public PrintJobStatus Status { get; set; } = PrintJobStatus.Pending;
    public int RetryCount { get; set; }
    public string? LastError { get; set; }
    public bool OpenCashDrawer { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SentAt { get; set; }
}

public sealed class PosTerminal
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Provider { get; set; } = "MOCK"; // SEP, BEHPARDAKHT, PASARGAD, SADAD, MOCK
    public string ConnectionType { get; set; } = "TCP"; // TCP, SERIAL, LOCAL_BRIDGE
    public string Endpoint { get; set; } = "127.0.0.1:8080";
    public string? TerminalId { get; set; }
    public long? BankAccountId { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class DevicePairingCode
{
    public long Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public PairedDeviceType DeviceType { get; set; }
    public string DeviceName { get; set; } = string.Empty;
    public long? KitchenStationId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
}
