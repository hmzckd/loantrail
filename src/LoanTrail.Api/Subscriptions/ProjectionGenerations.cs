using Dapper;
using LoanTrail.Api.EventSourcing;
using Npgsql;

namespace LoanTrail.Api.Subscriptions;

public sealed record Generation(int Number, string Status)
{
    public const string Active = "active";
    public const string Building = "building";

    public bool IsBuilding => Status == Building;
}

public sealed class ProjectionGenerations(
    NpgsqlDataSource dataSource, EventStore store, TimeProvider time, ILogger<ProjectionGenerations> logger)
{
    public async Task<IReadOnlyList<Generation>> LiveAsync(string projection, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var generations = await connection.QueryAsync<Generation>(new CommandDefinition(
            """
            SELECT generation AS Number, status AS Status
            FROM read.projection_generations
            WHERE projection = @projection
            ORDER BY generation
            """,
            new { projection },
            cancellationToken: ct));
        return generations.ToList();
    }

    public async Task<Generation> StartRebuildAsync(GenerationalProjection projection, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var generations = await LockAsync(transaction, projection.Name, ct);
        if (generations.Any(g => g.IsBuilding))
        {
            throw new RebuildInProgressException(projection.Name);
        }

        var next = new Generation(generations.Select(g => g.Number).DefaultIfEmpty(0).Max() + 1, Generation.Building);
        await connection.ExecuteAsync(new CommandDefinition(
            projection.CreateTableSql(projection.TableOf(next.Number)), transaction: transaction, cancellationToken: ct));
        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO read.projection_generations (projection, generation, status, created_at)
            VALUES (@Projection, @Generation, @Status, @Now)
            """,
            new { Projection = projection.Name, Generation = next.Number, next.Status, Now = time.GetUtcNow() },
            transaction,
            cancellationToken: ct));

        await transaction.CommitAsync(ct);
        logger.LogInformation("Building generation {Generation} of {Projection} from the first event", next.Number, projection.Name);
        return next;
    }

    public async Task<bool> TryActivateAsync(GenerationalProjection projection, int building, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var generations = await LockAsync(transaction, projection.Name, ct);
        if (!generations.Any(g => g.Number == building && g.IsBuilding))
        {
            return false;
        }

        var active = generations.SingleOrDefault(g => g.Status == Generation.Active);
        var buildingCheckpoint = await SubscriptionRunner.ReadCheckpointAsync(transaction, projection.SubscriptionOf(building), ct);
        var caughtUp = active is null
            ? (await store.ReadAllAsync(transaction, buildingCheckpoint, 1, ct)).Count == 0
            : !buildingCheckpoint.IsBefore(
                await SubscriptionRunner.ReadCheckpointAsync(transaction, projection.SubscriptionOf(active.Number), ct));
        if (!caughtUp)
        {
            return false;
        }

        await connection.ExecuteAsync(new CommandDefinition(
            $"CREATE OR REPLACE VIEW read.{projection.View} AS SELECT * FROM read.{projection.TableOf(building)}",
            transaction: transaction,
            cancellationToken: ct));
        if (active is not null)
        {
            await RetireAsync(transaction, projection, active.Number, ct);
        }

        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE read.projection_generations SET status = 'active', activated_at = @Now
            WHERE projection = @Projection AND generation = @Building
            """,
            new { Projection = projection.Name, Building = building, Now = time.GetUtcNow() },
            transaction,
            cancellationToken: ct));

        await transaction.CommitAsync(ct);
        logger.LogInformation("{Projection} now reads from generation {Generation}", projection.Name, building);
        return true;
    }

    private static Task RetireAsync(
        NpgsqlTransaction transaction, GenerationalProjection projection, int generation, CancellationToken ct) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            $"""
            DROP TABLE read.{projection.TableOf(generation)};
            DELETE FROM read.checkpoints WHERE subscription = @Subscription;
            DELETE FROM read.projection_generations WHERE projection = @Projection AND generation = @Generation;
            """,
            new { Subscription = projection.SubscriptionOf(generation), Projection = projection.Name, Generation = generation },
            transaction,
            cancellationToken: ct));

    private static async Task<List<Generation>> LockAsync(
        NpgsqlTransaction transaction, string projection, CancellationToken ct)
    {
        var generations = await transaction.Connection!.QueryAsync<Generation>(new CommandDefinition(
            """
            SELECT generation AS Number, status AS Status
            FROM read.projection_generations
            WHERE projection = @projection
            FOR UPDATE
            """,
            new { projection },
            transaction,
            cancellationToken: ct));
        return generations.ToList();
    }
}

public sealed class RebuildInProgressException(string projection)
    : Exception($"{projection} is already being rebuilt. Wait until the new generation is active.");

public sealed class NotRebuildableException(string subscription)
    : Exception($"{subscription} is a reactor. Replaying its events would call the outside world again.");

public sealed class UnknownSubscriptionException(string subscription)
    : Exception($"There is no projection or reactor called {subscription}.");
