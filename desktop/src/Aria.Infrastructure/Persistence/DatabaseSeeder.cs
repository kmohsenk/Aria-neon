using Aria.Application.Abstractions;
using Aria.Contracts.Security;
using Aria.Domain.Entities;
using Aria.Licensing;
using Microsoft.EntityFrameworkCore;

namespace Aria.Infrastructure.Persistence;

public sealed class DatabaseSeeder(
    AriaDbContext db,
    IPasswordHasher passwordHasher,
    IHardwareFingerprintProvider fingerprintProvider)
{
    public async Task SeedAsync(CancellationToken ct = default)
    {
        await SeedRolesAsync(ct);
        await SeedDefaultAdminAsync(ct);
        await SeedDefaultSettingsAsync(ct);
        await SeedLicenseStateAsync(ct);
    }

    private async Task SeedRolesAsync(CancellationToken ct)
    {
        var roleDefs = new (string Code, string NameFa, decimal MaxDiscount, IReadOnlyList<string> Perms)[]
        {
            ("ADMIN", "مدیر کل", 100m, Permissions.All),
            ("MANAGER", "مدیر سالن", 50m,
                Permissions.All.Where(p => p is not Permissions.System.BackupLicense and not Permissions.System.UsersRoles).ToList()),
            ("CASHIER", "صندوقدار", 10m,
            [
                Permissions.Pos.CreateOrder, Permissions.Pos.Settle, Permissions.Pos.SplitBill,
                Permissions.Pos.ApplyDiscount, Permissions.Pos.ManageShift,
                Permissions.Menu.ToggleAvailability, Permissions.Customers.Manage, Permissions.Reports.Sales
            ]),
            ("WAITER", "گارسون", 0m, [Permissions.Pos.CreateOrder]),
            ("CHEF", "آشپز", 0m, []),
            ("ACCOUNTANT", "حسابدار", 0m,
            [
                Permissions.Accounting.View, Permissions.Accounting.Manage, Permissions.Accounting.VatReport,
                Permissions.Customers.Manage, Permissions.Reports.Sales, Permissions.Reports.Profit,
                Permissions.Optional.PurchasingManage
            ])
        };

        var existingCodes = await db.Roles.Select(r => r.Code).ToListAsync(ct);
        foreach (var (code, nameFa, maxDiscount, perms) in roleDefs)
        {
            if (existingCodes.Contains(code))
                continue;

            var role = new Role
            {
                Code = code,
                NameFa = nameFa,
                IsSystem = true,
                MaxDiscountPercent = maxDiscount,
                Permissions = perms.Select(p => new RolePermission { PermissionKey = p }).ToList()
            };
            db.Roles.Add(role);
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task SeedDefaultAdminAsync(CancellationToken ct)
    {
        if (await db.Users.AnyAsync(ct))
            return;

        var adminRole = await db.Roles.SingleAsync(r => r.Code == "ADMIN", ct);
        db.Users.Add(new User
        {
            Username = "admin",
            FullName = "مدیر سیستم آریا",
            PasswordHash = passwordHasher.Hash("Admin@1234"),
            PinHash = passwordHasher.Hash("1234"),
            RoleId = adminRole.Id,
            IsActive = true,
            MustChangePassword = true
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task SeedDefaultSettingsAsync(CancellationToken ct)
    {
        var defaults = new (string Key, string ValueJson, string Group)[]
        {
            ("restaurant_name", "\"رستوران آریا\"", "general"),
            ("restaurant_phone", "\"\"", "general"),
            ("restaurant_address", "\"\"", "general"),
            ("currency_display", "\"TOMAN\"", "general"),
            ("business_day_cutoff_hour", "5", "general"),
            ("onboarding_completed", "false", "general"),
            ("tax_rate", "10", "tax"),
            ("tax_mode", "\"EXCLUSIVE\"", "tax"),
            ("tax_enabled_default", "true", "tax"),
            ("tax_on_service_charge", "false", "tax"),
            ("service_charge_rate", "0", "pos"),
            ("rounding_mode", "\"NONE\"", "pos"),
            ("require_open_shift_for_pos", "true", "pos"),
            ("open_drawer_on_cash_sale", "true", "pos")
        };

        var existingKeys = (await db.Settings.Select(s => s.Key).ToListAsync(ct)).ToHashSet();
        foreach (var (key, valueJson, group) in defaults)
        {
            if (existingKeys.Contains(key))
                continue;

            db.Settings.Add(new Setting { Key = key, ValueJson = valueJson, Group = group });
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task SeedLicenseStateAsync(CancellationToken ct)
    {
        if (await db.LicenseStates.AnyAsync(ct))
            return;

        db.LicenseStates.Add(new LicenseState
        {
            Id = 1,
            HardwareFingerprint = fingerprintProvider.GetFormattedFingerprint(),
            LastSeenUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }
}
