namespace LoanTrail.Api.Applications;

public sealed class ApplicationNotFoundException(Guid applicationId)
    : Exception($"Loan application {applicationId} was not found.")
{
    public Guid ApplicationId { get; } = applicationId;
}
