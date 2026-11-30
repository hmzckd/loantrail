namespace LoanTrail.Domain;

public abstract record LoanEvent;

public sealed record ApplicationStarted(Guid ApplicationId, Applicant Applicant, decimal Amount, int TermMonths)
    : LoanEvent;

public sealed record DocumentAttached(DocumentType Type, string FileName) : LoanEvent;

public sealed record ApplicationSubmitted : LoanEvent;

public sealed record ApplicationWithdrawn(string? Reason) : LoanEvent;
