namespace Supermarket.Core.Models;

public sealed record CheckoutSnapshotItem(
    int ProductId,
    string ProductName,
    decimal UnitPrice,
    int Quantity,
    int StockQuantity,
    bool IsActive);
