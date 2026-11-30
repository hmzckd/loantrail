using System.Security.Cryptography;
using LoanTrail.Api.Applications;
using LoanTrail.Api.Database;
using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Privacy;
using Npgsql;

namespace LoanTrail.Benchmarks;

public sealed class BenchmarkDatabase : IAsyncDisposable
{
    private const string DefaultServer = "Host=localhost;Port=5440;Database=postgres;Username=loantrail;Password=loantrail";

    private readonly string server;
    private readonly string name;
    private readonly NpgsqlDataSource dataSource;

    private BenchmarkDatabase(string server, string name, NpgsqlDataSource dataSource)
    {
        this.server = server;
        this.name = name;
        this.dataSource = dataSource;
        var index = new NationalIdIndex(RandomNumberGenerator.GetBytes(32));
        Store = new EventStore(
            dataSource,
            new EventSerializer(LoanEventTypes.Register(new EventTypeRegistry())),
            TimeProvider.System,
            new ApplicantDataProtector(index, TimeProvider.System));
    }

    public EventStore Store { get; }

    public static async Task<BenchmarkDatabase> CreateAsync()
    {
        var server = Environment.GetEnvironmentVariable("LOANTRAIL_BENCHMARK_SERVER") ?? DefaultServer;
        var name = $"benchmark_{Guid.NewGuid():N}";
        await ExecuteAsync(server, $"CREATE DATABASE {name}");

        var connectionString = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
        DatabaseMigrator.Migrate(connectionString);
        return new BenchmarkDatabase(server, name, NpgsqlDataSource.Create(connectionString));
    }

    public async ValueTask DisposeAsync()
    {
        await dataSource.DisposeAsync();
        await ExecuteAsync(server, $"DROP DATABASE {name} WITH (FORCE)");
    }

    private static async Task ExecuteAsync(string server, string sql)
    {
        await using var connection = new NpgsqlConnection(server);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
