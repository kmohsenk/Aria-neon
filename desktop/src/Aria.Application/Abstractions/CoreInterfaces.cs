using Aria.Contracts.Auth;
using Aria.Contracts.Common;
using Aria.Contracts.System;
using Aria.Licensing;

namespace Aria.Application.Abstractions;

public interface IPasswordHasher
{
    string Hash(string plainText);
    bool Verify(string plainText, string hash);
}

public interface ISecretProtector
{
    string Protect(string plainText);
    string Unprotect(string protectedText);
}

public interface IAuditLogger
{
    Task LogAsync(
        string action,
        string entityType,
        string? entityId = null,
        object? before = null,
        object? after = null,
        long? userId = null,
        long? approvedByUserId = null,
        string? reason = null,
        string? ipAddress = null,
        CancellationToken ct = default);
}

public interface ILicenseGuard
{
    Task<LicenseVerificationResult> GetStatusAsync(CancellationToken ct = default);
    Task<bool> IsModuleEnabledAsync(string moduleKey, CancellationToken ct = default);
    Task<LicenseVerificationResult> ActivateOfflineAsync(string signedBlob, long? actorUserId, CancellationToken ct = default);
    Task<LicenseVerificationResult> ActivateOnlineAsync(string licenseKey, string? cloudBaseUrl, long? actorUserId, CancellationToken ct = default);
    LicenseRequestCodeDto GetRequestCode();
}

public interface IAuthService
{
    Task<AuthResponse> LoginAsync(LoginRequest request, string? ip, CancellationToken ct = default);
    Task<AuthResponse> PinLoginAsync(PinLoginRequest request, string? ip, CancellationToken ct = default);
    Task<AuthResponse> RefreshAsync(RefreshTokenRequest request, CancellationToken ct = default);
    Task LogoutAsync(string refreshToken, long? userId, CancellationToken ct = default);
    Task<ManagerPinVerificationResponse> VerifyManagerPinAsync(VerifyManagerPinRequest request, CancellationToken ct = default);
    Task ChangePasswordAsync(long userId, ChangePasswordRequest request, CancellationToken ct = default);
    Task<UserProfileDto> GetProfileAsync(long userId, CancellationToken ct = default);
    Task<IReadOnlySet<string>> GetPermissionsForRoleAsync(long roleId, CancellationToken ct = default);
}

public interface IUserRoleService
{
    Task<IReadOnlyList<UserSummaryDto>> GetUsersAsync(CancellationToken ct = default);
    Task<UserSummaryDto> CreateUserAsync(CreateUserRequest request, long actorUserId, CancellationToken ct = default);
    Task<UserSummaryDto> UpdateUserAsync(long userId, UpdateUserRequest request, long actorUserId, CancellationToken ct = default);
    Task<IReadOnlyList<RoleDto>> GetRolesAsync(CancellationToken ct = default);
    Task<RoleDto> CreateRoleAsync(UpsertRoleRequest request, long actorUserId, CancellationToken ct = default);
    Task<RoleDto> UpdateRoleAsync(long roleId, UpsertRoleRequest request, long actorUserId, CancellationToken ct = default);
    Task<PagedResult<AuditLogDto>> GetAuditLogsAsync(string? action, string? entityType, int page, int pageSize, CancellationToken ct = default);
}

public interface ISettingsService
{
    Task<IReadOnlyList<SettingItemDto>> GetAllAsync(string? group = null, CancellationToken ct = default);
    Task<string?> GetRawAsync(string key, CancellationToken ct = default);
    Task UpdateAsync(UpdateSettingsRequest request, long actorUserId, CancellationToken ct = default);
}
