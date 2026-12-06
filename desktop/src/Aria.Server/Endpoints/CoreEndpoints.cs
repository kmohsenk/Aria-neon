using System.Security.Claims;
using System.Text.Json;
using Aria.Application.Abstractions;
using Aria.Contracts.Auth;
using Aria.Contracts.Security;
using Aria.Contracts.System;
using Aria.Licensing;
using Aria.Server.Security;

namespace Aria.Server.Endpoints;

public static class CoreEndpoints
{
    public static void MapPhase1Endpoints(this WebApplication app)
    {
        // Health
        app.MapGet("/api/system/health", () => Results.Ok(new { status = "ok", service = "Aria.Server", utc = DateTimeOffset.UtcNow }))
            .AllowAnonymous();

        // Auth
        var auth = app.MapGroup("/api/auth");
        auth.MapPost("/login", async (LoginRequest req, HttpContext ctx, IAuthService svc, CancellationToken ct) =>
            Results.Ok(await svc.LoginAsync(req, ctx.Connection.RemoteIpAddress?.ToString(), ct))).AllowAnonymous();

        auth.MapPost("/pin-login", async (PinLoginRequest req, HttpContext ctx, IAuthService svc, CancellationToken ct) =>
            Results.Ok(await svc.PinLoginAsync(req, ctx.Connection.RemoteIpAddress?.ToString(), ct))).AllowAnonymous();

        auth.MapPost("/refresh", async (RefreshTokenRequest req, IAuthService svc, CancellationToken ct) =>
            Results.Ok(await svc.RefreshAsync(req, ct))).AllowAnonymous();

        auth.MapPost("/logout", async (RefreshTokenRequest req, ClaimsPrincipal user, IAuthService svc, CancellationToken ct) =>
        {
            await svc.LogoutAsync(req.RefreshToken, user.GetUserId(), ct);
            return Results.NoContent();
        }).RequireAuthorization();

        auth.MapPost("/verify-manager-pin", async (VerifyManagerPinRequest req, IAuthService svc, CancellationToken ct) =>
            Results.Ok(await svc.VerifyManagerPinAsync(req, ct))).RequireAuthorization();

        auth.MapPost("/change-password", async (ChangePasswordRequest req, ClaimsPrincipal user, IAuthService svc, CancellationToken ct) =>
        {
            await svc.ChangePasswordAsync(user.GetUserId(), req, ct);
            return Results.NoContent();
        }).RequireAuthorization();

        auth.MapGet("/me", async (ClaimsPrincipal user, IAuthService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetProfileAsync(user.GetUserId(), ct))).RequireAuthorization();

        // Licensing (status & request code accessible pre-activation so wizard works)
        var lic = app.MapGroup("/api/licensing");
        lic.MapGet("/status", async (ILicenseGuard guard, CancellationToken ct) =>
        {
            var res = await guard.GetStatusAsync(ct);
            var reqCode = guard.GetRequestCode();
            return Results.Ok(MapLicenseStatus(res, reqCode.HardwareFingerprint));
        }).AllowAnonymous();

        lic.MapGet("/request-code", (ILicenseGuard guard) => Results.Ok(guard.GetRequestCode())).AllowAnonymous();

        lic.MapPost("/activate-offline", async (ActivateOfflineLicenseRequest req, ClaimsPrincipal user, ILicenseGuard guard, CancellationToken ct) =>
        {
            var res = await guard.ActivateOfflineAsync(req.SignedBlob, user.Identity?.IsAuthenticated == true ? user.GetUserId() : null, ct);
            return Results.Ok(MapLicenseStatus(res, guard.GetRequestCode().HardwareFingerprint));
        }).AllowAnonymous();

        lic.MapPost("/activate-online", async (ActivateOnlineLicenseRequest req, ClaimsPrincipal user, ILicenseGuard guard, CancellationToken ct) =>
        {
            var res = await guard.ActivateOnlineAsync(req.LicenseKey, req.CloudBaseUrl, user.Identity?.IsAuthenticated == true ? user.GetUserId() : null, ct);
            return Results.Ok(MapLicenseStatus(res, guard.GetRequestCode().HardwareFingerprint));
        }).AllowAnonymous();

        // System capabilities
        app.MapGet("/api/system/capabilities", async (
            ClaimsPrincipal user,
            ILicenseGuard guard,
            ISettingsService settings,
            IAuthService authService,
            CancellationToken ct) =>
        {
            var licRes = await guard.GetStatusAsync(ct);
            var allSettings = (await settings.GetAllAsync(null, ct)).ToDictionary(s => s.Key, s => s.ValueJson);
            var perms = await authService.GetPermissionsForRoleAsync(user.GetRoleId(), ct);

            return Results.Ok(new SystemCapabilitiesDto(
                MapLicenseStatus(licRes, guard.GetRequestCode().HardwareFingerprint),
                ParseBool(allSettings.GetValueOrDefault("onboarding_completed"), false),
                ParseString(allSettings.GetValueOrDefault("currency_display"), "TOMAN"),
                ParseDecimal(allSettings.GetValueOrDefault("tax_rate"), 10m),
                ParseString(allSettings.GetValueOrDefault("tax_mode"), "EXCLUSIVE"),
                ParseInt(allSettings.GetValueOrDefault("business_day_cutoff_hour"), 5),
                perms.OrderBy(x => x).ToList()));
        }).RequireAuthorization();

        // Users & Roles
        var users = app.MapGroup("/api/users").RequireAuthorization(Permissions.System.UsersRoles);
        users.MapGet("/", async (IUserRoleService svc, CancellationToken ct) => Results.Ok(await svc.GetUsersAsync(ct)));
        users.MapPost("/", async (CreateUserRequest req, ClaimsPrincipal user, IUserRoleService svc, CancellationToken ct) =>
            Results.Created("/api/users", await svc.CreateUserAsync(req, user.GetUserId(), ct)));
        users.MapPut("/{id:long}", async (long id, UpdateUserRequest req, ClaimsPrincipal user, IUserRoleService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateUserAsync(id, req, user.GetUserId(), ct)));

        var roles = app.MapGroup("/api/roles").RequireAuthorization(Permissions.System.UsersRoles);
        roles.MapGet("/", async (IUserRoleService svc, CancellationToken ct) => Results.Ok(await svc.GetRolesAsync(ct)));
        roles.MapPost("/", async (UpsertRoleRequest req, ClaimsPrincipal user, IUserRoleService svc, CancellationToken ct) =>
            Results.Created("/api/roles", await svc.CreateRoleAsync(req, user.GetUserId(), ct)));
        roles.MapPut("/{id:long}", async (long id, UpsertRoleRequest req, ClaimsPrincipal user, IUserRoleService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateRoleAsync(id, req, user.GetUserId(), ct)));

        // Audit logs
        app.MapGet("/api/audit-logs", async (string? action, string? entityType, int? page, int? pageSize, IUserRoleService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetAuditLogsAsync(action, entityType, page ?? 1, pageSize ?? 50, ct)))
            .RequireAuthorization(Permissions.Reports.Profit);

        // Settings
        var settingsGroup = app.MapGroup("/api/settings").RequireAuthorization();
        settingsGroup.MapGet("/", async (string? group, ISettingsService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetAllAsync(group, ct)));
        settingsGroup.MapPut("/", async (UpdateSettingsRequest req, ClaimsPrincipal user, ISettingsService svc, CancellationToken ct) =>
        {
            await svc.UpdateAsync(req, user.GetUserId(), ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.System.SettingsManage);

        // License-gating probe endpoint for optional modules verification
        app.MapGet("/api/inventory/ping", () => Results.Ok(new { module = LicenseFeature.Inventory, status = "enabled" }))
            .RequireAuthorization()
            .AddEndpointFilter(new RequireLicenseModuleFilter(LicenseFeature.Inventory));
    }

    private static LicenseStatusDto MapLicenseStatus(LicenseVerificationResult r, string fingerprint) =>
        new(
            r.State.ToString(),
            r.AllowsWriteOperations,
            r.AllowsReadOperations,
            r.MessageFa,
            r.Payload?.CustomerName,
            r.Payload?.Edition,
            r.Payload?.ExpiresAt,
            r.DaysRemaining,
            r.Payload?.MaxWaiterDevices ?? 0,
            r.Payload?.Modules ?? [],
            fingerprint,
            false);

    private static string ParseString(string? json, string fallback)
    {
        if (string.IsNullOrWhiteSpace(json)) return fallback;
        try { return JsonSerializer.Deserialize<string>(json) ?? fallback; } catch { return fallback; }
    }

    private static bool ParseBool(string? json, bool fallback)
    {
        if (string.IsNullOrWhiteSpace(json)) return fallback;
        try { return JsonSerializer.Deserialize<bool>(json); } catch { return fallback; }
    }

    private static int ParseInt(string? json, int fallback)
    {
        if (string.IsNullOrWhiteSpace(json)) return fallback;
        try { return JsonSerializer.Deserialize<int>(json); } catch { return fallback; }
    }

    private static decimal ParseDecimal(string? json, decimal fallback)
    {
        if (string.IsNullOrWhiteSpace(json)) return fallback;
        try { return JsonSerializer.Deserialize<decimal>(json); } catch { return fallback; }
    }
}
