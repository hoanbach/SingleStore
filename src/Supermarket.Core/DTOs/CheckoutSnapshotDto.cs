namespace Supermarket.Core.DTOs;

public sealed record CheckoutSnapshotDto(
    IReadOnlyList<CheckoutSnapshotLineDto> Items,
    decimal TotalAmount);
