using LoanTrail.Domain;

namespace LoanTrail.Api.Applications;

public sealed record StartApplicationRequest(
    string? FirstName,
    string? LastName,
    string? NationalId,
    string? Email,
    decimal MonthlyIncome,
    decimal Amount,
    int TermMonths);

public sealed record AttachDocumentRequest(DocumentType Type, string? FileName);

public sealed record WithdrawApplicationRequest(string? Reason);

public sealed record ApproveApplicationRequest(decimal? ApprovedAmount);

public sealed record RejectApplicationRequest(string? Reason);

public sealed record ApplicantResponse(
    string FirstName, string LastName, string NationalId, string Email, decimal MonthlyIncome);

public sealed record DocumentResponse(DocumentType Type, string FileName);

public sealed record DecisionResponse(
    string DecidedBy,
    decimal? ApprovedAmount,
    decimal? MonthlyRate,
    decimal? MonthlyInstallment,
    string? RejectionReason);

public sealed record ApplicationResponse(
    Guid Id,
    ApplicationStatus Status,
    ApplicantResponse? Applicant,
    decimal Amount,
    int TermMonths,
    IReadOnlyList<DocumentResponse> Documents,
    int? CreditScore,
    string? ReferralReason,
    DecisionResponse? Decision,
    int Version)
{
    public static ApplicationResponse From(ApplicationSnapshot snapshot)
    {
        var state = snapshot.State;
        var applicant = state.Applicant is { } a
            ? new ApplicantResponse(a.FirstName, a.LastName, a.NationalId, a.Email, a.MonthlyIncome)
            : null;
        var documents = state.Documents
            .OrderBy(d => d.Key)
            .Select(d => new DocumentResponse(d.Key, d.Value))
            .ToList();
        var decision = state.Decision is { } d
            ? new DecisionResponse(d.DecidedBy, d.ApprovedAmount, d.MonthlyRate, d.MonthlyInstallment, d.RejectionReason)
            : null;
        return new ApplicationResponse(
            state.Id,
            state.Status,
            applicant,
            state.Amount,
            state.TermMonths,
            documents,
            state.CreditScore,
            state.ReferralReason,
            decision,
            snapshot.Version);
    }
}
