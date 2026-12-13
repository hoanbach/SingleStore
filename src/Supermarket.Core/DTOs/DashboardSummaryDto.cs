using Supermarket.Core.Enums;

namespace Supermarket.Core.DTOs;

public sealed record DashboardSummaryDto(
    DashboardPeriod Period,
    DateOnly StartDate,
    DateOnly EndDate,
    int TotalOrders,
    int PendingOrders,
    int ActiveProducts,
    decimal Revenue,
    int LowStockProductCount,
    int OutOfStockProductCount,
    IReadOnlyList<DailyRevenuePointDto> DailyRevenue,
    IReadOnlyList<LowStockProductDto> LowStockProducts,
    IReadOnlyList<TopSellingProductDto> TopSellingProducts,
    IReadOnlyList<RecentOrderDto> RecentOrders);
