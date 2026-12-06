namespace Aria.Licensing;

public static class LicenseFeature
{
    public const string Core = "Core";
    public const string Inventory = "Inventory";
    public const string Purchasing = "Purchasing";
    public const string Hr = "HR";
    public const string WaiterApp = "WaiterApp";
    public const string Kds = "KDS";
    public const string Loyalty = "Loyalty";
    public const string Sms = "Sms";
    public const string CloudSync = "CloudSync";

    public static readonly IReadOnlyList<string> All =
    [
        Core, Inventory, Purchasing, Hr, WaiterApp, Kds, Loyalty, Sms, CloudSync
    ];
}

public sealed record LicensePayload(
    string LicenseId,
    string CustomerName,
    string Edition,
    IReadOnlyList<string> HwHashes,
    IReadOnlyList<string> Modules,
    DateTimeOffset IssuedAt,
    DateTimeOffset? ExpiresAt,
    int MaxWaiterDevices,
    int SignatureVersion = 1);

public enum LicenseValidationState
{
    Unlicensed = 0,
    Valid = 1,
    ExpiringSoon = 2,
    GracePeriodReadOnly = 3,
    Expired = 4,
    InvalidSignature = 5,
    HardwareMismatch = 6,
    InvalidFormat = 7,
    ClockTampered = 8
}

public sealed record LicenseVerificationResult(
    LicenseValidationState State,
    LicensePayload? Payload,
    string MessageFa,
    int? DaysRemaining = null)
{
    public bool AllowsWriteOperations => State is LicenseValidationState.Valid or LicenseValidationState.ExpiringSoon;
    public bool AllowsReadOperations => AllowsWriteOperations || State == LicenseValidationState.GracePeriodReadOnly;
}
