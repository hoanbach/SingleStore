using Supermarket.Core.Enums;

namespace Supermarket.Core.DTOs;

public sealed record RecentOrderDto(
    int OrderId,
    int UserId,
    string CustomerFullName,
    DateTime OrderDate,
    decimal TotalAmount,
    OrderStatus Status);
