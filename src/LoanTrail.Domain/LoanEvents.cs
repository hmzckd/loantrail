namespace LoanTrail.Domain;

public abstract record LoanEvent;

public sealed record ApplicationStarted(Guid ApplicationId, Applicant? Applicant, decimal Amount, int TermMonths)
    : LoanEvent;

public sealed record DocumentAttached(DocumentType Type, string FileName) : LoanEvent;

public sealed record ApplicationSubmitted : LoanEvent;

public sealed record ApplicationWithdrawn(string? Reason) : LoanEvent;

public sealed record CreditScoreRecorded(int Score) : LoanEvent;

public sealed record ApplicationReferred(string Reason) : LoanEvent;

public sealed record ApplicationApproved(
    decimal ApprovedAmount, decimal MonthlyRate, decimal MonthlyInstallment, string DecidedBy) : LoanEvent;

public sealed record ApplicationRejected(string Reason, string DecidedBy) : LoanEvent;

public sealed record PersonalDataErased : LoanEvent;
