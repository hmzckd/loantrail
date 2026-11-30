using LoanTrail.Api.EventSourcing;

namespace LoanTrail.Api.Applications;

public sealed record HistoryEntry(
    int Version,
    string Type,
    DateTimeOffset RecordedAt,
    string Actor,
    string CorrelationId,
    Guid? CausationId,
    Guid EventId,
    object Data)
{
    public static HistoryEntry From(StoredEvent e) => new(
        e.Version,
        e.EventType,
        e.RecordedAt,
        e.Metadata.Actor,
        e.Metadata.CorrelationId,
        e.Metadata.CausationId,
        e.EventId,
        e.Data);
}
