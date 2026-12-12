using Supermarket.Core.DTOs;
using Supermarket.Core.Models;

namespace Supermarket.Core.Interfaces;

public interface IProductRepository
{
    Task<IReadOnlyList<ProductCatalogItem>> SearchAsync(ProductSearchCriteria criteria,
        CancellationToken cancellationToken = default);
    Task<Product?> GetByIdAsync(int productId, CancellationToken cancellationToken = default);
    Task<Product> AddAsync(Product product, CancellationToken cancellationToken = default);
    Task UpdateAsync(Product product, CancellationToken cancellationToken = default);
    Task DiscontinueAsync(int productId, CancellationToken cancellationToken = default);
    Task<int> AdjustStockByDeltaAsync(int productId, int delta, CancellationToken cancellationToken = default);
    Task<int> SetStockQuantityAsync(int productId, int expectedQuantity, int newQuantity,
        CancellationToken cancellationToken = default);
}
