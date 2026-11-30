namespace LoanTrail.Api.EventSourcing;

public sealed record StoredEvent(
    long TransactionId,
    long Position,
    Guid StreamId,
    int Version,
    Guid EventId,
    string EventType,
    object Data,
    EventMetadata Metadata,
    DateTimeOffset RecordedAt);
