using System.Reflection;
using Microsoft.Data.SqlClient;
using Supermarket.Core.Enums;
using Supermarket.Core.Models;

namespace Supermarket.Tests.Database;

[Xunit.Collection(DatabaseIntegrationCollection.Name)]
public sealed class DomainSchemaIntegrationTests
{
    [Xunit.Fact]
    [Xunit.Trait("Category", "Integration")]
    public async Task SevenModelsMatchSqlColumnsAndNullabilityAsync()
    {
        var models = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            ["Users"] = typeof(User),
            ["Categories"] = typeof(Category),
            ["Products"] = typeof(Product),
            ["Carts"] = typeof(Cart),
            ["CartItems"] = typeof(CartItem),
            ["Orders"] = typeof(Order),
            ["OrderItems"] = typeof(OrderItem)
        };

        var expectedColumns = models.SelectMany(pair => pair.Value.GetProperties()
            .Select(property => $"{pair.Key}.{property.Name}")).OrderBy(name => name).ToArray();
        var actualColumns = new List<string>();
        var nullability = new NullabilityInfoContext();
        var factory = TestDatabaseGuard.FromConfigurationOrSkip();
        await using var connection = await factory.OpenConnectionAsync(Xunit.TestContext.Current.CancellationToken);
        Xunit.Assert.Equal(TestDatabaseGuard.ExpectedDatabase, connection.Database, ignoreCase: true);

        const string sql = """
            SELECT t.name, c.name, ty.name, c.is_nullable
            FROM sys.tables AS t
            JOIN sys.columns AS c ON c.object_id = t.object_id
            JOIN sys.types AS ty ON ty.user_type_id = c.user_type_id
            WHERE t.schema_id = SCHEMA_ID(N'dbo')
            """;
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Xunit.TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(Xunit.TestContext.Current.CancellationToken))
        {
            var table = reader.GetString(0);
            var column = reader.GetString(1);
            var sqlType = reader.GetString(2);
            Xunit.Assert.True(models.TryGetValue(table, out var model), $"Bảng dbo.{table} không có Model.");
            var property = model!.GetProperty(column, BindingFlags.Public | BindingFlags.Instance);
            Xunit.Assert.NotNull(property);
            Xunit.Assert.False(reader.GetBoolean(3), $"{table}.{column} phải NOT NULL theo DDL.");

            // Role/Status là enum trong Core nhưng lưu dưới dạng NVARCHAR trong SQL.
            var expectedType = (table, column) switch
            {
                ("Users", "Role") => typeof(UserRole),
                ("Orders", "Status") => typeof(OrderStatus),
                _ => sqlType switch
                {
                    "int" => typeof(int),
                    "nvarchar" => typeof(string),
                    "decimal" => typeof(decimal),
                    "bit" => typeof(bool),
                    "datetime2" => typeof(DateTime),
                    _ => throw new Xunit.Sdk.XunitException($"Kiểu SQL chưa được duyệt: {sqlType}.")
                }
            };
            Xunit.Assert.Equal(expectedType, property.PropertyType);
            Xunit.Assert.Equal(NullabilityState.NotNull, nullability.Create(property).ReadState);
            actualColumns.Add($"{table}.{column}");
        }

        Xunit.Assert.Equal(expectedColumns, actualColumns.OrderBy(name => name).ToArray());
    }
}
