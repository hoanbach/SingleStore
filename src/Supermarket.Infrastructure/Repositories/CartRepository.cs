using System.Data;
using Microsoft.Data.SqlClient;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Models;
using Supermarket.Infrastructure.Data;

namespace Supermarket.Infrastructure.Repositories;

public sealed class CartRepository : ICartRepository
{
    private readonly Func<SqlConnectionFactory> _connectionFactory;

    public CartRepository(Func<SqlConnectionFactory> connectionFactory) =>
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));

    public async Task<Cart> GetOrCreateCartAsync(int userId, CancellationToken cancellationToken = default)
    {
        ValidateId(userId, nameof(userId));
        try
        {
            return await InSerializableTransactionAsync(
                (connection, transaction, token) => GetOrCreateCartInTransactionAsync(connection, transaction, userId, token),
                cancellationToken).ConfigureAwait(false);
        }
        catch (SqlException exception) when (IsUniqueViolation(exception))
        {
            // Nếu UNIQUE(UserId) chặn đồng thời, đọc lại đúng dòng sau rollback thay vì trả lỗi duplicate thô.
            var existingCartId = await FindCartIdAfterConflictAsync(userId, cancellationToken).ConfigureAwait(false);
            if (existingCartId is not null)
                return new Cart { CartId = existingCartId.Value, UserId = userId };

            throw CreateDatabaseException(exception);
        }
        catch (SqlException exception)
        {
            throw CreateDatabaseException(exception);
        }
    }

    public async Task<IReadOnlyList<CartItemDetails>> GetItemsAsync(int userId,
        CancellationToken cancellationToken = default)
    {
        ValidateId(userId, nameof(userId));
        try
        {
            var factory = _connectionFactory();
            await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand("""
                SELECT ci.CartItemId, p.ProductId, p.Name, ci.Quantity, p.Price, p.StockQuantity, p.IsActive
                FROM dbo.Carts AS c
                INNER JOIN dbo.CartItems AS ci ON ci.CartId = c.CartId
                INNER JOIN dbo.Products AS p ON p.ProductId = ci.ProductId
                WHERE c.UserId = @UserId
                ORDER BY ci.CartItemId;
                """, connection);
            command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var items = new List<CartItemDetails>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                items.Add(new CartItemDetails(
                    reader.GetInt32(0),
                    reader.GetInt32(1),
                    reader.GetString(2),
                    reader.GetInt32(3),
                    reader.GetDecimal(4),
                    reader.GetInt32(5),
                    reader.GetBoolean(6)));
            }

            return items;
        }
        catch (SqlException exception)
        {
            throw CreateDatabaseException(exception);
        }
    }

    public async Task<Product?> GetProductAsync(int userId, int productId,
        CancellationToken cancellationToken = default)
    {
        ValidateId(userId, nameof(userId));
        ValidateId(productId, nameof(productId));
        try
        {
            var factory = _connectionFactory();
            await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand("""
                SELECT p.ProductId, p.CategoryId, p.Name, p.Price, p.StockQuantity, p.IsActive
                FROM dbo.Products AS p
                WHERE p.ProductId = @ProductId
                  AND EXISTS
                  (
                      SELECT 1
                      FROM dbo.Users AS u
                      WHERE u.UserId = @UserId AND u.Role = N'Customer'
                  );
                """, connection);
            command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
            command.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId;

            await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken)
                .ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadProduct(reader) : null;
        }
        catch (SqlException exception)
        {
            throw CreateDatabaseException(exception);
        }
    }

    public async Task AddOrIncreaseItemAsync(int userId, int productId, int quantity,
        CancellationToken cancellationToken = default)
    {
        ValidateId(userId, nameof(userId));
        ValidateId(productId, nameof(productId));
        if (quantity <= 0) throw new ArgumentOutOfRangeException(nameof(quantity));

        // Retry duplicate-key race only after rollback; the next transaction re-reads Cart/Product/CartItem state.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                await InSerializableTransactionAsync(async (connection, transaction, token) =>
                {
                    var cart = await GetOrCreateCartInTransactionAsync(connection, transaction, userId, token)
                        .ConfigureAwait(false);
                    var product = await GetLockedProductAsync(connection, transaction, productId, token)
                        .ConfigureAwait(false) ?? throw new CartProductNotFoundException(productId);
                    if (!product.IsActive) throw new ProductUnavailableException(productId);

                    var existing = await FindCartItemByProductAsync(connection, transaction, cart.CartId, productId, token)
                        .ConfigureAwait(false);
                    var requestedTotal = (long)(existing?.Quantity ?? 0) + quantity;
                    if (requestedTotal > product.StockQuantity)
                        throw new CartQuantityExceedsStockException(productId, requestedTotal, product.StockQuantity);

                    if (existing is null)
                    {
                        await using var insert = new SqlCommand("""
                            INSERT dbo.CartItems (CartId, ProductId, Quantity)
                            VALUES (@CartId, @ProductId, @Quantity);
                            """, connection, transaction);
                        insert.Parameters.Add("@CartId", SqlDbType.Int).Value = cart.CartId;
                        insert.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId;
                        insert.Parameters.Add("@Quantity", SqlDbType.Int).Value = quantity;
                        await insert.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    }
                    else
                    {
                        await using var update = new SqlCommand("""
                            UPDATE dbo.CartItems
                            SET Quantity = @Quantity
                            WHERE CartItemId = @CartItemId AND CartId = @CartId;
                            """, connection, transaction);
                        update.Parameters.Add("@Quantity", SqlDbType.Int).Value = (int)requestedTotal;
                        update.Parameters.Add("@CartItemId", SqlDbType.Int).Value = existing.CartItemId;
                        update.Parameters.Add("@CartId", SqlDbType.Int).Value = cart.CartId;
                        if (await update.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                            throw new CartItemNotFoundException(existing.CartItemId);
                    }

                    return true;
                }, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (SqlException exception) when (IsUniqueViolation(exception) && attempt == 0)
            {
                // Retry enters a new transaction and reads the unique row before deciding insert vs. increment.
            }
            catch (SqlException exception)
            {
                throw CreateDatabaseException(exception);
            }
        }

        throw new InvalidOperationException("Không thể hoàn tất cập nhật giỏ hàng do xung đột dữ liệu đồng thời.");
    }

    public async Task UpdateQuantityAsync(int userId, int cartItemId, int quantity,
        CancellationToken cancellationToken = default)
    {
        ValidateId(userId, nameof(userId));
        ValidateId(cartItemId, nameof(cartItemId));
        if (quantity <= 0) throw new ArgumentOutOfRangeException(nameof(quantity));

        try
        {
            await InSerializableTransactionAsync(async (connection, transaction, token) =>
            {
                var cartId = await GetExistingCartIdInTransactionAsync(connection, transaction, userId, token)
                    .ConfigureAwait(false) ?? throw new CartItemNotFoundException(cartItemId);
                var item = await FindCartItemAsync(connection, transaction, cartId, cartItemId, token)
                    .ConfigureAwait(false) ?? throw new CartItemNotFoundException(cartItemId);
                var product = await GetLockedProductAsync(connection, transaction, item.ProductId, token)
                    .ConfigureAwait(false) ?? throw new CartProductNotFoundException(item.ProductId);
                if (!product.IsActive) throw new ProductUnavailableException(item.ProductId);
                if (quantity > product.StockQuantity)
                    throw new CartQuantityExceedsStockException(item.ProductId, quantity, product.StockQuantity);

                await using var command = new SqlCommand("""
                    UPDATE dbo.CartItems
                    SET Quantity = @Quantity
                    WHERE CartItemId = @CartItemId AND CartId = @CartId;
                    """, connection, transaction);
                command.Parameters.Add("@Quantity", SqlDbType.Int).Value = quantity;
                command.Parameters.Add("@CartItemId", SqlDbType.Int).Value = cartItemId;
                command.Parameters.Add("@CartId", SqlDbType.Int).Value = cartId;
                if (await command.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                    throw new CartItemNotFoundException(cartItemId);

                return true;
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (SqlException exception)
        {
            throw CreateDatabaseException(exception);
        }
    }

    public async Task RemoveItemAsync(int userId, int cartItemId, CancellationToken cancellationToken = default)
    {
        ValidateId(userId, nameof(userId));
        ValidateId(cartItemId, nameof(cartItemId));
        try
        {
            await InSerializableTransactionAsync(async (connection, transaction, token) =>
            {
                var cartId = await GetExistingCartIdInTransactionAsync(connection, transaction, userId, token)
                    .ConfigureAwait(false) ?? throw new CartItemNotFoundException(cartItemId);
                await using var command = new SqlCommand("""
                    DELETE FROM dbo.CartItems
                    WHERE CartId = @CartId AND CartItemId = @CartItemId;
                    """, connection, transaction);
                command.Parameters.Add("@CartId", SqlDbType.Int).Value = cartId;
                command.Parameters.Add("@CartItemId", SqlDbType.Int).Value = cartItemId;
                if (await command.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                    throw new CartItemNotFoundException(cartItemId);
                return true;
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (SqlException exception)
        {
            throw CreateDatabaseException(exception);
        }
    }

    public async Task ClearItemsAsync(int userId, CancellationToken cancellationToken = default)
    {
        ValidateId(userId, nameof(userId));
        try
        {
            await InSerializableTransactionAsync(async (connection, transaction, token) =>
            {
                var cartId = await GetExistingCartIdInTransactionAsync(connection, transaction, userId, token)
                    .ConfigureAwait(false);
                if (cartId is null) return 0;

                await using var command = new SqlCommand("DELETE dbo.CartItems WHERE CartId = @CartId;", connection, transaction);
                command.Parameters.Add("@CartId", SqlDbType.Int).Value = cartId.Value;
                return await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (SqlException exception)
        {
            throw CreateDatabaseException(exception);
        }
    }

    private async Task<T> InSerializableTransactionAsync<T>(
        Func<SqlConnection, SqlTransaction, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        var factory = _connectionFactory();
        await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection
            .BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await operation(connection, transaction, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch
        {
            try
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Ưu tiên lỗi nghiệp vụ/lỗi SQL ban đầu; Dispose connection cũng kết thúc transaction còn mở.
            }

            throw;
        }
    }

    private static async Task<Cart> GetOrCreateCartInTransactionAsync(SqlConnection connection, SqlTransaction transaction,
        int userId, CancellationToken cancellationToken)
    {
        var existingCartId = await GetExistingCartIdInTransactionAsync(connection, transaction, userId, cancellationToken)
            .ConfigureAwait(false);
        if (existingCartId is not null)
            return new Cart { CartId = existingCartId.Value, UserId = userId };

        await using var command = new SqlCommand("""
            INSERT dbo.Carts (UserId) VALUES (@UserId);
            SELECT CONVERT(INT, SCOPE_IDENTITY());
            """, connection, transaction);
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
        var cartId = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (cartId is null or DBNull)
            throw new InvalidOperationException("SQL Server không trả CartId sau khi tạo giỏ hàng.");
        return new Cart { CartId = Convert.ToInt32(cartId), UserId = userId };
    }

    private static async Task<int?> GetExistingCartIdInTransactionAsync(SqlConnection connection, SqlTransaction transaction,
        int userId, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT CartId
            FROM dbo.Carts WITH (UPDLOCK, HOLDLOCK)
            WHERE UserId = @UserId;
            """, connection, transaction);
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is null or DBNull ? null : Convert.ToInt32(value);
    }

    private async Task<int?> FindCartIdAfterConflictAsync(int userId, CancellationToken cancellationToken)
    {
        try
        {
            var factory = _connectionFactory();
            await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand("SELECT CartId FROM dbo.Carts WHERE UserId = @UserId;", connection);
            command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
            var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return value is null or DBNull ? null : Convert.ToInt32(value);
        }
        catch (SqlException exception)
        {
            throw CreateDatabaseException(exception);
        }
    }

    private static async Task<Product?> GetLockedProductAsync(SqlConnection connection, SqlTransaction transaction,
        int productId, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT ProductId, CategoryId, Name, Price, StockQuantity, IsActive
            FROM dbo.Products WITH (UPDLOCK, HOLDLOCK)
            WHERE ProductId = @ProductId;
            """, connection, transaction);
        command.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId;
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken)
            .ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadProduct(reader) : null;
    }

    private static async Task<CartItem?> FindCartItemByProductAsync(SqlConnection connection, SqlTransaction transaction,
        int cartId, int productId, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT CartItemId, CartId, ProductId, Quantity
            FROM dbo.CartItems WITH (UPDLOCK, HOLDLOCK)
            WHERE CartId = @CartId AND ProductId = @ProductId;
            """, connection, transaction);
        command.Parameters.Add("@CartId", SqlDbType.Int).Value = cartId;
        command.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId;
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken)
            .ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadCartItem(reader) : null;
    }

    private static async Task<CartItem?> FindCartItemAsync(SqlConnection connection, SqlTransaction transaction,
        int cartId, int cartItemId, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT CartItemId, CartId, ProductId, Quantity
            FROM dbo.CartItems WITH (UPDLOCK, HOLDLOCK)
            WHERE CartId = @CartId AND CartItemId = @CartItemId;
            """, connection, transaction);
        command.Parameters.Add("@CartId", SqlDbType.Int).Value = cartId;
        command.Parameters.Add("@CartItemId", SqlDbType.Int).Value = cartItemId;
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken)
            .ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadCartItem(reader) : null;
    }

    private static Product ReadProduct(SqlDataReader reader) => new()
    {
        ProductId = reader.GetInt32(0),
        CategoryId = reader.GetInt32(1),
        Name = reader.GetString(2),
        Price = reader.GetDecimal(3),
        StockQuantity = reader.GetInt32(4),
        IsActive = reader.GetBoolean(5)
    };

    private static CartItem ReadCartItem(SqlDataReader reader) => new()
    {
        CartItemId = reader.GetInt32(0),
        CartId = reader.GetInt32(1),
        ProductId = reader.GetInt32(2),
        Quantity = reader.GetInt32(3)
    };

    private static bool IsUniqueViolation(SqlException exception) => exception.Number is 2601 or 2627;

    private static InvalidOperationException CreateDatabaseException(SqlException exception) => exception.Number switch
    {
        547 => new InvalidOperationException("Thao tác giỏ hàng vi phạm quan hệ hoặc điều kiện dữ liệu trong cơ sở dữ liệu."),
        2601 or 2627 => new InvalidOperationException("Thao tác giỏ hàng xung đột với một dòng dữ liệu duy nhất đã tồn tại."),
        _ => new InvalidOperationException("Không thể hoàn tất thao tác giỏ hàng do lỗi lưu trữ dữ liệu.")
    };

    private static void ValidateId(int id, string parameterName)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(parameterName);
    }
}
