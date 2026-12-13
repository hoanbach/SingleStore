namespace Supermarket.Core.DTOs;

public sealed record LowStockProductDto(
    int ProductId,
    string ProductName,
    string CategoryName,
    int StockQuantity);
