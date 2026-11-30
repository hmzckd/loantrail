namespace LoanTrail.Api.Applications;

public sealed class StaleVersionException(Guid applicationId, int seenVersion)
    : Exception($"Loan application {applicationId} has changed since version {seenVersion}. Read it again before deciding.")
{
    public Guid ApplicationId { get; } = applicationId;

    public int SeenVersion { get; } = seenVersion;
}
