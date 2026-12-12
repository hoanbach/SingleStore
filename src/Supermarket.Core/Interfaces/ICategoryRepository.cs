using Supermarket.Core.Enums;
using Supermarket.Core.Models;

namespace Supermarket.Core.Interfaces;

public interface ICategoryRepository
{
    Task<IReadOnlyList<Category>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<Category?> GetByIdAsync(int categoryId, CancellationToken cancellationToken = default);
    Task<Category> AddAsync(Category category, CancellationToken cancellationToken = default);
    Task UpdateAsync(Category category, CancellationToken cancellationToken = default);
    Task<CategoryDeleteResult> DeleteIfUnusedAsync(int categoryId, CancellationToken cancellationToken = default);
}
