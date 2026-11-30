using LoanTrail.Api.EventSourcing;
using LoanTrail.Domain;

namespace LoanTrail.Api.Applications;

public sealed record ApplicationSnapshot(LoanState State, int Version);

public sealed class LoanApplicationHandler(EventStore store)
{
    public async Task<ApplicationSnapshot> LoadAsync(Guid applicationId, CancellationToken ct)
    {
        var history = await store.ReadStreamAsync(applicationId, ct);
        if (history.Count == 0)
        {
            throw new ApplicationNotFoundException(applicationId);
        }

        return new ApplicationSnapshot(LoanApplication.Fold(history.Select(e => (LoanEvent)e.Data)), history[^1].Version);
    }

    public Task<ApplicationSnapshot> HandleAsync(
        Guid applicationId, LoanCommand command, EventMetadata metadata, CancellationToken ct) =>
        HandleAsync(applicationId, command, metadata, seenVersion: null, ct);

    public async Task<ApplicationSnapshot> HandleAsync(
        Guid applicationId, LoanCommand command, EventMetadata metadata, int? seenVersion, CancellationToken ct)
    {
        var history = await store.ReadStreamAsync(applicationId, ct);
        if (history.Count == 0 && command is not StartApplication)
        {
            throw new ApplicationNotFoundException(applicationId);
        }

        var state = LoanApplication.Fold(history.Select(e => (LoanEvent)e.Data));
        var currentVersion = history.Count == 0 ? 0 : history[^1].Version;
        if (seenVersion is { } seen && seen != currentVersion)
        {
            throw new StaleVersionException(applicationId, seen);
        }

        var newEvents = LoanApplication.Decide(command, state);
        try
        {
            var newVersion = await store.AppendAsync(applicationId, currentVersion, newEvents, metadata, ct);
            return new ApplicationSnapshot(newEvents.Aggregate(state, LoanApplication.Evolve), newVersion);
        }
        catch (ConcurrencyException) when (seenVersion.HasValue)
        {
            throw new StaleVersionException(applicationId, seenVersion.Value);
        }
    }
}
