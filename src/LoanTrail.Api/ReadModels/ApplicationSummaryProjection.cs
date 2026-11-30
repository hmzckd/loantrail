using Dapper;
using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Subscriptions;
using LoanTrail.Domain;
using Npgsql;

namespace LoanTrail.Api.ReadModels;

public sealed class ApplicationSummaryProjection : ISubscription
{
    public string Name => "application-summaries";

    public Task HandleAsync(StoredEvent @event, NpgsqlTransaction transaction, CancellationToken ct) => @event.Data switch
    {
        ApplicationStarted started => InsertAsync(@event, started, transaction, ct),
        ApplicationSubmitted => UpdateAsync(@event, ApplicationStatus.Submitted, transaction, ct),
        ApplicationWithdrawn => UpdateAsync(@event, ApplicationStatus.Withdrawn, transaction, ct),
        ApplicationReferred => UpdateAsync(@event, ApplicationStatus.InReview, transaction, ct),
        ApplicationRejected => UpdateAsync(@event, ApplicationStatus.Rejected, transaction, ct),
        CreditScoreRecorded recorded => UpdateAsync(@event, status: null, transaction, ct, creditScore: recorded.Score),
        ApplicationApproved approved => UpdateAsync(
            @event, ApplicationStatus.Approved, transaction, ct, approvedAmount: approved.ApprovedAmount),
        _ => UpdateAsync(@event, status: null, transaction, ct),
    };

    private static Task InsertAsync(
        StoredEvent @event, ApplicationStarted started, NpgsqlTransaction transaction, CancellationToken ct) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO read.application_summaries
                (application_id, applicant_name, amount, term_months, status, version, started_at, updated_at)
            VALUES (@ApplicationId, @ApplicantName, @Amount, @TermMonths, @Status, @Version, @RecordedAt, @RecordedAt)
            """,
            new
            {
                started.ApplicationId,
                ApplicantName = started.Applicant.FullName,
                started.Amount,
                started.TermMonths,
                Status = nameof(ApplicationStatus.Draft),
                @event.Version,
                @event.RecordedAt,
            },
            transaction,
            cancellationToken: ct));

    private static Task UpdateAsync(
        StoredEvent @event,
        ApplicationStatus? status,
        NpgsqlTransaction transaction,
        CancellationToken ct,
        int? creditScore = null,
        decimal? approvedAmount = null) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE read.application_summaries
            SET status = coalesce(@Status, status),
                credit_score = coalesce(@CreditScore, credit_score),
                approved_amount = coalesce(@ApprovedAmount, approved_amount),
                version = @Version,
                updated_at = @RecordedAt
            WHERE application_id = @StreamId
            """,
            new
            {
                Status = status?.ToString(),
                CreditScore = creditScore,
                ApprovedAmount = approvedAmount,
                @event.Version,
                @event.RecordedAt,
                @event.StreamId,
            },
            transaction,
            cancellationToken: ct));
}
