namespace Supermarket.Core.DTOs;

public sealed record ProductSearchCriteria(
    string? Name = null,
    int? CategoryId = null,
    bool? IsActive = null);
