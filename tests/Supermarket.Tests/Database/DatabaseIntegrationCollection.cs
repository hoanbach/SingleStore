namespace Supermarket.Tests.Database;

/// <summary>
/// Tuần tự hóa các Integration Test dùng chung cơ sở dữ liệu thử nghiệm
/// SingleStoreSupermarket_Test để tránh deadlock chéo giữa các test class.
/// </summary>
[Xunit.CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DatabaseIntegrationCollection
{
    public const string Name = "DatabaseIntegration";
}
