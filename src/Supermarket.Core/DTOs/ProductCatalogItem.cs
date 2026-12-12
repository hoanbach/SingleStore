namespace Supermarket.Core.DTOs;

public sealed record ProductCatalogItem(
    int ProductId,
    int CategoryId,
    string CategoryName,
    string Name,
    decimal Price,
    int StockQuantity,
    bool IsActive);
