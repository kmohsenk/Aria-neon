namespace Aria.Contracts.Business;

public sealed record ChartPointDto(string Label, long Value, int Count = 0);
public sealed record RevenueExpensePointDto(string Label, long Revenue, long Expense);

public sealed record ExecutiveDashboardDto(
    int Days,
    DateOnly FromDate,
    DateOnly ToDate,
    // 6 Executive KPIs
    long NetSales,
    decimal SalesGrowthPercent,
    int OrderCount,
    long AverageTicket,
    long OperatingProfit,
    long VatCollected,
    long TotalDiscountsAndVoids,
    int OpenOrdersCount,
    int OccupiedTablesCount,
    // 7 Chart Datasets
    IReadOnlyList<ChartPointDto> DailySalesTrend,
    IReadOnlyList<ChartPointDto> HourlyPeakSales,
    IReadOnlyList<ChartPointDto> PaymentMethodMix,
    IReadOnlyList<ChartPointDto> OrderTypeMix,
    IReadOnlyList<ChartPointDto> TopSellingItems,
    IReadOnlyList<ChartPointDto> SalesByCategory,
    IReadOnlyList<RevenueExpensePointDto> RevenueVsExpenses);
