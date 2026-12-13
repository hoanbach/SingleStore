using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;

namespace Supermarket.Core.Interfaces;

public interface IStatisticsRepository
{
    /// <summary>
    /// Tổng hợp số liệu Dashboard theo kỳ lọc (Today / 7 ngày / 30 ngày).
    /// Doanh thu và top bán chạy chỉ tính đơn Completed theo Orders.OrderDate.
    /// </summary>
    Task<DashboardSummaryDto> GetDashboardAsync(
        DashboardPeriod period,
        DateOnly? referenceDate = null,
        int topProductsLimit = 5,
        int recentOrdersLimit = 5,
        CancellationToken cancellationToken = default);
}
