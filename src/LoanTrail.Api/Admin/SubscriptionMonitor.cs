using Dapper;
using LoanTrail.Api.Subscriptions;
using Npgsql;

namespace LoanTrail.Api.Admin;

public sealed record SubscriptionStatus(
    string Subscription,
    string Kind,
    int? Generation,
    string? GenerationStatus,
    long Position,
    long EventsBehind,
    DateTimeOffset? UpdatedAt);

public sealed class SubscriptionMonitor(
    NpgsqlDataSource dataSource,
    IEnumerable<ISubscription> reactors,
    IEnumerable<GenerationalProjection> projections,
    ProjectionGenerations generations)
{
    public async Task<IReadOnlyList<SubscriptionStatus>> ListAsync(CancellationToken ct)
    {
        var statuses = new List<SubscriptionStatus>();
        foreach (var projection in projections)
        {
            foreach (var generation in await generations.LiveAsync(projection.Name, ct))
            {
                var (position, behind, updatedAt) = await ProgressAsync(projection.SubscriptionOf(generation.Number), ct);
                statuses.Add(new SubscriptionStatus(
                    projection.SubscriptionOf(generation.Number), "projection", generation.Number, generation.Status,
                    position, behind, updatedAt));
            }
        }

        foreach (var reactor in reactors)
        {
            var (position, behind, updatedAt) = await ProgressAsync(reactor.Name, ct);
            statuses.Add(new SubscriptionStatus(reactor.Name, "reactor", null, null, position, behind, updatedAt));
        }

        return statuses;
    }

    private async Task<(long Position, long EventsBehind, DateTimeOffset? UpdatedAt)> ProgressAsync(
        string subscription, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var (position, behind, updatedAt) = await connection.QuerySingleAsync<(long, long, DateTime?)>(new CommandDefinition(
            """
            SELECT coalesce(c.position, 0),
                   (SELECT count(*)
                    FROM events.events e
                    WHERE (e.transaction_id, e.position) > (coalesce(c.transaction_id, '0'::xid8), coalesce(c.position, 0))),
                   c.updated_at
            FROM (SELECT @subscription AS subscription) s
            LEFT JOIN read.checkpoints c USING (subscription)
            """,
            new { subscription },
            cancellationToken: ct));
        return (position, behind, updatedAt is { } at ? new DateTimeOffset(at, TimeSpan.Zero) : null);
    }
}
