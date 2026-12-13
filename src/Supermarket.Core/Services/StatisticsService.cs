using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;

namespace Supermarket.Core.Services;

public sealed class StatisticsService
{
    private const int TopProductsLimit = 5;
    private const int RecentOrdersLimit = 5;
    private readonly IStatisticsRepository _statistics;
    private readonly IUserSession _session;

    public StatisticsService(IStatisticsRepository statistics, IUserSession session)
    {
        _statistics = statistics ?? throw new ArgumentNullException(nameof(statistics));
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public Task<DashboardSummaryDto> GetDashboardAsync(DashboardPeriod period,
        CancellationToken cancellationToken = default)
    {
        RequireAdmin();
        if (!Enum.IsDefined(period))
            throw new StatisticsValidationException("Kỳ thống kê Dashboard không hợp lệ.", nameof(period));

        // Neo ngày chuẩn theo SQL Server (referenceDate = null) và dùng hạn mức Top 5 / Recent 5 đã duyệt.
        return _statistics.GetDashboardAsync(
            period,
            referenceDate: null,
            TopProductsLimit,
            RecentOrdersLimit,
            cancellationToken);
    }

    private void RequireAdmin()
    {
        var user = _session.CurrentUser;
        if (user is null || user.Role != UserRole.Admin || user.UserId <= 0)
            throw new StatisticsAuthorizationException();
    }
}
