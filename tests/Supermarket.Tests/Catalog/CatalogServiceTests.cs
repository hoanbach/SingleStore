using Supermarket.Core.DTOs;
using Supermarket.Core.Enums;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Models;
using Supermarket.Core.Services;

namespace Supermarket.Tests.Catalog;

public sealed class CatalogServiceTests
{
    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CustomerCanReadActiveCatalogButCannotModifyIt()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var session = CreateSession(UserRole.Customer);
        var products = new FakeProductRepository();
        var service = new ProductService(products, session);

        await service.SearchAsync(new ProductSearchCriteria(IsActive: false), cancellationToken);
        Xunit.Assert.Equal(new ProductSearchCriteria(IsActive: true), products.LastCriteria);
        await Xunit.Assert.ThrowsAsync<AdminAuthorizationException>(() => service.AddAsync(NewProduct(), cancellationToken));
        Xunit.Assert.Equal(1, products.Calls);
        Xunit.Assert.Equal(0, products.AddCalls);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CustomerCannotReadDiscontinuedProductById()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var discontinued = NewProduct(id: 7);
        discontinued.IsActive = false;
        var products = new FakeProductRepository { LookupResult = discontinued };
        var service = new ProductService(products, CreateSession(UserRole.Customer));

        Xunit.Assert.Null(await service.GetByIdAsync(7, cancellationToken));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task AdminCanSearchAndAddAndProductRulesAreValidated()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var products = new FakeProductRepository();
        var service = new ProductService(products, CreateSession(UserRole.Admin));
        await service.SearchAsync(new ProductSearchCriteria("  cam ", 2, true), cancellationToken);
        Xunit.Assert.Equal(new ProductSearchCriteria("cam", 2, true), products.LastCriteria);

        await Xunit.Assert.ThrowsAsync<ArgumentException>(() => service.AddAsync(NewProduct(name: " "), cancellationToken));
        await Xunit.Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.AddAsync(NewProduct(price: -1), cancellationToken));
        await Xunit.Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.AddAsync(NewProduct(stock: -1), cancellationToken));
        Xunit.Assert.Equal(0, products.AddCalls);

        var added = await service.AddAsync(NewProduct(name: " Cam "), cancellationToken);
        Xunit.Assert.Equal("Cam", added.Name);
        Xunit.Assert.Equal(1, products.AddCalls);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task ProductPriceAcceptsZeroAndOneOrTwoDecimalPlacesWithinSqlRange()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var products = new FakeProductRepository();
        var service = new ProductService(products, CreateSession(UserRole.Admin));

        foreach (var price in new[] { 0m, 12.3m, 12.34m, 9999999999999999.99m })
        {
            var created = await service.AddAsync(NewProduct(price: price), cancellationToken);
            Xunit.Assert.Equal(price, created.Price);
        }

        Xunit.Assert.Equal(4, products.AddCalls);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task InvalidSqlPricesAreRejectedBeforeRepositoryCalls()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var products = new FakeProductRepository();
        var service = new ProductService(products, CreateSession(UserRole.Admin));

        foreach (var price in new[] { -0.01m, 12.345m, 12.340m, 10000000000000000m })
        {
            await Xunit.Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                service.AddAsync(NewProduct(price: price), cancellationToken));
            var existing = NewProduct(id: 8, price: price);
            await Xunit.Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                service.UpdateAsync(existing, cancellationToken));
        }

        Xunit.Assert.Equal(0, products.AddCalls);
        Xunit.Assert.Equal(0, products.UpdateCalls);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task ProductUpdateDoesNotPassStockToRepositoryUpdate()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var products = new FakeProductRepository { StockQuantity = 80 };
        var service = new ProductService(products, CreateSession(UserRole.Admin));
        var product = NewProduct(id: 9, stock: 80);

        await service.UpdateAsync(product, cancellationToken);

        Xunit.Assert.Equal(80, products.LastUpdatedProduct!.StockQuantity);
        Xunit.Assert.Equal(80, products.StockQuantity);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task StockOperationsValidateInputsAndUseCompareValueForAbsoluteSet()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var products = new FakeProductRepository { StockQuantity = 8 };
        var service = new ProductService(products, CreateSession(UserRole.Admin));

        Xunit.Assert.Equal(6, await service.AdjustStockByDeltaAsync(3, -2, cancellationToken));
        await Xunit.Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.AdjustStockByDeltaAsync(3, 0, cancellationToken));
        Xunit.Assert.Equal(12, await service.SetStockQuantityAsync(3, 6, 12, cancellationToken));
        Xunit.Assert.Equal((6, 12), products.LastStockSet);
        await Xunit.Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.SetStockQuantityAsync(3, 6, -1, cancellationToken));
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public async Task CategoryMutationsRequireAdminAndPropagateInUseResult()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var categories = new FakeCategoryRepository();
        var customerService = new CategoryService(categories, CreateSession(UserRole.Customer));
        await customerService.GetAllAsync(cancellationToken);
        Xunit.Assert.Equal(1, categories.Calls);
        await Xunit.Assert.ThrowsAsync<AdminAuthorizationException>(() => customerService.AddAsync(new Category { Name = "Food" }, cancellationToken));

        var adminService = new CategoryService(categories, CreateSession(UserRole.Admin));
        await Xunit.Assert.ThrowsAsync<ArgumentException>(() => adminService.AddAsync(new Category { Name = "  " }, cancellationToken));
        await Xunit.Assert.ThrowsAsync<CategoryInUseException>(() => adminService.DeleteAsync(4, cancellationToken));
        Xunit.Assert.Equal(1, categories.DeleteCalls);
    }

    private static UserSession CreateSession(UserRole role)
    {
        var session = new UserSession();
        session.SetUser(new SessionUser(1, "test", "Test User", role));
        return session;
    }

    private static Product NewProduct(int id = 0, string name = "Cam", decimal price = 1000, int stock = 5) => new()
    {
        ProductId = id, CategoryId = 1, Name = name, Price = price, StockQuantity = stock, IsActive = true
    };

    private sealed class FakeProductRepository : IProductRepository
    {
        public int Calls { get; private set; }
        public int AddCalls { get; private set; }
        public int UpdateCalls { get; private set; }
        public int StockQuantity { get; set; } = 5;
        public ProductSearchCriteria? LastCriteria { get; private set; }
        public Product? LookupResult { get; set; }
        public Product? LastUpdatedProduct { get; private set; }
        public (int Expected, int New)? LastStockSet { get; private set; }
        public Task<IReadOnlyList<ProductCatalogItem>> SearchAsync(ProductSearchCriteria criteria, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastCriteria = criteria;
            return Task.FromResult<IReadOnlyList<ProductCatalogItem>>(Array.Empty<ProductCatalogItem>());
        }
        public Task<Product?> GetByIdAsync(int productId, CancellationToken cancellationToken = default) => Task.FromResult(LookupResult);
        public Task<Product> AddAsync(Product product, CancellationToken cancellationToken = default)
        {
            AddCalls++;
            product.ProductId = 11;
            return Task.FromResult(product);
        }
        public Task UpdateAsync(Product product, CancellationToken cancellationToken = default)
        {
            UpdateCalls++;
            LastUpdatedProduct = product;
            return Task.CompletedTask;
        }
        public Task DiscontinueAsync(int productId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> AdjustStockByDeltaAsync(int productId, int delta, CancellationToken cancellationToken = default)
        {
            StockQuantity += delta;
            return Task.FromResult(StockQuantity);
        }
        public Task<int> SetStockQuantityAsync(int productId, int expectedQuantity, int newQuantity, CancellationToken cancellationToken = default)
        {
            LastStockSet = (expectedQuantity, newQuantity);
            StockQuantity = newQuantity;
            return Task.FromResult(newQuantity);
        }
    }

    private sealed class FakeCategoryRepository : ICategoryRepository
    {
        public int Calls { get; private set; }
        public int DeleteCalls { get; private set; }
        public Task<IReadOnlyList<Category>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<Category>>(Array.Empty<Category>());
        }
        public Task<Category?> GetByIdAsync(int categoryId, CancellationToken cancellationToken = default) => Task.FromResult<Category?>(null);
        public Task<Category> AddAsync(Category category, CancellationToken cancellationToken = default) => Task.FromResult(category);
        public Task UpdateAsync(Category category, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<CategoryDeleteResult> DeleteIfUnusedAsync(int categoryId, CancellationToken cancellationToken = default)
        {
            DeleteCalls++;
            return Task.FromResult(CategoryDeleteResult.InUse);
        }
    }
}
