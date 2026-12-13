using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Services;

namespace Supermarket.WPF.ViewModels.Admin;

public sealed class DashboardViewModel : ObservableObject, IDisposable
{
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");
    private const double MaxChartBarHeight = 140.0;

    private readonly StatisticsService _statisticsService;
    private CancellationTokenSource? _loadCts;
    private long _requestSequence;
    private bool _disposed;

    private DashboardPeriod _selectedPeriod = DashboardPeriod.Today;
    private DashboardSummaryDto? _summary;
    private bool _isLoading;
    private string? _errorMessage;

    public DashboardPeriod SelectedPeriod
    {
        get => _selectedPeriod;
        private set
        {
            if (SetProperty(ref _selectedPeriod, value))
            {
                OnPropertyChanged(nameof(IsTodaySelected));
                OnPropertyChanged(nameof(IsLast7DaysSelected));
                OnPropertyChanged(nameof(IsLast30DaysSelected));
            }
        }
    }

    public bool IsTodaySelected => SelectedPeriod == DashboardPeriod.Today;
    public bool IsLast7DaysSelected => SelectedPeriod == DashboardPeriod.Last7Days;
    public bool IsLast30DaysSelected => SelectedPeriod == DashboardPeriod.Last30Days;

    public DashboardSummaryDto? Summary
    {
        get => _summary;
        private set
        {
            if (SetProperty(ref _summary, value))
            {
                OnPropertyChanged(nameof(HasSummary));
                OnPropertyChanged(nameof(IsEmptyState));
                OnPropertyChanged(nameof(DateRangeText));
                OnPropertyChanged(nameof(TotalOrdersText));
                OnPropertyChanged(nameof(PendingOrdersText));
                OnPropertyChanged(nameof(ActiveProductsText));
                OnPropertyChanged(nameof(RevenueText));
                OnPropertyChanged(nameof(OutOfStockCountText));
                OnPropertyChanged(nameof(LowStockCountText));
                OnPropertyChanged(nameof(HasLowStockProducts));
                OnPropertyChanged(nameof(HasTopSellingProducts));
                OnPropertyChanged(nameof(HasRecentOrders));
                OnPropertyChanged(nameof(ChartItems));
                OnPropertyChanged(nameof(TopSellingItems));
                OnPropertyChanged(nameof(RecentOrderItems));
            }
        }
    }

    public bool HasSummary => Summary is not null;

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool IsEmptyState => Summary is not null && Summary.TotalOrders == 0 && Summary.Revenue == 0m;

    public string DateRangeText => Summary is null
        ? "—"
        : Summary.StartDate == Summary.EndDate
            ? Summary.StartDate.ToString("dd/MM/yyyy", ViCulture)
            : $"{Summary.StartDate.ToString("dd/MM/yyyy", ViCulture)} – {Summary.EndDate.ToString("dd/MM/yyyy", ViCulture)}";

    public string TotalOrdersText => Summary is null ? "—" : Summary.TotalOrders.ToString("#,##0", ViCulture);
    public string PendingOrdersText => Summary is null ? "—" : Summary.PendingOrders.ToString("#,##0", ViCulture);
    public string ActiveProductsText => Summary is null ? "—" : Summary.ActiveProducts.ToString("#,##0", ViCulture);
    public string RevenueText => Summary is null ? "—" : FormatVnd(Summary.Revenue);
    public string OutOfStockCountText => Summary is null ? "—" : Summary.OutOfStockProductCount.ToString("#,##0", ViCulture);
    public string LowStockCountText => Summary is null ? "—" : Summary.LowStockProductCount.ToString("#,##0", ViCulture);

    public bool HasLowStockProducts => Summary is { LowStockProducts.Count: > 0 };
    public bool HasTopSellingProducts => Summary is { TopSellingProducts.Count: > 0 };
    public bool HasRecentOrders => Summary is { RecentOrders.Count: > 0 };

    public IReadOnlyList<DailyRevenueChartItem> ChartItems => BuildChartItems(Summary?.DailyRevenue);

    public IReadOnlyList<TopSellingDisplayItem> TopSellingItems => Summary?.TopSellingProducts
        .Select(item => new TopSellingDisplayItem(
            item.ProductId,
            item.ProductNameSnapshot,
            item.TotalQuantitySold,
            FormatVnd(item.TotalRevenue)))
        .ToArray() ?? [];

    public IReadOnlyList<RecentOrderDisplayItem> RecentOrderItems => Summary?.RecentOrders
        .Select(order => new RecentOrderDisplayItem(
            order.OrderId,
            $"#{order.OrderId}",
            order.CustomerFullName,
            order.OrderDate.ToString("dd/MM/yyyy HH:mm", ViCulture),
            FormatVnd(order.TotalAmount),
            FormatOrderStatus(order.Status)))
        .ToArray() ?? [];

    public IAsyncRelayCommand ReloadCommand { get; }
    public IAsyncRelayCommand<DashboardPeriod> SelectPeriodCommand { get; }

    public DashboardViewModel(StatisticsService statisticsService)
    {
        _statisticsService = statisticsService ?? throw new ArgumentNullException(nameof(statisticsService));
        ReloadCommand = new AsyncRelayCommand(() => LoadAsync(CancellationToken.None), () => !_disposed);
        SelectPeriodCommand = new AsyncRelayCommand<DashboardPeriod>(
            period => SelectPeriodAsync(period, CancellationToken.None),
            _ => !_disposed);
    }

    public Task SelectPeriodAsync(DashboardPeriod period, CancellationToken cancellationToken = default)
    {
        if (_disposed) return Task.CompletedTask;
        SelectedPeriod = period;
        return LoadAsync(cancellationToken);
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed) return;

        var requestId = Interlocked.Increment(ref _requestSequence);
        var previousCts = _loadCts;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loadCts = cts;
        previousCts?.Cancel();

        IsLoading = true;
        ErrorMessage = null;

        try
        {
            var result = await _statisticsService.GetDashboardAsync(SelectedPeriod, cts.Token);
            if (_disposed || requestId != Volatile.Read(ref _requestSequence) || cts.IsCancellationRequested)
                return;

            Summary = result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // Hủy do chuyển bộ lọc hoặc Dispose ViewModel; không hiển thị lỗi.
        }
        catch (Exception ex) when (ex is StatisticsAuthorizationException or StatisticsValidationException or InvalidOperationException)
        {
            if (!_disposed && requestId == Volatile.Read(ref _requestSequence))
                ErrorMessage = ex.Message;
        }
        catch (Exception)
        {
            // Fallback cho lỗi bất thường ngoài dự kiến để không bỏ sót lỗi và không lộ chi tiết kỹ thuật.
            if (!_disposed && requestId == Volatile.Read(ref _requestSequence))
                ErrorMessage = "Không thể tải dữ liệu Dashboard. Vui lòng thử lại.";
        }
        finally
        {
            if (requestId == Volatile.Read(ref _requestSequence))
                IsLoading = false;

            if (ReferenceEquals(_loadCts, cts))
                _loadCts = null;

            cts.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        ReloadCommand.NotifyCanExecuteChanged();
        SelectPeriodCommand.NotifyCanExecuteChanged();
    }

    private static IReadOnlyList<DailyRevenueChartItem> BuildChartItems(IReadOnlyList<DailyRevenuePointDto>? points)
    {
        if (points is null || points.Count == 0)
            return [];

        var maxRevenue = points.Max(p => p.Revenue);
        return points.Select(point =>
        {
            var height = maxRevenue > 0m && point.Revenue > 0m
                ? Math.Max(6.0, (double)(point.Revenue / maxRevenue) * MaxChartBarHeight)
                : 2.0;
            var formatted = FormatVnd(point.Revenue);
            return new DailyRevenueChartItem(
                point.Date.ToString("dd/MM", ViCulture),
                formatted,
                height,
                $"{point.Date.ToString("dd/MM/yyyy", ViCulture)}: {formatted}");
        }).ToArray();
    }

    private static string FormatVnd(decimal amount) => $"{amount.ToString("#,##0", ViCulture)} ₫";

    private static string FormatOrderStatus(OrderStatus status) => status switch
    {
        OrderStatus.Pending => "Chờ xử lý",
        OrderStatus.Confirmed => "Đã xác nhận",
        OrderStatus.Completed => "Hoàn tất",
        _ => status.ToString()
    };

    public sealed record DailyRevenueChartItem(string DateLabel, string RevenueText, double BarHeight, string TooltipText);
    public sealed record TopSellingDisplayItem(int ProductId, string ProductNameSnapshot, int TotalQuantitySold, string RevenueText);
    public sealed record RecentOrderDisplayItem(int OrderId, string OrderCode, string CustomerFullName, string OrderDateText, string TotalAmountText, string StatusText);
}
