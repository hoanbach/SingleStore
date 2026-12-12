namespace Supermarket.Core.Models;

// Projection nội bộ của Repository gồm dữ liệu sản phẩm hiện tại, không phải DTO của UI.
public sealed record CartItemDetails(
    int CartItemId,
    int ProductId,
    string ProductName,
    int Quantity,
    decimal UnitPrice,
    int StockQuantity,
    bool IsActive);
