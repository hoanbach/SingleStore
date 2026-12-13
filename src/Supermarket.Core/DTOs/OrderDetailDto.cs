using Supermarket.Core.Enums;

namespace Supermarket.Core.DTOs;

public sealed record OrderDetailDto(
    int OrderId,
    int UserId,
    string CustomerUsername,
    string CustomerFullName,
    DateTime OrderDate,
    decimal TotalAmount,
    OrderStatus Status,
    string PaymentStatus,
    IReadOnlyList<OrderItemDetailDto> Items);
