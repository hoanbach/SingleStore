using System.Data;
using Microsoft.Data.SqlClient;
using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Interfaces;
using Supermarket.Infrastructure.Data;

namespace Supermarket.Infrastructure.Repositories;

public sealed class StatisticsRepository : IStatisticsRepository
{
    private readonly Func<SqlConnectionFactory> _connectionFactory;

    public StatisticsRepository(Func<SqlConnectionFactory> connectionFactory) =>
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));

    public async Task<DashboardSummaryDto> GetDashboardAsync(
        DashboardPeriod period,
        DateOnly? referenceDate = null,
        int topProductsLimit = 5,
        int recentOrdersLimit = 5,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(period))
            throw new ArgumentOutOfRangeException(nameof(period));
        if (topProductsLimit <= 0)
            throw new ArgumentOutOfRangeException(nameof(topProductsLimit));
        if (recentOrdersLimit <= 0)
            throw new ArgumentOutOfRangeException(nameof(recentOrdersLimit));

        try
        {
            var factory = _connectionFactory();
            await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

            // Neo ngày chuẩn một lần duy nhất trên SQL Server để các metric dùng cùng mốc thời gian.
            var endDate = referenceDate ?? await ReadSqlCurrentDateAsync(connection, cancellationToken).ConfigureAwait(false);
            var startDate = period switch
            {
                DashboardPeriod.Today => endDate,
                DashboardPeriod.Last7Days => endDate.AddDays(-6),
                DashboardPeriod.Last30Days => endDate.AddDays(-29),
                _ => throw new ArgumentOutOfRangeException(nameof(period))
            };

            var startInclusive = startDate.ToDateTime(TimeOnly.MinValue);
            var endExclusive = endDate.AddDays(1).ToDateTime(TimeOnly.MinValue);

            var (totalOrders, pendingOrders, revenue) = await ReadOrderSummaryAsync(
                connection, startInclusive, endExclusive, cancellationToken).ConfigureAwait(false);

            var dailyRevenueMap = await ReadDailyRevenueMapAsync(
                connection, startInclusive, endExclusive, cancellationToken).ConfigureAwait(false);
            var dailyRevenue = BuildContinuousDailySeries(startDate, endDate, dailyRevenueMap);

            var (activeProducts, outOfStockCount) = await ReadProductSummaryAsync(
                connection, cancellationToken).ConfigureAwait(false);
            var lowStockProducts = await ReadLowStockProductsAsync(
                connection, cancellationToken).ConfigureAwait(false);

            var topSellingProducts = await ReadTopSellingProductsAsync(
                connection, startInclusive, endExclusive, topProductsLimit, cancellationToken).ConfigureAwait(false);
            var recentOrders = await ReadRecentOrdersAsync(
                connection, recentOrdersLimit, cancellationToken).ConfigureAwait(false);

            return new DashboardSummaryDto(
                Period: period,
                StartDate: startDate,
                EndDate: endDate,
                TotalOrders: totalOrders,
                PendingOrders: pendingOrders,
                ActiveProducts: activeProducts,
                Revenue: revenue,
                LowStockProductCount: lowStockProducts.Count,
                OutOfStockProductCount: outOfStockCount,
                DailyRevenue: dailyRevenue,
                LowStockProducts: lowStockProducts,
                TopSellingProducts: topSellingProducts,
                RecentOrders: recentOrders);
        }
        catch (SqlException exception)
        {
            throw new InvalidOperationException("Không thể hoàn tất truy vấn thống kê Dashboard.", exception);
        }
    }

    private static async Task<DateOnly> ReadSqlCurrentDateAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("SELECT CONVERT(DATE, SYSDATETIME());", connection);
        var scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return DateOnly.FromDateTime(Convert.ToDateTime(scalar));
    }

    private static async Task<(int TotalOrders, int PendingOrders, decimal Revenue)> ReadOrderSummaryAsync(
        SqlConnection connection, DateTime startInclusive, DateTime endExclusive, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT
                (SELECT COUNT(*)
                 FROM dbo.Orders
                 WHERE OrderDate >= @StartInclusive AND OrderDate < @EndExclusive) AS TotalOrders,
                (SELECT COUNT(*)
                 FROM dbo.Orders
                 WHERE Status = N'Pending') AS PendingOrders,
                (SELECT COALESCE(SUM(TotalAmount), 0)
                 FROM dbo.Orders
                 WHERE Status = N'Completed'
                   AND OrderDate >= @StartInclusive
                   AND OrderDate < @EndExclusive) AS Revenue;
            """, connection);
        AddDateBounds(command, startInclusive, endExclusive);

        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken)
            .ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return (0, 0, 0m);

        return (reader.GetInt32(0), reader.GetInt32(1), reader.GetDecimal(2));
    }

    private static async Task<Dictionary<DateOnly, decimal>> ReadDailyRevenueMapAsync(
        SqlConnection connection, DateTime startInclusive, DateTime endExclusive, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT
                CAST(OrderDate AS DATE) AS OrderDay,
                COALESCE(SUM(TotalAmount), 0) AS DayRevenue
            FROM dbo.Orders
            WHERE Status = N'Completed'
              AND OrderDate >= @StartInclusive
              AND OrderDate < @EndExclusive
            GROUP BY CAST(OrderDate AS DATE)
            ORDER BY OrderDay;
            """, connection);
        AddDateBounds(command, startInclusive, endExclusive);

        var revenueByDay = new Dictionary<DateOnly, decimal>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            revenueByDay[DateOnly.FromDateTime(reader.GetDateTime(0))] = reader.GetDecimal(1);
        }

        return revenueByDay;
    }

    private static IReadOnlyList<DailyRevenuePointDto> BuildContinuousDailySeries(
        DateOnly startDate, DateOnly endDate, IReadOnlyDictionary<DateOnly, decimal> revenueByDay)
    {
        var points = new List<DailyRevenuePointDto>();
        for (var day = startDate; day <= endDate; day = day.AddDays(1))
        {
            points.Add(new DailyRevenuePointDto(day, revenueByDay.GetValueOrDefault(day, 0m)));
        }

        return Array.AsReadOnly(points.ToArray());
    }

    private static async Task<(int ActiveProducts, int OutOfStockCount)> ReadProductSummaryAsync(
        SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT
                COUNT(CASE WHEN IsActive = 1 THEN 1 END) AS ActiveProducts,
                COUNT(CASE WHEN IsActive = 1 AND StockQuantity = 0 THEN 1 END) AS OutOfStockProductCount
            FROM dbo.Products;
            """, connection);

        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken)
            .ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return (0, 0);

        return (reader.GetInt32(0), reader.GetInt32(1));
    }

    private static async Task<IReadOnlyList<LowStockProductDto>> ReadLowStockProductsAsync(
        SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT p.ProductId, p.Name, c.Name, p.StockQuantity
            FROM dbo.Products AS p
            INNER JOIN dbo.Categories AS c ON c.CategoryId = p.CategoryId
            WHERE p.IsActive = 1
              AND p.StockQuantity BETWEEN 1 AND 4
            ORDER BY p.StockQuantity ASC, p.Name ASC, p.ProductId ASC;
            """, connection);

        var items = new List<LowStockProductDto>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new LowStockProductDto(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3)));
        }

        return Array.AsReadOnly(items.ToArray());
    }

    private static async Task<IReadOnlyList<TopSellingProductDto>> ReadTopSellingProductsAsync(
        SqlConnection connection, DateTime startInclusive, DateTime endExclusive, int topProductsLimit,
        CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            WITH QualifyingLines AS
            (
                SELECT
                    oi.ProductId,
                    oi.ProductNameSnapshot,
                    oi.UnitPrice,
                    oi.Quantity,
                    o.OrderDate,
                    oi.OrderItemId,
                    ROW_NUMBER() OVER (
                        PARTITION BY oi.ProductId
                        ORDER BY o.OrderDate DESC, oi.OrderItemId DESC
                    ) AS SnapshotRank
                FROM dbo.OrderItems AS oi
                INNER JOIN dbo.Orders AS o ON o.OrderId = oi.OrderId
                WHERE o.Status = N'Completed'
                  AND o.OrderDate >= @StartInclusive
                  AND o.OrderDate < @EndExclusive
            ),
            Aggregated AS
            (
                SELECT
                    ProductId,
                    SUM(Quantity) AS TotalQuantitySold,
                    SUM(UnitPrice * Quantity) AS TotalRevenue
                FROM QualifyingLines
                GROUP BY ProductId
            )
            SELECT TOP (@TopLimit)
                a.ProductId,
                q.ProductNameSnapshot,
                a.TotalQuantitySold,
                a.TotalRevenue
            FROM Aggregated AS a
            INNER JOIN QualifyingLines AS q
                ON q.ProductId = a.ProductId AND q.SnapshotRank = 1
            ORDER BY a.TotalQuantitySold DESC, a.TotalRevenue DESC, a.ProductId ASC;
            """, connection);
        command.Parameters.Add("@TopLimit", SqlDbType.Int).Value = topProductsLimit;
        AddDateBounds(command, startInclusive, endExclusive);

        var items = new List<TopSellingProductDto>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new TopSellingProductDto(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.GetDecimal(3)));
        }

        return Array.AsReadOnly(items.ToArray());
    }

    private static async Task<IReadOnlyList<RecentOrderDto>> ReadRecentOrdersAsync(
        SqlConnection connection, int recentOrdersLimit, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT TOP (@RecentLimit)
                o.OrderId,
                o.UserId,
                u.FullName,
                o.OrderDate,
                o.TotalAmount,
                o.Status
            FROM dbo.Orders AS o
            INNER JOIN dbo.Users AS u ON u.UserId = o.UserId
            ORDER BY o.OrderDate DESC, o.OrderId DESC;
            """, connection);
        command.Parameters.Add("@RecentLimit", SqlDbType.Int).Value = recentOrdersLimit;

        var items = new List<RecentOrderDto>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new RecentOrderDto(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetDateTime(3),
                reader.GetDecimal(4),
                ParseOrderStatus(reader.GetString(5))));
        }

        return Array.AsReadOnly(items.ToArray());
    }

    private static void AddDateBounds(SqlCommand command, DateTime startInclusive, DateTime endExclusive)
    {
        var startParam = command.Parameters.Add("@StartInclusive", SqlDbType.DateTime2);
        startParam.Scale = 0;
        startParam.Value = startInclusive;

        var endParam = command.Parameters.Add("@EndExclusive", SqlDbType.DateTime2);
        endParam.Scale = 0;
        endParam.Value = endExclusive;
    }

    private static OrderStatus ParseOrderStatus(string status) => status switch
    {
        "Pending" => OrderStatus.Pending,
        "Confirmed" => OrderStatus.Confirmed,
        "Completed" => OrderStatus.Completed,
        _ => throw new InvalidOperationException($"Trạng thái đơn hàng trong cơ sở dữ liệu không hợp lệ: '{status}'.")
    };
}
