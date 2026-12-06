using Aria.Contracts.Auth;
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

    public MainViewModel(AriaApiClient api)
    {
        _api = api;
    }

    [ObservableProperty] private AppScreen _currentScreen = AppScreen.Login;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _isBusy;

    // License Activation
    [ObservableProperty] private string _hardwareFingerprint = string.Empty;
    [ObservableProperty] private string _offlineRequestCode = string.Empty;
    [ObservableProperty] private string _offlineLicenseBlob = string.Empty;
    [ObservableProperty] private string _onlineLicenseKey = string.Empty;

    // Login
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

    // Capability-driven optional module visibility
    public bool ShowInventory => Capabilities?.License.EnabledModules.Contains("Inventory") == true;
    public bool ShowPurchasing => Capabilities?.License.EnabledModules.Contains("Purchasing") == true;
    public bool ShowHr => Capabilities?.License.EnabledModules.Contains("HR") == true;
    public bool ShowCloudSync => Capabilities?.License.EnabledModules.Contains("CloudSync") == true;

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
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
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
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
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
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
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
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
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
            {
                await _api.ChangePasswordAsync(Password, NewAdminPassword);
            }

            await LoadCapabilitiesAndRouteAsync();
            StatusMessage = "راه‌اندازی اولیه با موفقیت انجام شد.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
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
    }
}
