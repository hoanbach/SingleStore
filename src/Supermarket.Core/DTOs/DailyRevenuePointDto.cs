namespace Supermarket.Core.DTOs;

public sealed record DailyRevenuePointDto(
    DateOnly Date,
    decimal Revenue);
