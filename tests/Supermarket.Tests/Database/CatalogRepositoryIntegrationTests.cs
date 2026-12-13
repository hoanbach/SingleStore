using System.Data;
using Microsoft.Data.SqlClient;
using Supermarket.Core.DTOs;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Models;
using Supermarket.Infrastructure.Data;
using Supermarket.Infrastructure.Repositories;

namespace Supermarket.Tests.Database;

[Xunit.Collection(DatabaseIntegrationCollection.Name)]
public sealed class CatalogRepositoryIntegrationTests
{
    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task ConcurrentStockDeltasAreBothAppliedAsync()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var (factory, categoryId, productId) = await CreateIsolatedProductAsync(initialStock: 10, cancellationToken);
        var products = new ProductRepository(() => factory);

        try
        {
            var results = await Task.WhenAll(
                products.AdjustStockByDeltaAsync(productId, 3, cancellationToken),
                products.AdjustStockByDeltaAsync(productId, 5, cancellationToken));
            var finalProduct = await products.GetByIdAsync(productId, cancellationToken);

            Xunit.Assert.Equal(18, finalProduct!.StockQuantity);
            var orderedResults = results.OrderBy(x => x).ToArray();
            Xunit.Assert.True(
                orderedResults.SequenceEqual(new[] { 13, 18 }) || orderedResults.SequenceEqual(new[] { 15, 18 }),
                $"Expected [13, 18] or [15, 18], actual [{string.Join(", ", orderedResults)}].");
        }
        finally
        {
            await CleanupIsolatedProductAsync(factory, categoryId, productId, CancellationToken.None);
        }
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task ConcurrentAbsoluteStockSetsWithSameExpectedQuantityHaveOneConflictAsync()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var (factory, categoryId, productId) = await CreateIsolatedProductAsync(initialStock: 10, cancellationToken);
        var products = new ProductRepository(() => factory);

        try
        {
            var outcomes = await Task.WhenAll(
                TrySetStockAsync(products, productId, expected: 10, newQuantity: 20, cancellationToken),
                TrySetStockAsync(products, productId, expected: 10, newQuantity: 30, cancellationToken));
            var successfulSet = Xunit.Assert.Single(outcomes, outcome => !outcome.Conflict);
            Xunit.Assert.Single(outcomes, outcome => outcome.Conflict);

            var finalProduct = await products.GetByIdAsync(productId, cancellationToken);
            Xunit.Assert.Equal(successfulSet.Quantity, finalProduct!.StockQuantity);
            Xunit.Assert.Contains(finalProduct.StockQuantity, new[] { 20, 30 });
        }
        finally
        {
            await CleanupIsolatedProductAsync(factory, categoryId, productId, CancellationToken.None);
        }
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task MultipleMatchingNoOpAbsoluteSetsMaySucceedWithoutChangingStockAsync()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        const int expectedQuantity = 10;
        var (factory, categoryId, productId) = await CreateIsolatedProductAsync(expectedQuantity, cancellationToken);
        var products = new ProductRepository(() => factory);

        try
        {
            var results = await Task.WhenAll(
                products.SetStockQuantityAsync(productId, expectedQuantity, expectedQuantity, cancellationToken),
                products.SetStockQuantityAsync(productId, expectedQuantity, expectedQuantity, cancellationToken));

            Xunit.Assert.Equal(new[] { expectedQuantity, expectedQuantity }, results);
            var finalProduct = await products.GetByIdAsync(productId, cancellationToken);
            Xunit.Assert.Equal(expectedQuantity, finalProduct!.StockQuantity);
        }
        finally
        {
            await CleanupIsolatedProductAsync(factory, categoryId, productId, CancellationToken.None);
        }
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task CatalogCrudAndStockConcurrencyWorkOnlyInTestDatabaseAsync()
    {
        var factory = TestDatabaseGuard.FromConfigurationOrSkip();
        var categories = new CategoryRepository(() => factory);
        var products = new ProductRepository(() => factory);
        var categoryName = "m06_" + Guid.NewGuid().ToString("N");
        var productName = "m06_" + Guid.NewGuid().ToString("N");
        var category = await categories.AddAsync(new Category { Name = categoryName }, Xunit.TestContext.Current.CancellationToken);
        int? productId = null;

        try
        {
            await Xunit.Assert.ThrowsAsync<DuplicateCategoryNameException>(() =>
                categories.AddAsync(new Category { Name = categoryName }, Xunit.TestContext.Current.CancellationToken));

            var created = await products.AddAsync(new Product
            {
                CategoryId = category.CategoryId, Name = productName, Price = 1250.50m, StockQuantity = 4, IsActive = true
            }, Xunit.TestContext.Current.CancellationToken);
            productId = created.ProductId;
            Xunit.Assert.Equal(4, created.StockQuantity);

            var found = await products.SearchAsync(new ProductSearchCriteria(productName, category.CategoryId, true),
                Xunit.TestContext.Current.CancellationToken);
            Xunit.Assert.Contains(found, item => item.ProductId == created.ProductId && item.CategoryName == categoryName);
            Xunit.Assert.NotNull(await products.GetByIdAsync(created.ProductId, Xunit.TestContext.Current.CancellationToken));

            await Xunit.Assert.ThrowsAsync<ProductStockConflictException>(() => products.SetStockQuantityAsync(
                created.ProductId, expectedQuantity: 99, newQuantity: 10, Xunit.TestContext.Current.CancellationToken));
            Xunit.Assert.Equal(7, await products.AdjustStockByDeltaAsync(created.ProductId, 3,
                Xunit.TestContext.Current.CancellationToken));
            Xunit.Assert.Equal(10, await products.SetStockQuantityAsync(created.ProductId, 7, 10,
                Xunit.TestContext.Current.CancellationToken));
            await Xunit.Assert.ThrowsAsync<InsufficientStockException>(() => products.AdjustStockByDeltaAsync(
                created.ProductId, -11, Xunit.TestContext.Current.CancellationToken));

            created.Name = productName + "_updated";
            created.Price = 1300m;
            created.StockQuantity = 1; // UpdateAsync intentionally must not overwrite stock.
            await products.UpdateAsync(created, Xunit.TestContext.Current.CancellationToken);
            Xunit.Assert.Equal(10, (await products.GetByIdAsync(created.ProductId, Xunit.TestContext.Current.CancellationToken))!.StockQuantity);

            await products.DiscontinueAsync(created.ProductId, Xunit.TestContext.Current.CancellationToken);
            Xunit.Assert.False((await products.GetByIdAsync(created.ProductId, Xunit.TestContext.Current.CancellationToken))!.IsActive);
            await Xunit.Assert.ThrowsAsync<CategoryInUseException>(() => categories.DeleteIfReferencedViaServiceAsync(
                category.CategoryId, Xunit.TestContext.Current.CancellationToken));
        }
        finally
        {
            // Cleanup được giới hạn chặt vào DB đã được TestDatabaseGuard xác minh.
            await using var connection = await factory.OpenConnectionAsync(Xunit.TestContext.Current.CancellationToken);
            Xunit.Assert.Equal(TestDatabaseGuard.ExpectedDatabase, connection.Database, ignoreCase: true);
            if (productId is not null)
            {
                await using var deleteProduct = new SqlCommand("DELETE dbo.Products WHERE ProductId = @ProductId", connection);
                deleteProduct.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId.Value;
                await deleteProduct.ExecuteNonQueryAsync(Xunit.TestContext.Current.CancellationToken);
            }
            await using var deleteCategory = new SqlCommand("DELETE dbo.Categories WHERE CategoryId = @CategoryId", connection);
            deleteCategory.Parameters.Add("@CategoryId", SqlDbType.Int).Value = category.CategoryId;
            await deleteCategory.ExecuteNonQueryAsync(Xunit.TestContext.Current.CancellationToken);
        }
    }

    private static async Task<(SqlConnectionFactory Factory, int CategoryId, int ProductId)> CreateIsolatedProductAsync(
        int initialStock, CancellationToken cancellationToken)
    {
        // Guard kiểm tra Initial Catalog trước khi mở kết nối; xác nhận thêm catalog thật trước mọi thao tác ghi.
        var factory = TestDatabaseGuard.FromConfigurationOrSkip();
        await using (var connection = await factory.OpenConnectionAsync(cancellationToken))
        {
            Xunit.Assert.Equal(TestDatabaseGuard.ExpectedDatabase, connection.Database, ignoreCase: true);
        }

        var categories = new CategoryRepository(() => factory);
        var products = new ProductRepository(() => factory);
        var category = await categories.AddAsync(new Category { Name = "m06_" + Guid.NewGuid().ToString("N") }, cancellationToken);
        try
        {
            var product = await products.AddAsync(new Product
            {
                CategoryId = category.CategoryId,
                Name = "m06_" + Guid.NewGuid().ToString("N"),
                Price = 10m,
                StockQuantity = initialStock,
                IsActive = true
            }, cancellationToken);
            return (factory, category.CategoryId, product.ProductId);
        }
        catch
        {
            await CleanupIsolatedProductAsync(factory, category.CategoryId, null, CancellationToken.None);
            throw;
        }
    }

    private static async Task CleanupIsolatedProductAsync(SqlConnectionFactory factory, int categoryId, int? productId,
        CancellationToken cancellationToken)
    {
        await using var connection = await factory.OpenConnectionAsync(cancellationToken);
        Xunit.Assert.Equal(TestDatabaseGuard.ExpectedDatabase, connection.Database, ignoreCase: true);
        if (productId is not null)
        {
            await using var deleteProduct = new SqlCommand("DELETE dbo.Products WHERE ProductId = @ProductId", connection);
            deleteProduct.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId.Value;
            Xunit.Assert.Equal(1, await deleteProduct.ExecuteNonQueryAsync(cancellationToken));
        }

        await using var deleteCategory = new SqlCommand("DELETE dbo.Categories WHERE CategoryId = @CategoryId", connection);
        deleteCategory.Parameters.Add("@CategoryId", SqlDbType.Int).Value = categoryId;
        Xunit.Assert.Equal(1, await deleteCategory.ExecuteNonQueryAsync(cancellationToken));
    }

    private static async Task<(int? Quantity, bool Conflict)> TrySetStockAsync(ProductRepository products, int productId,
        int expected, int newQuantity, CancellationToken cancellationToken)
    {
        try
        {
            var quantity = await products.SetStockQuantityAsync(productId, expected, newQuantity, cancellationToken);
            return (quantity, false);
        }
        catch (ProductStockConflictException)
        {
            return (null, true);
        }
    }
}

internal static class CategoryRepositoryIntegrationTestExtensions
{
    internal static async Task DeleteIfReferencedViaServiceAsync(this CategoryRepository repository, int categoryId,
        CancellationToken cancellationToken)
    {
        var result = await repository.DeleteIfUnusedAsync(categoryId, cancellationToken);
        if (result == Supermarket.Core.Enums.CategoryDeleteResult.InUse) throw new CategoryInUseException(categoryId);
        throw new Xunit.Sdk.XunitException($"Expected category in use, got {result}.");
    }
}
