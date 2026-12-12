namespace Supermarket.Core.DTOs;

public sealed record CheckoutRequest(IReadOnlyList<CheckoutLineConfirmationDto> Items);
