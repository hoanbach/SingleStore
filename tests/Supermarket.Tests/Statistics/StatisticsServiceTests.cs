using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Services;

namespace Supermarket.Tests.Statistics;

public sealed class StatisticsServiceTests
{
    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task NullSessionIsRejectedBeforeRepositoryCall()
    {
        var repository = new FakeStatisticsRepository();
        var service = new StatisticsService(repository, new UserSession());

        await Xunit.Assert.ThrowsAsync<StatisticsAuthorizationException>(() =>
            service.GetDashboardAsync(DashboardPeriod.Today, Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(0, repository.CallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CustomerSessionIsRejectedBeforeRepositoryCall()
    {
        var repository = new FakeStatisticsRepository();
        var session = new UserSession();
        session.SetUser(new SessionUser(15, "customer01", "Customer", UserRole.Customer));
        var service = new StatisticsService(repository, session);

        await Xunit.Assert.ThrowsAsync<StatisticsAuthorizationException>(() =>
            service.GetDashboardAsync(DashboardPeriod.Today, Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(0, repository.CallCount);
    }

    [Xunit.Theory]
    [Xunit.Trait("Category", "Unit")]
    [Xunit.InlineData(0)]
    [Xunit.InlineData(-1)]
    public async Task InvalidAdminUserIdIsRejectedBeforeRepositoryCall(int invalidUserId)
    {
        var repository = new FakeStatisticsRepository();
        var session = new FakeUserSession(new SessionUser(invalidUserId, "admin01", "Admin", UserRole.Admin));
        var service = new StatisticsService(repository, session);

        await Xunit.Assert.ThrowsAsync<StatisticsAuthorizationException>(() =>
            service.GetDashboardAsync(DashboardPeriod.Today, Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(0, repository.CallCount);
    }

    [Xunit.Theory]
    [Xunit.Trait("Category", "Unit")]
    [Xunit.InlineData(DashboardPeriod.Today)]
    [Xunit.InlineData(DashboardPeriod.Last7Days)]
    [Xunit.InlineData(DashboardPeriod.Last30Days)]
    public async Task AdminCanGetDashboardForValidPeriodAndDelegatesExactArguments(DashboardPeriod period)
    {
        var expected = CreateSummary(period);
        var repository = new FakeStatisticsRepository { Result = expected };
        var service = CreateAdminService(repository);

        var actual = await service.GetDashboardAsync(period, Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Same(expected, actual);
        Xunit.Assert.Equal(1, repository.CallCount);
        Xunit.Assert.Equal(period, repository.LastPeriod);
        Xunit.Assert.Null(repository.LastReferenceDate);
        Xunit.Assert.Equal(5, repository.LastTopProductsLimit);
        Xunit.Assert.Equal(5, repository.LastRecentOrdersLimit);
    }

    [Xunit.Theory]
    [Xunit.Trait("Category", "Unit")]
    [Xunit.InlineData((DashboardPeriod)0)]
    [Xunit.InlineData((DashboardPeriod)99)]
    public async Task InvalidPeriodIsRejectedBeforeRepositoryCall(DashboardPeriod invalidPeriod)
    {
        var repository = new FakeStatisticsRepository();
        var service = CreateAdminService(repository);

        await Xunit.Assert.ThrowsAsync<StatisticsValidationException>(() =>
            service.GetDashboardAsync(invalidPeriod, Xunit.TestContext.Current.CancellationToken));

        Xunit.Assert.Equal(0, repository.CallCount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CancellationTokenIsForwardedAndOperationCanceledIsPropagated()
    {
        using var cts = new CancellationTokenSource();
        var repository = new FakeStatisticsRepository();
        var service = CreateAdminService(repository);

        await service.GetDashboardAsync(DashboardPeriod.Last7Days, cts.Token);
        Xunit.Assert.Equal(cts.Token, repository.LastCancellationToken);

        using var canceledCts = new CancellationTokenSource();
        canceledCts.Cancel();
        await Xunit.Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.GetDashboardAsync(DashboardPeriod.Last7Days, canceledCts.Token));
    }

    private static StatisticsService CreateAdminService(FakeStatisticsRepository repository)
    {
        var session = new UserSession();
        session.SetUser(new SessionUser(1, "admin01", "Admin", UserRole.Admin));
        return new StatisticsService(repository, session);
    }

    private static DashboardSummaryDto CreateSummary(DashboardPeriod period) => new(
        Period: period,
        StartDate: new DateOnly(2026, 12, 13),
        EndDate: new DateOnly(2026, 12, 13),
        TotalOrders: 3,
        PendingOrders: 1,
        ActiveProducts: 12,
        Revenue: 150.00m,
        LowStockProductCount: 2,
        OutOfStockProductCount: 1,
        DailyRevenue: [new DailyRevenuePointDto(new DateOnly(2026, 12, 13), 150.00m)],
        LowStockProducts: [new LowStockProductDto(4, "Apple", "Fruit", 2)],
        TopSellingProducts: [new TopSellingProductDto(4, "Apple", 5, 62.50m)],
        RecentOrders: [new RecentOrderDto(10, 2, "Customer", new DateTime(2026, 12, 13, 10, 0, 0), 50.00m, OrderStatus.Completed)]);

    private sealed class FakeUserSession(SessionUser? currentUser) : IUserSession
    {
        public SessionUser? CurrentUser { get; private set; } = currentUser;
        public void SetUser(SessionUser user) => CurrentUser = user;
        public void Clear() => CurrentUser = null;
    }

    private sealed class FakeStatisticsRepository : IStatisticsRepository
    {
        public int CallCount { get; private set; }
        public DashboardPeriod LastPeriod { get; private set; }
        public DateOnly? LastReferenceDate { get; private set; }
        public int LastTopProductsLimit { get; private set; }
        public int LastRecentOrdersLimit { get; private set; }
        public CancellationToken LastCancellationToken { get; private set; }
        public DashboardSummaryDto? Result { get; set; }

        public Task<DashboardSummaryDto> GetDashboardAsync(
            DashboardPeriod period,
            DateOnly? referenceDate = null,
            int topProductsLimit = 5,
            int recentOrdersLimit = 5,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            LastPeriod = period;
            LastReferenceDate = referenceDate;
            LastTopProductsLimit = topProductsLimit;
            LastRecentOrdersLimit = recentOrdersLimit;
            LastCancellationToken = cancellationToken;
            return Task.FromResult(Result ?? CreateSummary(period));
        }
    }
}
