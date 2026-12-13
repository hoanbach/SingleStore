using Supermarket.Core.Enums;

namespace Supermarket.Core.DTOs;

public sealed record OrderSearchCriteria(
    string? SearchTerm = null,
    OrderStatus? Status = null);
