using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;

namespace Supermarket.Core.Services;

public sealed class OrderService
{
    private const int MaximumSearchTermLength = 150;
    private readonly IOrderRepository _orders;
    private readonly IUserSession _session;

    public OrderService(IOrderRepository orders, IUserSession session)
    {
        _orders = orders ?? throw new ArgumentNullException(nameof(orders));
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public Task<IReadOnlyList<OrderSummaryDto>> GetAllOrdersAsync(OrderSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        RequireAdmin();
        var normalized = NormalizeCriteria(criteria);
        return _orders.SearchAsync(normalized, cancellationToken);
    }

    public Task<IReadOnlyList<OrderSummaryDto>> GetMyOrdersAsync(OrderSearchCriteria? criteria = null,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireCustomerUserId();
        var normalized = NormalizeCriteria(criteria);
        return _orders.GetByUserIdAsync(userId, normalized, cancellationToken);
    }

    public async Task<OrderDetailDto> GetOrderDetailAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var user = RequireAuthenticatedUser();
        ValidateOrderId(orderId);

        // Customer chỉ được đọc đơn thuộc tài khoản hiện tại; không tiết lộ đơn của tài khoản khác.
        int? requiredUserId = user.Role == UserRole.Customer ? user.UserId : null;
        var detail = await _orders.GetDetailByIdAsync(orderId, requiredUserId, cancellationToken)
            .ConfigureAwait(false);
        return detail ?? throw new OrderNotFoundException(orderId);
    }

    public async Task AdvanceStatusAsync(int orderId, OrderStatus targetStatus,
        CancellationToken cancellationToken = default)
    {
        RequireAdmin();
        ValidateOrderId(orderId);
        if (!Enum.IsDefined(targetStatus))
            throw new OrderValidationException("Trạng thái đơn hàng đích không hợp lệ.", nameof(targetStatus));

        var current = await _orders.GetDetailByIdAsync(orderId, requiredUserId: null, cancellationToken)
            .ConfigureAwait(false) ?? throw new OrderNotFoundException(orderId);

        if (!IsValidTransition(current.Status, targetStatus))
            throw new OrderInvalidStatusTransitionException(orderId, current.Status, targetStatus);

        var result = await _orders.UpdateStatusAsync(orderId, current.Status, targetStatus, cancellationToken)
            .ConfigureAwait(false);

        switch (result)
        {
            case OrderStatusUpdateResult.Updated:
                return;
            case OrderStatusUpdateResult.NotFound:
                throw new OrderNotFoundException(orderId);
            case OrderStatusUpdateResult.StatusConflict:
                throw new OrderStatusConflictException(orderId, current.Status);
            default:
                throw new InvalidOperationException("Kết quả cập nhật trạng thái đơn hàng không hợp lệ.");
        }
    }

    private static bool IsValidTransition(OrderStatus currentStatus, OrderStatus targetStatus) =>
        (currentStatus, targetStatus) switch
        {
            (OrderStatus.Pending, OrderStatus.Confirmed) => true,
            (OrderStatus.Confirmed, OrderStatus.Completed) => true,
            _ => false
        };

    private static OrderSearchCriteria NormalizeCriteria(OrderSearchCriteria? criteria)
    {
        if (criteria is null) return new OrderSearchCriteria();

        if (criteria.Status is not null && !Enum.IsDefined(criteria.Status.Value))
            throw new OrderValidationException("Trạng thái lọc đơn hàng không hợp lệ.", nameof(criteria));

        var normalizedTerm = string.IsNullOrWhiteSpace(criteria.SearchTerm) ? null : criteria.SearchTerm.Trim();
        if (normalizedTerm?.Length > MaximumSearchTermLength)
            throw new OrderValidationException("Từ khóa tìm kiếm không vượt quá 150 ký tự.", nameof(criteria));

        return criteria with { SearchTerm = normalizedTerm };
    }

    private static void ValidateOrderId(int orderId)
    {
        if (orderId <= 0)
            throw new OrderValidationException("OrderId phải lớn hơn 0.", nameof(orderId));
    }

    private void RequireAdmin()
    {
        var user = _session.CurrentUser;
        if (user is null || user.Role != UserRole.Admin || user.UserId <= 0)
            throw new OrderAuthorizationException("Chỉ Admin được phép thực hiện thao tác quản lý đơn hàng này.");
    }

    private int RequireCustomerUserId()
    {
        var user = _session.CurrentUser;
        if (user is null || user.Role != UserRole.Customer || user.UserId <= 0)
            throw new OrderAuthorizationException("Chỉ khách hàng đang đăng nhập được phép xem lịch sử đơn hàng của mình.");
        return user.UserId;
    }

    private SessionUser RequireAuthenticatedUser()
    {
        var user = _session.CurrentUser;
        if (user is null || user.UserId <= 0 || user.Role is not (UserRole.Admin or UserRole.Customer))
            throw new OrderAuthorizationException();
        return user;
    }
}
