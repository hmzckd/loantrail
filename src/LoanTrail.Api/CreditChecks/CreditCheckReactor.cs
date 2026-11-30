using LoanTrail.Api.Applications;
using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Subscriptions;
using LoanTrail.Domain;
using Npgsql;

namespace LoanTrail.Api.CreditChecks;

public sealed class CreditCheckReactor(
    LoanApplicationHandler applications, ICreditBureau bureau, ILogger<CreditCheckReactor> logger) : ISubscription
{
    public const string Actor = "system:credit-check";

    public string Name => "credit-check";

    public async Task HandleAsync(StoredEvent @event, NpgsqlTransaction transaction, CancellationToken ct)
    {
        if (@event.Data is not ApplicationSubmitted)
        {
            return;
        }

        var application = await applications.LoadAsync(@event.StreamId, ct);
        if (application.State.Status != ApplicationStatus.Submitted)
        {
            logger.LogInformation("Application {ApplicationId} is {Status}, no credit check needed",
                @event.StreamId, application.State.Status);
            return;
        }

        var score = await bureau.GetScoreAsync(application.State.Applicant!.NationalId, ct);
        var metadata = new EventMetadata(Actor, @event.Metadata.CorrelationId, @event.EventId);
        var result = await applications.HandleAsync(@event.StreamId, new RecordCreditScore(score), metadata, ct);
        logger.LogInformation("Application {ApplicationId} scored {Score} and is now {Status}",
            @event.StreamId, score, result.State.Status);
    }
}
