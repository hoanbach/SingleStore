namespace Supermarket.Core.DTOs;

public sealed record CheckoutLineConfirmationDto(
    int ProductId,
    string ProductName,
    decimal UnitPrice,
    int Quantity);
