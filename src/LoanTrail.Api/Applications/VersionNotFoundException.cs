namespace LoanTrail.Api.Applications;

public sealed class VersionNotFoundException(Guid applicationId, int version, int latestVersion)
    : Exception($"Loan application {applicationId} has no version {version} yet. Its latest version is {latestVersion}.")
{
    public Guid ApplicationId { get; } = applicationId;
}
