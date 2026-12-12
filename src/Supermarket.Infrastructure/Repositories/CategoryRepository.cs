using System.Data;
using Microsoft.Data.SqlClient;
using Supermarket.Core.Enums;
using Supermarket.Core.Exceptions;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Models;
using Supermarket.Infrastructure.Data;

namespace Supermarket.Infrastructure.Repositories;

public sealed class CategoryRepository : ICategoryRepository
{
    private readonly Func<SqlConnectionFactory> _connectionFactory;

    public CategoryRepository(Func<SqlConnectionFactory> connectionFactory) =>
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));

    public async Task<IReadOnlyList<Category>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var factory = _connectionFactory();
        await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CategoryId, Name FROM dbo.Categories ORDER BY Name, CategoryId";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var categories = new List<Category>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            categories.Add(new Category { CategoryId = reader.GetInt32(0), Name = reader.GetString(1) });
        return categories;
    }

    public async Task<Category?> GetByIdAsync(int categoryId, CancellationToken cancellationToken = default)
    {
        var factory = _connectionFactory();
        await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateGetByIdCommand(connection, categoryId);
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new Category { CategoryId = reader.GetInt32(0), Name = reader.GetString(1) }
            : null;
    }

    public async Task<Category> AddAsync(Category category, CancellationToken cancellationToken = default)
    {
        var factory = _connectionFactory();
        await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateAddCommand(connection, category);
        try
        {
            var id = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            if (id is null or DBNull) throw new InvalidOperationException("SQL không trả về CategoryId mới.");
            return new Category { CategoryId = Convert.ToInt32(id), Name = category.Name };
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            throw new DuplicateCategoryNameException(category.Name);
        }
    }

    public async Task UpdateAsync(Category category, CancellationToken cancellationToken = default)
    {
        var factory = _connectionFactory();
        await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateUpdateCommand(connection, category);
        try
        {
            if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
                throw new CatalogEntityNotFoundException("danh mục", category.CategoryId);
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            throw new DuplicateCategoryNameException(category.Name);
        }
    }

    public async Task<CategoryDeleteResult> DeleteIfUnusedAsync(int categoryId, CancellationToken cancellationToken = default)
    {
        var factory = _connectionFactory();
        await using var connection = await factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateDeleteIfUnusedCommand(connection, categoryId);
        try
        {
            if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1)
                return CategoryDeleteResult.Deleted;
        }
        catch (SqlException exception) when (exception.Number == 547)
        {
            throw new CategoryInUseException(categoryId);
        }

        var exists = await ExistsAsync(connection, categoryId, cancellationToken).ConfigureAwait(false);
        return exists ? CategoryDeleteResult.InUse : CategoryDeleteResult.NotFound;
    }

    internal static SqlCommand CreateGetByIdCommand(SqlConnection connection, int categoryId)
    {
        var command = connection.CreateCommand();
        command.CommandText = "SELECT CategoryId, Name FROM dbo.Categories WHERE CategoryId = @CategoryId";
        command.Parameters.Add("@CategoryId", SqlDbType.Int).Value = categoryId;
        return command;
    }

    internal static SqlCommand CreateAddCommand(SqlConnection connection, Category category)
    {
        var command = connection.CreateCommand();
        command.CommandText = "INSERT dbo.Categories (Name) OUTPUT INSERTED.CategoryId VALUES (@Name)";
        command.Parameters.Add("@Name", SqlDbType.NVarChar, 100).Value = category.Name;
        return command;
    }

    internal static SqlCommand CreateUpdateCommand(SqlConnection connection, Category category)
    {
        var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.Categories SET Name = @Name WHERE CategoryId = @CategoryId";
        command.Parameters.Add("@Name", SqlDbType.NVarChar, 100).Value = category.Name;
        command.Parameters.Add("@CategoryId", SqlDbType.Int).Value = category.CategoryId;
        return command;
    }

    internal static SqlCommand CreateDeleteIfUnusedCommand(SqlConnection connection, int categoryId)
    {
        var command = connection.CreateCommand();
        command.CommandText = "DELETE c FROM dbo.Categories AS c WHERE c.CategoryId = @CategoryId " +
            "AND NOT EXISTS (SELECT 1 FROM dbo.Products AS p WHERE p.CategoryId = c.CategoryId)";
        command.Parameters.Add("@CategoryId", SqlDbType.Int).Value = categoryId;
        return command;
    }

    private static async Task<bool> ExistsAsync(SqlConnection connection, int categoryId, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.Categories WHERE CategoryId = @CategoryId) THEN 1 ELSE 0 END";
        command.Parameters.Add("@CategoryId", SqlDbType.Int).Value = categoryId;
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)) == 1;
    }
}
