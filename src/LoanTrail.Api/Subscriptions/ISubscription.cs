using LoanTrail.Api.EventSourcing;
using Npgsql;

namespace LoanTrail.Api.Subscriptions;

public interface ISubscription
{
    string Name { get; }

    Task HandleAsync(StoredEvent @event, NpgsqlTransaction transaction, CancellationToken ct);
}
