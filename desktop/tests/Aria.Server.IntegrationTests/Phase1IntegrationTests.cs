using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aria.Contracts.Auth;
using Aria.Contracts.Common;
using Aria.Contracts.Security;
using Aria.Contracts.System;
using Aria.Licensing;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit;

namespace Aria.Server.IntegrationTests;

public sealed class AriaServerFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("aria_test")
        .WithUsername("aria_app")
        .WithPassword("aria_test_pwd")
        .Build();

    public (byte[] PrivateKey, byte[] PublicKey) TestLicenseKeyPair { get; } = LicenseVerifier.GenerateKeyPair();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Environment.SetEnvironmentVariable("ARIA_ALLOW_TEST_KEY", "true");
        builder.UseSetting("ConnectionStrings:DefaultConnection", _postgres.GetConnectionString());
        builder.UseSetting("License:PublicKeyBase64", Convert.ToBase64String(TestLicenseKeyPair.PublicKey));
    }

    public async Task ActivateLicenseAsync(HttpClient client, IReadOnlyList<string> modules)
    {
        using var scope = Services.CreateScope();
        var hwProvider = scope.ServiceProvider.GetRequiredService<IHardwareFingerprintProvider>();
        var signedBlob = LicenseVerifier.SignPayload(
            new LicensePayload(
                Guid.NewGuid().ToString(),
                "رستوران آزمایشی آریا",
                "COMMERCIAL",
                hwProvider.GetComponents().AsList(),
                modules,
                DateTimeOffset.UtcNow,
                null,
                5),
            TestLicenseKeyPair.PrivateKey);

        var resp = await client.PostAsJsonAsync("/api/licensing/activate-offline", new ActivateOfflineLicenseRequest(signedBlob));
        resp.EnsureSuccessStatusCode();
    }

    public async Task InitializeAsync() => await _postgres.StartAsync();
    public new async Task DisposeAsync() => await _postgres.DisposeAsync();
}

public sealed class Phase1IntegrationTests(AriaServerFactory factory) : IClassFixture<AriaServerFactory>
{
    [Fact]
    public async Task FullPhase1Flow_AuthRbacLicensingSettingsAndAudit()
    {
        using var client = factory.CreateClient();

        // 1. Health check works anonymously
        var health = await client.GetAsync("/api/system/health");
        health.StatusCode.Should().Be(HttpStatusCode.OK);

        // 2. Default admin login works
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Admin@1234"));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = (await loginResp.Content.ReadFromJsonAsync<AuthResponse>())!;
        auth.User.Username.Should().Be("admin");
        auth.User.MustChangePassword.Should().BeTrue();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        // 3. STRICT ANTI-COPY: Before activation, ALL business APIs return 402 PaymentRequired!
        var blockedOrder = await client.GetAsync("/api/orders/active");
        blockedOrder.StatusCode.Should().Be(HttpStatusCode.PaymentRequired);

        // Copying a license signed for ANOTHER PC is strictly rejected (400 INVALID_LICENSE)
        var foreignBlob = LicenseVerifier.SignPayload(
            new LicensePayload(
                Guid.NewGuid().ToString(), "سیستم دیگر", "COMMERCIAL",
                ["mb_other", "bios_other", "cpu_other", "disk_other", "guid_other"],
                [LicenseFeature.Core], DateTimeOffset.UtcNow, null, 5),
            factory.TestLicenseKeyPair.PrivateKey);
        var foreignAct = await client.PostAsJsonAsync("/api/licensing/activate-offline", new ActivateOfflineLicenseRequest(foreignBlob));
        foreignAct.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Activate Core-only license -> core works, but Inventory returns 403 MODULE_DISABLED
        await factory.ActivateLicenseAsync(client, [LicenseFeature.Core]);
        var invBefore = await client.GetAsync("/api/inventory/ping");
        invBefore.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var invErr = await invBefore.Content.ReadFromJsonAsync<ApiErrorEnvelope>();
        invErr!.Code.Should().Be("MODULE_DISABLED");

        // 4. Upgrade offline Ed25519 license to include Inventory -> unlocks immediately
        await factory.ActivateLicenseAsync(client, [LicenseFeature.Core, LicenseFeature.Inventory]);
        var invAfter = await client.GetAsync("/api/inventory/ping");
        invAfter.StatusCode.Should().Be(HttpStatusCode.OK);

        // 5. Manager PIN verification works for admin (PIN 1234)
        var pinVerify = await client.PostAsJsonAsync(
            "/api/auth/verify-manager-pin",
            new VerifyManagerPinRequest("۱۲۳۴", Permissions.Pos.ToggleTax));
        pinVerify.StatusCode.Should().Be(HttpStatusCode.OK);
        var pinResult = await pinVerify.Content.ReadFromJsonAsync<ManagerPinVerificationResponse>();
        pinResult!.Approved.Should().BeTrue();

        // 6. Create a cashier user and verify RBAC blocks /api/users (403 Forbidden)
        var roles = await client.GetFromJsonAsync<List<RoleDto>>("/api/roles");
        var cashierRole = roles!.Single(r => r.Code == "CASHIER");
        var createCashier = await client.PostAsJsonAsync(
            "/api/users",
            new CreateUserRequest("cashier1", "صندوقدار یک", "09121112233", "Cash@1234", "5678", cashierRole.Id));
        createCashier.StatusCode.Should().Be(HttpStatusCode.Created);

        using var cashierClient = factory.CreateClient();
        var cashierLogin = await cashierClient.PostAsJsonAsync("/api/auth/pin-login", new PinLoginRequest("۵۶۷۸"));
        cashierLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        var cashierAuth = (await cashierLogin.Content.ReadFromJsonAsync<AuthResponse>())!;
        cashierClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", cashierAuth.AccessToken);

        var forbiddenUsers = await cashierClient.GetAsync("/api/users");
        forbiddenUsers.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 7. Settings update & Audit log verification
        var putSettings = await client.PutAsJsonAsync(
            "/api/settings",
            new UpdateSettingsRequest([new SettingItemDto("tax_rate", "10", "tax")]));
        putSettings.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var logs = await client.GetFromJsonAsync<PagedResult<AuditLogDto>>("/api/audit-logs?page=1&pageSize=20");
        logs!.TotalCount.Should().BeGreaterThan(0);
    }
}
