using Aria.Contracts.Business;
using Aria.Desktop.Client;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace Aria.Desktop.ViewModels;

public sealed partial class ExecutiveDashboardViewModel(AriaApiClient api) : ObservableObject
{
    private static readonly SKColor Emerald = SKColor.Parse("#0B9A3E");
    private static readonly SKColor SoftMint = SKColor.Parse("#440B9A3E");
    private static readonly SKColor Amber = SKColor.Parse("#F5C443");
    private static readonly SKColor Blue = SKColor.Parse("#2563EB");
    private static readonly SKColor Purple = SKColor.Parse("#7C3AED");
    private static readonly SKColor Coral = SKColor.Parse("#EF4444");
    private static readonly SKColor Teal = SKColor.Parse("#0D9488");

    [ObservableProperty] private int _selectedDays = 7;
    [ObservableProperty] private ExecutiveDashboardDto? _data;

    // 7 LiveCharts2 Interactive Chart Series + Axes
    [ObservableProperty] private ISeries[] _dailySalesSeries = [];
    [ObservableProperty] private Axis[] _dailySalesXAxes = [];

    [ObservableProperty] private ISeries[] _hourlyPeakSeries = [];
    [ObservableProperty] private Axis[] _hourlyPeakXAxes = [];

    [ObservableProperty] private ISeries[] _paymentMixSeries = [];
    [ObservableProperty] private ISeries[] _orderTypeMixSeries = [];

    [ObservableProperty] private ISeries[] _topItemsSeries = [];
    [ObservableProperty] private Axis[] _topItemsYAxes = [];

    [ObservableProperty] private ISeries[] _categorySalesSeries = [];
    [ObservableProperty] private Axis[] _categorySalesXAxes = [];

    [ObservableProperty] private ISeries[] _revenueVsExpenseSeries = [];
    [ObservableProperty] private Axis[] _revenueVsExpenseXAxes = [];

    [RelayCommand]
    public async Task LoadRangeAsync(string daysParam)
    {
        if (int.TryParse(daysParam, out var d))
            SelectedDays = d;
        await LoadAsync();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var dto = await api.GetExecutiveDashboardAsync(SelectedDays);
        Data = dto;

        // 1. Daily Sales Trend (Smooth Emerald Area/Line Chart in Toman)
        DailySalesSeries =
        [
            new LineSeries<double>
            {
                Name = "فروش روزانه (تومان)",
                Values = dto.DailySalesTrend.Select(p => p.Value / 10.0).ToArray(),
                Stroke = new SolidColorPaint(Emerald, 3),
                Fill = new SolidColorPaint(SoftMint),
                GeometryFill = new SolidColorPaint(SKColors.White),
                GeometryStroke = new SolidColorPaint(Emerald, 2.5f),
                GeometrySize = 8,
                LineSmoothness = 0.65
            }
        ];
        DailySalesXAxes = [new Axis { Labels = dto.DailySalesTrend.Select(p => p.Label).ToArray(), TextSize = 11 }];

        // 2. Hourly Peak Sales (Amber/Emerald Column Chart)
        HourlyPeakSeries =
        [
            new ColumnSeries<double>
            {
                Name = "فروش ساعتی (تومان)",
                Values = dto.HourlyPeakSales.Select(p => p.Value / 10.0).ToArray(),
                Fill = new SolidColorPaint(Emerald),
                Rx = 6,
                Ry = 6
            }
        ];
        HourlyPeakXAxes = [new Axis { Labels = dto.HourlyPeakSales.Select(p => p.Label).ToArray(), TextSize = 10 }];

        // 3. Payment Methods Mix (Donut Chart)
        var payColors = new[] { Emerald, Blue, Amber, Purple };
        PaymentMixSeries = dto.PaymentMethodMix.Select((p, idx) => (ISeries)new PieSeries<double>
        {
            Name = p.Label,
            Values = new[] { p.Value / 10.0 },
            InnerRadius = 55,
            Fill = new SolidColorPaint(payColors[idx % payColors.Length])
        }).ToArray();

        // 4. Order Types Mix (Donut Chart)
        var typeColors = new[] { Teal, Amber, Blue };
        OrderTypeMixSeries = dto.OrderTypeMix.Select((p, idx) => (ISeries)new PieSeries<double>
        {
            Name = p.Label,
            Values = new[] { p.Value / 10.0 },
            InnerRadius = 55,
            Fill = new SolidColorPaint(typeColors[idx % typeColors.Length])
        }).ToArray();

        // 5. Top 10 Selling Items (Horizontal RowBar Chart)
        var topRev = dto.TopSellingItems.Reverse().ToList();
        TopItemsSeries =
        [
            new RowSeries<double>
            {
                Name = "فروش (تومان)",
                Values = topRev.Select(p => p.Value / 10.0).ToArray(),
                Fill = new SolidColorPaint(Emerald),
                Rx = 6,
                Ry = 6
            }
        ];
        TopItemsYAxes = [new Axis { Labels = topRev.Select(p => p.Label).ToArray(), TextSize = 11 }];

        // 6. Sales by Menu Category (Column Chart)
        CategorySalesSeries =
        [
            new ColumnSeries<double>
            {
                Name = "فروش دسته‌بندی (تومان)",
                Values = dto.SalesByCategory.Select(p => p.Value / 10.0).ToArray(),
                Fill = new SolidColorPaint(Purple),
                Rx = 8,
                Ry = 8
            }
        ];
        CategorySalesXAxes = [new Axis { Labels = dto.SalesByCategory.Select(p => p.Label).ToArray(), TextSize = 11 }];

        // 7. Revenue vs Expenses (Grouped Column Chart)
        RevenueVsExpenseSeries =
        [
            new ColumnSeries<double>
            {
                Name = "درآمد فروش (تومان)",
                Values = dto.RevenueVsExpenses.Select(p => p.Revenue / 10.0).ToArray(),
                Fill = new SolidColorPaint(Emerald),
                Rx = 5,
                Ry = 5
            },
            new ColumnSeries<double>
            {
                Name = "هزینه‌ها (تومان)",
                Values = dto.RevenueVsExpenses.Select(p => p.Expense / 10.0).ToArray(),
                Fill = new SolidColorPaint(Coral),
                Rx = 5,
                Ry = 5
            }
        ];
        RevenueVsExpenseXAxes = [new Axis { Labels = dto.RevenueVsExpenses.Select(p => p.Label).ToArray(), TextSize = 11 }];
    }
}
