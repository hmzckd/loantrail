namespace LoanTrail.Api.EventSourcing;

public sealed record Checkpoint(long TransactionId, long Position)
{
    public static readonly Checkpoint Start = new(0, 0);

    public static Checkpoint After(StoredEvent @event) => new(@event.TransactionId, @event.Position);

    public bool IsBefore(Checkpoint other) =>
        TransactionId < other.TransactionId || (TransactionId == other.TransactionId && Position < other.Position);
}
