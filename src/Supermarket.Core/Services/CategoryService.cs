using Supermarket.Core.Enums;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Models;

namespace Supermarket.Core.Services;

public sealed class CategoryService
{
    private readonly ICategoryRepository _categories;
    private readonly IUserSession _session;

    public CategoryService(ICategoryRepository categories, IUserSession session)
    {
        _categories = categories ?? throw new ArgumentNullException(nameof(categories));
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public Task<IReadOnlyList<Category>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        EnsureAuthenticated();
        return _categories.GetAllAsync(cancellationToken);
    }

    public Task<Category> AddAsync(Category category, CancellationToken cancellationToken = default)
    {
        EnsureAdmin();
        ArgumentNullException.ThrowIfNull(category);
        if (category.CategoryId != 0) throw new ArgumentException("Danh mục mới không được có CategoryId.", nameof(category));
        category.Name = ValidateName(category.Name);
        return _categories.AddAsync(category, cancellationToken);
    }

    public Task UpdateAsync(Category category, CancellationToken cancellationToken = default)
    {
        EnsureAdmin();
        ArgumentNullException.ThrowIfNull(category);
        if (category.CategoryId <= 0) throw new ArgumentOutOfRangeException(nameof(category.CategoryId));
        category.Name = ValidateName(category.Name);
        return _categories.UpdateAsync(category, cancellationToken);
    }

    public async Task DeleteAsync(int categoryId, CancellationToken cancellationToken = default)
    {
        EnsureAdmin();
        if (categoryId <= 0) throw new ArgumentOutOfRangeException(nameof(categoryId));
        switch (await _categories.DeleteIfUnusedAsync(categoryId, cancellationToken).ConfigureAwait(false))
        {
            case CategoryDeleteResult.Deleted: return;
            case CategoryDeleteResult.NotFound: throw new CatalogEntityNotFoundException("danh mục", categoryId);
            case CategoryDeleteResult.InUse: throw new CategoryInUseException(categoryId);
            default: throw new InvalidOperationException("Kết quả xóa danh mục không hợp lệ.");
        }
    }

    private void EnsureAdmin()
    {
        if (_session.CurrentUser?.Role != UserRole.Admin) throw new AdminAuthorizationException();
    }

    private void EnsureAuthenticated()
    {
        if (_session.CurrentUser?.Role is not (UserRole.Admin or UserRole.Customer))
            throw new AdminAuthorizationException();
    }

    private static string ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Tên danh mục không được rỗng.", nameof(name));
        var normalized = name.Trim();
        if (normalized.Length > 100) throw new ArgumentException("Tên danh mục không vượt quá 100 ký tự.", nameof(name));
        return normalized;
    }
}
