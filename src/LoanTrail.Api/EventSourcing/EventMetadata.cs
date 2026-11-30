namespace LoanTrail.Api.EventSourcing;

public sealed record EventMetadata(string Actor, string CorrelationId, Guid? CausationId = null);
