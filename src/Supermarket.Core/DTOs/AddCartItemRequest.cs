namespace Supermarket.Core.DTOs;

public sealed record AddCartItemRequest(int ProductId, int Quantity);
