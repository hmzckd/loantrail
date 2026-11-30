using System.Collections.Immutable;

namespace LoanTrail.Domain;

public sealed record LoanDecision(
    string DecidedBy,
    decimal? ApprovedAmount,
    decimal? MonthlyRate,
    decimal? MonthlyInstallment,
    string? RejectionReason);

public sealed record LoanState(
    Guid Id,
    ApplicationStatus Status,
    Applicant? Applicant,
    decimal Amount,
    int TermMonths,
    ImmutableDictionary<DocumentType, string> Documents,
    int? CreditScore = null,
    string? ReferralReason = null,
    LoanDecision? Decision = null,
    bool PersonalDataErased = false)
{
    public static readonly LoanState Initial = new(
        Guid.Empty, ApplicationStatus.NotStarted, null, 0m, 0, ImmutableDictionary<DocumentType, string>.Empty);

    public bool IsOpen => Status is ApplicationStatus.Draft or ApplicationStatus.Submitted or ApplicationStatus.InReview;
}
