using Supermarket.Core.Enums;

namespace Supermarket.Core.DTOs;

public sealed record CheckoutResultDto(
    int OrderId,
    DateTime OrderDate,
    decimal TotalAmount,
    OrderStatus Status,
    string PaymentStatus,
    IReadOnlyList<CheckoutLineDto> Items);
