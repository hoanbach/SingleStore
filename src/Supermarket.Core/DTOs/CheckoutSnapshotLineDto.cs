namespace Supermarket.Core.DTOs;

public sealed record CheckoutSnapshotLineDto(
    int ProductId,
    string ProductName,
    decimal UnitPrice,
    int Quantity,
    int StockQuantity,
    bool IsActive,
    decimal LineTotal);
