using Supermarket.Core.Enums;

namespace Supermarket.Core.Exceptions;

public sealed class OrderAuthorizationException : UnauthorizedAccessException
{
    public OrderAuthorizationException()
        : base("Tài khoản hiện tại không có quyền thực hiện thao tác đơn hàng này.") { }

    public OrderAuthorizationException(string message)
        : base(message) { }
}

public sealed class OrderNotFoundException : InvalidOperationException
{
    public int OrderId { get; }

    public OrderNotFoundException(int orderId)
        : base($"Không tìm thấy đơn hàng có mã {orderId}.")
    {
        OrderId = orderId;
    }
}

public sealed class OrderInvalidStatusTransitionException : InvalidOperationException
{
    public int OrderId { get; }
    public OrderStatus CurrentStatus { get; }
    public OrderStatus TargetStatus { get; }

    public OrderInvalidStatusTransitionException(int orderId, OrderStatus currentStatus, OrderStatus targetStatus)
        : base($"Không thể chuyển đơn hàng {orderId} từ trạng thái {currentStatus} sang {targetStatus}.")
    {
        OrderId = orderId;
        CurrentStatus = currentStatus;
        TargetStatus = targetStatus;
    }
}

public sealed class OrderStatusConflictException : InvalidOperationException
{
    public int OrderId { get; }
    public OrderStatus ExpectedStatus { get; }

    public OrderStatusConflictException(int orderId, OrderStatus expectedStatus)
        : base($"Trạng thái đơn hàng {orderId} đã thay đổi trước khi cập nhật (kỳ vọng {expectedStatus}). Vui lòng tải lại.")
    {
        OrderId = orderId;
        ExpectedStatus = expectedStatus;
    }
}

public sealed class OrderValidationException : ArgumentException
{
    public OrderValidationException(string message, string paramName)
        : base(message, paramName) { }
}
