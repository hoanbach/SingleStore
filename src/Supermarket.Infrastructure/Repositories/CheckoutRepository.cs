using System.Data;
using Microsoft.Data.SqlClient;
using Supermarket.Core.DTOs;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Models;
using Supermarket.Infrastructure.Data;

namespace Supermarket.Infrastructure.Repositories;

public sealed class CheckoutRepository : ICheckoutRepository
{
    private const int MaximumDeadlockRetries = 2;
    private const decimal MaximumOrderTotal = 9999999999999999.99m;
    private readonly Func<SqlConnectionFactory> _connectionFactory;
    private readonly Action<CheckoutFaultPoint>? _faultInjection;
    private readonly Func<SqlTransaction, CancellationToken, Task> _commitTransaction;

    public CheckoutRepository(Func<SqlConnectionFactory> connectionFactory)
        : this(connectionFactory, null, null) { }

    internal CheckoutRepository(Func<SqlConnectionFactory> connectionFactory,
        Action<CheckoutFaultPoint>? faultInjection,
        Func<SqlTransaction, CancellationToken, Task>? commitTransaction = null)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _faultInjection = faultInjection;
        _commitTransaction = commitTransaction ?? DefaultCommitTransactionAsync;
    }

    private static Task DefaultCommitTransactionAsync(SqlTransaction transaction, CancellationToken cancellationToken) =>
        transaction.CommitAsync(cancellationToken);

    public async Task<CheckoutSnapshot> GetSnapshotAsync(int userId,
        CancellationToken cancellationToken = default)
    {
        ValidateUserId(userId);
        try
        {
            var factory = _connectionFactory();
            await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            var loaded = await LoadCartAsync(connection, null, userId, lockRows: false, cancellationToken)
                .ConfigureAwait(false);
            return loaded.Snapshot;
        }
        catch (SqlException exception)
        {
            throw new CheckoutPersistenceException(exception);
        }
    }

    public async Task<CheckoutReceipt> CheckoutAsync(int userId, CheckoutRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateUserId(userId);
        ValidateRequest(request);

        for (var attempt = 0; attempt <= MaximumDeadlockRetries; attempt++)
        {
            try
            {
                return await CheckoutOnceAsync(userId, request, cancellationToken).ConfigureAwait(false);
            }
            catch (SqlException exception) when (exception.Number == 1205 && attempt < MaximumDeadlockRetries)
            {
                // SQL Server dã rollback victim; ch? retry deadlock, ch?y l?i toàn b? transaction m?i.
            }
            catch (SqlException exception)
            {
                throw new CheckoutPersistenceException(exception);
            }
        }

        throw new CheckoutPersistenceException(new InvalidOperationException("Deadlock retry limit reached."));
    }

    private async Task<CheckoutReceipt> CheckoutOnceAsync(int userId, CheckoutRequest request,
        CancellationToken cancellationToken)
    {
        var factory = _connectionFactory();
        await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection
            .BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);

        var commitAttempted = false;
        try
        {
            // M?i lu?ng ghi Cart trong M07 khóa Cart tru?c; Checkout gi? cùng th? t? d? tu?n t? hóa thay d?i gi?.
            var loaded = await LoadCartAsync(connection, transaction, userId, lockRows: true, cancellationToken)
                .ConfigureAwait(false);
            EnsureSnapshotMatches(request, loaded.Snapshot);
            EnsureProductsAvailable(loaded.Snapshot);
            var total = CalculateTotal(loaded.Snapshot.Items);

            var order = await InsertOrderAsync(connection, transaction, userId, total, cancellationToken)
                .ConfigureAwait(false);
            var orderItems = await InsertOrderItemsAsync(connection, transaction, order.OrderId,
                loaded.Snapshot.Items, cancellationToken).ConfigureAwait(false);

            foreach (var item in loaded.Snapshot.Items.OrderBy(item => item.ProductId))
            {
                await DecrementStockAsync(connection, transaction, item, cancellationToken).ConfigureAwait(false);
            }

            // Internal-only seam used by SQL integration tests to prove rollback after writes.
            _faultInjection?.Invoke(CheckoutFaultPoint.AfterOrderAndStockUpdatesBeforeCartDelete);

            foreach (var cartItem in loaded.CartItems.OrderBy(item => item.ProductId))
            {
                await DeletePurchasedCartItemAsync(connection, transaction, loaded.CartId!.Value,
                    cartItem, cancellationToken).ConfigureAwait(false);
            }

            commitAttempted = true;
            try
            {
                await _commitTransaction(transaction, cancellationToken).ConfigureAwait(false);
            }
            catch (SqlException exception) when (exception.Number == 1205)
            {
                // SQL Server xác nhận transaction này là deadlock victim và đã rollback.
                // Để lỗi 1205 về retry loop bên ngoài chạy lại toàn bộ transaction.
                throw;
            }
            catch (Exception exception)
            {
                // Ngoài deadlock 1205, không đủ căn cứ xác định Commit thất bại:
                // không rollback/retry vì transaction có thể đã được commit.
                throw new CheckoutOutcomeUnknownException(exception);
            }

            return new CheckoutReceipt(order, orderItems);
        }
        catch
        {
            if (!commitAttempted)
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                    // Gi? l?i g?c; dóng connection cung k?t thúc transaction còn m?.
                }
            }

            throw;
        }
    }

    private static async Task<LoadedCart> LoadCartAsync(SqlConnection connection, SqlTransaction? transaction,
        int userId, bool lockRows, CancellationToken cancellationToken)
    {
        var userRole = await ReadUserRoleAsync(connection, transaction, userId, lockRows, cancellationToken)
            .ConfigureAwait(false);
        if (userRole is null) throw new CheckoutCustomerNotFoundException(userId);
        if (!string.Equals(userRole, "Customer", StringComparison.Ordinal))
            throw new CheckoutAuthorizationException();

        var cartId = await ReadCartIdAsync(connection, transaction, userId, lockRows, cancellationToken)
            .ConfigureAwait(false);
        if (cartId is null)
            return new LoadedCart(null, new CheckoutSnapshot([]), []);

        var cartItems = await ReadCartItemKeysAsync(connection, transaction, cartId.Value, lockRows, cancellationToken)
            .ConfigureAwait(false);
        var snapshotItems = new List<CheckoutSnapshotItem>(cartItems.Count);

        // Product locks are acquired one at a time in stable ProductId order.
        foreach (var cartItem in cartItems.OrderBy(item => item.ProductId))
        {
            var product = await ReadProductAsync(connection, transaction, cartItem.ProductId, lockRows, cancellationToken)
                .ConfigureAwait(false);
            if (product is null) throw new CheckoutSnapshotChangedException();

            snapshotItems.Add(new CheckoutSnapshotItem(product.ProductId, product.Name, product.Price,
                cartItem.Quantity, product.StockQuantity, product.IsActive));
        }

        return new LoadedCart(cartId, new CheckoutSnapshot(snapshotItems), cartItems);
    }

    private static async Task<string?> ReadUserRoleAsync(SqlConnection connection, SqlTransaction? transaction,
        int userId, bool lockRows, CancellationToken cancellationToken)
    {
        var hint = lockRows ? " WITH (UPDLOCK, HOLDLOCK)" : string.Empty;
        await using var command = new SqlCommand(
            $"SELECT Role FROM dbo.Users{hint} WHERE UserId = @UserId;", connection, transaction);
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is null or DBNull ? null : Convert.ToString(value);
    }

    private static async Task<int?> ReadCartIdAsync(SqlConnection connection, SqlTransaction? transaction,
        int userId, bool lockRows, CancellationToken cancellationToken)
    {
        var hint = lockRows ? " WITH (UPDLOCK, HOLDLOCK)" : string.Empty;
        await using var command = new SqlCommand(
            $"SELECT CartId FROM dbo.Carts{hint} WHERE UserId = @UserId;", connection, transaction);
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is null or DBNull ? null : Convert.ToInt32(value);
    }

    private static async Task<List<CartItemKey>> ReadCartItemKeysAsync(SqlConnection connection,
        SqlTransaction? transaction, int cartId, bool lockRows, CancellationToken cancellationToken)
    {
        var hint = lockRows ? " WITH (UPDLOCK, HOLDLOCK)" : string.Empty;
        await using var command = new SqlCommand($"""
            SELECT CartItemId, ProductId, Quantity
            FROM dbo.CartItems{hint}
            WHERE CartId = @CartId
            ORDER BY ProductId, CartItemId;
            """, connection, transaction);
        command.Parameters.Add("@CartId", SqlDbType.Int).Value = cartId;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var items = new List<CartItemKey>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new CartItemKey(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2)));
        }

        return items;
    }

    private static async Task<ProductState?> ReadProductAsync(SqlConnection connection, SqlTransaction? transaction,
        int productId, bool lockRows, CancellationToken cancellationToken)
    {
        var hint = lockRows ? " WITH (UPDLOCK, HOLDLOCK)" : string.Empty;
        await using var command = new SqlCommand($"""
            SELECT ProductId, Name, Price, StockQuantity, IsActive
            FROM dbo.Products{hint}
            WHERE ProductId = @ProductId;
            """, connection, transaction);
        command.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId;

        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken)
            .ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) return null;

        return new ProductState(reader.GetInt32(0), reader.GetString(1), reader.GetDecimal(2),
            reader.GetInt32(3), reader.GetBoolean(4));
    }

    private static void EnsureSnapshotMatches(CheckoutRequest request, CheckoutSnapshot snapshot)
    {
        if (snapshot.Items.Count == 0) throw new CheckoutCartEmptyException();
        if (request.Items.Count != snapshot.Items.Count) throw new CheckoutSnapshotChangedException();

        var current = snapshot.Items.ToDictionary(item => item.ProductId);
        foreach (var confirmed in request.Items)
        {
            if (!current.TryGetValue(confirmed.ProductId, out var item) ||
                !string.Equals(item.ProductName, confirmed.ProductName, StringComparison.Ordinal) ||
                item.UnitPrice != confirmed.UnitPrice ||
                item.Quantity != confirmed.Quantity)
            {
                throw new CheckoutSnapshotChangedException();
            }
        }
    }

    private static void EnsureProductsAvailable(CheckoutSnapshot snapshot)
    {
        foreach (var item in snapshot.Items)
        {
            if (!item.IsActive) throw new CheckoutProductUnavailableException(item.ProductId);
            if (item.Quantity > item.StockQuantity)
                throw new CheckoutInsufficientStockException(item.ProductId, item.Quantity, item.StockQuantity);
        }
    }

    private static decimal CalculateTotal(IEnumerable<CheckoutSnapshotItem> items)
    {
        decimal total = 0;
        try
        {
            foreach (var item in items)
            {
                total = checked(total + checked(item.UnitPrice * item.Quantity));
                if (total > MaximumOrderTotal) throw new CheckoutTotalOverflowException();
            }
        }
        catch (OverflowException exception)
        {
            throw new CheckoutTotalOverflowException(exception);
        }

        return total;
    }

    private static async Task<Order> InsertOrderAsync(SqlConnection connection, SqlTransaction transaction,
        int userId, decimal total, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            INSERT dbo.Orders (UserId, TotalAmount, Status, PaymentStatus)
            OUTPUT INSERTED.OrderId, INSERTED.OrderDate
            VALUES (@UserId, @TotalAmount, N'Pending', N'Paid');
            """, connection, transaction);
        command.Parameters.Add("@UserId", SqlDbType.Int).Value = userId;
        AddDecimalParameter(command, "@TotalAmount", total);

        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken)
            .ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("SQL Server không tr? OrderId sau khi t?o don.");

        return new Order
        {
            OrderId = reader.GetInt32(0),
            UserId = userId,
            OrderDate = reader.GetDateTime(1),
            TotalAmount = total,
            Status = Supermarket.Core.Enums.OrderStatus.Pending,
            PaymentStatus = "Paid"
        };
    }

    private static async Task<List<OrderItem>> InsertOrderItemsAsync(SqlConnection connection,
        SqlTransaction transaction, int orderId, IReadOnlyList<CheckoutSnapshotItem> snapshotItems,
        CancellationToken cancellationToken)
    {
        var orderItems = new List<OrderItem>(snapshotItems.Count);
        foreach (var item in snapshotItems.OrderBy(item => item.ProductId))
        {
            await using var command = new SqlCommand("""
                INSERT dbo.OrderItems (OrderId, ProductId, ProductNameSnapshot, UnitPrice, Quantity)
                OUTPUT INSERTED.OrderItemId
                VALUES (@OrderId, @ProductId, @ProductNameSnapshot, @UnitPrice, @Quantity);
                """, connection, transaction);
            command.Parameters.Add("@OrderId", SqlDbType.Int).Value = orderId;
            command.Parameters.Add("@ProductId", SqlDbType.Int).Value = item.ProductId;
            command.Parameters.Add("@ProductNameSnapshot", SqlDbType.NVarChar, 150).Value = item.ProductName;
            AddDecimalParameter(command, "@UnitPrice", item.UnitPrice);
            command.Parameters.Add("@Quantity", SqlDbType.Int).Value = item.Quantity;

            var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            if (value is null or DBNull)
                throw new InvalidOperationException("SQL Server không tr? OrderItemId sau khi t?o dòng don.");

            orderItems.Add(new OrderItem
            {
                OrderItemId = Convert.ToInt32(value),
                OrderId = orderId,
                ProductId = item.ProductId,
                ProductNameSnapshot = item.ProductName,
                UnitPrice = item.UnitPrice,
                Quantity = item.Quantity
            });
        }

        return orderItems;
    }

    private static async Task DecrementStockAsync(SqlConnection connection, SqlTransaction transaction,
        CheckoutSnapshotItem item, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            UPDATE dbo.Products
            SET StockQuantity = StockQuantity - @Quantity
            WHERE ProductId = @ProductId
              AND IsActive = 1
              AND StockQuantity >= @Quantity;
            """, connection, transaction);
        command.Parameters.Add("@Quantity", SqlDbType.Int).Value = item.Quantity;
        command.Parameters.Add("@ProductId", SqlDbType.Int).Value = item.ProductId;
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            throw new CheckoutConcurrencyException();
    }

    private static async Task DeletePurchasedCartItemAsync(SqlConnection connection, SqlTransaction transaction,
        int cartId, CartItemKey item, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            DELETE dbo.CartItems
            WHERE CartId = @CartId
              AND CartItemId = @CartItemId
              AND ProductId = @ProductId
              AND Quantity = @Quantity;
            """, connection, transaction);
        command.Parameters.Add("@CartId", SqlDbType.Int).Value = cartId;
        command.Parameters.Add("@CartItemId", SqlDbType.Int).Value = item.CartItemId;
        command.Parameters.Add("@ProductId", SqlDbType.Int).Value = item.ProductId;
        command.Parameters.Add("@Quantity", SqlDbType.Int).Value = item.Quantity;
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            throw new CheckoutConcurrencyException();
    }

    private static void AddDecimalParameter(SqlCommand command, string name, decimal value)
    {
        var parameter = command.Parameters.Add(name, SqlDbType.Decimal);
        parameter.Precision = 18;
        parameter.Scale = 2;
        parameter.Value = value;
    }

    private static void ValidateUserId(int userId)
    {
        if (userId <= 0) throw new ArgumentOutOfRangeException(nameof(userId));
    }

    private static void ValidateRequest(CheckoutRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Items is null || request.Items.Count == 0) throw new CheckoutCartEmptyException();
        var productIds = new HashSet<int>();
        foreach (var item in request.Items)
        {
            if (item is null || item.ProductId <= 0 || item.Quantity <= 0 ||
                string.IsNullOrWhiteSpace(item.ProductName) || item.ProductName.Length > 150 ||
                item.UnitPrice < 0 || item.UnitPrice > MaximumOrderTotal ||
                item.UnitPrice * 100m != decimal.Truncate(item.UnitPrice * 100m))
            {
                throw new CheckoutValidationException("Snapshot Checkout không h?p l?.", nameof(request));
            }

            if (!productIds.Add(item.ProductId))
                throw new CheckoutValidationException("Snapshot không du?c ch?a s?n ph?m trùng.", nameof(request));
        }
    }

    private sealed record CartItemKey(int CartItemId, int ProductId, int Quantity);
    private sealed record ProductState(int ProductId, string Name, decimal Price, int StockQuantity, bool IsActive);
    private sealed record LoadedCart(int? CartId, CheckoutSnapshot Snapshot, IReadOnlyList<CartItemKey> CartItems);
}

internal enum CheckoutFaultPoint
{
    AfterOrderAndStockUpdatesBeforeCartDelete
}
