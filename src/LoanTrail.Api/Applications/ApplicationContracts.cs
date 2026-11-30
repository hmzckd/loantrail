using LoanTrail.Domain;

namespace LoanTrail.Api.Applications;

public sealed record StartApplicationRequest(
    string? FullName, string? NationalId, string? Email, decimal MonthlyIncome, decimal Amount, int TermMonths);

public sealed record AttachDocumentRequest(DocumentType Type, string? FileName);

public sealed record WithdrawApplicationRequest(string? Reason);

public sealed record ApplicantResponse(string FullName, string NationalId, string Email, decimal MonthlyIncome);

public sealed record DocumentResponse(DocumentType Type, string FileName);

public sealed record ApplicationResponse(
    Guid Id,
    ApplicationStatus Status,
    ApplicantResponse? Applicant,
    decimal Amount,
    int TermMonths,
    IReadOnlyList<DocumentResponse> Documents,
    int Version)
{
    public static ApplicationResponse From(ApplicationSnapshot snapshot)
    {
        var state = snapshot.State;
        var applicant = state.Applicant is { } a
            ? new ApplicantResponse(a.FullName, a.NationalId, a.Email, a.MonthlyIncome)
            : null;
        var documents = state.Documents
            .OrderBy(d => d.Key)
            .Select(d => new DocumentResponse(d.Key, d.Value))
            .ToList();
        return new ApplicationResponse(
            state.Id, state.Status, applicant, state.Amount, state.TermMonths, documents, snapshot.Version);
    }
}
