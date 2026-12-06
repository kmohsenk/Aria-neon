using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aria.Contracts.Auth;
using Aria.Contracts.Common;
using Aria.Contracts.System;

namespace Aria.Desktop.Client;

public sealed class AriaApiException(string code, string message, int statusCode) : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public sealed class AriaApiClient
{
    private readonly HttpClient _http;
    public string? AccessToken { get; private set; }
    public string? RefreshToken { get; private set; }

    public AriaApiClient(HttpClient http)
    {
        _http = http;
    }

    public void SetTokens(string accessToken, string refreshToken)
    {
        AccessToken = accessToken;
        RefreshToken = refreshToken;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public void ClearTokens()
    {
        AccessToken = null;
        RefreshToken = null;
        _http.DefaultRequestHeaders.Authorization = null;
    }

    public Task<LicenseStatusDto> GetLicenseStatusAsync(CancellationToken ct = default) =>
        GetAsync<LicenseStatusDto>("/api/licensing/status", ct);

    public Task<LicenseRequestCodeDto> GetLicenseRequestCodeAsync(CancellationToken ct = default) =>
        GetAsync<LicenseRequestCodeDto>("/api/licensing/request-code", ct);

    public Task<LicenseStatusDto> ActivateOfflineAsync(string signedBlob, CancellationToken ct = default) =>
        PostAsync<LicenseStatusDto>("/api/licensing/activate-offline", new ActivateOfflineLicenseRequest(signedBlob), ct);

    public Task<LicenseStatusDto> ActivateOnlineAsync(string licenseKey, string? cloudUrl = null, CancellationToken ct = default) =>
        PostAsync<LicenseStatusDto>("/api/licensing/activate-online", new ActivateOnlineLicenseRequest(licenseKey, cloudUrl), ct);

    public async Task<AuthResponse> LoginAsync(string username, string password, CancellationToken ct = default)
    {
        var res = await PostAsync<AuthResponse>("/api/auth/login", new LoginRequest(username, password), ct);
        SetTokens(res.AccessToken, res.RefreshToken);
        return res;
    }

    public async Task<AuthResponse> PinLoginAsync(string pin, CancellationToken ct = default)
    {
        var res = await PostAsync<AuthResponse>("/api/auth/pin-login", new PinLoginRequest(pin), ct);
        SetTokens(res.AccessToken, res.RefreshToken);
        return res;
    }

    public Task<SystemCapabilitiesDto> GetCapabilitiesAsync(CancellationToken ct = default) =>
        GetAsync<SystemCapabilitiesDto>("/api/system/capabilities", ct);

    public Task<IReadOnlyList<SettingItemDto>> GetSettingsAsync(string? group = null, CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<SettingItemDto>>(group is null ? "/api/settings" : $"/api/settings?group={Uri.EscapeDataString(group)}", ct);

    public async Task UpdateSettingsAsync(IReadOnlyList<SettingItemDto> settings, CancellationToken ct = default)
    {
        var resp = await _http.PutAsJsonAsync("/api/settings", new UpdateSettingsRequest(settings), ct);
        await EnsureSuccessAsync(resp, ct);
    }

    public async Task ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequest(currentPassword, newPassword), ct);
        await EnsureSuccessAsync(resp, ct);
    }

    public Task<IReadOnlyList<UserSummaryDto>> GetUsersAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<UserSummaryDto>>("/api/users", ct);

    public Task<IReadOnlyList<RoleDto>> GetRolesAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<RoleDto>>("/api/roles", ct);

    public Task<PagedResult<AuditLogDto>> GetAuditLogsAsync(int page = 1, int pageSize = 50, CancellationToken ct = default) =>
        GetAsync<PagedResult<AuditLogDto>>($"/api/audit-logs?page={page}&pageSize={pageSize}", ct);

    private async Task<T> GetAsync<T>(string path, CancellationToken ct)
    {
        var resp = await _http.GetAsync(path, ct);
        await EnsureSuccessAsync(resp, ct);
        return (await resp.Content.ReadFromJsonAsync<T>(ct))!;
    }

    private async Task<T> PostAsync<T>(string path, object body, CancellationToken ct)
    {
        var resp = await _http.PostAsJsonAsync(path, body, ct);
        await EnsureSuccessAsync(resp, ct);
        return (await resp.Content.ReadFromJsonAsync<T>(ct))!;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode)
            return;

        ApiErrorEnvelope? err = null;
        try { err = await resp.Content.ReadFromJsonAsync<ApiErrorEnvelope>(ct); } catch { }
        throw new AriaApiException(
            err?.Code ?? "HTTP_ERROR",
            err?.Message ?? $"خطای ارتباط با سرور ({(int)resp.StatusCode})",
            (int)resp.StatusCode);
    }
}
