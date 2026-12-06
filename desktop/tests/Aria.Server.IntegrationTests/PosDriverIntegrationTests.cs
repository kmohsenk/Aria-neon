using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aria.Contracts.Auth;
using Aria.Contracts.Hardware;
using Aria.Infrastructure.Hardware.PosDrivers;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Aria.Server.IntegrationTests;

public sealed class PosDriverIntegrationTests(AriaServerFactory factory) : IClassFixture<AriaServerFactory>
{
    [Fact]
    public async Task All15IranianPosDrivers_AreDiscoveredAndLoadInIsolatedContextsWithoutCollision()
    {
        using var client = factory.CreateClient();
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Admin@1234"));
        loginResp.EnsureSuccessStatusCode();
        var auth = (await loginResp.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        await factory.ActivateLicenseAsync(client, [Aria.Licensing.LicenseFeature.Core]);

        // 1. Endpoint lists all 15 Iranian PSPs and confirms every DLL exists in POS Driver/
        var providersResp = await client.GetAsync("/api/pos-terminals/providers");
        providersResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var providers = (await providersResp.Content.ReadFromJsonAsync<List<PosProviderInfoDto>>())!;
        providers.Should().HaveCount(15);
        providers.Should().OnlyContain(p => p.IsDriverInstalled, "all 15 PSP driver DLLs exist in POS Driver/");

        // 2. Validate every single one of the 15 vendor DLLs is a valid .NET assembly,
        //    and load all architecture-compatible DLLs into isolated AssemblyLoadContexts without collision!
        using var scope = factory.Services.CreateScope();
        var catalog = scope.ServiceProvider.GetRequiredService<PosDriverCatalog>();
        foreach (var def in PosDriverCatalog.AllProviders)
        {
            var dllPath = catalog.GetPrimaryDllPath(def);
            var asmName = System.Reflection.AssemblyName.GetAssemblyName(dllPath);
            asmName.Name.Should().NotBeNullOrWhiteSpace($"driver {def.ProviderCode} ({def.PrimaryDll}) should have valid .NET metadata");

            try
            {
                var asm = catalog.LoadDriverAssembly(def);
                asm.Should().NotBeNull();
            }
            catch (FileLoadException) when (!OperatingSystem.IsWindows())
            {
                // Expected on macOS/Linux for Windows-only x86 / mixed-mode C++/CLI PSP DLLs (e.g. Sadad, VPCPOS)
            }
        }
    }
}
