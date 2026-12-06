using System.Net.Http;
using System.Windows;
using Aria.Desktop.Client;
using Aria.Desktop.ViewModels;

namespace Aria.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();
        var http = new HttpClient { BaseAddress = new Uri("http://localhost:5080") };
        _vm = new MainViewModel(new AriaApiClient(http));
        DataContext = _vm;
        Loaded += async (_, _) => await _vm.InitializeAsync();
    }
}
