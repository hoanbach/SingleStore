using System.Data;
using Microsoft.Data.SqlClient;
using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Infrastructure.Data;
using Supermarket.Infrastructure.Repositories;

namespace Supermarket.Tests.Database;

[Xunit.Collection(DatabaseIntegrationCollection.Name)]
public sealed class OrderRepositoryIntegrationTests
{
    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task AdminSearchFiltersByStatusOrderIdCustomerNameAndUsername()
    {
        await using var scope = await OrderFixture.CreateAsync();
        var user1 = await scope.InsertCustomerAsync("Alpha");
        var user2 = await scope.InsertCustomerAsync("Beta");
        var product1 = await scope.InsertProductAsync("Apple", 10.00m, 10);
        var order1 = await scope.InsertOrderAsync(user1.UserId, OrderStatus.Pending, 20.00m, (product1, "Apple", 10.00m, 2));
        var order2 = await scope.InsertOrderAsync(user2.UserId, OrderStatus.Confirmed, 30.00m, (product1, "Apple", 10.00m, 3));
        var repo = scope.Repository();
        var ct = Xunit.TestContext.Current.CancellationToken;

        var byStatus = await repo.SearchAsync(new OrderSearchCriteria(Status: OrderStatus.Confirmed), ct);
        Xunit.Assert.Contains(byStatus, o => o.OrderId == order2);
        Xunit.Assert.DoesNotContain(byStatus, o => o.OrderId == order1);

        var byOrderId = await repo.SearchAsync(new OrderSearchCriteria(order1.ToString()), ct);
        var matchedById = Xunit.Assert.Single(byOrderId, o => o.OrderId == order1);
        Xunit.Assert.Equal(user1.Username, matchedById.CustomerUsername);

        var byFullName = await repo.SearchAsync(new OrderSearchCriteria(user2.FullName), ct);
        var matchedByName = Xunit.Assert.Single(byFullName, o => o.OrderId == order2);
        Xunit.Assert.Equal(user2.UserId, matchedByName.UserId);

        var byUsername = await repo.SearchAsync(new OrderSearchCriteria(user1.Username), ct);
        Xunit.Assert.Single(byUsername, o => o.OrderId == order1);
        Xunit.Assert.DoesNotContain(byUsername, o => o.OrderId == order2);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task CustomerGetByUserIdReturnsOnlyOwnOrdersAndSupportsFilters()
    {
        await using var scope = await OrderFixture.CreateAsync();
        var customer1 = await scope.InsertCustomerAsync("One");
        var customer2 = await scope.InsertCustomerAsync("Two");
        var product = await scope.InsertProductAsync("Bread", 5.00m, 10);
        var c1Pending = await scope.InsertOrderAsync(customer1.UserId, OrderStatus.Pending, 5.00m, (product, "Bread", 5.00m, 1));
        var c1Completed = await scope.InsertOrderAsync(customer1.UserId, OrderStatus.Completed, 10.00m, (product, "Bread", 5.00m, 2));
        var c2Pending = await scope.InsertOrderAsync(customer2.UserId, OrderStatus.Pending, 15.00m, (product, "Bread", 5.00m, 3));
        var repo = scope.Repository();
        var ct = Xunit.TestContext.Current.CancellationToken;

        var allMine = await repo.GetByUserIdAsync(customer1.UserId, null, ct);
        Xunit.Assert.Equal(2, allMine.Count);
        Xunit.Assert.All(allMine, o => Xunit.Assert.Equal(customer1.UserId, o.UserId));
        Xunit.Assert.DoesNotContain(allMine, o => o.OrderId == c2Pending);

        var onlyCompleted = await repo.GetByUserIdAsync(customer1.UserId, new OrderSearchCriteria(Status: OrderStatus.Completed), ct);
        var singleCompleted = Xunit.Assert.Single(onlyCompleted);
        Xunit.Assert.Equal(c1Completed, singleCompleted.OrderId);

        var searchOtherId = await repo.GetByUserIdAsync(customer1.UserId, new OrderSearchCriteria(c2Pending.ToString()), ct);
        Xunit.Assert.DoesNotContain(searchOtherId, o => o.OrderId == c2Pending);
        Xunit.Assert.DoesNotContain(onlyCompleted, o => o.OrderId == c1Pending);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task CustomerCannotViewAnotherCustomersOrderDetail()
    {
        await using var scope = await OrderFixture.CreateAsync();
        var owner = await scope.InsertCustomerAsync("Owner");
        var other = await scope.InsertCustomerAsync("Other");
        var product = await scope.InsertProductAsync("Milk", 12.00m, 5);
        var orderId = await scope.InsertOrderAsync(owner.UserId, OrderStatus.Pending, 12.00m, (product, "Milk", 12.00m, 1));
        var repo = scope.Repository();
        var ct = Xunit.TestContext.Current.CancellationToken;

        var ownerView = await repo.GetDetailByIdAsync(orderId, owner.UserId, ct);
        Xunit.Assert.NotNull(ownerView);
        Xunit.Assert.Equal(orderId, ownerView.OrderId);

        var otherView = await repo.GetDetailByIdAsync(orderId, other.UserId, ct);
        Xunit.Assert.Null(otherView);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task OrderDetailPreservesProductNameAndPriceSnapshotsAfterCatalogUpdate()
    {
        await using var scope = await OrderFixture.CreateAsync();
        var customer = await scope.InsertCustomerAsync("Snap");
        var productId = await scope.InsertProductAsync("Original Name", 15.50m, 10);
        var orderId = await scope.InsertOrderAsync(customer.UserId, OrderStatus.Confirmed, 31.00m,
            (productId, "Original Name", 15.50m, 2));

        await scope.UpdateProductNameAndPriceAsync(productId, "Renamed Product", 99.99m);
        var repo = scope.Repository();

        var detail = await repo.GetDetailByIdAsync(orderId, requiredUserId: null, Xunit.TestContext.Current.CancellationToken);

        Xunit.Assert.NotNull(detail);
        var item = Xunit.Assert.Single(detail.Items);
        Xunit.Assert.Equal("Original Name", item.ProductNameSnapshot);
        Xunit.Assert.Equal(15.50m, item.UnitPrice);
        Xunit.Assert.Equal(2, item.Quantity);
        Xunit.Assert.Equal(31.00m, item.LineTotal);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task OrderSummaryCalculatesItemCountAndDistinctProductCountAccurately()
    {
        await using var scope = await OrderFixture.CreateAsync();
        var customer = await scope.InsertCustomerAsync("Counts");
        var productA = await scope.InsertProductAsync("ItemA", 4.00m, 20);
        var productB = await scope.InsertProductAsync("ItemB", 6.00m, 20);
        var orderId = await scope.InsertOrderAsync(customer.UserId, OrderStatus.Pending, 38.00m,
            (productA, "ItemA", 4.00m, 5),
            (productB, "ItemB", 6.00m, 3));
        var repo = scope.Repository();

        var summaries = await repo.GetByUserIdAsync(customer.UserId, null, Xunit.TestContext.Current.CancellationToken);
        var summary = Xunit.Assert.Single(summaries, o => o.OrderId == orderId);

        Xunit.Assert.Equal(8, summary.ItemCount);
        Xunit.Assert.Equal(2, summary.DistinctProductCount);
        Xunit.Assert.Equal(38.00m, summary.TotalAmount);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task UpdateStatusTransitionsSequentiallyFromPendingToConfirmedToCompleted()
    {
        await using var scope = await OrderFixture.CreateAsync();
        var customer = await scope.InsertCustomerAsync("Flow");
        var product = await scope.InsertProductAsync("Rice", 20.00m, 5);
        var orderId = await scope.InsertOrderAsync(customer.UserId, OrderStatus.Pending, 20.00m, (product, "Rice", 20.00m, 1));
        var repo = scope.Repository();
        var ct = Xunit.TestContext.Current.CancellationToken;

        var first = await repo.UpdateStatusAsync(orderId, OrderStatus.Pending, OrderStatus.Confirmed, ct);
        Xunit.Assert.Equal(OrderStatusUpdateResult.Updated, first);

        var midDetail = await repo.GetDetailByIdAsync(orderId, null, ct);
        Xunit.Assert.Equal(OrderStatus.Confirmed, midDetail!.Status);

        var second = await repo.UpdateStatusAsync(orderId, OrderStatus.Confirmed, OrderStatus.Completed, ct);
        Xunit.Assert.Equal(OrderStatusUpdateResult.Updated, second);

        var finalDetail = await repo.GetDetailByIdAsync(orderId, null, ct);
        Xunit.Assert.Equal(OrderStatus.Completed, finalDetail!.Status);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task UpdateStatusRejectsWrongExpectedStatusWithoutOverwriting()
    {
        await using var scope = await OrderFixture.CreateAsync();
        var customer = await scope.InsertCustomerAsync("WrongExp");
        var product = await scope.InsertProductAsync("Tea", 8.00m, 5);
        var orderId = await scope.InsertOrderAsync(customer.UserId, OrderStatus.Confirmed, 8.00m, (product, "Tea", 8.00m, 1));
        var repo = scope.Repository();
        var ct = Xunit.TestContext.Current.CancellationToken;

        var result = await repo.UpdateStatusAsync(orderId, OrderStatus.Pending, OrderStatus.Completed, ct);
        Xunit.Assert.Equal(OrderStatusUpdateResult.StatusConflict, result);

        var detail = await repo.GetDetailByIdAsync(orderId, null, ct);
        Xunit.Assert.Equal(OrderStatus.Confirmed, detail!.Status);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task ConcurrentStatusUpdatesAllowOnlyOneWinnerAndReturnStatusConflict()
    {
        await using var scope = await OrderFixture.CreateAsync();
        var customer = await scope.InsertCustomerAsync("Race");
        var product = await scope.InsertProductAsync("Coffee", 11.00m, 5);
        var orderId = await scope.InsertOrderAsync(customer.UserId, OrderStatus.Pending, 11.00m, (product, "Coffee", 11.00m, 1));
        var repo1 = scope.Repository();
        var repo2 = scope.Repository();
        var ct = Xunit.TestContext.Current.CancellationToken;

        var results = await Task.WhenAll(
            repo1.UpdateStatusAsync(orderId, OrderStatus.Pending, OrderStatus.Confirmed, ct),
            repo2.UpdateStatusAsync(orderId, OrderStatus.Pending, OrderStatus.Confirmed, ct));

        Xunit.Assert.Single(results, r => r == OrderStatusUpdateResult.Updated);
        Xunit.Assert.Single(results, r => r == OrderStatusUpdateResult.StatusConflict);

        var detail = await repo1.GetDetailByIdAsync(orderId, null, ct);
        Xunit.Assert.Equal(OrderStatus.Confirmed, detail!.Status);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task UpdateStatusDistinguishesNotFoundFromStatusConflict()
    {
        await using var scope = await OrderFixture.CreateAsync();
        var customer = await scope.InsertCustomerAsync("Dist");
        var product = await scope.InsertProductAsync("Juice", 9.00m, 5);
        var existingOrderId = await scope.InsertOrderAsync(customer.UserId, OrderStatus.Completed, 9.00m, (product, "Juice", 9.00m, 1));
        var repo = scope.Repository();
        var ct = Xunit.TestContext.Current.CancellationToken;

        var notFound = await repo.UpdateStatusAsync(int.MaxValue - 1, OrderStatus.Pending, OrderStatus.Confirmed, ct);
        var conflict = await repo.UpdateStatusAsync(existingOrderId, OrderStatus.Pending, OrderStatus.Confirmed, ct);

        Xunit.Assert.Equal(OrderStatusUpdateResult.NotFound, notFound);
        Xunit.Assert.Equal(OrderStatusUpdateResult.StatusConflict, conflict);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task StatusTransitionDoesNotModifyPaymentStatusOrProductStock()
    {
        await using var scope = await OrderFixture.CreateAsync();
        var customer = await scope.InsertCustomerAsync("Invariant");
        var productId = await scope.InsertProductAsync("Water", 3.00m, 17);
        var orderId = await scope.InsertOrderAsync(customer.UserId, OrderStatus.Pending, 6.00m, (productId, "Water", 3.00m, 2));
        var repo = scope.Repository();
        var ct = Xunit.TestContext.Current.CancellationToken;

        Xunit.Assert.Equal(OrderStatusUpdateResult.Updated,
            await repo.UpdateStatusAsync(orderId, OrderStatus.Pending, OrderStatus.Confirmed, ct));
        Xunit.Assert.Equal(OrderStatusUpdateResult.Updated,
            await repo.UpdateStatusAsync(orderId, OrderStatus.Confirmed, OrderStatus.Completed, ct));

        var detail = await repo.GetDetailByIdAsync(orderId, null, ct);
        Xunit.Assert.Equal("Paid", detail!.PaymentStatus);
        Xunit.Assert.Equal(17, await scope.ReadProductStockAsync(productId));
    }

    private sealed class OrderFixture : IAsyncDisposable
    {
        private readonly SqlConnectionFactory _factory;
        private readonly string _key = Guid.NewGuid().ToString("N");
        private readonly List<int> _userIds = [];
        private readonly List<int> _productIds = [];
        private readonly List<int> _orderIds = [];
        private int? _categoryId;

        private OrderFixture(SqlConnectionFactory factory) => _factory = factory;

        public static async Task<OrderFixture> CreateAsync()
        {
            var factory = TestDatabaseGuard.FromConfigurationOrSkip();
            await using (var verify = await factory.OpenConnectionAsync(Xunit.TestContext.Current.CancellationToken))
                Xunit.Assert.Equal(TestDatabaseGuard.ExpectedDatabase, verify.Database, ignoreCase: true);

            var fixture = new OrderFixture(factory);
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

        public OrderRepository Repository() => new(() => _factory);

        public async Task<(int UserId, string Username, string FullName)> InsertCustomerAsync(string label)
        {
            await using var connection = await OpenTestConnectionAsync();
            var username = $"m09_{label}_{Guid.NewGuid():N}";
            var fullName = $"M09 Customer {label} {_key[..8]}";
            await using var command = new SqlCommand("""
                INSERT dbo.Users (Username, PasswordHash, FullName, Role)
                OUTPUT INSERTED.UserId
                VALUES (@Username, N'test-only-hash', @FullName, N'Customer');
                """, connection);
            command.Parameters.Add("@Username", SqlDbType.NVarChar, 50).Value = username;
            command.Parameters.Add("@FullName", SqlDbType.NVarChar, 100).Value = fullName;
            var userId = Convert.ToInt32(await command.ExecuteScalarAsync(Xunit.TestContext.Current.CancellationToken));
            _userIds.Add(userId);
            return (userId, username, fullName);
        }

        public async Task<int> InsertProductAsync(string name, decimal price, int stock)
        {
            await using var connection = await OpenTestConnectionAsync();
            await using var command = new SqlCommand("""
                INSERT dbo.Products (CategoryId, Name, Price, StockQuantity, IsActive)
                OUTPUT INSERTED.ProductId
                VALUES (@CategoryId, @Name, @Price, @Stock, 1);
                """, connection);
            command.Parameters.Add("@CategoryId", SqlDbType.Int).Value = _categoryId!.Value;
            command.Parameters.Add("@Name", SqlDbType.NVarChar, 150).Value = name;
            var priceParam = command.Parameters.Add("@Price", SqlDbType.Decimal);
            priceParam.Precision = 18;
            priceParam.Scale = 2;
            priceParam.Value = price;
            command.Parameters.Add("@Stock", SqlDbType.Int).Value = stock;
            var productId = Convert.ToInt32(await command.ExecuteScalarAsync(Xunit.TestContext.Current.CancellationToken));
            _productIds.Add(productId);
            return productId;
        }

        public async Task<int> InsertOrderAsync(int userId, OrderStatus status, decimal totalAmount,
            params (int ProductId, string NameSnapshot, decimal UnitPrice, int Quantity)[] items)
        {
            await using var connection = await OpenTestConnectionAsync();
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(
                IsolationLevel.Serializable, Xunit.TestContext.Current.CancellationToken);
            try
            {
                await using var orderCmd = new SqlCommand("""
                    INSERT dbo.Orders (UserId, TotalAmount, Status, PaymentStatus)
                    OUTPUT INSERTED.OrderId
                    VALUES (@UserId, @TotalAmount, @Status, N'Paid');
                    """, connection, transaction);
                orderCmd.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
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

        public async Task UpdateProductNameAndPriceAsync(int productId, string newName, decimal newPrice)
        {
            await using var connection = await OpenTestConnectionAsync();
            await using var command = new SqlCommand(
                "UPDATE dbo.Products SET Name = @Name, Price = @Price WHERE ProductId = @ProductId;",
                connection);
            command.Parameters.Add("@Name", SqlDbType.NVarChar, 150).Value = newName;
            var priceParam = command.Parameters.Add("@Price", SqlDbType.Decimal);
            priceParam.Precision = 18;
            priceParam.Scale = 2;
            priceParam.Value = newPrice;
            command.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId;
            Xunit.Assert.Equal(1, await command.ExecuteNonQueryAsync(Xunit.TestContext.Current.CancellationToken));
        }

        public async Task<int> ReadProductStockAsync(int productId)
        {
            await using var connection = await OpenTestConnectionAsync();
            await using var command = new SqlCommand("SELECT StockQuantity FROM dbo.Products WHERE ProductId = @ProductId;", connection);
            command.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId;
            return Convert.ToInt32(await command.ExecuteScalarAsync(Xunit.TestContext.Current.CancellationToken));
        }

        private async Task CreateCategoryAsync()
        {
            await using var connection = await OpenTestConnectionAsync();
            await using var command = new SqlCommand("INSERT dbo.Categories (Name) OUTPUT INSERTED.CategoryId VALUES (@Name);", connection);
            command.Parameters.Add("@Name", SqlDbType.NVarChar, 100).Value = "m09_" + _key;
            _categoryId = Convert.ToInt32(await command.ExecuteScalarAsync(Xunit.TestContext.Current.CancellationToken));
        }

        private async Task<SqlConnection> OpenTestConnectionAsync()
        {
            var connection = await _factory.OpenConnectionAsync(Xunit.TestContext.Current.CancellationToken);
            if (!string.Equals(connection.Database, TestDatabaseGuard.ExpectedDatabase, StringComparison.OrdinalIgnoreCase))
            {
                await connection.DisposeAsync();
                throw new InvalidOperationException("Order integration fixture refused unexpected database.");
            }
            return connection;
        }

        public async ValueTask DisposeAsync()
        {
            if (_orderIds.Count == 0 && _productIds.Count == 0 && _userIds.Count == 0 && _categoryId is null)
                return;

            await using var connection = await _factory.OpenConnectionAsync(CancellationToken.None);
            if (!string.Equals(connection.Database, TestDatabaseGuard.ExpectedDatabase, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Order integration cleanup refused unexpected database.");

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
