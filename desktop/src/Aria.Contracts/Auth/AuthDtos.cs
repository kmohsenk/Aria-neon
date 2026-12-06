namespace Aria.Contracts.Auth;

public sealed record LoginRequest(string Username, string Password);
public sealed record PinLoginRequest(string Pin);
public sealed record RefreshTokenRequest(string RefreshToken);
public sealed record VerifyManagerPinRequest(string Pin, string RequiredPermission);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record UserProfileDto(
    long Id,
    string Username,
    string FullName,
    string? Phone,
    long RoleId,
    string RoleCode,
    string RoleNameFa,
    decimal MaxDiscountPercent,
    bool MustChangePassword,
    IReadOnlyList<string> Permissions);

public sealed record AuthResponse(
    string AccessToken,
    string RefreshToken,
    DateTimeOffset AccessTokenExpiresAt,
    UserProfileDto User);

public sealed record ManagerPinVerificationResponse(
    bool Approved,
    long? ApprovedByUserId,
    string? ApprovedByFullName);

public sealed record CreateUserRequest(
    string Username,
    string FullName,
    string? Phone,
    string Password,
    string? Pin,
    long RoleId);

public sealed record UpdateUserRequest(
    string FullName,
    string? Phone,
    long RoleId,
    bool IsActive,
    string? NewPassword = null,
    string? NewPin = null);

public sealed record UserSummaryDto(
    long Id,
    string Username,
    string FullName,
    string? Phone,
    long RoleId,
    string RoleCode,
    string RoleNameFa,
    bool IsActive,
    DateTimeOffset? LastLoginAt);

public sealed record RoleDto(
    long Id,
    string Code,
    string NameFa,
    bool IsSystem,
    decimal MaxDiscountPercent,
    IReadOnlyList<string> Permissions);

public sealed record UpsertRoleRequest(
    string Code,
    string NameFa,
    decimal MaxDiscountPercent,
    IReadOnlyList<string> Permissions);
