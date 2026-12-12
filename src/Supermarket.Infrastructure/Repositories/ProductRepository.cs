using System.Data;
using Microsoft.Data.SqlClient;
using Supermarket.Core.DTOs;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Models;
using Supermarket.Infrastructure.Data;

namespace Supermarket.Infrastructure.Repositories;

public sealed class ProductRepository : IProductRepository
{
    private readonly Func<SqlConnectionFactory> _connectionFactory;

    public ProductRepository(Func<SqlConnectionFactory> connectionFactory) =>
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));

    public async Task<IReadOnlyList<ProductCatalogItem>> SearchAsync(ProductSearchCriteria criteria,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        var factory = _connectionFactory();
        await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateSearchCommand(connection, criteria);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var products = new List<ProductCatalogItem>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            products.Add(new ProductCatalogItem(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2),
                reader.GetString(3), reader.GetDecimal(4), reader.GetInt32(5), reader.GetBoolean(6)));
        }

        return products;
    }

    public async Task<Product?> GetByIdAsync(int productId, CancellationToken cancellationToken = default)
    {
        var factory = _connectionFactory();
        await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateGetByIdCommand(connection, productId);
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadProduct(reader) : null;
    }

    public async Task<Product> AddAsync(Product product, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(product);
        var factory = _connectionFactory();
        await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateAddCommand(connection, product);
        try
        {
            var id = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            if (id is null or DBNull) throw new InvalidOperationException("SQL không trả về ProductId mới.");
            return new Product
            {
                ProductId = Convert.ToInt32(id), CategoryId = product.CategoryId, Name = product.Name,
                Price = product.Price, StockQuantity = product.StockQuantity, IsActive = product.IsActive
            };
        }
        catch (SqlException exception) when (exception.Number == 547)
        {
            throw new CatalogConstraintException("Danh mục sản phẩm không tồn tại hoặc dữ liệu vi phạm CHECK constraint.", exception);
        }
    }

    public async Task UpdateAsync(Product product, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(product);
        var factory = _connectionFactory();
        await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateUpdateCommand(connection, product);
        try
        {
            if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
                throw new CatalogEntityNotFoundException("sản phẩm", product.ProductId);
        }
        catch (SqlException exception) when (exception.Number == 547)
        {
            throw new CatalogConstraintException("Danh mục sản phẩm không tồn tại hoặc dữ liệu vi phạm CHECK constraint.", exception);
        }
    }

    public async Task DiscontinueAsync(int productId, CancellationToken cancellationToken = default)
    {
        var factory = _connectionFactory();
        await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateDiscontinueCommand(connection, productId);
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            throw new CatalogEntityNotFoundException("sản phẩm", productId);
    }

    public async Task<int> AdjustStockByDeltaAsync(int productId, int delta, CancellationToken cancellationToken = default)
    {
        var factory = _connectionFactory();
        await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateAdjustStockCommand(connection, productId, delta);
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (result is not null and not DBNull) return Convert.ToInt32(result);
        if (!await ProductExistsAsync(connection, productId, cancellationToken).ConfigureAwait(false))
            throw new CatalogEntityNotFoundException("sản phẩm", productId);
        if (delta < 0) throw new InsufficientStockException(productId);
        throw new StockQuantityOutOfRangeException(productId);
    }

    public async Task<int> SetStockQuantityAsync(int productId, int expectedQuantity, int newQuantity,
        CancellationToken cancellationToken = default)
    {
        var factory = _connectionFactory();
        await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateSetStockCommand(connection, productId, expectedQuantity, newQuantity);
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (result is not null and not DBNull) return Convert.ToInt32(result);
        if (!await ProductExistsAsync(connection, productId, cancellationToken).ConfigureAwait(false))
            throw new CatalogEntityNotFoundException("sản phẩm", productId);
        throw new ProductStockConflictException(productId);
    }

    internal static SqlCommand CreateSearchCommand(SqlConnection connection, ProductSearchCriteria criteria)
    {
        var command = connection.CreateCommand();
        command.CommandText = "SELECT p.ProductId, p.CategoryId, c.Name, p.Name, p.Price, p.StockQuantity, p.IsActive " +
            "FROM dbo.Products AS p INNER JOIN dbo.Categories AS c ON c.CategoryId = p.CategoryId " +
            "WHERE (@Name IS NULL OR CHARINDEX(@Name, p.Name) > 0) " +
            "AND (@CategoryId IS NULL OR p.CategoryId = @CategoryId) " +
            "AND (@IsActive IS NULL OR p.IsActive = @IsActive) ORDER BY p.Name, p.ProductId";
        command.Parameters.Add("@Name", SqlDbType.NVarChar, 150).Value = (object?)criteria.Name ?? DBNull.Value;
        command.Parameters.Add("@CategoryId", SqlDbType.Int).Value = (object?)criteria.CategoryId ?? DBNull.Value;
        command.Parameters.Add("@IsActive", SqlDbType.Bit).Value = (object?)criteria.IsActive ?? DBNull.Value;
        return command;
    }

    internal static SqlCommand CreateGetByIdCommand(SqlConnection connection, int productId)
    {
        var command = connection.CreateCommand();
        command.CommandText = "SELECT ProductId, CategoryId, Name, Price, StockQuantity, IsActive FROM dbo.Products WHERE ProductId = @ProductId";
        command.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId;
        return command;
    }

    internal static SqlCommand CreateAddCommand(SqlConnection connection, Product product)
    {
        var command = connection.CreateCommand();
        command.CommandText = "INSERT dbo.Products (CategoryId, Name, Price, StockQuantity, IsActive) " +
            "OUTPUT INSERTED.ProductId VALUES (@CategoryId, @Name, @Price, @StockQuantity, @IsActive)";
        AddProductParameters(command, product);
        command.Parameters.RemoveAt("@ProductId");
        return command;
    }

    internal static SqlCommand CreateUpdateCommand(SqlConnection connection, Product product)
    {
        var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.Products SET CategoryId = @CategoryId, Name = @Name, Price = @Price, IsActive = @IsActive " +
            "WHERE ProductId = @ProductId";
        AddProductParameters(command, product);
        command.Parameters.RemoveAt("@StockQuantity");
        return command;
    }

    internal static SqlCommand CreateDiscontinueCommand(SqlConnection connection, int productId)
    {
        var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.Products SET IsActive = 0 WHERE ProductId = @ProductId";
        command.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId;
        return command;
    }

    internal static SqlCommand CreateAdjustStockCommand(SqlConnection connection, int productId, int delta)
    {
        var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.Products SET StockQuantity = CONVERT(int, CONVERT(bigint, StockQuantity) + @Delta) " +
            "OUTPUT INSERTED.StockQuantity WHERE ProductId = @ProductId " +
            "AND CONVERT(bigint, StockQuantity) + @Delta BETWEEN 0 AND 2147483647";
        command.Parameters.Add("@Delta", SqlDbType.Int).Value = delta;
        command.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId;
        return command;
    }

    internal static SqlCommand CreateSetStockCommand(SqlConnection connection, int productId, int expectedQuantity, int newQuantity)
    {
        var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.Products SET StockQuantity = @NewQuantity OUTPUT INSERTED.StockQuantity " +
            "WHERE ProductId = @ProductId AND StockQuantity = @ExpectedQuantity";
        command.Parameters.Add("@NewQuantity", SqlDbType.Int).Value = newQuantity;
        command.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId;
        command.Parameters.Add("@ExpectedQuantity", SqlDbType.Int).Value = expectedQuantity;
        return command;
    }

    private static void AddProductParameters(SqlCommand command, Product product)
    {
        command.Parameters.Add("@ProductId", SqlDbType.Int).Value = product.ProductId;
        command.Parameters.Add("@CategoryId", SqlDbType.Int).Value = product.CategoryId;
        command.Parameters.Add("@Name", SqlDbType.NVarChar, 150).Value = product.Name;
        var price = command.Parameters.Add("@Price", SqlDbType.Decimal);
        price.Precision = 18;
        price.Scale = 2;
        price.Value = product.Price;
        command.Parameters.Add("@StockQuantity", SqlDbType.Int).Value = product.StockQuantity;
        command.Parameters.Add("@IsActive", SqlDbType.Bit).Value = product.IsActive;
    }

    private static Product ReadProduct(SqlDataReader reader) => new()
    {
        ProductId = reader.GetInt32(0), CategoryId = reader.GetInt32(1), Name = reader.GetString(2),
        Price = reader.GetDecimal(3), StockQuantity = reader.GetInt32(4), IsActive = reader.GetBoolean(5)
    };

    private static async Task<bool> ProductExistsAsync(SqlConnection connection, int productId, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.Products WHERE ProductId = @ProductId) THEN 1 ELSE 0 END";
        command.Parameters.Add("@ProductId", SqlDbType.Int).Value = productId;
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)) == 1;
    }
}
