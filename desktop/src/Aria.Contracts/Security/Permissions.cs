namespace Aria.Contracts.Security;

public static class Permissions
{
    public static class Pos
    {
        public const string CreateOrder = "pos:create_order";
        public const string Settle = "pos:settle";
        public const string SplitBill = "pos:split_bill";
        public const string ApplyDiscount = "pos:apply_discount";
        public const string VoidSentItem = "pos:void_sent_item";
        public const string CancelOrder = "pos:cancel_order";
        public const string ToggleTax = "pos:toggle_tax";
        public const string OpenDrawer = "pos:open_drawer";
        public const string ManageShift = "pos:manage_shift";
    }

    public static class Menu
    {
        public const string Manage = "menu:manage";
        public const string ToggleAvailability = "menu:toggle_availability";
    }

    public static class Tables
    {
        public const string Manage = "tables:manage";
    }

    public static class Customers
    {
        public const string Manage = "customers:manage";
    }

    public static class Accounting
    {
        public const string View = "accounting:view";
        public const string Manage = "accounting:manage";
        public const string VatReport = "accounting:vat_report";
    }

    public static class Reports
    {
        public const string Sales = "reports:sales";
        public const string Profit = "reports:profit";
    }

    public static class Optional
    {
        public const string InventoryManage = "inventory:manage";
        public const string PurchasingManage = "purchasing:manage";
        public const string HrManage = "hr:manage";
    }

    public static class System
    {
        public const string SettingsManage = "settings:manage";
        public const string UsersRoles = "system:users_roles";
        public const string BackupLicense = "system:backup_license";
    }

    public static readonly IReadOnlyList<string> All =
    [
        Pos.CreateOrder, Pos.Settle, Pos.SplitBill, Pos.ApplyDiscount,
        Pos.VoidSentItem, Pos.CancelOrder, Pos.ToggleTax, Pos.OpenDrawer, Pos.ManageShift,
        Menu.Manage, Menu.ToggleAvailability,
        Tables.Manage, Customers.Manage,
        Accounting.View, Accounting.Manage, Accounting.VatReport,
        Reports.Sales, Reports.Profit,
        Optional.InventoryManage, Optional.PurchasingManage, Optional.HrManage,
        System.SettingsManage, System.UsersRoles, System.BackupLicense
    ];
}
