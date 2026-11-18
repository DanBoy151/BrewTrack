using Npgsql;
using Testcontainers.PostgreSql;

namespace BrewTrack.IntegrationTests.Infrastructure;

/// <summary>
/// One real PostgreSQL 16 container shared by every integration test. Each test gets its own database inside it,
/// so tests are isolated without paying for a container each. The rules under test depend on PostgreSQL behaviour
/// (partial unique indexes, check constraints, xmin), so an in-memory substitute is deliberately not used.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16").Build();

    public async Task InitializeAsync() => await _container.StartAsync();

    public async Task DisposeAsync() => await _container.DisposeAsync();

    public string ConnectionStringFor(string database) =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = database }.ConnectionString;

    public async Task DropDatabaseAsync(string database)
    {
        await using var connection = new NpgsqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
