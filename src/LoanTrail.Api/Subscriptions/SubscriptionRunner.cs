using Dapper;
using LoanTrail.Api.EventSourcing;
using Npgsql;

namespace LoanTrail.Api.Subscriptions;

public sealed class SubscriptionRunner(NpgsqlDataSource dataSource, EventStore store, TimeProvider time)
{
    public const int BatchSize = 100;

    public async Task<int> ProcessNextBatchAsync(ISubscription subscription, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var checkpoint = await ReadCheckpointAsync(transaction, subscription.Name, ct);
        var events = await store.ReadAllAsync(transaction, checkpoint, BatchSize, ct);
        if (events.Count == 0)
        {
            return 0;
        }

        foreach (var @event in events)
        {
            await subscription.HandleAsync(@event, transaction, ct);
        }

        await MoveCheckpointAsync(transaction, subscription.Name, checkpoint, events[^1].Position, ct);
        await transaction.CommitAsync(ct);
        return events.Count;
    }

    public async Task<long> ReadCheckpointAsync(string subscription, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        return await ReadCheckpointAsync(transaction, subscription, ct);
    }

    private static Task<long> ReadCheckpointAsync(NpgsqlTransaction transaction, string subscription, CancellationToken ct) =>
        transaction.Connection!.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT coalesce((SELECT position FROM read.checkpoints WHERE subscription = @subscription), 0)",
            new { subscription },
            transaction,
            cancellationToken: ct));

    private async Task MoveCheckpointAsync(
        NpgsqlTransaction transaction, string subscription, long from, long to, CancellationToken ct)
    {
        var moved = await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO read.checkpoints (subscription, position, updated_at)
            VALUES (@subscription, @to, @now)
            ON CONFLICT (subscription) DO UPDATE
                SET position = excluded.position, updated_at = excluded.updated_at
                WHERE read.checkpoints.position = @from
            """,
            new { subscription, from, to, now = time.GetUtcNow() },
            transaction,
            cancellationToken: ct));
        if (moved == 0)
        {
            throw new CheckpointMovedException(subscription, from);
        }
    }
}

public sealed class CheckpointMovedException(string subscription, long expectedPosition)
    : Exception($"The checkpoint of {subscription} was moved away from {expectedPosition} by another runner.");
