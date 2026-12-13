namespace Supermarket.Core.DTOs;

public sealed record OrderItemDetailDto(
    int OrderItemId,
    int ProductId,
    string ProductNameSnapshot,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal);
