namespace Supermarket.Core.DTOs;

public sealed record CartItemDto(
    int CartItemId,
    int ProductId,
    string ProductName,
    int Quantity,
    decimal UnitPrice,
    int StockQuantity,
    bool IsActive,
    decimal LineTotal);
