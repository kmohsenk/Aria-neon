using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Aria.Application.Abstractions;
using Aria.Contracts.Auth;
using Aria.Domain.Entities;
using Aria.Domain.Exceptions;
using Aria.Domain.Primitives;
using Aria.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Tokens;

namespace Aria.Infrastructure.Services;

public sealed class JwtOptions
{
    public string SigningKey { get; set; } = "AriaLocalServerSuperSecretKey_ChangeInProduction_AtLeast32Bytes!!";
    public string Issuer { get; set; } = "Aria.Server";
    public string Audience { get; set; } = "Aria.Clients";
    public int AccessTokenHours { get; set; } = 8;
    public int RefreshTokenDays { get; set; } = 30;
}

public sealed class AuthService(
    AriaDbContext db,
    IPasswordHasher passwordHasher,
    IBusinessClock clock,
    IAuditLogger auditLogger,
    IMemoryCache cache,
    JwtOptions jwtOptions) : IAuthService
{
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    public async Task<AuthResponse> LoginAsync(LoginRequest request, string? ip, CancellationToken ct = default)
    {
        var username = request.Username.Trim().ToLowerInvariant();
        var user = await db.Users
            .Include(u => u.Role)
            .ThenInclude(r => r.Permissions)
            .FirstOrDefaultAsync(u => u.Username.ToLower() == username, ct);

        if (user is null || !user.IsActive)
        {
            await auditLogger.LogAsync("LOGIN_FAILED", "User", username, ipAddress: ip, reason: "کاربر یافت نشد یا غیرفعال است", ct: ct);
            throw new AriaDomainException("INVALID_CREDENTIALS", "نام کاربری یا رمز عبور نادرست است.", 401);
        }

        EnsureNotLockedOut(user);

        if (!passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            await RecordFailedAttemptAsync(user, ip, ct);
            throw new AriaDomainException("INVALID_CREDENTIALS", "نام کاربری یا رمز عبور نادرست است.", 401);
        }

        return await CompleteLoginAsync(user, "LOGIN_SUCCESS", ip, ct);
    }

    public async Task<AuthResponse> PinLoginAsync(PinLoginRequest request, string? ip, CancellationToken ct = default)
    {
        var pin = PersianNumberNormalizer.ToLatinDigits(request.Pin).Trim();
        if (pin.Length is < 4 or > 6)
            throw new AriaDomainException("INVALID_PIN", "پین باید بین ۴ تا ۶ رقم باشد.", 400);

        var candidates = await db.Users
            .Include(u => u.Role)
            .ThenInclude(r => r.Permissions)
            .Where(u => u.IsActive && u.PinHash != null)
            .ToListAsync(ct);

        var matched = candidates.FirstOrDefault(u => passwordHasher.Verify(pin, u.PinHash!));
        if (matched is null)
        {
            await auditLogger.LogAsync("PIN_LOGIN_FAILED", "User", null, ipAddress: ip, reason: "پین نامعتبر", ct: ct);
            throw new AriaDomainException("INVALID_PIN", "پین وارد شده نادرست است.", 401);
        }

        EnsureNotLockedOut(matched);
        return await CompleteLoginAsync(matched, "PIN_LOGIN_SUCCESS", ip, ct);
    }

    public async Task<AuthResponse> RefreshAsync(RefreshTokenRequest request, CancellationToken ct = default)
    {
        var hash = HashToken(request.RefreshToken);
        var existing = await db.RefreshTokens
            .Include(t => t.User)
            .ThenInclude(u => u.Role)
            .ThenInclude(r => r.Permissions)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (existing is null || existing.RevokedAt is not null || existing.ExpiresAt <= clock.UtcNow || !existing.User.IsActive)
            throw new AriaDomainException("INVALID_REFRESH_TOKEN", "نشست کاری منقضی شده است؛ لطفاً دوباره وارد شوید.", 401);

        existing.RevokedAt = clock.UtcNow;
        var (refreshRaw, refreshEntity) = CreateRefreshToken(existing.UserId);
        db.RefreshTokens.Add(refreshEntity);
        await db.SaveChangesAsync(ct);

        var (accessToken, accessExp) = CreateAccessToken(existing.User);
        return new AuthResponse(accessToken, refreshRaw, accessExp, MapProfile(existing.User));
    }

    public async Task LogoutAsync(string refreshToken, long? userId, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            var hash = HashToken(refreshToken);
            var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
            if (token is not null && token.RevokedAt is null)
            {
                token.RevokedAt = clock.UtcNow;
                await db.SaveChangesAsync(ct);
            }
        }

        await auditLogger.LogAsync("LOGOUT", "User", userId?.ToString(), userId: userId, ct: ct);
    }

    public async Task<ManagerPinVerificationResponse> VerifyManagerPinAsync(
        VerifyManagerPinRequest request,
        CancellationToken ct = default)
    {
        var pin = PersianNumberNormalizer.ToLatinDigits(request.Pin).Trim();
        if (pin.Length is < 4 or > 6)
            return new ManagerPinVerificationResponse(false, null, null);

        var candidates = await db.Users
            .Include(u => u.Role)
            .ThenInclude(r => r.Permissions)
            .Where(u => u.IsActive && u.PinHash != null)
            .ToListAsync(ct);

        foreach (var user in candidates)
        {
            if (!passwordHasher.Verify(pin, user.PinHash!))
                continue;

            var hasPerm = user.Role.Permissions.Any(p => p.PermissionKey == request.RequiredPermission);
            if (hasPerm)
                return new ManagerPinVerificationResponse(true, user.Id, user.FullName);
        }

        return new ManagerPinVerificationResponse(false, null, null);
    }

    public async Task ChangePasswordAsync(long userId, ChangePasswordRequest request, CancellationToken ct = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new AriaDomainException("USER_NOT_FOUND", "کاربر یافت نشد.", 404);

        if (!passwordHasher.Verify(request.CurrentPassword, user.PasswordHash))
            throw new AriaDomainException("INVALID_PASSWORD", "رمز عبور فعلی نادرست است.", 400);

        if (request.NewPassword.Length < 6)
            throw new AriaDomainException("WEAK_PASSWORD", "رمز عبور جدید باید حداقل ۶ کاراکتر باشد.", 400);

        user.PasswordHash = passwordHasher.Hash(request.NewPassword);
        user.MustChangePassword = false;
        user.UpdatedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);

        await auditLogger.LogAsync("PASSWORD_CHANGED", "User", user.Id.ToString(), userId: user.Id, ct: ct);
    }

    public async Task<UserProfileDto> GetProfileAsync(long userId, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking()
            .Include(u => u.Role)
            .ThenInclude(r => r.Permissions)
            .FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new AriaDomainException("USER_NOT_FOUND", "کاربر یافت نشد.", 404);

        return MapProfile(user);
    }

    public async Task<IReadOnlySet<string>> GetPermissionsForRoleAsync(long roleId, CancellationToken ct = default)
    {
        var key = $"aria:role:perms:{roleId}";
        if (cache.TryGetValue(key, out HashSet<string>? cached) && cached is not null)
            return cached;

        var perms = (await db.RolePermissions
            .AsNoTracking()
            .Where(rp => rp.RoleId == roleId)
            .Select(rp => rp.PermissionKey)
            .ToListAsync(ct)).ToHashSet();

        cache.Set(key, perms, TimeSpan.FromMinutes(10));
        return perms;
    }

    private void EnsureNotLockedOut(User user)
    {
        if (user.LockoutEndUtc.HasValue && user.LockoutEndUtc.Value > clock.UtcNow)
        {
            var mins = Math.Ceiling((user.LockoutEndUtc.Value - clock.UtcNow).TotalMinutes);
            throw new AriaDomainException(
                "ACCOUNT_LOCKED",
                $"حساب کاربری به دلیل تلاش‌های ناموفق متعدد تا {mins} دقیقه دیگر قفل شده است.",
                423);
        }
    }

    private async Task RecordFailedAttemptAsync(User user, string? ip, CancellationToken ct)
    {
        user.FailedLoginAttempts++;
        if (user.FailedLoginAttempts >= MaxFailedAttempts)
        {
            user.LockoutEndUtc = clock.UtcNow.Add(LockoutDuration);
            user.FailedLoginAttempts = 0;
        }
        await db.SaveChangesAsync(ct);
        await auditLogger.LogAsync("LOGIN_FAILED", "User", user.Id.ToString(), userId: user.Id, ipAddress: ip, reason: "رمز عبور نادرست", ct: ct);
    }

    private async Task<AuthResponse> CompleteLoginAsync(User user, string auditAction, string? ip, CancellationToken ct)
    {
        user.FailedLoginAttempts = 0;
        user.LockoutEndUtc = null;
        user.LastLoginAt = clock.UtcNow;

        var (refreshRaw, refreshEntity) = CreateRefreshToken(user.Id);
        db.RefreshTokens.Add(refreshEntity);
        await db.SaveChangesAsync(ct);

        await auditLogger.LogAsync(auditAction, "User", user.Id.ToString(), userId: user.Id, ipAddress: ip, ct: ct);

        var (accessToken, accessExp) = CreateAccessToken(user);
        return new AuthResponse(accessToken, refreshRaw, accessExp, MapProfile(user));
    }

    private (string Token, DateTimeOffset ExpiresAt) CreateAccessToken(User user)
    {
        var expiresAt = clock.UtcNow.AddHours(jwtOptions.AccessTokenHours);
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.Username),
            new("full_name", user.FullName),
            new("role_id", user.RoleId.ToString()),
            new(ClaimTypes.Role, user.Role.Code)
        };

        var token = new JwtSecurityToken(
            issuer: jwtOptions.Issuer,
            audience: jwtOptions.Audience,
            claims: claims,
            notBefore: clock.UtcNow.UtcDateTime,
            expires: expiresAt.UtcDateTime,
            signingCredentials: creds);

        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }

    private (string Raw, RefreshToken Entity) CreateRefreshToken(long userId)
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var entity = new RefreshToken
        {
            UserId = userId,
            TokenHash = HashToken(raw),
            ExpiresAt = clock.UtcNow.AddDays(jwtOptions.RefreshTokenDays),
            CreatedAt = clock.UtcNow
        };
        return (raw, entity);
    }

    private static string HashToken(string raw) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();

    private static UserProfileDto MapProfile(User u) =>
        new(
            u.Id,
            u.Username,
            u.FullName,
            u.Phone,
            u.RoleId,
            u.Role.Code,
            u.Role.NameFa,
            u.Role.MaxDiscountPercent,
            u.MustChangePassword,
            u.Role.Permissions.Select(p => p.PermissionKey).OrderBy(x => x).ToList());
}
