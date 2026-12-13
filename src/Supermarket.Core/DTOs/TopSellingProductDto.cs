namespace Supermarket.Core.DTOs;

public sealed record TopSellingProductDto(
    int ProductId,
    string ProductNameSnapshot,
    int TotalQuantitySold,
    decimal TotalRevenue);
