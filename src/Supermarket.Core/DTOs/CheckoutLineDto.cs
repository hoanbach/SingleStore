namespace Supermarket.Core.DTOs;

public sealed record CheckoutLineDto(
    int ProductId,
    string ProductName,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal);
