using Dapper;
using LoanTrail.Api.Applications;
using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Subscriptions;
using LoanTrail.Domain;
using Npgsql;

namespace LoanTrail.Api.Notifications;

public sealed class NotificationReactor(
    LoanApplicationHandler applications, TimeProvider time, ILogger<NotificationReactor> logger) : ISubscription
{
    public string Name => "notifications";

    public async Task HandleAsync(StoredEvent @event, NpgsqlTransaction transaction, CancellationToken ct)
    {
        var kind = @event.Data switch
        {
            ApplicationApproved => "ApplicationApproved",
            ApplicationRejected => "ApplicationRejected",
            _ => null,
        };
        if (kind is null)
        {
            return;
        }

        var application = await applications.LoadAsync(@event.StreamId, ct);
        var inserted = await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO read.notifications (event_id, application_id, kind, sent_at)
            VALUES (@EventId, @StreamId, @Kind, @SentAt)
            ON CONFLICT (event_id) DO NOTHING
            """,
            new { @event.EventId, @event.StreamId, Kind = kind, SentAt = time.GetUtcNow() },
            transaction,
            cancellationToken: ct));
        if (inserted == 1)
        {
            logger.LogInformation("E-mail {Kind} sent to {Recipient} for application {ApplicationId}",
                kind, Mask(application.State.Applicant?.Email), @event.StreamId);
        }
    }

    private static string Mask(string? email) =>
        email is { Length: > 0 } && email.IndexOf('@') is > 0 and var at
            ? $"{email[0]}***{email[at..]}"
            : "(unknown)";
}
