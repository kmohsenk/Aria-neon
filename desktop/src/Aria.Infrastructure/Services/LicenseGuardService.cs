using System.Net.Http.Json;
using Aria.Application.Abstractions;
using Aria.Contracts.System;
using Aria.Domain.Entities;
using Aria.Domain.Exceptions;
using Aria.Domain.Primitives;
using Aria.Infrastructure.Persistence;
using Aria.Licensing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Aria.Infrastructure.Services;

public sealed class LicenseOptions
{
    public string PublicKeyBase64 { get; set; } = string.Empty;
    public string DefaultCloudBaseUrl { get; set; } = "https://cloud.ariarestaurant.ir";
}

public sealed class LicenseGuardService(
    AriaDbContext db,
    IHardwareFingerprintProvider fingerprintProvider,
    LicenseVerifier verifier,
    ISecretProtector secretProtector,
    IBusinessClock clock,
    IAuditLogger auditLogger,
    IMemoryCache cache,
    IHttpClientFactory httpClientFactory,
    LicenseOptions options) : ILicenseGuard
{
    private const string CacheKey = "aria:license:status";

    public async Task<LicenseVerificationResult> GetStatusAsync(CancellationToken ct = default)
    {
        if (cache.TryGetValue(CacheKey, out LicenseVerificationResult? cached) && cached is not null)
            return cached;

        var state = await db.LicenseStates.FirstOrDefaultAsync(x => x.Id == 1, ct);
        var now = clock.UtcNow;

        // 1. Anti-clock-tampering check: if Windows clock rolled backwards > 1 hour, lock immediately
        if (state is not null)
        {
            if (state.ClockTamperDetected || now < state.LastSeenUtc - TimeSpan.FromHours(1))
            {
                if (!state.ClockTamperDetected)
                {
                    state.ClockTamperDetected = true;
                    await db.SaveChangesAsync(ct);
                    await auditLogger.LogAsync("LICENSE_CLOCK_TAMPER_DETECTED", "LicenseState", "1",
                        new { state.LastSeenUtc }, new { currentUtc = now }, ct: ct);
                }

                var tampered = new LicenseVerificationResult(
                    LicenseValidationState.ClockTampered,
                    null,
                    "تغییر غیرمجاز ساعت سیستم شناسایی شد. نرم‌افزار تا اصلاح ساعت و تایید مجدد قفل شده است.");
                cache.Set(CacheKey, tampered, TimeSpan.FromMinutes(1));
                return tampered;
            }

            if (now > state.LastSeenUtc + TimeSpan.FromMinutes(15))
            {
                state.LastSeenUtc = now;
                await db.SaveChangesAsync(ct);
            }
        }

        // 2. Decrypt DPAPI-bound machine copy (if DB was copied to another PC, DPAPI Unprotect fails!)
        string? rawBlob = null;
        if (!string.IsNullOrWhiteSpace(state?.SignedBlob))
        {
            try
            {
                rawBlob = state.SignedBlob.StartsWith("dpapi:", StringComparison.Ordinal) ||
                          state.SignedBlob.StartsWith("aesgcm:", StringComparison.Ordinal)
                    ? secretProtector.Unprotect(state.SignedBlob)
                    : state.SignedBlob;
            }
            catch
            {
                var copyBlocked = new LicenseVerificationResult(
                    LicenseValidationState.HardwareMismatch,
                    null,
                    "لایسنس رمزنگاری‌شده متعلق به این ویندوز نیست (انتقال غیرمجاز دیتابیس مسدود شد).");
                cache.Set(CacheKey, copyBlocked, TimeSpan.FromMinutes(1));
                return copyBlocked;
            }
        }

        // 3. Verify Ed25519 signature + strict 5-of-5 hardware match + expiry
        var result = verifier.Verify(rawBlob, fingerprintProvider.GetComponents(), now);
        cache.Set(CacheKey, result, TimeSpan.FromMinutes(1));
        return result;
    }

    public async Task<bool> IsModuleEnabledAsync(string moduleKey, CancellationToken ct = default)
    {
        var status = await GetStatusAsync(ct);
        if (!status.AllowsReadOperations || status.Payload is null)
            return false;

        if (string.Equals(moduleKey, LicenseFeature.Core, StringComparison.OrdinalIgnoreCase))
            return true;

        return status.Payload.Modules.Contains(moduleKey, StringComparer.OrdinalIgnoreCase);
    }

    public LicenseRequestCodeDto GetRequestCode() =>
        new(fingerprintProvider.GetFormattedFingerprint(), fingerprintProvider.GetOfflineRequestCode());

    public async Task<LicenseVerificationResult> ActivateOfflineAsync(
        string signedBlob,
        long? actorUserId,
        CancellationToken ct = default)
    {
        var components = fingerprintProvider.GetComponents();
        var result = verifier.Verify(signedBlob, components, clock.UtcNow);
        if (!result.AllowsReadOperations)
            throw new AriaDomainException("INVALID_LICENSE", result.MessageFa, 400);

        var state = await db.LicenseStates.FirstOrDefaultAsync(x => x.Id == 1, ct);
        if (state is null)
        {
            state = new LicenseState { Id = 1 };
            db.LicenseStates.Add(state);
        }

        // Protect the signed license blob with machine-scoped Windows DPAPI so copying DB to another PC cannot decrypt it!
        state.SignedBlob = secretProtector.Protect(signedBlob.Trim());
        state.HardwareFingerprint = fingerprintProvider.GetFormattedFingerprint();
        state.ActivatedAt = clock.UtcNow;
        state.LastSeenUtc = clock.UtcNow;
        state.ClockTamperDetected = false;
        await db.SaveChangesAsync(ct);

        cache.Remove(CacheKey);
        await auditLogger.LogAsync(
            "LICENSE_ACTIVATED_OFFLINE",
            "LicenseState",
            result.Payload?.LicenseId,
            after: new { result.Payload?.CustomerName, result.Payload?.Modules, result.Payload?.ExpiresAt },
            userId: actorUserId,
            ct: ct);

        return result;
    }

    public async Task<LicenseVerificationResult> ActivateOnlineAsync(
        string licenseKey,
        string? cloudBaseUrl,
        long? actorUserId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(licenseKey))
            throw new AriaDomainException("INVALID_LICENSE_KEY", "کلید لایسنس وارد نشده است.", 400);

        var baseUrl = (string.IsNullOrWhiteSpace(cloudBaseUrl) ? options.DefaultCloudBaseUrl : cloudBaseUrl).TrimEnd('/');
        var client = httpClientFactory.CreateClient("AriaCloud");
        var components = fingerprintProvider.GetComponents();

        HttpResponseMessage response;
        try
        {
            response = await client.PostAsJsonAsync(
                $"{baseUrl}/api/v1/licensing/activate",
                new { license_key = licenseKey.Trim(), hw_hashes = components.AsList(), app_version = "1.0.0" },
                ct);
        }
        catch (Exception ex)
        {
            throw new AriaDomainException("CLOUD_UNREACHABLE", $"اتصال به سرور لایسنس برقرار نشد: {ex.Message}", 503);
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new AriaDomainException(
                "ONLINE_ACTIVATION_FAILED",
                "فعال‌سازی آنلاین ناموفق بود. کلید لایسنس را بررسی کنید یا از فعال‌سازی آفلاین استفاده نمایید.",
                (int)response.StatusCode);
        }

        var body = await response.Content.ReadFromJsonAsync<OnlineActivationPayload>(ct);
        if (string.IsNullOrWhiteSpace(body?.SignedBlob))
            throw new AriaDomainException("INVALID_CLOUD_RESPONSE", "پاسخ سرور لایسنس نامعتبر بود.", 502);

        return await ActivateOfflineAsync(body.SignedBlob, actorUserId, ct);
    }

    private sealed record OnlineActivationPayload(string SignedBlob);
}
