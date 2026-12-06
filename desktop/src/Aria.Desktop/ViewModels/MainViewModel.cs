using System.Collections.ObjectModel;
using Aria.Contracts.Auth;
using Aria.Contracts.Business;
using Aria.Contracts.Hardware;
using Aria.Contracts.Pos;
using Aria.Contracts.System;
using Aria.Desktop.Client;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Aria.Desktop.ViewModels;

public enum AppScreen
{
    LicenseActivation,
    Login,
    Onboarding,
    Shell
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly AriaApiClient _api;
    public ExecutiveDashboardViewModel ExecutiveDashboard { get; }

    public MainViewModel(AriaApiClient api)
    {
        _api = api;
        ExecutiveDashboard = new ExecutiveDashboardViewModel(api);
    }

    [ObservableProperty] private AppScreen _currentScreen = AppScreen.Login;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _isBusy;

    // License Activation
    [ObservableProperty] private string _hardwareFingerprint = string.Empty;
    [ObservableProperty] private string _offlineRequestCode = string.Empty;
    [ObservableProperty] private string _offlineLicenseBlob = string.Empty;
    [ObservableProperty] private string _onlineLicenseKey = string.Empty;

    // Login & User
    [ObservableProperty] private string _username = "admin";
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _pinCode = string.Empty;
    [ObservableProperty] private UserProfileDto? _currentUser;
    [ObservableProperty] private SystemCapabilitiesDto? _capabilities;

    // Onboarding
    [ObservableProperty] private string _restaurantName = "رستوران آریا";
    [ObservableProperty] private string _restaurantPhone = string.Empty;
    [ObservableProperty] private string _taxRateInput = "10";
    [ObservableProperty] private string _newAdminPassword = string.Empty;

    // Navigation & POS Filters (matching Fresh Green POS UI)
    [ObservableProperty] private string _activeNavSection = "POS";
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private long? _selectedCategoryId;
    [ObservableProperty] private string _selectedOrderType = "DineIn";
    [ObservableProperty] private string _selectedPaymentMethod = "Cash";

    // Live Workspace Data
    [ObservableProperty] private CashShiftDto? _currentShift;
    [ObservableProperty] private DashboardDto? _dashboard;
    [ObservableProperty] private OrderDto? _selectedOrder;
    [ObservableProperty] private long _openingCashInput = 5_000_000;
    [ObservableProperty] private long _actualCashCloseInput;
    [ObservableProperty] private long _actualPosCloseInput;
    [ObservableProperty] private int _equalSplitPersons = 2;
    [ObservableProperty] private string _newCustomerName = string.Empty;
    [ObservableProperty] private string _newCustomerPhone = string.Empty;

    public ObservableCollection<MenuCategoryDto> Categories { get; } = [];
    public ObservableCollection<MenuItemDto> MenuItems { get; } = [];
    public ObservableCollection<MenuItemDto> FilteredMenuItems { get; } = [];
    public ObservableCollection<DiningTableDto> Tables { get; } = [];
    public ObservableCollection<OrderDto> ActiveOrders { get; } = [];
    public ObservableCollection<CustomerDto> Customers { get; } = [];
    public ObservableCollection<BankAccountDto> BankAccounts { get; } = [];
    public ObservableCollection<ExpenseDto> Expenses { get; } = [];
    public ObservableCollection<InventoryItemDto> InventoryItems { get; } = [];
    public ObservableCollection<SupplierDto> Suppliers { get; } = [];
    public ObservableCollection<EmployeeDto> Employees { get; } = [];
    public ObservableCollection<PrinterDto> Printers { get; } = [];
    public ObservableCollection<PosProviderInfoDto> PosProviders { get; } = [];
    public ObservableCollection<BackupFileDto> Backups { get; } = [];

    // Capability-driven optional module visibility
    public bool ShowInventory => Capabilities?.License.EnabledModules.Contains("Inventory") == true;
    public bool ShowPurchasing => Capabilities?.License.EnabledModules.Contains("Purchasing") == true;
    public bool ShowHr => Capabilities?.License.EnabledModules.Contains("HR") == true;
    public bool ShowCloudSync => Capabilities?.License.EnabledModules.Contains("CloudSync") == true;

    partial void OnSearchQueryChanged(string value) => ApplyMenuFilter();
    partial void OnSelectedCategoryIdChanged(long? value) => ApplyMenuFilter();

    [RelayCommand]
    public void Navigate(string section) => ActiveNavSection = section;

    [RelayCommand]
    public void SelectCategory(long? categoryId) => SelectedCategoryId = categoryId;

    [RelayCommand]
    public void SelectOrderType(string orderType) => SelectedOrderType = orderType;

    [RelayCommand]
    public void SelectPaymentMethod(string method) => SelectedPaymentMethod = method;

    [RelayCommand]
    public void SelectActiveOrder(OrderDto? order) => SelectedOrder = order;

    [RelayCommand]
    public void Logout()
    {
        _api.ClearTokens();
        CurrentUser = null;
        CurrentScreen = AppScreen.Login;
        StatusMessage = "از حساب کاربری خارج شدید.";
    }

    private void ApplyMenuFilter()
    {
        var q = SearchQuery.Trim();
        var filtered = MenuItems.Where(m =>
            (!SelectedCategoryId.HasValue || m.CategoryId == SelectedCategoryId.Value) &&
            (string.IsNullOrEmpty(q) || m.Name.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
        ReplaceCollection(FilteredMenuItems, filtered);
    }

    [RelayCommand]
    public async Task InitializeAsync()
    {
        IsBusy = true;
        StatusMessage = "در حال اتصال به سرویس آریا...";
        try
        {
            var lic = await _api.GetLicenseStatusAsync();
            var req = await _api.GetLicenseRequestCodeAsync();
            HardwareFingerprint = req.HardwareFingerprint;
            OfflineRequestCode = req.OfflineRequestCode;

            CurrentScreen = lic.AllowsRead ? AppScreen.Login : AppScreen.LicenseActivation;
            StatusMessage = lic.MessageFa;
        }
        catch (Exception ex)
        {
            StatusMessage = $"خطا در اتصال به سرویس محلی آریا: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task ActivateOfflineAsync()
    {
        IsBusy = true;
        try
        {
            var res = await _api.ActivateOfflineAsync(OfflineLicenseBlob);
            StatusMessage = res.MessageFa;
            CurrentScreen = AppScreen.Login;
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    public async Task ActivateOnlineAsync()
    {
        IsBusy = true;
        try
        {
            var res = await _api.ActivateOnlineAsync(OnlineLicenseKey);
            StatusMessage = res.MessageFa;
            CurrentScreen = AppScreen.Login;
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    public async Task LoginAsync()
    {
        IsBusy = true;
        try
        {
            var auth = await _api.LoginAsync(Username, Password);
            CurrentUser = auth.User;
            await LoadCapabilitiesAndRouteAsync();
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    public async Task PinLoginAsync()
    {
        IsBusy = true;
        try
        {
            var auth = await _api.PinLoginAsync(PinCode);
            CurrentUser = auth.User;
            await LoadCapabilitiesAndRouteAsync();
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    public async Task CompleteOnboardingAsync()
    {
        IsBusy = true;
        try
        {
            await _api.UpdateSettingsAsync(
            [
                new SettingItemDto("restaurant_name", $"\"{RestaurantName.Trim()}\"", "general"),
                new SettingItemDto("restaurant_phone", $"\"{RestaurantPhone.Trim()}\"", "general"),
                new SettingItemDto("tax_rate", string.IsNullOrWhiteSpace(TaxRateInput) ? "10" : TaxRateInput.Trim(), "tax"),
                new SettingItemDto("onboarding_completed", "true", "general")
            ]);

            if (!string.IsNullOrWhiteSpace(NewAdminPassword) && !string.IsNullOrWhiteSpace(Password))
                await _api.ChangePasswordAsync(Password, NewAdminPassword);

            await LoadCapabilitiesAndRouteAsync();
            StatusMessage = "راه‌اندازی اولیه با موفقیت انجام شد.";
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    public async Task RefreshWorkspaceAsync()
    {
        IsBusy = true;
        try
        {
            CurrentShift = await _api.GetCurrentShiftAsync();
            Dashboard = await _api.GetDashboardAsync();
            await ExecutiveDashboard.LoadAsync();
            ReplaceCollection(Categories, await _api.GetCategoriesAsync());
            ReplaceCollection(MenuItems, await _api.GetMenuItemsAsync());
            ApplyMenuFilter();
            ReplaceCollection(Tables, await _api.GetTablesAsync());
            ReplaceCollection(ActiveOrders, await _api.GetActiveOrdersAsync());
            ReplaceCollection(Customers, await _api.SearchCustomersAsync());
            ReplaceCollection(BankAccounts, await _api.GetBankAccountsAsync());
            ReplaceCollection(Expenses, await _api.GetExpensesAsync());
            ReplaceCollection(Printers, await _api.GetPrintersAsync());
            ReplaceCollection(PosProviders, await _api.GetPosProvidersAsync());
            ReplaceCollection(Backups, await _api.GetBackupsAsync());

            if (ShowInventory) ReplaceCollection(InventoryItems, await _api.GetInventoryItemsAsync());
            if (ShowPurchasing) ReplaceCollection(Suppliers, await _api.GetSuppliersAsync());
            if (ShowHr) ReplaceCollection(Employees, await _api.GetEmployeesAsync());

            StatusMessage = "اطلاعات بروزرسانی شد.";
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    public async Task OpenShiftAsync()
    {
        try
        {
            CurrentShift = await _api.OpenShiftAsync(OpeningCashInput, "شروع شیفت");
            StatusMessage = "شیفت صندوق با موفقیت باز شد.";
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
    }

    [RelayCommand]
    public async Task CloseShiftAsync()
    {
        try
        {
            CurrentShift = await _api.CloseShiftAsync(ActualCashCloseInput, ActualPosCloseInput, "بستن شیفت");
            StatusMessage = $"شیفت بسته شد — مغایرت نقد: {CurrentShift.CashVariance} ریال | مغایرت کارتخوان: {CurrentShift.PosVariance} ریال";
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
    }

    [RelayCommand]
    public async Task CreateTakeawayOrderAsync()
    {
        try
        {
            SelectedOrder = await _api.CreateOrderAsync(new CreateOrderRequest("Takeaway"));
            await RefreshWorkspaceAsync();
            StatusMessage = $"سفارش #{SelectedOrder.OrderNumber} ایجاد شد.";
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
    }

    [RelayCommand]
    public async Task AddMenuItemToSelectedOrderAsync(MenuItemDto? item)
    {
        if (item is null) return;
        try
        {
            if (SelectedOrder is null)
                SelectedOrder = await _api.CreateOrderAsync(new CreateOrderRequest("Takeaway"));

            SelectedOrder = await _api.AddOrderItemAsync(SelectedOrder.Id, new AddOrderItemRequest(item.Id, 1m));
            StatusMessage = $"«{item.Name}» به سفارش #{SelectedOrder.OrderNumber} اضافه شد.";
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
    }

    [RelayCommand]
    public async Task SendSelectedOrderToKitchenAsync()
    {
        if (SelectedOrder is null) return;
        try
        {
            var res = await _api.SendToKitchenAsync(SelectedOrder.Id);
            StatusMessage = $"{res.DispatchedItems.Count} قلم جدید به آشپزخانه ارسال شد.";
            await RefreshWorkspaceAsync();
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
    }

    [RelayCommand]
    public async Task SplitSelectedOrderEqualAsync()
    {
        if (SelectedOrder is null || EqualSplitPersons < 2) return;
        try
        {
            var groups = Enumerable.Range(1, EqualSplitPersons).Select(i => new SplitGroupInputDto($"نفر {i}")).ToList();
            SelectedOrder = await _api.ApplySplitAsync(SelectedOrder.Id, new SplitOrderRequest("Equal", groups));
            StatusMessage = $"فاکتور به‌صورت دونگی بین {EqualSplitPersons} نفر تقسیم شد.";
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
    }

    [RelayCommand]
    public async Task SettleSelectedOrderCashAsync()
    {
        if (SelectedOrder is null) return;
        try
        {
            var remaining = SelectedOrder.TotalAmount - SelectedOrder.PaidAmount;
            await _api.SettleOrderAsync(new SettleOrderRequest(
                [SelectedOrder.Id],
                Payments: [new SettlementPaymentInput("Cash", remaining)]));
            StatusMessage = $"سفارش #{SelectedOrder.OrderNumber} با موفقیت تسویه شد.";
            SelectedOrder = null;
            await RefreshWorkspaceAsync();
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
    }

    [RelayCommand]
    public async Task AddCustomerAsync()
    {
        if (string.IsNullOrWhiteSpace(NewCustomerName) || string.IsNullOrWhiteSpace(NewCustomerPhone)) return;
        try
        {
            await _api.CreateCustomerAsync(new UpsertCustomerRequest(NewCustomerName, NewCustomerPhone));
            NewCustomerName = string.Empty;
            NewCustomerPhone = string.Empty;
            await RefreshWorkspaceAsync();
            StatusMessage = "مشتری جدید ثبت شد.";
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
    }

    [RelayCommand]
    public async Task CreateBackupNowAsync()
    {
        try
        {
            var bk = await _api.CreateBackupNowAsync();
            Backups.Insert(0, bk);
            StatusMessage = $"فایل پشتیبان «{bk.FileName}» با موفقیت ایجاد شد.";
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
    }

    private async Task LoadCapabilitiesAndRouteAsync()
    {
        Capabilities = await _api.GetCapabilitiesAsync();
        OnPropertyChanged(nameof(ShowInventory));
        OnPropertyChanged(nameof(ShowPurchasing));
        OnPropertyChanged(nameof(ShowHr));
        OnPropertyChanged(nameof(ShowCloudSync));

        CurrentScreen = Capabilities.OnboardingCompleted ? AppScreen.Shell : AppScreen.Onboarding;
        StatusMessage = $"خوش آمدید، {CurrentUser?.FullName}";
        if (CurrentScreen == AppScreen.Shell)
            await RefreshWorkspaceAsync();
    }

    private static void ReplaceCollection<T>(ObservableCollection<T> target, IReadOnlyList<T> source)
    {
        target.Clear();
        foreach (var item in source) target.Add(item);
    }
}
