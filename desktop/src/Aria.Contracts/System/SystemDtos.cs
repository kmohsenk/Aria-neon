namespace Aria.Contracts.System;

public sealed record LicenseStatusDto(
    string State,
    bool AllowsWrite,
    bool AllowsRead,
    string MessageFa,
    string? CustomerName,
    string? Edition,
    DateTimeOffset? ExpiresAt,
    int? DaysRemaining,
    int MaxWaiterDevices,
    IReadOnlyList<string> EnabledModules,
    string HardwareFingerprint,
    bool ClockTamperDetected);

public sealed record LicenseRequestCodeDto(
    string HardwareFingerprint,
    string OfflineRequestCode);

public sealed record ActivateOfflineLicenseRequest(string SignedBlob);
public sealed record ActivateOnlineLicenseRequest(string LicenseKey, string? CloudBaseUrl = null);

public sealed record SystemCapabilitiesDto(
    LicenseStatusDto License,
    bool OnboardingCompleted,
    string CurrencyDisplay,
    decimal GlobalTaxRate,
    string TaxMode,
    int BusinessDayCutoffHour,
    IReadOnlyList<string> UserPermissions);

public sealed record SettingItemDto(string Key, string ValueJson, string Group);
public sealed record UpdateSettingsRequest(IReadOnlyList<SettingItemDto> Settings);

public sealed record AuditLogDto(
    long Id,
    long? UserId,
    long? ApprovedByUserId,
    string Action,
    string EntityType,
    string? EntityId,
    string? BeforeJson,
    string? AfterJson,
    string? Reason,
    DateTimeOffset CreatedAt);
