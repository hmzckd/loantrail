namespace LoanTrail.Domain;

public abstract record LoanCommand;

public sealed record StartApplication(Guid ApplicationId, Applicant Applicant, decimal Amount, int TermMonths)
    : LoanCommand;

public sealed record AttachDocument(DocumentType Type, string FileName) : LoanCommand;

public sealed record SubmitApplication : LoanCommand;

public sealed record WithdrawApplication(string? Reason) : LoanCommand;

public sealed record RecordCreditScore(int Score) : LoanCommand;
