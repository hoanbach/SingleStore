using System.Data;
using Microsoft.Data.SqlClient;
using Supermarket.Core.Enums;
using Supermarket.Infrastructure.Data;
using Supermarket.Infrastructure.Repositories;

namespace Supermarket.Tests.Database;

[Xunit.Collection(DatabaseIntegrationCollection.Name)]
public sealed class StatisticsRepositoryIntegrationTests
{
    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task TodayIncludesStartBoundaryExcludesNextMidnightAndCountsCompletedRevenueByOrderDate()
    {
        await using var scope = await StatisticsFixture.CreateAsync();
        var refDate = new DateOnly(2035, 6, 15);
        var customerId = await scope.InsertCustomerAsync("Today");
        var productId = await scope.InsertProductAsync("Apple", 10.00m, 20, isActive: true);

        // Included in Today Completed revenue (00:00:00 and 23:59:59)
        await scope.InsertOrderAsync(customerId, new DateTime(2035, 6, 15, 0, 0, 0), OrderStatus.Completed, 20.00m,
            (productId, "Apple", 10.00m, 2));
        var updatedOrderId = await scope.InsertOrderAsync(customerId, new DateTime(2035, 6, 15, 23, 59, 59), OrderStatus.Pending, 30.00m,
            (productId, "Apple", 10.00m, 3));
        // Pending & Confirmed on Today count toward TotalOrders, NOT Revenue
        await scope.InsertOrderAsync(customerId, new DateTime(2035, 6, 15, 12, 0, 0), OrderStatus.Pending, 10.00m,
            (productId, "Apple", 10.00m, 1));
        await scope.InsertOrderAsync(customerId, new DateTime(2035, 6, 15, 14, 0, 0), OrderStatus.Confirmed, 10.00m,
            (productId, "Apple", 10.00m, 1));
        // Next-day midnight (00:00:00) MUST be excluded
        await scope.InsertOrderAsync(customerId, new DateTime(2035, 6, 16, 0, 0, 0), OrderStatus.Completed, 99.00m,
            (productId, "Apple", 99.00m, 1));

        // Completing an earlier order later still attributes revenue to its OrderDate (2035-06-15)
        await scope.UpdateOrderStatusAsync(updatedOrderId, OrderStatus.Completed);

        var summary = await scope.Repository().GetDashboardAsync(
            DashboardPeriod.Today, referenceDate: refDate, cancellationToken: Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Equal(refDate, summary.StartDate);
        Xunit.Assert.Equal(refDate, summary.EndDate);
        Xunit.Assert.Equal(4, summary.TotalOrders);
        Xunit.Assert.Equal(50.00m, summary.Revenue);
        var point = Xunit.Assert.Single(summary.DailyRevenue);
        Xunit.Assert.Equal(refDate, point.Date);
        Xunit.Assert.Equal(50.00m, point.Revenue);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task Last7DaysAndLast30DaysReturnContinuousDailyAxisWithZeroFillAndEmptyPeriod()
    {
        await using var scope = await StatisticsFixture.CreateAsync();
        var refDate = new DateOnly(2036, 4, 20);
        var customerId = await scope.InsertCustomerAsync("Range");
        var productId = await scope.InsertProductAsync("Bread", 5.00m, 20, isActive: true);

        // Start of 7-day window: 2036-04-14; day before (2036-04-13) is in 30-day window only
        await scope.InsertOrderAsync(customerId, new DateTime(2036, 4, 13, 23, 59, 59), OrderStatus.Completed, 40.00m,
            (productId, "Bread", 5.00m, 8));
        await scope.InsertOrderAsync(customerId, new DateTime(2036, 4, 14, 0, 0, 0), OrderStatus.Completed, 15.00m,
            (productId, "Bread", 5.00m, 3));
        await scope.InsertOrderAsync(customerId, new DateTime(2036, 4, 20, 10, 0, 0), OrderStatus.Completed, 25.00m,
            (productId, "Bread", 5.00m, 5));

        var repo = scope.Repository();
        var ct = Xunit.TestContext.Current.CancellationToken;

        var sevenDays = await repo.GetDashboardAsync(DashboardPeriod.Last7Days, refDate, cancellationToken: ct);
        Xunit.Assert.Equal(new DateOnly(2036, 4, 14), sevenDays.StartDate);
        Xunit.Assert.Equal(refDate, sevenDays.EndDate);
        Xunit.Assert.Equal(40.00m, sevenDays.Revenue);
        Xunit.Assert.Equal(7, sevenDays.DailyRevenue.Count);
        Xunit.Assert.Equal(15.00m, sevenDays.DailyRevenue[0].Revenue);
        Xunit.Assert.Equal(0m, sevenDays.DailyRevenue[1].Revenue);
        Xunit.Assert.Equal(25.00m, sevenDays.DailyRevenue[6].Revenue);

        var thirtyDays = await repo.GetDashboardAsync(DashboardPeriod.Last30Days, refDate, cancellationToken: ct);
        Xunit.Assert.Equal(new DateOnly(2036, 3, 22), thirtyDays.StartDate);
        Xunit.Assert.Equal(refDate, thirtyDays.EndDate);
        Xunit.Assert.Equal(80.00m, thirtyDays.Revenue);
        Xunit.Assert.Equal(30, thirtyDays.DailyRevenue.Count);

        var emptyPeriod = await repo.GetDashboardAsync(DashboardPeriod.Last7Days, new DateOnly(2041, 1, 15), cancellationToken: ct);
        Xunit.Assert.Equal(0, emptyPeriod.TotalOrders);
        Xunit.Assert.Equal(0m, emptyPeriod.Revenue);
        Xunit.Assert.Equal(7, emptyPeriod.DailyRevenue.Count);
        Xunit.Assert.All(emptyPeriod.DailyRevenue, p => Xunit.Assert.Equal(0m, p.Revenue));
        Xunit.Assert.Empty(emptyPeriod.TopSellingProducts);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task GlobalInventoryAndPendingOrderMetricsRespectThresholdsAndFilters()
    {
        await using var scope = await StatisticsFixture.CreateAsync();
        var repo = scope.Repository();
        var ct = Xunit.TestContext.Current.CancellationToken;
        var isolatedDate = new DateOnly(2042, 5, 10);
        var baseline = await repo.GetDashboardAsync(DashboardPeriod.Today, isolatedDate, cancellationToken: ct);

        var customerId = await scope.InsertCustomerAsync("Global");
        var stock0 = await scope.InsertProductAsync("Zero", 5.00m, 0, isActive: true);
        var stock1 = await scope.InsertProductAsync("One", 5.00m, 1, isActive: true);
        var stock4 = await scope.InsertProductAsync("Four", 5.00m, 4, isActive: true);
        var stock5 = await scope.InsertProductAsync("Five", 5.00m, 5, isActive: true);
        _ = await scope.InsertProductAsync("InactiveLow", 5.00m, 2, isActive: false);
        _ = await scope.InsertProductAsync("InactiveZero", 5.00m, 0, isActive: false);

        // Pending order outside Today period must still count toward global PendingOrders
        await scope.InsertOrderAsync(customerId, new DateTime(2030, 1, 5, 8, 0, 0), OrderStatus.Pending, 10.00m,
            (stock5, "Five", 5.00m, 2));
        await scope.InsertOrderAsync(customerId, new DateTime(2030, 1, 5, 9, 0, 0), OrderStatus.Completed, 5.00m,
            (stock5, "Five", 5.00m, 1));

        var after = await repo.GetDashboardAsync(DashboardPeriod.Today, isolatedDate, cancellationToken: ct);

        Xunit.Assert.Equal(0, after.TotalOrders);
        Xunit.Assert.Equal(1, after.PendingOrders - baseline.PendingOrders);
        Xunit.Assert.Equal(4, after.ActiveProducts - baseline.ActiveProducts);
        Xunit.Assert.Equal(1, after.OutOfStockProductCount - baseline.OutOfStockProductCount);
        Xunit.Assert.Equal(after.LowStockProducts.Count, after.LowStockProductCount);

        var low1 = Xunit.Assert.Single(after.LowStockProducts, p => p.ProductId == stock1);
        Xunit.Assert.Equal("One", low1.ProductName);
        Xunit.Assert.Equal(scope.CategoryName, low1.CategoryName);
        Xunit.Assert.Equal(1, low1.StockQuantity);

        var low4 = Xunit.Assert.Single(after.LowStockProducts, p => p.ProductId == stock4);
        Xunit.Assert.Equal(4, low4.StockQuantity);

        Xunit.Assert.DoesNotContain(after.LowStockProducts, p => p.ProductId == stock0 || p.ProductId == stock5);
        Xunit.Assert.DoesNotContain(after.LowStockProducts, p => p.ProductName is "InactiveLow" or "InactiveZero");
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task TopSellingProductsRanksByQuantityThenRevenueUsingLatestQualifyingSnapshot()
    {
        await using var scope = await StatisticsFixture.CreateAsync();
        var refDate = new DateOnly(2034, 8, 10);
        var customerId = await scope.InsertCustomerAsync("Top");

        var p1 = await scope.InsertProductAsync("CurrentName1", 99.00m, 50, isActive: true);
        var p2 = await scope.InsertProductAsync("CurrentName2", 20.00m, 50, isActive: true);
        var p3 = await scope.InsertProductAsync("CurrentName3", 10.00m, 50, isActive: true);
        var pPending = await scope.InsertProductAsync("PendingOnly", 10.00m, 50, isActive: true);

        // p1: qty 5 (2 + 3), snapshot changed from "Old A" -> "Newer A" (must use "Newer A"), revenue 2*10 + 3*12 = 56
        await scope.InsertOrderAsync(customerId, new DateTime(2034, 8, 9, 9, 0, 0), OrderStatus.Completed, 20.00m,
            (p1, "Old A", 10.00m, 2));
        await scope.InsertOrderAsync(customerId, new DateTime(2034, 8, 10, 9, 0, 0), OrderStatus.Completed, 36.00m,
            (p1, "Newer A", 12.00m, 3));

        // p2: qty 5 (tie with p1), higher revenue 100.00 -> must rank BEFORE p1
        await scope.InsertOrderAsync(customerId, new DateTime(2034, 8, 10, 10, 0, 0), OrderStatus.Completed, 100.00m,
            (p2, "Snap 2", 20.00m, 5));

        // p3: qty 2, lower than p1/p2 -> excluded when topProductsLimit = 2
        await scope.InsertOrderAsync(customerId, new DateTime(2034, 8, 10, 11, 0, 0), OrderStatus.Completed, 20.00m,
            (p3, "Snap 3", 10.00m, 2));

        // Pending order must be excluded from TopSelling
        await scope.InsertOrderAsync(customerId, new DateTime(2034, 8, 10, 12, 0, 0), OrderStatus.Pending, 200.00m,
            (pPending, "PendingOnly", 10.00m, 20));

        // Update current product price in catalog; snapshot revenue must NOT change
        await scope.UpdateProductPriceAsync(p1, 500.00m);

        var summary = await scope.Repository().GetDashboardAsync(
            DashboardPeriod.Last7Days, refDate, topProductsLimit: 2, recentOrdersLimit: 5,
            cancellationToken: Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Equal(2, summary.TopSellingProducts.Count);
        Xunit.Assert.Equal(p2, summary.TopSellingProducts[0].ProductId);
        Xunit.Assert.Equal(5, summary.TopSellingProducts[0].TotalQuantitySold);
        Xunit.Assert.Equal(100.00m, summary.TopSellingProducts[0].TotalRevenue);

        Xunit.Assert.Equal(p1, summary.TopSellingProducts[1].ProductId);
        Xunit.Assert.Equal("Newer A", summary.TopSellingProducts[1].ProductNameSnapshot);
        Xunit.Assert.Equal(5, summary.TopSellingProducts[1].TotalQuantitySold);
        Xunit.Assert.Equal(56.00m, summary.TopSellingProducts[1].TotalRevenue);
        Xunit.Assert.DoesNotContain(summary.TopSellingProducts, t => t.ProductId == pPending || t.ProductId == p3);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task RecentOrdersReturnsLatestGlobalOrdersAcrossAllStatusesAndRespectsLimit()
    {
        await using var scope = await StatisticsFixture.CreateAsync();
        var customerId = await scope.InsertCustomerAsync("Recent");
        var productId = await scope.InsertProductAsync("Water", 4.00m, 20, isActive: true);

        // Future dates guarantee fixture orders sort ahead of any baseline seed rows
        var o1 = await scope.InsertOrderAsync(customerId, new DateTime(2038, 1, 1, 10, 0, 0), OrderStatus.Pending, 4.00m,
            (productId, "Water", 4.00m, 1));
        var o2 = await scope.InsertOrderAsync(customerId, new DateTime(2038, 1, 2, 10, 0, 0), OrderStatus.Confirmed, 8.00m,
            (productId, "Water", 4.00m, 2));
        var o3 = await scope.InsertOrderAsync(customerId, new DateTime(2038, 1, 2, 10, 0, 0), OrderStatus.Completed, 12.00m,
            (productId, "Water", 4.00m, 3));

        // Query Today with a completely different date; RecentOrders must still return global latest orders
        var summary = await scope.Repository().GetDashboardAsync(
            DashboardPeriod.Today, referenceDate: new DateOnly(2026, 12, 13), topProductsLimit: 5, recentOrdersLimit: 2,
            cancellationToken: Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.Equal(2, summary.RecentOrders.Count);
        Xunit.Assert.Equal(o3, summary.RecentOrders[0].OrderId);
        Xunit.Assert.Equal(OrderStatus.Completed, summary.RecentOrders[0].Status);
        Xunit.Assert.Equal(o2, summary.RecentOrders[1].OrderId);
        Xunit.Assert.Equal(OrderStatus.Confirmed, summary.RecentOrders[1].Status);
        Xunit.Assert.DoesNotContain(summary.RecentOrders, o => o.OrderId == o1);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task RepositoryValidatesArgumentsAndPropagatesCancellationToken()
    {
        await using var scope = await StatisticsFixture.CreateAsync();
        var repo = scope.Repository();

        await Xunit.Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            repo.GetDashboardAsync((DashboardPeriod)99, cancellationToken: Xunit.TestContext.Current.CancellationToken));
        await Xunit.Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            repo.GetDashboardAsync(DashboardPeriod.Today, topProductsLimit: 0, cancellationToken: Xunit.TestContext.Current.CancellationToken));
        await Xunit.Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            repo.GetDashboardAsync(DashboardPeriod.Today, recentOrdersLimit: 0, cancellationToken: Xunit.TestContext.Current.CancellationToken));

        using var canceledCts = new CancellationTokenSource();
        canceledCts.Cancel();
        await Xunit.Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repo.GetDashboardAsync(DashboardPeriod.Today, cancellationToken: canceledCts.Token));
    }

    private sealed class StatisticsFixture : IAsyncDisposable
    {
        private readonly SqlConnectionFactory _factory;
        private readonly string _key = Guid.NewGuid().ToString("N");
        private readonly List<int> _userIds = [];
        private readonly List<int> _productIds = [];
        private readonly List<int> _orderIds = [];
        private int? _categoryId;

        private StatisticsFixture(SqlConnectionFactory factory) => _factory = factory;

        public string CategoryName { get; private set; } = string.Empty;

        public static async Task<StatisticsFixture> CreateAsync()
        {
            var factory = TestDatabaseGuard.FromConfigurationOrSkip();
            await using (var verify = await factory.OpenConnectionAsync(Xunit.TestContext.Current.CancellationToken))
                Xunit.Assert.Equal(TestDatabaseGuard.ExpectedDatabase, verify.Database, ignoreCase: true);

            var fixture = new StatisticsFixture(factory);
            try
            {
                await fixture.CreateCategoryAsync();
                return fixture;
            }
            catch
            {
                await fixture.DisposeAsync();
                throw;
            }
        }

        public StatisticsRepository Repository() => new(() => _factory);

        public async Task<int> InsertCustomerAsync(string label)
        {
            await using var connection = await OpenTestConnectionAsync();
            await using var command = new SqlCommand("""
                INSERT dbo.Users (Username, PasswordHash, FullName, Role)
                OUTPUT INSERTED.UserId
                VALUES (@Username, N'test-only-hash', @FullName, N'Customer');
                """, connection);
            command.Parameters.Add("@Username", SqlDbType.NVarChar, 50).Value = $"m10_{label}_{Guid.NewGuid():N}";
            command.Parameters.Add("@FullName", SqlDbType.NVarChar, 100).Value = $"M10 Customer {label}";
            var userId = Convert.ToInt32(await command.ExecuteScalarAsync(Xunit.TestContext.Current.CancellationToken));
            _userIds.Add(userId);
            return userId;
        }

        public async Task<int> InsertProductAsync(string name, decimal price, int stock, bool isActive)
        {
            await using var connection = await OpenTestConnectionAsync();
            await using var command = new SqlCommand("""
                INSERT dbo.Products (CategoryId, Name, Price, StockQuantity, IsActive)
                OUTPUT INSERTED.ProductId
                VALUES (@CategoryId, @Name, @Price, @Stock, @IsActive);
                """, connection);
            command.Parameters.Add("@CategoryId", SqlDbType.Int).Value = _categoryId!.Value;
            command.Parameters.Add("@Name", SqlDbType.NVarChar, 150).Value = name;
            var priceParam = command.Parameters.Add("@Price", SqlDbType.Decimal);
            priceParam.Precision = 18;
            priceParam.Scale = 2;
            priceParam.Value = price;
            command.Parameters.Add("@Stock", SqlDbType.Int).Value = stock;
            command.Parameters.Add("@IsActive", SqlDbType.Bit).Value = isActive;
            var productId = Convert.ToInt32(await command.ExecuteScalarAsync(Xunit.TestContext.Current.CancellationToken));
            _productIds.Add(productId);
            return productId;
        }

        public async Task UpdateProductPriceAsync(int productId, decimal newPrice)
        {
            await using var connection = await OpenTestConnectionAsync();
            await using var command = new SqlCommand("UPDATE dbo.Products SET Price = @Price WHERE ProductId = @ProductId;", connection);
            var priceParam = command.Parameters.Add("@Price", SqlDbType.Decimal);
            priceParam.Precision = 18;
            priceParam.Scale = 2;
            priceParam.Value = newPrice;
            command.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId;
            Xunit.Assert.Equal(1, await command.ExecuteNonQueryAsync(Xunit.TestContext.Current.CancellationToken));
        }

        public async Task<int> InsertOrderAsync(int userId, DateTime orderDate, OrderStatus status, decimal totalAmount,
            params (int ProductId, string NameSnapshot, decimal UnitPrice, int Quantity)[] items)
        {
            await using var connection = await OpenTestConnectionAsync();
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(
                IsolationLevel.Serializable, Xunit.TestContext.Current.CancellationToken);
            try
            {
                await using var orderCmd = new SqlCommand("""
                    INSERT dbo.Orders (UserId, OrderDate, TotalAmount, Status, PaymentStatus)
                    OUTPUT INSERTED.OrderId
                    VALUES (@UserId, @OrderDate, @TotalAmount, @Status, N'Paid');
                    """, connection, transaction);
                orderCmd.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
                var dateParam = orderCmd.Parameters.Add("@OrderDate", SqlDbType.DateTime2);
                dateParam.Scale = 0;
                dateParam.Value = orderDate;
                var totalParam = orderCmd.Parameters.Add("@TotalAmount", SqlDbType.Decimal);
                totalParam.Precision = 18;
                totalParam.Scale = 2;
                totalParam.Value = totalAmount;
                orderCmd.Parameters.Add("@Status", SqlDbType.NVarChar, 20).Value = status.ToString();
                var orderId = Convert.ToInt32(await orderCmd.ExecuteScalarAsync(Xunit.TestContext.Current.CancellationToken));

                foreach (var item in items)
                {
                    await using var itemCmd = new SqlCommand("""
                        INSERT dbo.OrderItems (OrderId, ProductId, ProductNameSnapshot, UnitPrice, Quantity)
                        VALUES (@OrderId, @ProductId, @Name, @Price, @Qty);
                        """, connection, transaction);
                    itemCmd.Parameters.Add("@OrderId", SqlDbType.Int).Value = orderId;
                    itemCmd.Parameters.Add("@ProductId", SqlDbType.Int).Value = item.ProductId;
                    itemCmd.Parameters.Add("@Name", SqlDbType.NVarChar, 150).Value = item.NameSnapshot;
                    var unitPriceParam = itemCmd.Parameters.Add("@Price", SqlDbType.Decimal);
                    unitPriceParam.Precision = 18;
                    unitPriceParam.Scale = 2;
                    unitPriceParam.Value = item.UnitPrice;
                    itemCmd.Parameters.Add("@Qty", SqlDbType.Int).Value = item.Quantity;
                    await itemCmd.ExecuteNonQueryAsync(Xunit.TestContext.Current.CancellationToken);
                }

                await transaction.CommitAsync(Xunit.TestContext.Current.CancellationToken);
                _orderIds.Add(orderId);
                return orderId;
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
        }

        public async Task UpdateOrderStatusAsync(int orderId, OrderStatus status)
        {
            await using var connection = await OpenTestConnectionAsync();
            await using var command = new SqlCommand("UPDATE dbo.Orders SET Status = @Status WHERE OrderId = @OrderId;", connection);
            command.Parameters.Add("@Status", SqlDbType.NVarChar, 20).Value = status.ToString();
            command.Parameters.Add("@OrderId", SqlDbType.Int).Value = orderId;
            Xunit.Assert.Equal(1, await command.ExecuteNonQueryAsync(Xunit.TestContext.Current.CancellationToken));
        }

        private async Task CreateCategoryAsync()
        {
            await using var connection = await OpenTestConnectionAsync();
            CategoryName = "m10_" + _key;
            await using var command = new SqlCommand("INSERT dbo.Categories (Name) OUTPUT INSERTED.CategoryId VALUES (@Name);", connection);
            command.Parameters.Add("@Name", SqlDbType.NVarChar, 100).Value = CategoryName;
            _categoryId = Convert.ToInt32(await command.ExecuteScalarAsync(Xunit.TestContext.Current.CancellationToken));
        }

        private async Task<SqlConnection> OpenTestConnectionAsync()
        {
            var connection = await _factory.OpenConnectionAsync(Xunit.TestContext.Current.CancellationToken);
            if (!string.Equals(connection.Database, TestDatabaseGuard.ExpectedDatabase, StringComparison.OrdinalIgnoreCase))
            {
                await connection.DisposeAsync();
                throw new InvalidOperationException("Statistics integration fixture refused unexpected database.");
            }
            return connection;
        }

        public async ValueTask DisposeAsync()
        {
            if (_orderIds.Count == 0 && _productIds.Count == 0 && _userIds.Count == 0 && _categoryId is null)
                return;

            await using var connection = await _factory.OpenConnectionAsync(CancellationToken.None);
            if (!string.Equals(connection.Database, TestDatabaseGuard.ExpectedDatabase, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Statistics integration cleanup refused unexpected database.");

            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, CancellationToken.None);
            try
            {
                foreach (var orderId in _orderIds)
                {
                    await ExecuteDeleteAsync(connection, transaction, "DELETE dbo.OrderItems WHERE OrderId = @Id;", orderId);
                    await ExecuteDeleteAsync(connection, transaction, "DELETE dbo.Orders WHERE OrderId = @Id;", orderId);
                }

                foreach (var productId in _productIds)
                    await ExecuteDeleteAsync(connection, transaction, "DELETE dbo.Products WHERE ProductId = @Id;", productId);

                if (_categoryId is not null)
                    await ExecuteDeleteAsync(connection, transaction, "DELETE dbo.Categories WHERE CategoryId = @Id;", _categoryId.Value);

                foreach (var userId in _userIds)
                    await ExecuteDeleteAsync(connection, transaction, "DELETE dbo.Users WHERE UserId = @Id;", userId);

                await transaction.CommitAsync(CancellationToken.None);
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
        }

        private static async Task ExecuteDeleteAsync(SqlConnection connection, SqlTransaction transaction, string sql, int id)
        {
            await using var command = new SqlCommand(sql, connection, transaction);
            command.Parameters.Add("@Id", SqlDbType.Int).Value = id;
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }
}
