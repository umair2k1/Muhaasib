using Muhaasib.IntegrationTests;

namespace Muhaasib.ConcurrencyTests;

[CollectionDefinition("postgres")]
public class ConcurrencyPostgresCollection : ICollectionFixture<PostgresTestFixture>
{
}
