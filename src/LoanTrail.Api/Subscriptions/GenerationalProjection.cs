using LoanTrail.Api.EventSourcing;
using Npgsql;

namespace LoanTrail.Api.Subscriptions;

public abstract class GenerationalProjection
{
    public abstract string Name { get; }

    public abstract string View { get; }

    public string TableOf(int generation) => $"{View}_{generation}";

    public string SubscriptionOf(int generation) => $"{Name}/{generation}";

    public ISubscription ForGeneration(int generation) => new GenerationSubscription(this, generation);

    public abstract string CreateTableSql(string table);

    public abstract Task HandleAsync(StoredEvent @event, string table, NpgsqlTransaction transaction, CancellationToken ct);

    private sealed class GenerationSubscription(GenerationalProjection projection, int generation) : ISubscription
    {
        public string Name => projection.SubscriptionOf(generation);

        public Task HandleAsync(StoredEvent @event, NpgsqlTransaction transaction, CancellationToken ct) =>
            projection.HandleAsync(@event, projection.TableOf(generation), transaction, ct);
    }
}
