using System.Data;
using Microsoft.Data.SqlClient;
using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Interfaces;
using Supermarket.Infrastructure.Data;

namespace Supermarket.Infrastructure.Repositories;

public sealed class OrderRepository : IOrderRepository
{
    private readonly Func<SqlConnectionFactory> _connectionFactory;

    public OrderRepository(Func<SqlConnectionFactory> connectionFactory) =>
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));

    public Task<IReadOnlyList<OrderSummaryDto>> SearchAsync(OrderSearchCriteria criteria,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        return QuerySummariesAsync(requiredUserId: null, criteria, includeCustomerMatch: true, cancellationToken);
    }

    public Task<IReadOnlyList<OrderSummaryDto>> GetByUserIdAsync(int userId, OrderSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        if (userId <= 0) throw new ArgumentOutOfRangeException(nameof(userId));
        return QuerySummariesAsync(requiredUserId: userId, criteria ?? new OrderSearchCriteria(),
            includeCustomerMatch: false, cancellationToken);
    }

    public async Task<OrderDetailDto?> GetDetailByIdAsync(int orderId, int? requiredUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (orderId <= 0) throw new ArgumentOutOfRangeException(nameof(orderId));
        if (requiredUserId is <= 0) throw new ArgumentOutOfRangeException(nameof(requiredUserId));

        try
        {
            var factory = _connectionFactory();
            await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

            await using var headerCommand = new SqlCommand("""
                SELECT
                    o.OrderId,
                    o.UserId,
                    u.Username,
                    u.FullName,
                    o.OrderDate,
                    o.TotalAmount,
                    o.Status,
                    o.PaymentStatus
                FROM dbo.Orders AS o
                INNER JOIN dbo.Users AS u ON u.UserId = o.UserId
                WHERE o.OrderId = @OrderId
                  AND (@RequiredUserId IS NULL OR o.UserId = @RequiredUserId);
                """, connection);
            headerCommand.Parameters.Add("@OrderId", SqlDbType.Int).Value = orderId;
            headerCommand.Parameters.Add("@RequiredUserId", SqlDbType.Int).Value = (object?)requiredUserId ?? DBNull.Value;

            OrderHeader? header;
            await using (var reader = await headerCommand.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken)
                .ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    return null;

                header = new OrderHeader(
                    reader.GetInt32(0),
                    reader.GetInt32(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetDateTime(4),
                    reader.GetDecimal(5),
                    ParseOrderStatus(reader.GetString(6)),
                    reader.GetString(7));
            }

            await using var itemsCommand = new SqlCommand("""
                SELECT OrderItemId, ProductId, ProductNameSnapshot, UnitPrice, Quantity
                FROM dbo.OrderItems
                WHERE OrderId = @OrderId
                ORDER BY OrderItemId;
                """, connection);
            itemsCommand.Parameters.Add("@OrderId", SqlDbType.Int).Value = orderId;

            var items = new List<OrderItemDetailDto>();
            await using var itemReader = await itemsCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await itemReader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var unitPrice = itemReader.GetDecimal(3);
                var quantity = itemReader.GetInt32(4);
                items.Add(new OrderItemDetailDto(
                    itemReader.GetInt32(0),
                    itemReader.GetInt32(1),
                    itemReader.GetString(2),
                    unitPrice,
                    quantity,
                    unitPrice * quantity));
            }

            return new OrderDetailDto(
                header.OrderId,
                header.UserId,
                header.CustomerUsername,
                header.CustomerFullName,
                header.OrderDate,
                header.TotalAmount,
                header.Status,
                header.PaymentStatus,
                Array.AsReadOnly(items.ToArray()));
        }
        catch (SqlException exception)
        {
            throw CreatePersistenceException(exception);
        }
    }

    public async Task<OrderStatusUpdateResult> UpdateStatusAsync(int orderId, OrderStatus expectedCurrentStatus,
        OrderStatus newStatus, CancellationToken cancellationToken = default)
    {
        if (orderId <= 0) throw new ArgumentOutOfRangeException(nameof(orderId));
        var expectedSql = ToSqlStatus(expectedCurrentStatus, nameof(expectedCurrentStatus));
        var newSql = ToSqlStatus(newStatus, nameof(newStatus));

        try
        {
            var factory = _connectionFactory();
            await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

            await using var updateCommand = new SqlCommand("""
                UPDATE dbo.Orders
                SET Status = @NewStatus
                WHERE OrderId = @OrderId
                  AND Status = @ExpectedCurrentStatus;
                """, connection);
            updateCommand.Parameters.Add("@NewStatus", SqlDbType.NVarChar, 20).Value = newSql;
            updateCommand.Parameters.Add("@OrderId", SqlDbType.Int).Value = orderId;
            updateCommand.Parameters.Add("@ExpectedCurrentStatus", SqlDbType.NVarChar, 20).Value = expectedSql;

            if (await updateCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1)
                return OrderStatusUpdateResult.Updated;

            await using var existsCommand = new SqlCommand(
                "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.Orders WHERE OrderId = @OrderId) THEN 1 ELSE 0 END;",
                connection);
            existsCommand.Parameters.Add("@OrderId", SqlDbType.Int).Value = orderId;
            var exists = Convert.ToInt32(await existsCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)) == 1;
            return exists ? OrderStatusUpdateResult.StatusConflict : OrderStatusUpdateResult.NotFound;
        }
        catch (SqlException exception)
        {
            throw CreatePersistenceException(exception);
        }
    }

    private async Task<IReadOnlyList<OrderSummaryDto>> QuerySummariesAsync(int? requiredUserId,
        OrderSearchCriteria criteria, bool includeCustomerMatch, CancellationToken cancellationToken)
    {
        var searchTerm = string.IsNullOrWhiteSpace(criteria.SearchTerm) ? null : criteria.SearchTerm.Trim();
        var statusSql = criteria.Status is null ? null : ToSqlStatus(criteria.Status.Value, nameof(criteria));

        try
        {
            var factory = _connectionFactory();
            await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand("""
                SELECT
                    o.OrderId,
                    o.UserId,
                    u.Username,
                    u.FullName,
                    o.OrderDate,
                    COALESCE(SUM(oi.Quantity), 0) AS ItemCount,
                    COUNT(DISTINCT oi.ProductId) AS DistinctProductCount,
                    o.TotalAmount,
                    o.Status,
                    o.PaymentStatus
                FROM dbo.Orders AS o
                INNER JOIN dbo.Users AS u ON u.UserId = o.UserId
                LEFT JOIN dbo.OrderItems AS oi ON oi.OrderId = o.OrderId
                WHERE (@RequiredUserId IS NULL OR o.UserId = @RequiredUserId)
                  AND (@Status IS NULL OR o.Status = @Status)
                  AND (
                      @SearchTerm IS NULL
                      OR CHARINDEX(@SearchTerm, CONVERT(NVARCHAR(20), o.OrderId)) > 0
                      OR (
                          @IncludeCustomerMatch = 1
                          AND (
                              CHARINDEX(@SearchTerm, u.FullName) > 0
                              OR CHARINDEX(@SearchTerm, u.Username) > 0
                          )
                      )
                  )
                GROUP BY o.OrderId, o.UserId, u.Username, u.FullName, o.OrderDate, o.TotalAmount, o.Status, o.PaymentStatus
                ORDER BY o.OrderDate DESC, o.OrderId DESC;
                """, connection);

            command.Parameters.Add("@RequiredUserId", SqlDbType.Int).Value = (object?)requiredUserId ?? DBNull.Value;
            command.Parameters.Add("@Status", SqlDbType.NVarChar, 20).Value = (object?)statusSql ?? DBNull.Value;
            command.Parameters.Add("@SearchTerm", SqlDbType.NVarChar, 150).Value = (object?)searchTerm ?? DBNull.Value;
            command.Parameters.Add("@IncludeCustomerMatch", SqlDbType.Bit).Value = includeCustomerMatch;

            var summaries = new List<OrderSummaryDto>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                summaries.Add(new OrderSummaryDto(
                    reader.GetInt32(0),
                    reader.GetInt32(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetDateTime(4),
                    reader.GetInt32(5),
                    reader.GetInt32(6),
                    reader.GetDecimal(7),
                    ParseOrderStatus(reader.GetString(8)),
                    reader.GetString(9)));
            }

            return Array.AsReadOnly(summaries.ToArray());
        }
        catch (SqlException exception)
        {
            throw CreatePersistenceException(exception);
        }
    }

    private static string ToSqlStatus(OrderStatus status, string parameterName) => status switch
    {
        OrderStatus.Pending => "Pending",
        OrderStatus.Confirmed => "Confirmed",
        OrderStatus.Completed => "Completed",
        _ => throw new ArgumentOutOfRangeException(parameterName)
    };

    private static OrderStatus ParseOrderStatus(string status) => status switch
    {
        "Pending" => OrderStatus.Pending,
        "Confirmed" => OrderStatus.Confirmed,
        "Completed" => OrderStatus.Completed,
        _ => throw new InvalidOperationException($"Trạng thái đơn hàng trong cơ sở dữ liệu không hợp lệ: '{status}'.")
    };

    private static InvalidOperationException CreatePersistenceException(SqlException exception) =>
        new("Không thể hoàn tất thao tác dữ liệu đơn hàng trong cơ sở dữ liệu.", exception);

    private sealed record OrderHeader(
        int OrderId,
        int UserId,
        string CustomerUsername,
        string CustomerFullName,
        DateTime OrderDate,
        decimal TotalAmount,
        OrderStatus Status,
        string PaymentStatus);
}
