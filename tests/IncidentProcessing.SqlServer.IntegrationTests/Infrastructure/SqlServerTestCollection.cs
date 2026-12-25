using Xunit;

namespace IncidentProcessing.SqlServer.IntegrationTests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class SqlServerTestCollection
    : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SQL Server integration tests";
}
