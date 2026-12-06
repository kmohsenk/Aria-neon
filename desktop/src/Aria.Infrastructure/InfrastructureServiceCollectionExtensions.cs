using Aria.Application.Abstractions;
using Aria.Domain.Primitives;
using Aria.Infrastructure.Hardware.PosDrivers;
using Aria.Infrastructure.Persistence;
using Aria.Infrastructure.Security;
using Aria.Infrastructure.Services;
using Aria.Licensing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aria.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    // Deterministic dev Ed25519 public key (override in production via License:PublicKeyBase64)
    public static readonly byte[] DefaultPublicKeyBytes =
        Convert.FromBase64String("x6m4K3+2a3o4S0J6k3y6p3+2a3o4S0J6k3y6p3+2a3o=");

    public static IServiceCollection AddAriaInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? "Host=localhost;Port=5488;Database=aria;Username=aria_app;Password=aria_dev_password";

        services.AddDbContext<AriaDbContext>(opt =>
            opt.UseNpgsql(connectionString).UseSnakeCaseNamingConvention());

        var jwtOptions = new JwtOptions();
        configuration.GetSection("Jwt").Bind(jwtOptions);
        services.AddSingleton(jwtOptions);

        var licenseOptions = new LicenseOptions();
        configuration.GetSection("License").Bind(licenseOptions);
        services.AddSingleton(licenseOptions);

        // Security: in Release/Production, ignore appsettings PublicKeyBase64 so users cannot swap the public key!
        var allowConfigKeyOverride =
            string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT"), "Development", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Environment.GetEnvironmentVariable("ARIA_ALLOW_TEST_KEY"), "true", StringComparison.OrdinalIgnoreCase);

        var pubKey = allowConfigKeyOverride && !string.IsNullOrWhiteSpace(licenseOptions.PublicKeyBase64)
            ? Convert.FromBase64String(licenseOptions.PublicKeyBase64)
            : DefaultPublicKeyBytes;

        services.AddMemoryCache();
        services.AddHttpClient("AriaCloud", c => c.Timeout = TimeSpan.FromSeconds(15));

        services.AddSingleton<IBusinessClock, SystemBusinessClock>();
        services.AddSingleton<IPasswordHasher, Argon2PasswordHasher>();
        services.AddSingleton<ISecretProtector, DpapiSecretProtector>();
        services.AddSingleton<IHardwareFingerprintProvider, HardwareFingerprintProvider>();
        services.AddSingleton(new LicenseVerifier(pubKey));

        services.AddScoped<DatabaseSeeder>();
        services.AddScoped<IAuditLogger, AuditLogger>();
        services.AddScoped<ILicenseGuard, LicenseGuardService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserRoleService, UserRoleService>();
        services.AddScoped<ISettingsService, SettingsService>();
        services.AddScoped<IMenuService, MenuService>();
        services.AddScoped<ITableService, TableService>();
        services.AddScoped<IShiftService, ShiftService>();
        services.AddScoped<IOrderService, OrderService>();
        var posDriverOptions = new PosDriverOptions();
        configuration.GetSection("PosDrivers").Bind(posDriverOptions);
        var posDriverCatalog = new PosDriverCatalog(posDriverOptions);
        services.AddSingleton(posDriverCatalog);
        services.AddSingleton<IPosTerminalAdapter, MockPosTerminalAdapter>();
        foreach (var providerDef in PosDriverCatalog.AllProviders)
        {
            var captured = providerDef;
            services.AddSingleton<IPosTerminalAdapter>(sp =>
                new IranianPspTerminalAdapter(captured, sp.GetRequiredService<PosDriverCatalog>()));
        }
        services.AddScoped<IPosTerminalService, PosTerminalService>();
        services.AddScoped<IPrintService, PrintService>();
        services.AddScoped<IDevicePairingService, DevicePairingService>();
        services.AddScoped<IKdsService, KdsService>();

        services.AddSingleton<ITaxInvoiceSubmitter, NoOpTaxInvoiceSubmitter>();
        services.AddScoped<ISmsSender, KavenegarSmsSender>();
        services.AddScoped<ICrmService, CrmService>();
        services.AddScoped<IAccountingService, AccountingService>();
        services.AddScoped<IInventoryService, InventoryService>();
        services.AddScoped<IPurchasingService, PurchasingService>();
        services.AddScoped<IHrService, HrService>();
        services.AddScoped<IBackupService, LocalBackupService>();
        services.AddScoped<ICloudSyncService, CloudSyncService>();

        return services;
    }
}
