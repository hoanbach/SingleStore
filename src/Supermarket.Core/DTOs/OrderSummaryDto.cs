using Supermarket.Core.Enums;

namespace Supermarket.Core.DTOs;

public sealed record OrderSummaryDto(
    int OrderId,
    int UserId,
    string CustomerUsername,
    string CustomerFullName,
    DateTime OrderDate,
    int ItemCount,
    int DistinctProductCount,
    decimal TotalAmount,
    OrderStatus Status,
    string PaymentStatus);
