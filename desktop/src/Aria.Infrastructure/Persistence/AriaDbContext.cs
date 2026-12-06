using Aria.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Aria.Infrastructure.Persistence;

public sealed class AriaDbContext(DbContextOptions<AriaDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PairedDevice> PairedDevices => Set<PairedDevice>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<LicenseState> LicenseStates => Set<LicenseState>();

    // Phase 2: Menu, Tables, Shifts, Orders, Split Bill, Payments
    public DbSet<KitchenStation> KitchenStations => Set<KitchenStation>();
    public DbSet<MenuCategory> MenuCategories => Set<MenuCategory>();
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();
    public DbSet<MenuItemCombo> MenuItemCombos => Set<MenuItemCombo>();
    public DbSet<AddonGroup> AddonGroups => Set<AddonGroup>();
    public DbSet<Addon> Addons => Set<Addon>();
    public DbSet<MenuItemAddonGroup> MenuItemAddonGroups => Set<MenuItemAddonGroup>();
    public DbSet<DiningSection> DiningSections => Set<DiningSection>();
    public DbSet<DiningTable> DiningTables => Set<DiningTable>();
    public DbSet<CashShift> CashShifts => Set<CashShift>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<OrderItemAddon> OrderItemAddons => Set<OrderItemAddon>();
    public DbSet<OrderSplitGroup> OrderSplitGroups => Set<OrderSplitGroup>();
    public DbSet<OrderSplitAssignment> OrderSplitAssignments => Set<OrderSplitAssignment>();
    public DbSet<Payment> Payments => Set<Payment>();

    // Phase 3: Hardware & Devices
    public DbSet<Printer> Printers => Set<Printer>();
    public DbSet<PrintJob> PrintJobs => Set<PrintJob>();
    public DbSet<PosTerminal> PosTerminals => Set<PosTerminal>();
    public DbSet<DevicePairingCode> DevicePairingCodes => Set<DevicePairingCode>();

    // Phase 4: CRM, Loyalty, SMS, Accounting, VAT
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CustomerAddress> CustomerAddresses => Set<CustomerAddress>();
    public DbSet<LoyaltyTransaction> LoyaltyTransactions => Set<LoyaltyTransaction>();
    public DbSet<Coupon> Coupons => Set<Coupon>();
    public DbSet<GiftCard> GiftCards => Set<GiftCard>();
    public DbSet<SmsDelivery> SmsDeliveries => Set<SmsDelivery>();
    public DbSet<BankAccount> BankAccounts => Set<BankAccount>();
    public DbSet<CashBankTransaction> CashBankTransactions => Set<CashBankTransaction>();
    public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<Cheque> Cheques => Set<Cheque>();
    public DbSet<SalesReturn> SalesReturns => Set<SalesReturn>();
    public DbSet<SalesReturnItem> SalesReturnItems => Set<SalesReturnItem>();
    public DbSet<VatReport> VatReports => Set<VatReport>();

    // Phase 5: Optional Modules (Inventory, Purchasing, HR) & Cloud Sync
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<InventoryItem> InventoryItems => Set<InventoryItem>();
    public DbSet<WarehouseStock> WarehouseStocks => Set<WarehouseStock>();
    public DbSet<MenuItemRecipe> MenuItemRecipes => Set<MenuItemRecipe>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderItem> PurchaseOrderItems => Set<PurchaseOrderItem>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();
    public DbSet<PayrollRun> PayrollRuns => Set<PayrollRun>();
    public DbSet<PayrollItem> PayrollItems => Set<PayrollItem>();
    public DbSet<SyncOutboxEvent> SyncOutboxEvents => Set<SyncOutboxEvent>();
    public DbSet<SyncInboxEvent> SyncInboxEvents => Set<SyncInboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Username).HasMaxLength(60).IsRequired();
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.FullName).HasMaxLength(120).IsRequired();
            e.Property(x => x.Phone).HasMaxLength(20);
            e.Property(x => x.PasswordHash).HasMaxLength(256).IsRequired();
            e.Property(x => x.PinHash).HasMaxLength(256);
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Role>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(40).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.NameFa).HasMaxLength(80).IsRequired();
            e.Property(x => x.MaxDiscountPercent).HasPrecision(6, 3);
        });

        modelBuilder.Entity<RolePermission>(e =>
        {
            e.HasKey(x => new { x.RoleId, x.PermissionKey });
            e.Property(x => x.PermissionKey).HasMaxLength(80).IsRequired();
            e.HasOne(x => x.Role).WithMany(r => r.Permissions).HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RefreshToken>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PairedDevice>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
        });

        modelBuilder.Entity<Setting>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(100).IsRequired();
            e.Property(x => x.ValueJson).HasColumnType("jsonb").IsRequired();
            e.Property(x => x.Group).HasMaxLength(40).IsRequired();
        });

        modelBuilder.Entity<AuditLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Action).HasMaxLength(80).IsRequired();
            e.Property(x => x.EntityType).HasMaxLength(80).IsRequired();
            e.Property(x => x.EntityId).HasMaxLength(80);
            e.Property(x => x.BeforeJson).HasColumnType("jsonb");
            e.Property(x => x.AfterJson).HasColumnType("jsonb");
            e.Property(x => x.IpAddress).HasMaxLength(60);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => new { x.EntityType, x.EntityId });
        });

        modelBuilder.Entity<LicenseState>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.HardwareFingerprint).HasMaxLength(120).IsRequired();
        });

        ConfigurePhase2(modelBuilder);
    }

    private static void ConfigurePhase2(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<KitchenStation>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
        });

        modelBuilder.Entity<MenuCategory>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MenuItem>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(140).IsRequired();
            e.Property(x => x.Code).HasMaxLength(60);
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.TaxRateOverride).HasPrecision(6, 3);
            e.Property(x => x.MoadianCommodityId).HasMaxLength(30);
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.KitchenStation).WithMany().HasForeignKey(x => x.KitchenStationId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<MenuItemCombo>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Quantity).HasPrecision(14, 4);
            e.HasOne(x => x.ComboMenuItem).WithMany(m => m.ComboComponents).HasForeignKey(x => x.ComboMenuItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.ComponentMenuItem).WithMany().HasForeignKey(x => x.ComponentMenuItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AddonGroup>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
        });

        modelBuilder.Entity<Addon>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.HasOne(x => x.Group).WithMany(g => g.Addons).HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MenuItemAddonGroup>(e =>
        {
            e.HasKey(x => new { x.MenuItemId, x.AddonGroupId });
            e.HasOne(x => x.MenuItem).WithMany(m => m.AddonGroups).HasForeignKey(x => x.MenuItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.AddonGroup).WithMany().HasForeignKey(x => x.AddonGroupId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DiningSection>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
        });

        modelBuilder.Entity<DiningTable>(e =>
        {
            e.ToTable("tables");
            e.HasKey(x => x.Id);
            e.Property(x => x.Number).HasMaxLength(20).IsRequired();
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.HasOne(x => x.Section).WithMany(s => s.Tables).HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CashShift>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.BusinessDate);
        });

        modelBuilder.Entity<Order>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.InvoiceNumber).HasMaxLength(30);
            e.HasIndex(x => x.InvoiceNumber).IsUnique();
            e.HasIndex(x => x.CloudOrderId).IsUnique();
            e.HasIndex(x => new { x.BusinessDate, x.OrderNumber }).IsUnique();
            e.Property(x => x.OrderDiscountPercent).HasPrecision(6, 3);
            e.Property(x => x.ServiceChargeRate).HasPrecision(6, 3);
            e.Property(x => x.TaxRate).HasPrecision(6, 3);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.HasOne(x => x.Shift).WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Table).WithMany().HasForeignKey(x => x.TableId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<OrderItem>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.ItemNameSnapshot).HasMaxLength(140).IsRequired();
            e.Property(x => x.Quantity).HasPrecision(14, 4);
            e.Property(x => x.TaxRate).HasPrecision(6, 3);
            e.HasOne(x => x.Order).WithMany(o => o.Items).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OrderItemAddon>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.AddonNameSnapshot).HasMaxLength(100).IsRequired();
            e.HasOne(x => x.OrderItem).WithMany(i => i.Addons).HasForeignKey(x => x.OrderItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OrderSplitGroup>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Label).HasMaxLength(60).IsRequired();
            e.HasOne(x => x.Order).WithMany(o => o.SplitGroups).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OrderSplitAssignment>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.DisplayName).HasMaxLength(160).IsRequired();
            e.Property(x => x.AssignedQuantity).HasPrecision(14, 4);
            e.HasOne(x => x.SplitGroup).WithMany(g => g.Assignments).HasForeignKey(x => x.SplitGroupId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Payment>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.ReferenceNumber).HasMaxLength(80);
            e.Property(x => x.TraceNumber).HasMaxLength(40);
            e.HasOne(x => x.Order).WithMany(o => o.Payments).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Printer>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
        });

        modelBuilder.Entity<PrintJob>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
            e.HasIndex(x => x.Status);
        });

        modelBuilder.Entity<PosTerminal>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.Provider).HasMaxLength(40).IsRequired();
        });

        modelBuilder.Entity<DevicePairingCode>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(16).IsRequired();
            e.HasIndex(x => x.Code);
        });

        modelBuilder.Entity<Customer>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Phone).HasMaxLength(20).IsRequired();
            e.HasIndex(x => x.Phone).IsUnique();
        });
        modelBuilder.Entity<Coupon>(e => { e.HasKey(x => x.Id); e.HasIndex(x => x.Code).IsUnique(); });
        modelBuilder.Entity<GiftCard>(e => { e.HasKey(x => x.Id); e.HasIndex(x => x.Code).IsUnique(); });
        modelBuilder.Entity<WarehouseStock>(e =>
        {
            e.HasKey(x => new { x.WarehouseId, x.InventoryItemId });
            e.Property(x => x.Quantity).HasPrecision(14, 4);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        modelBuilder.Entity<MenuItemRecipe>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.QuantityPerUnit).HasPrecision(14, 4);
            e.Property(x => x.WastePercent).HasPrecision(5, 2);
        });
        modelBuilder.Entity<StockMovement>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.QuantityDelta).HasPrecision(14, 4);
        });
        modelBuilder.Entity<PurchaseOrderItem>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Quantity).HasPrecision(14, 4);
        });
        modelBuilder.Entity<SalesReturnItem>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Quantity).HasPrecision(14, 4);
        });
        modelBuilder.Entity<SyncOutboxEvent>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
            e.HasIndex(x => x.Status);
        });
        modelBuilder.Entity<SyncInboxEvent>(e =>
        {
            e.HasKey(x => x.CloudEventId);
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
        });
    }
}
