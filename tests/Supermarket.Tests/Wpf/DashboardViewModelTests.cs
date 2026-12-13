using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Services;
using Supermarket.WPF.Navigation;
using Supermarket.WPF.ViewModels.Admin;
using Supermarket.WPF.ViewModels.Customer;

namespace Supermarket.Tests.Wpf;

public sealed class DashboardViewModelTests
{
    [Xunit.Fact]
    public void AdminOpensDashboardAndCustomerCannotNavigateToDashboard()
    {
        var session = new UserSession();
        var navigation = new NavigationService(session);
        var dialogs = new StubDialogService();
        var repo = new FakeStatisticsRepository();
        var statsService = new StatisticsService(repo, session);
        using var dashboard = new DashboardViewModel(statsService);

        session.SetUser(new SessionUser(1, "admin01", "Admin", UserRole.Admin));
        navigation.EnterSession();
        using var adminShell = new AdminShellViewModel(navigation, dialogs, session, dashboard);
        Xunit.Assert.Same(dashboard, adminShell.CurrentPageViewModel);

        adminShell.LogoutCommand.Execute(null);
        session.SetUser(new SessionUser(2, "customer01", "Customer", UserRole.Customer));
        navigation.EnterSession();
        using var customerShell = new CustomerShellViewModel(navigation, dialogs, session);
        Xunit.Assert.Null(customerShell.CurrentPageViewModel);
        Xunit.Assert.Throws<InvalidOperationException>(() => navigation.NavigateTo(PageRoute.AdminDashboard));
    }

    [Xunit.Fact]
    public async Task LoadPopulatesDashboardSummaryAndFormattedProperties()
    {
        var repo = new FakeStatisticsRepository();
        var vm = CreateViewModel(repo, UserRole.Admin);

        await vm.LoadAsync(Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.False(vm.IsLoading);
        Xunit.Assert.False(vm.HasError);
        Xunit.Assert.True(vm.HasSummary);
        Xunit.Assert.False(vm.IsEmptyState);
        Xunit.Assert.Equal("150.000 ₫", vm.RevenueText);
        Xunit.Assert.Equal("3", vm.TotalOrdersText);
        Xunit.Assert.Equal("1", vm.PendingOrdersText);
        Xunit.Assert.Equal("12", vm.ActiveProductsText);
        Xunit.Assert.Equal("1", vm.OutOfStockCountText);
        Xunit.Assert.Single(vm.ChartItems);
        Xunit.Assert.Single(vm.TopSellingItems);
        Xunit.Assert.Single(vm.RecentOrderItems);
        Xunit.Assert.True(vm.HasLowStockProducts);
    }

    [Xunit.Theory]
    [Xunit.InlineData(DashboardPeriod.Today)]
    [Xunit.InlineData(DashboardPeriod.Last7Days)]
    [Xunit.InlineData(DashboardPeriod.Last30Days)]
    public async Task SelectPeriodCommandLoadsRequestedPeriod(DashboardPeriod period)
    {
        var repo = new FakeStatisticsRepository();
        var vm = CreateViewModel(repo, UserRole.Admin);

        await vm.SelectPeriodCommand.ExecuteAsync(period);

        Xunit.Assert.Equal(period, vm.SelectedPeriod);
        Xunit.Assert.Equal(period, repo.LastPeriod);
        Xunit.Assert.Equal(period, vm.Summary!.Period);
    }

    [Xunit.Fact]
    public async Task ReloadCommandRefreshesCurrentPeriod()
    {
        var repo = new FakeStatisticsRepository();
        var vm = CreateViewModel(repo, UserRole.Admin);
        await vm.SelectPeriodCommand.ExecuteAsync(DashboardPeriod.Last7Days);

        await vm.ReloadCommand.ExecuteAsync(null);

        Xunit.Assert.Equal(2, repo.CallCount);
        Xunit.Assert.Equal(DashboardPeriod.Last7Days, repo.LastPeriod);
    }

    [Xunit.Fact]
    public async Task LoadingStateIsTrueWhileAwaitingRepositoryAndFalseAfterCompletion()
    {
        var gate = new TaskCompletionSource<DashboardSummaryDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var repo = new FakeStatisticsRepository((_, _) => gate.Task);
        var vm = CreateViewModel(repo, UserRole.Admin);

        var loadTask = vm.LoadAsync(Xunit.TestContext.Current.CancellationToken);
        Xunit.Assert.True(vm.IsLoading);

        gate.SetResult(CreateSummary(DashboardPeriod.Today));
        await loadTask;

        Xunit.Assert.False(vm.IsLoading);
        Xunit.Assert.NotNull(vm.Summary);
    }

    [Xunit.Fact]
    public async Task ErrorAndInvalidSessionStatesSetHelpfulErrorMessage()
    {
        var repo = new FakeStatisticsRepository((_, _) =>
            Task.FromException<DashboardSummaryDto>(new InvalidOperationException("Không thể kết nối cơ sở dữ liệu.")));
        var session = new UserSession();
        session.SetUser(new SessionUser(1, "admin01", "Admin", UserRole.Admin));
        using var vm = new DashboardViewModel(new StatisticsService(repo, session));

        await vm.LoadAsync(Xunit.TestContext.Current.CancellationToken);
        Xunit.Assert.True(vm.HasError);
        Xunit.Assert.Equal("Không thể kết nối cơ sở dữ liệu.", vm.ErrorMessage);
        Xunit.Assert.False(vm.IsLoading);

        session.Clear();
        await vm.LoadAsync(Xunit.TestContext.Current.CancellationToken);
        Xunit.Assert.True(vm.HasError);
        Xunit.Assert.Contains("Admin", vm.ErrorMessage);
        Xunit.Assert.False(vm.IsLoading);
    }

    [Xunit.Fact]
    public async Task EmptyStateSetsIsEmptyStateWhileKeepingProductAndLowStockZones()
    {
        var emptySummary = new DashboardSummaryDto(
            Period: DashboardPeriod.Today,
            StartDate: new DateOnly(2026, 12, 13),
            EndDate: new DateOnly(2026, 12, 13),
            TotalOrders: 0,
            PendingOrders: 0,
            ActiveProducts: 8,
            Revenue: 0m,
            LowStockProductCount: 1,
            OutOfStockProductCount: 2,
            DailyRevenue: [new DailyRevenuePointDto(new DateOnly(2026, 12, 13), 0m)],
            LowStockProducts: [new LowStockProductDto(4, "Apple", "Fruit", 2)],
            TopSellingProducts: [],
            RecentOrders: []);
        var repo = new FakeStatisticsRepository((_, _) => Task.FromResult(emptySummary));
        var vm = CreateViewModel(repo, UserRole.Admin);

        await vm.LoadAsync(Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.True(vm.IsEmptyState);
        Xunit.Assert.Equal("8", vm.ActiveProductsText);
        Xunit.Assert.True(vm.HasLowStockProducts);
        Xunit.Assert.False(vm.HasTopSellingProducts);
        Xunit.Assert.False(vm.HasRecentOrders);
    }

    [Xunit.Fact]
    public async Task StaleRequestDoesNotOverwriteNewerPeriodResult()
    {
        var firstGate = new TaskCompletionSource<DashboardSummaryDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondGate = new TaskCompletionSource<DashboardSummaryDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var call = 0;
        var repo = new FakeStatisticsRepository((period, _) =>
            Interlocked.Increment(ref call) == 1 ? firstGate.Task : secondGate.Task);
        var vm = CreateViewModel(repo, UserRole.Admin);

        var firstLoad = vm.SelectPeriodAsync(DashboardPeriod.Today, Xunit.TestContext.Current.CancellationToken);
        var secondLoad = vm.SelectPeriodAsync(DashboardPeriod.Last30Days, Xunit.TestContext.Current.CancellationToken);

        var expected = CreateSummary(DashboardPeriod.Last30Days, revenue: 999000m);
        secondGate.SetResult(expected);
        await secondLoad;

        firstGate.SetResult(CreateSummary(DashboardPeriod.Today, revenue: 111000m));
        await firstLoad;

        Xunit.Assert.Equal(DashboardPeriod.Last30Days, vm.SelectedPeriod);
        Xunit.Assert.Same(expected, vm.Summary);
        Xunit.Assert.False(vm.IsLoading);
    }

    [Xunit.Fact]
    public async Task UnexpectedExceptionSetsFriendlyFallbackErrorAndResetsLoading()
    {
        var repo = new FakeStatisticsRepository((_, _) =>
            Task.FromException<DashboardSummaryDto>(new InvalidDataException("Raw internal DB column error")));
        using var vm = CreateViewModel(repo, UserRole.Admin);

        await vm.LoadAsync(Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.True(vm.HasError);
        Xunit.Assert.Equal("Không thể tải dữ liệu Dashboard. Vui lòng thử lại.", vm.ErrorMessage);
        Xunit.Assert.False(vm.IsLoading);
    }

    [Xunit.Fact]
    public async Task ExternalCancellationStillPropagatesOperationCanceledException()
    {
        var repo = new FakeStatisticsRepository((_, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(CreateSummary(DashboardPeriod.Today));
        });
        using var vm = CreateViewModel(repo, UserRole.Admin);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Xunit.Assert.ThrowsAnyAsync<OperationCanceledException>(() => vm.LoadAsync(cts.Token));

        Xunit.Assert.False(vm.HasError);
        Xunit.Assert.False(vm.IsLoading);
    }

    private static DashboardViewModel CreateViewModel(FakeStatisticsRepository repo, UserRole role)
    {
        var session = new UserSession();
        session.SetUser(new SessionUser(1, "user01", "Test User", role));
        return new DashboardViewModel(new StatisticsService(repo, session));
    }

    private static DashboardSummaryDto CreateSummary(DashboardPeriod period, decimal revenue = 150000m) => new(
        Period: period,
        StartDate: new DateOnly(2026, 12, 13),
        EndDate: new DateOnly(2026, 12, 13),
        TotalOrders: 3,
        PendingOrders: 1,
        ActiveProducts: 12,
        Revenue: revenue,
        LowStockProductCount: 1,
        OutOfStockProductCount: 1,
        DailyRevenue: [new DailyRevenuePointDto(new DateOnly(2026, 12, 13), revenue)],
        LowStockProducts: [new LowStockProductDto(4, "Apple", "Fruit", 2)],
        TopSellingProducts: [new TopSellingProductDto(4, "Apple", 5, revenue)],
        RecentOrders: [new RecentOrderDto(10, 2, "Customer", new DateTime(2026, 12, 13, 10, 0, 0), 50000m, OrderStatus.Completed)]);

    private sealed class FakeStatisticsRepository(
        Func<DashboardPeriod, CancellationToken, Task<DashboardSummaryDto>>? handler = null) : IStatisticsRepository
    {
        public int CallCount { get; private set; }
        public DashboardPeriod LastPeriod { get; private set; }

        public Task<DashboardSummaryDto> GetDashboardAsync(
            DashboardPeriod period,
            DateOnly? referenceDate = null,
            int topProductsLimit = 5,
            int recentOrdersLimit = 5,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastPeriod = period;
            if (handler is not null)
                return handler(period, cancellationToken);
            return Task.FromResult(CreateSummary(period));
        }
    }

    private sealed class StubDialogService : IDialogService
    {
        public bool Confirm(string title, string message) => false;
        public void ShowError(string title, string message) { }
        public void CloseOpenDialogs() { }
    }
}
