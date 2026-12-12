using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Models;

namespace Supermarket.Core.Services;

public sealed class ProductService
{
    private const decimal MaximumSqlPrice = 9999999999999999.99m;
    private readonly IProductRepository _products;
    private readonly IUserSession _session;

    public ProductService(IProductRepository products, IUserSession session)
    {
        _products = products ?? throw new ArgumentNullException(nameof(products));
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public Task<IReadOnlyList<ProductCatalogItem>> SearchAsync(ProductSearchCriteria criteria,
        CancellationToken cancellationToken = default)
    {
        var role = EnsureAuthenticated();
        ArgumentNullException.ThrowIfNull(criteria);
        if (criteria.CategoryId is <= 0) throw new ArgumentOutOfRangeException(nameof(criteria.CategoryId));
        if (criteria.Name?.Length > 150) throw new ArgumentException("Từ khóa không vượt quá 150 ký tự.", nameof(criteria));
        var safeCriteria = criteria with
        {
            Name = string.IsNullOrWhiteSpace(criteria.Name) ? null : criteria.Name.Trim(),
            IsActive = role == UserRole.Customer ? true : criteria.IsActive
        };
        return _products.SearchAsync(safeCriteria, cancellationToken);
    }

    public async Task<Product?> GetByIdAsync(int productId, CancellationToken cancellationToken = default)
    {
        var role = EnsureAuthenticated();
        ValidateId(productId, nameof(productId));
        var product = await _products.GetByIdAsync(productId, cancellationToken).ConfigureAwait(false);
        return role == UserRole.Customer && product?.IsActive != true ? null : product;
    }

    public Task<Product> AddAsync(Product product, CancellationToken cancellationToken = default)
    {
        EnsureAdmin();
        ArgumentNullException.ThrowIfNull(product);
        if (product.ProductId != 0) throw new ArgumentException("Sản phẩm mới không được có ProductId.", nameof(product));
        ValidateProduct(product);
        product.Name = product.Name.Trim();
        return _products.AddAsync(product, cancellationToken);
    }

    public async Task UpdateAsync(Product product, CancellationToken cancellationToken = default)
    {
        EnsureAdmin();
        ArgumentNullException.ThrowIfNull(product);
        ValidateId(product.ProductId, nameof(product.ProductId));
        ValidateProduct(product);
        product.Name = product.Name.Trim();
        // Repository không cập nhật StockQuantity ở thao tác sửa thông tin để tránh ghi đè tồn mới.
        await _products.UpdateAsync(product, cancellationToken).ConfigureAwait(false);
    }

    public Task DiscontinueAsync(int productId, CancellationToken cancellationToken = default)
    {
        EnsureAdmin();
        ValidateId(productId, nameof(productId));
        return _products.DiscontinueAsync(productId, cancellationToken);
    }

    public Task<int> AdjustStockByDeltaAsync(int productId, int delta, CancellationToken cancellationToken = default)
    {
        EnsureAdmin();
        ValidateId(productId, nameof(productId));
        if (delta == 0) throw new ArgumentOutOfRangeException(nameof(delta), "Mức điều chỉnh phải khác 0.");
        return _products.AdjustStockByDeltaAsync(productId, delta, cancellationToken);
    }

    public Task<int> SetStockQuantityAsync(int productId, int expectedQuantity, int newQuantity,
        CancellationToken cancellationToken = default)
    {
        EnsureAdmin();
        ValidateId(productId, nameof(productId));
        if (expectedQuantity < 0) throw new ArgumentOutOfRangeException(nameof(expectedQuantity));
        if (newQuantity < 0) throw new ArgumentOutOfRangeException(nameof(newQuantity));
        return _products.SetStockQuantityAsync(productId, expectedQuantity, newQuantity, cancellationToken);
    }

    private UserRole EnsureAuthenticated()
    {
        var role = _session.CurrentUser?.Role;
        if (role is not (UserRole.Admin or UserRole.Customer)) throw new AdminAuthorizationException();
        return role.Value;
    }

    private void EnsureAdmin()
    {
        if (_session.CurrentUser?.Role != UserRole.Admin) throw new AdminAuthorizationException();
    }

    private static void ValidateProduct(Product product)
    {
        if (product.CategoryId <= 0) throw new ArgumentOutOfRangeException(nameof(product.CategoryId));
        if (string.IsNullOrWhiteSpace(product.Name)) throw new ArgumentException("Tên sản phẩm không được rỗng.", nameof(product));
        if (product.Name.Trim().Length > 150) throw new ArgumentException("Tên sản phẩm không vượt quá 150 ký tự.", nameof(product));
        if (product.Price < 0 || product.Price > MaximumSqlPrice)
            throw new ArgumentOutOfRangeException(nameof(product.Price), "Giá phải nằm trong khoảng DECIMAL(18,2) không âm.");
        // Kiểm tra scale trực tiếp để không làm tròn hoặc âm thầm bỏ chữ số 0 vượt quá 2 số lẻ.
        var decimalScale = (decimal.GetBits(product.Price)[3] >> 16) & 0x7F;
        if (decimalScale > 2)
            throw new ArgumentOutOfRangeException(nameof(product.Price), "Giá không được có quá hai chữ số thập phân.");
        if (product.StockQuantity < 0) throw new ArgumentOutOfRangeException(nameof(product.StockQuantity));
    }

    private static void ValidateId(int id, string name)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(name);
    }
}
