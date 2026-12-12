using System.Data;
using Microsoft.Data.SqlClient;
using Supermarket.Core.DTOs;
using Supermarket.Core.Models;
using Supermarket.Infrastructure.Repositories;

namespace Supermarket.Tests.Database;

public sealed class CatalogRepositoryTests
{
    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public void ProductSearchUsesTypedParametersAndOptionalFilters()
    {
        using var connection = new SqlConnection();
        using var command = ProductRepository.CreateSearchCommand(connection,
            new ProductSearchCriteria("cam", 7, false));

        Xunit.Assert.Contains("CHARINDEX(@Name, p.Name)", command.CommandText);
        Xunit.Assert.Contains("p.CategoryId = @CategoryId", command.CommandText);
        Xunit.Assert.Contains("p.IsActive = @IsActive", command.CommandText);
        Xunit.Assert.DoesNotContain("cam", command.CommandText);
        Xunit.Assert.Equal(SqlDbType.NVarChar, command.Parameters["@Name"].SqlDbType);
        Xunit.Assert.Equal(150, command.Parameters["@Name"].Size);
        Xunit.Assert.Equal(7, command.Parameters["@CategoryId"].Value);
        Xunit.Assert.Equal(false, command.Parameters["@IsActive"].Value);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public void ProductUpdateDoesNotWriteStockAndUsesDecimal18Scale2()
    {
        using var connection = new SqlConnection();
        using var command = ProductRepository.CreateUpdateCommand(connection, new Product
        {
            ProductId = 3, CategoryId = 4, Name = "Cam", Price = 12.50m, StockQuantity = 999, IsActive = true
        });

        Xunit.Assert.Contains("CategoryId = @CategoryId, Name = @Name, Price = @Price, IsActive = @IsActive", command.CommandText);
        Xunit.Assert.DoesNotContain("StockQuantity = @StockQuantity", command.CommandText);
        Xunit.Assert.DoesNotContain("@StockQuantity", command.Parameters.Cast<SqlParameter>().Select(p => p.ParameterName));
        Xunit.Assert.Equal((byte)18, command.Parameters["@Price"].Precision);
        Xunit.Assert.Equal((byte)2, command.Parameters["@Price"].Scale);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public void StockCommandsAreAtomicAndCompareExpectedValue()
    {
        using var connection = new SqlConnection();
        using var delta = ProductRepository.CreateAdjustStockCommand(connection, 5, -2);
        using var absolute = ProductRepository.CreateSetStockCommand(connection, 5, 8, 12);

        Xunit.Assert.Contains("StockQuantity = CONVERT(int, CONVERT(bigint, StockQuantity) + @Delta)", delta.CommandText);
        Xunit.Assert.Contains("BETWEEN 0 AND 2147483647", delta.CommandText);
        Xunit.Assert.Contains("StockQuantity = @ExpectedQuantity", absolute.CommandText);
        Xunit.Assert.Equal(SqlDbType.Int, absolute.Parameters["@ExpectedQuantity"].SqlDbType);
        Xunit.Assert.Equal(8, absolute.Parameters["@ExpectedQuantity"].Value);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public void CategoryDeleteOnlyTargetsUnreferencedCategories()
    {
        using var connection = new SqlConnection();
        using var command = CategoryRepository.CreateDeleteIfUnusedCommand(connection, 5);

        Xunit.Assert.Contains("NOT EXISTS (SELECT 1 FROM dbo.Products AS p WHERE p.CategoryId = c.CategoryId)", command.CommandText);
        Xunit.Assert.Equal(SqlDbType.Int, command.Parameters["@CategoryId"].SqlDbType);
    }

    [Xunit.Fact]
    [Xunit.Trait("Category", "Unit")]
    public void CategoryNameUsesNVarChar100Parameter()
    {
        using var connection = new SqlConnection();
        using var command = CategoryRepository.CreateAddCommand(connection, new Category { Name = "Đồ uống" });

        var parameter = command.Parameters["@Name"];
        Xunit.Assert.Equal(SqlDbType.NVarChar, parameter.SqlDbType);
        Xunit.Assert.Equal(100, parameter.Size);
        Xunit.Assert.Equal("Đồ uống", parameter.Value);
    }
}
