namespace LoanTrail.Api.EventStore;

public sealed record EventMetadata(string Actor, string CorrelationId, Guid? CausationId = null);
