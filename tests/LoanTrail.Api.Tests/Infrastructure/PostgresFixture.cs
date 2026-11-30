using LoanTrail.Api.Database;
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(LoanTrail.Api.Tests.Infrastructure.PostgresFixture))]

namespace LoanTrail.Api.Tests.Infrastructure;

public abstract class PostgresServer : IAsyncLifetime
{
    private readonly PostgreSqlContainer container = new PostgreSqlBuilder("postgres:18-alpine").Build();

    public async ValueTask InitializeAsync() => await container.StartAsync();

    public async ValueTask DisposeAsync() => await container.DisposeAsync();

    public async Task<string> CreateMigratedDatabaseAsync()
    {
        var name = $"test_{Guid.NewGuid():N}";
        await using (var server = NpgsqlDataSource.Create(container.GetConnectionString()))
        await using (var command = server.CreateCommand($"CREATE DATABASE {name}"))
        {
            await command.ExecuteNonQueryAsync();
        }

        var connectionString = new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Database = name }
            .ConnectionString;
        DatabaseMigrator.Migrate(connectionString);
        return connectionString;
    }
}

public sealed class PostgresFixture : PostgresServer;

public sealed class DedicatedPostgres : PostgresServer;
