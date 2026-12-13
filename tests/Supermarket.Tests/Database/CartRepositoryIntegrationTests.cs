using System.Data;
using Microsoft.Data.SqlClient;
using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Services;
using Supermarket.Infrastructure.Data;
using Supermarket.Infrastructure.Repositories;

namespace Supermarket.Tests.Database;

[Xunit.Collection(DatabaseIntegrationCollection.Name)]
public sealed class CartRepositoryIntegrationTests
{
    private static CancellationToken TestCancellationToken => Xunit.TestContext.Current.CancellationToken;

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task CustomersHaveIndependentCartsAndItemsAsync()
    {
        await using var data = await CartTestScope.CreateAsync();
        var secondUserId = await data.CreateAdditionalCustomerAsync(TestCancellationToken);
        var repository = data.CreateRepository();

        var firstCart = await repository.GetOrCreateCartAsync(data.UserId, TestCancellationToken);
        var secondCart = await repository.GetOrCreateCartAsync(secondUserId, TestCancellationToken);
        await repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 2, TestCancellationToken);

        Xunit.Assert.NotEqual(firstCart.CartId, secondCart.CartId);
        Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));
        Xunit.Assert.Empty(await repository.GetItemsAsync(secondUserId, TestCancellationToken));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task GetOrCreateCartIsIdempotentAndDoesNotCreateDuplicateAsync()
    {
        await using var data = await CartTestScope.CreateAsync();
        var repository = data.CreateRepository();

        var first = await repository.GetOrCreateCartAsync(data.UserId, TestCancellationToken);
        var second = await repository.GetOrCreateCartAsync(data.UserId, TestCancellationToken);
        var count = await data.CountCartsAsync(data.UserId, TestCancellationToken);

        Xunit.Assert.Equal(first.CartId, second.CartId);
        Xunit.Assert.Equal(1, count);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task AddNewProductCreatesOneCartItemAsync()
    {
        await using var data = await CartTestScope.CreateAsync(initialStock: 8);
        var repository = data.CreateRepository();

        await repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 3, TestCancellationToken);
        var item = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));

        Xunit.Assert.Equal(data.ProductId, item.ProductId);
        Xunit.Assert.Equal(3, item.Quantity);
        Xunit.Assert.Equal(8, item.StockQuantity);
        Xunit.Assert.Equal(100m, item.UnitPrice);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task AddDuplicateProductIncreasesExistingRowAsync()
    {
        await using var data = await CartTestScope.CreateAsync(initialStock: 8);
        var repository = data.CreateRepository();

        await repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 2, TestCancellationToken);
        var firstItem = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));
        await repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 3, TestCancellationToken);
        var mergedItem = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));

        Xunit.Assert.Equal(firstItem.CartItemId, mergedItem.CartItemId);
        Xunit.Assert.Equal(5, mergedItem.Quantity);
        Xunit.Assert.Equal(1, await data.CountItemsAsync(data.UserId, TestCancellationToken));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task AddBeyondStockIsRejectedAndExistingCartItemIsUnchangedAsync()
    {
        await using var data = await CartTestScope.CreateAsync(initialStock: 5);
        var repository = data.CreateRepository();
        await repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 4, TestCancellationToken);
        var before = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));

        var exception = await Xunit.Assert.ThrowsAsync<CartQuantityExceedsStockException>(
            () => repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 2, TestCancellationToken));
        var after = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));

        Xunit.Assert.Equal(6L, exception.RequestedQuantity);
        Xunit.Assert.Equal(4, after.Quantity);
        Xunit.Assert.Equal(before.CartItemId, after.CartItemId);
        Xunit.Assert.Equal(1, await data.CountItemsAsync(data.UserId, TestCancellationToken));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task InactiveProductCannotBeAddedAsync()
    {
        await using var data = await CartTestScope.CreateAsync();
        await data.SetProductStateAsync(isActive: false, stockQuantity: 10, TestCancellationToken);
        var repository = data.CreateRepository();

        await Xunit.Assert.ThrowsAsync<ProductUnavailableException>(
            () => repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 1, TestCancellationToken));

        Xunit.Assert.Empty(await repository.GetItemsAsync(data.UserId, TestCancellationToken));
        Xunit.Assert.Equal(0, await data.CountItemsAsync(data.UserId, TestCancellationToken));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task UpdateQuantityToAvailableValueSucceedsAsync()
    {
        await using var data = await CartTestScope.CreateAsync(initialStock: 8);
        var repository = data.CreateRepository();
        await repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 2, TestCancellationToken);
        var item = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));

        await repository.UpdateQuantityAsync(data.UserId, item.CartItemId, 6, TestCancellationToken);
        var updated = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));

        Xunit.Assert.Equal(item.CartItemId, updated.CartItemId);
        Xunit.Assert.Equal(6, updated.Quantity);
        Xunit.Assert.Equal(8, updated.StockQuantity);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task UpdateBeyondReducedStockIsRejectedWithoutChangingCartAsync()
    {
        await using var data = await CartTestScope.CreateAsync(initialStock: 8);
        var repository = data.CreateRepository();
        await repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 4, TestCancellationToken);
        var item = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));
        await data.SetProductStateAsync(isActive: true, stockQuantity: 2, TestCancellationToken);

        var exception = await Xunit.Assert.ThrowsAsync<CartQuantityExceedsStockException>(
            () => repository.UpdateQuantityAsync(data.UserId, item.CartItemId, 3, TestCancellationToken));
        var unchanged = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));

        Xunit.Assert.Equal(3L, exception.RequestedQuantity);
        Xunit.Assert.Equal(2, exception.StockQuantity);
        Xunit.Assert.Equal(4, unchanged.Quantity);
        Xunit.Assert.Equal(2, unchanged.StockQuantity);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task UpdateInactiveProductIsRejectedWithoutChangingCartAsync()
    {
        await using var data = await CartTestScope.CreateAsync(initialStock: 8);
        var repository = data.CreateRepository();
        await repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 2, TestCancellationToken);
        var item = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));
        await data.SetProductStateAsync(isActive: false, stockQuantity: 8, TestCancellationToken);

        await Xunit.Assert.ThrowsAsync<ProductUnavailableException>(
            () => repository.UpdateQuantityAsync(data.UserId, item.CartItemId, 3, TestCancellationToken));

        var unchanged = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));
        Xunit.Assert.Equal(2, unchanged.Quantity);
        Xunit.Assert.False(unchanged.IsActive);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task ServiceMapsUpdateQuantityZeroToRemovalAsync()
    {
        await using var data = await CartTestScope.CreateAsync(initialStock: 8);
        var repository = data.CreateRepository();
        var service = data.CreateService(repository);
        var added = await service.AddItemAsync(new AddCartItemRequest(data.ProductId, 2), TestCancellationToken);
        var itemId = Xunit.Assert.Single(added.Items).CartItemId;

        var result = await service.UpdateQuantityAsync(itemId, 0, TestCancellationToken);

        Xunit.Assert.Empty(result.Items);
        Xunit.Assert.Equal(0m, result.CartTotal);
        Xunit.Assert.Equal(0, await data.CountItemsAsync(data.UserId, TestCancellationToken));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task InactiveProductCanBeRemovedWithoutStockCheckAsync()
    {
        await using var data = await CartTestScope.CreateAsync(initialStock: 8);
        var repository = data.CreateRepository();
        await repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 2, TestCancellationToken);
        var item = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));
        await data.SetProductStateAsync(isActive: false, stockQuantity: 0, TestCancellationToken);

        await repository.RemoveItemAsync(data.UserId, item.CartItemId, TestCancellationToken);

        Xunit.Assert.Empty(await repository.GetItemsAsync(data.UserId, TestCancellationToken));
        Xunit.Assert.Equal(0, await data.ReadStockAsync(TestCancellationToken));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task RemoveMissingOrForeignCartItemReturnsNotFoundAsync()
    {
        await using var data = await CartTestScope.CreateAsync();
        var otherUserId = await data.CreateAdditionalCustomerAsync(TestCancellationToken);
        var repository = data.CreateRepository();
        await repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 2, TestCancellationToken);
        var item = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));

        await Xunit.Assert.ThrowsAsync<CartItemNotFoundException>(
            () => repository.RemoveItemAsync(otherUserId, item.CartItemId, TestCancellationToken));
        await Xunit.Assert.ThrowsAsync<CartItemNotFoundException>(
            () => repository.RemoveItemAsync(data.UserId, item.CartItemId + 100000, TestCancellationToken));

        var unchanged = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));
        Xunit.Assert.Equal(item.CartItemId, unchanged.CartItemId);
        Xunit.Assert.Equal(2, unchanged.Quantity);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task ClearItemsKeepsCartAndStockAsync()
    {
        await using var data = await CartTestScope.CreateAsync(initialStock: 8);
        var repository = data.CreateRepository();
        var cart = await repository.GetOrCreateCartAsync(data.UserId, TestCancellationToken);
        await repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 2, TestCancellationToken);

        await repository.ClearItemsAsync(data.UserId, TestCancellationToken);

        Xunit.Assert.Empty(await repository.GetItemsAsync(data.UserId, TestCancellationToken));
        Xunit.Assert.Equal(cart.CartId, (await repository.GetOrCreateCartAsync(data.UserId, TestCancellationToken)).CartId);
        Xunit.Assert.Equal(1, await data.CountCartsAsync(data.UserId, TestCancellationToken));
        Xunit.Assert.Equal(8, await data.ReadStockAsync(TestCancellationToken));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task GetItemsIncludesInactiveAndUnderstockedRowsWithCurrentProductDataAsync()
    {
        await using var data = await CartTestScope.CreateAsync(initialStock: 8, price: 125.50m);
        var repository = data.CreateRepository();
        await repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 5, TestCancellationToken);
        await data.SetProductStateAsync(isActive: false, stockQuantity: 1, TestCancellationToken);

        var item = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken));

        Xunit.Assert.Equal(5, item.Quantity);
        Xunit.Assert.Equal(1, item.StockQuantity);
        Xunit.Assert.False(item.IsActive);
        Xunit.Assert.Equal(125.50m, item.UnitPrice);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task CartOperationsNeverChangeProductStockAsync()
    {
        await using var data = await CartTestScope.CreateAsync(initialStock: 9);
        var repository = data.CreateRepository();
        var service = data.CreateService(repository);
        var originalStock = await data.ReadStockAsync(TestCancellationToken);
        var added = await service.AddItemAsync(new AddCartItemRequest(data.ProductId, 2), TestCancellationToken);
        var itemId = Xunit.Assert.Single(added.Items).CartItemId;
        await service.UpdateQuantityAsync(itemId, 4, TestCancellationToken);
        await service.RemoveItemAsync(itemId, TestCancellationToken);
        await service.AddItemAsync(new AddCartItemRequest(data.ProductId, 3), TestCancellationToken);
        await service.ClearCartAsync(TestCancellationToken);

        Xunit.Assert.Equal(originalStock, await data.ReadStockAsync(TestCancellationToken));
        Xunit.Assert.Empty(await repository.GetItemsAsync(data.UserId, TestCancellationToken));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task ConcurrentAddsDoNotCreateDuplicateRowsOrExceedStockAsync()
    {
        await using var data = await CartTestScope.CreateAsync(initialStock: 5);
        var repository = data.CreateRepository();
        var start = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<bool> AddAfterStartAsync()
        {
            await start.Task;
            try
            {
                await repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 4, TestCancellationToken);
                return true;
            }
            catch (CartQuantityExceedsStockException)
            {
                return false;
            }
        }

        var first = AddAfterStartAsync();
        var second = AddAfterStartAsync();
        start.SetResult(true);
        var outcomes = await Task.WhenAll(first, second);
        var items = await repository.GetItemsAsync(data.UserId, TestCancellationToken);

        Xunit.Assert.Single(outcomes, succeeded => succeeded);
        Xunit.Assert.Single(outcomes, succeeded => !succeeded);
        var finalItem = Xunit.Assert.Single(items);
        Xunit.Assert.Equal(4, finalItem.Quantity);
        Xunit.Assert.True(finalItem.Quantity <= finalItem.StockQuantity);
        Xunit.Assert.Equal(1, await data.CountItemsAsync(data.UserId, TestCancellationToken));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task ConcurrentGetOrCreateReturnsOneCartForUserAsync()
    {
        await using var data = await CartTestScope.CreateAsync();
        var repository = data.CreateRepository();
        var start = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<int> GetAfterStartAsync()
        {
            await start.Task;
            return (await repository.GetOrCreateCartAsync(data.UserId, TestCancellationToken)).CartId;
        }

        var first = GetAfterStartAsync();
        var second = GetAfterStartAsync();
        start.SetResult(true);
        var cartIds = await Task.WhenAll(first, second);

        Xunit.Assert.Equal(cartIds[0], cartIds[1]);
        Xunit.Assert.Equal(1, await data.CountCartsAsync(data.UserId, TestCancellationToken));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task ConcurrentRemovesHaveOneSuccessAndOneNotFoundAsync()
    {
        await using var data = await CartTestScope.CreateAsync();
        var repository = data.CreateRepository();
        await repository.AddOrIncreaseItemAsync(data.UserId, data.ProductId, 2, TestCancellationToken);
        var itemId = Xunit.Assert.Single(await repository.GetItemsAsync(data.UserId, TestCancellationToken)).CartItemId;
        var start = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<bool> RemoveAfterStartAsync()
        {
            await start.Task;
            try
            {
                await repository.RemoveItemAsync(data.UserId, itemId, TestCancellationToken);
                return true;
            }
            catch (CartItemNotFoundException)
            {
                return false;
            }
        }

        var first = RemoveAfterStartAsync();
        var second = RemoveAfterStartAsync();
        start.SetResult(true);
        var outcomes = await Task.WhenAll(first, second);

        Xunit.Assert.Single(outcomes, succeeded => succeeded);
        Xunit.Assert.Single(outcomes, succeeded => !succeeded);
        Xunit.Assert.Empty(await repository.GetItemsAsync(data.UserId, TestCancellationToken));
    }

    private sealed class CartTestScope : IAsyncDisposable
    {
        private readonly List<int> _userIds = [];

        private CartTestScope(SqlConnectionFactory factory) => Factory = factory;

        public SqlConnectionFactory Factory { get; }
        public int UserId => _userIds[0];
        public int CategoryId { get; private set; }
        public int ProductId { get; private set; }

        public static async Task<CartTestScope> CreateAsync(int initialStock = 10, decimal price = 100m)
        {
            var cancellationToken = Xunit.TestContext.Current.CancellationToken;
            var factory = TestDatabaseGuard.FromConfigurationOrSkip();
            var scope = new CartTestScope(factory);
            try
            {
                await using var connection = await scope.OpenVerifiedConnectionAsync(cancellationToken);
                await using var transaction = (SqlTransaction)await connection
                    .BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

                scope._userIds.Add(await InsertCustomerAsync(connection, transaction, cancellationToken));
                scope.CategoryId = await InsertCategoryAsync(connection, transaction, cancellationToken);
                scope.ProductId = await InsertProductAsync(connection, transaction, scope.CategoryId, initialStock, price,
                    cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return scope;
            }
            catch
            {
                await scope.DisposeAsync();
                throw;
            }
        }

        public CartRepository CreateRepository() => new(() => Factory);

        public CartService CreateService(CartRepository repository)
        {
            var session = new UserSession();
            session.SetUser(new SessionUser(UserId, "test-customer", "Test Customer", UserRole.Customer));
            return new CartService(repository, session);
        }

        public async Task<int> CreateAdditionalCustomerAsync(CancellationToken cancellationToken)
        {
            await using var connection = await OpenVerifiedConnectionAsync(cancellationToken);
            await using var transaction = (SqlTransaction)await connection
                .BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var userId = await InsertCustomerAsync(connection, transaction, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            _userIds.Add(userId);
            return userId;
        }

        public async Task SetProductStateAsync(bool isActive, int stockQuantity, CancellationToken cancellationToken)
        {
            await using var connection = await OpenVerifiedConnectionAsync(cancellationToken);
            await using var command = new SqlCommand("""
                UPDATE dbo.Products
                SET IsActive = @IsActive, StockQuantity = @StockQuantity
                WHERE ProductId = @ProductId;
                """, connection);
            command.Parameters.Add("@IsActive", SqlDbType.Bit).Value = isActive;
            command.Parameters.Add("@StockQuantity", SqlDbType.Int).Value = stockQuantity;
            command.Parameters.Add("@ProductId", SqlDbType.Int).Value = ProductId;
            Xunit.Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
        }

        public async Task<int> ReadStockAsync(CancellationToken cancellationToken)
        {
            await using var connection = await OpenVerifiedConnectionAsync(cancellationToken);
            await using var command = new SqlCommand("SELECT StockQuantity FROM dbo.Products WHERE ProductId = @ProductId;", connection);
            command.Parameters.Add("@ProductId", SqlDbType.Int).Value = ProductId;
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        }

        public async Task<int> CountCartsAsync(int userId, CancellationToken cancellationToken) => await CountAsync(
            "SELECT COUNT(*) FROM dbo.Carts WHERE UserId = @UserId;", "@UserId", userId, cancellationToken);

        public async Task<int> CountItemsAsync(int userId, CancellationToken cancellationToken) => await CountAsync("""
            SELECT COUNT(*)
            FROM dbo.CartItems AS ci
            INNER JOIN dbo.Carts AS c ON c.CartId = ci.CartId
            WHERE c.UserId = @UserId;
            """, "@UserId", userId, cancellationToken);

        public async ValueTask DisposeAsync()
        {
            if (_userIds.Count == 0 && CategoryId == 0 && ProductId == 0) return;

            await using var connection = await OpenVerifiedConnectionAsync(CancellationToken.None);
            await using var transaction = (SqlTransaction)await connection
                .BeginTransactionAsync(IsolationLevel.ReadCommitted, CancellationToken.None);
            try
            {
                foreach (var userId in _userIds)
                {
                    await using var deleteItems = new SqlCommand("""
                        DELETE ci
                        FROM dbo.CartItems AS ci
                        INNER JOIN dbo.Carts AS c ON c.CartId = ci.CartId
                        WHERE c.UserId = @UserId;
                        """, connection, transaction);
                    deleteItems.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
                    await deleteItems.ExecuteNonQueryAsync(CancellationToken.None);

                    await using var deleteCart = new SqlCommand("DELETE dbo.Carts WHERE UserId = @UserId;", connection, transaction);
                    deleteCart.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
                    await deleteCart.ExecuteNonQueryAsync(CancellationToken.None);
                }

                if (ProductId > 0)
                {
                    await using var deleteProduct = new SqlCommand("DELETE dbo.Products WHERE ProductId = @ProductId;", connection, transaction);
                    deleteProduct.Parameters.Add("@ProductId", SqlDbType.Int).Value = ProductId;
                    await deleteProduct.ExecuteNonQueryAsync(CancellationToken.None);
                }

                if (CategoryId > 0)
                {
                    await using var deleteCategory = new SqlCommand("DELETE dbo.Categories WHERE CategoryId = @CategoryId;", connection, transaction);
                    deleteCategory.Parameters.Add("@CategoryId", SqlDbType.Int).Value = CategoryId;
                    await deleteCategory.ExecuteNonQueryAsync(CancellationToken.None);
                }

                foreach (var userId in _userIds)
                {
                    await using var deleteUser = new SqlCommand("DELETE dbo.Users WHERE UserId = @UserId;", connection, transaction);
                    deleteUser.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
                    await deleteUser.ExecuteNonQueryAsync(CancellationToken.None);
                }

                await transaction.CommitAsync(CancellationToken.None);
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
        }

        private async Task<int> CountAsync(string sql, string parameterName, int value, CancellationToken cancellationToken)
        {
            await using var connection = await OpenVerifiedConnectionAsync(cancellationToken);
            await using var command = new SqlCommand(sql, connection);
            command.Parameters.Add(parameterName, SqlDbType.Int).Value = value;
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        }

        private async Task<SqlConnection> OpenVerifiedConnectionAsync(CancellationToken cancellationToken)
        {
            var connection = await Factory.OpenConnectionAsync(cancellationToken);
            if (!string.Equals(connection.Database, TestDatabaseGuard.ExpectedDatabase, StringComparison.OrdinalIgnoreCase))
            {
                await connection.DisposeAsync();
                throw new InvalidOperationException("Integration Test chỉ được phép kết nối SingleStoreSupermarket_Test.");
            }

            return connection;
        }

        private static async Task<int> InsertCustomerAsync(SqlConnection connection, SqlTransaction transaction,
            CancellationToken cancellationToken)
        {
            await using var command = new SqlCommand("""
                INSERT dbo.Users (Username, PasswordHash, FullName, Role)
                VALUES (@Username, @PasswordHash, @FullName, N'Customer');
                SELECT CONVERT(INT, SCOPE_IDENTITY());
                """, connection, transaction);
            command.Parameters.Add("@Username", SqlDbType.NVarChar, 50).Value = "cart_" + Guid.NewGuid().ToString("N");
            command.Parameters.Add("@PasswordHash", SqlDbType.NVarChar, 255).Value = "integration-test-only";
            command.Parameters.Add("@FullName", SqlDbType.NVarChar, 100).Value = "Cart Integration Test";
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        }

        private static async Task<int> InsertCategoryAsync(SqlConnection connection, SqlTransaction transaction,
            CancellationToken cancellationToken)
        {
            await using var command = new SqlCommand("""
                INSERT dbo.Categories (Name) VALUES (@Name);
                SELECT CONVERT(INT, SCOPE_IDENTITY());
                """, connection, transaction);
            command.Parameters.Add("@Name", SqlDbType.NVarChar, 100).Value = "cart_" + Guid.NewGuid().ToString("N");
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        }

        private static async Task<int> InsertProductAsync(SqlConnection connection, SqlTransaction transaction,
            int categoryId, int stockQuantity, decimal price, CancellationToken cancellationToken)
        {
            await using var command = new SqlCommand("""
                INSERT dbo.Products (CategoryId, Name, Price, StockQuantity, IsActive)
                VALUES (@CategoryId, @Name, @Price, @StockQuantity, 1);
                SELECT CONVERT(INT, SCOPE_IDENTITY());
                """, connection, transaction);
            command.Parameters.Add("@CategoryId", SqlDbType.Int).Value = categoryId;
            command.Parameters.Add("@Name", SqlDbType.NVarChar, 150).Value = "Cart integration " + Guid.NewGuid().ToString("N");
            var priceParameter = command.Parameters.Add("@Price", SqlDbType.Decimal);
            priceParameter.Precision = 18;
            priceParameter.Scale = 2;
            priceParameter.Value = price;
            command.Parameters.Add("@StockQuantity", SqlDbType.Int).Value = stockQuantity;
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        }
    }
}
