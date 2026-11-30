namespace LoanTrail.Api.EventSourcing;

public sealed class ConcurrencyException(Guid streamId, int expectedVersion)
    : Exception($"Stream {streamId} is no longer at version {expectedVersion}.")
{
    public Guid StreamId { get; } = streamId;

    public int ExpectedVersion { get; } = expectedVersion;
}
