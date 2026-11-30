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

        await MoveCheckpointAsync(transaction, subscription.Name, checkpoint, Checkpoint.After(events[^1]), ct);
        await transaction.CommitAsync(ct);
        return events.Count;
    }

    public async Task<Checkpoint> ReadCheckpointAsync(string subscription, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        return await ReadCheckpointAsync(transaction, subscription, ct);
    }

    private static async Task<Checkpoint> ReadCheckpointAsync(
        NpgsqlTransaction transaction, string subscription, CancellationToken ct) =>
        await transaction.Connection!.QuerySingleOrDefaultAsync<Checkpoint>(new CommandDefinition(
            """
            SELECT transaction_id::text::bigint AS TransactionId, position AS Position
            FROM read.checkpoints
            WHERE subscription = @subscription
            """,
            new { subscription },
            transaction,
            cancellationToken: ct))
        ?? Checkpoint.Start;

    private async Task MoveCheckpointAsync(
        NpgsqlTransaction transaction, string subscription, Checkpoint from, Checkpoint to, CancellationToken ct)
    {
        var moved = await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO read.checkpoints (subscription, transaction_id, position, updated_at)
            VALUES (@Subscription, @ToTransactionId::text::xid8, @ToPosition, @Now)
            ON CONFLICT (subscription) DO UPDATE
                SET transaction_id = excluded.transaction_id, position = excluded.position, updated_at = excluded.updated_at
                WHERE (read.checkpoints.transaction_id, read.checkpoints.position)
                    = (@FromTransactionId::text::xid8, @FromPosition)
            """,
            new
            {
                Subscription = subscription,
                ToTransactionId = to.TransactionId,
                ToPosition = to.Position,
                FromTransactionId = from.TransactionId,
                FromPosition = from.Position,
                Now = time.GetUtcNow(),
            },
            transaction,
            cancellationToken: ct));
        if (moved == 0)
        {
            throw new CheckpointMovedException(subscription, from);
        }
    }
}

public sealed class CheckpointMovedException(string subscription, Checkpoint expected)
    : Exception($"The checkpoint of {subscription} was moved away from {expected} by another runner.");
