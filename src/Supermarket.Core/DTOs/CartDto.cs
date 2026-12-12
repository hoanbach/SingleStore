namespace Supermarket.Core.DTOs;

public sealed record CartDto(
    int CartId,
    IReadOnlyList<CartItemDto> Items,
    decimal CartTotal);
