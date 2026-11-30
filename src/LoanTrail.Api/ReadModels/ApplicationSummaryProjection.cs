using Dapper;
using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Subscriptions;
using LoanTrail.Domain;
using Npgsql;

namespace LoanTrail.Api.ReadModels;

public sealed class ApplicationSummaryProjection : GenerationalProjection
{
    public override string Name => "application-summaries";

    public override string View => "application_summaries";

    public override string CreateTableSql(string table) =>
        $"""
        CREATE TABLE read.{table} (
            application_id  uuid           PRIMARY KEY,
            applicant_name  text,
            amount          numeric(14, 2) NOT NULL,
            term_months     int            NOT NULL,
            status          text           NOT NULL,
            version         int            NOT NULL,
            started_at      timestamptz    NOT NULL,
            updated_at      timestamptz    NOT NULL,
            credit_score    int,
            approved_amount numeric(14, 2)
        );

        CREATE INDEX {table}_status_updated_at ON read.{table} (status, updated_at DESC);
        """;

    public override Task HandleAsync(
        StoredEvent @event, string table, NpgsqlTransaction transaction, CancellationToken ct) => @event.Data switch
    {
        ApplicationStarted started => InsertAsync(@event, started, table, transaction, ct),
        ApplicationSubmitted => UpdateAsync(@event, table, ApplicationStatus.Submitted, transaction, ct),
        ApplicationWithdrawn => UpdateAsync(@event, table, ApplicationStatus.Withdrawn, transaction, ct),
        ApplicationReferred => UpdateAsync(@event, table, ApplicationStatus.InReview, transaction, ct),
        ApplicationRejected => UpdateAsync(@event, table, ApplicationStatus.Rejected, transaction, ct),
        CreditScoreRecorded recorded => UpdateAsync(
            @event, table, status: null, transaction, ct, creditScore: recorded.Score),
        ApplicationApproved approved => UpdateAsync(
            @event, table, ApplicationStatus.Approved, transaction, ct, approvedAmount: approved.ApprovedAmount),
        PersonalDataErased => EraseNameAsync(@event, table, transaction, ct),
        _ => UpdateAsync(@event, table, status: null, transaction, ct),
    };

    private static Task InsertAsync(
        StoredEvent @event, ApplicationStarted started, string table, NpgsqlTransaction transaction, CancellationToken ct) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            $"""
            INSERT INTO read.{table}
                (application_id, applicant_name, amount, term_months, status, version, started_at, updated_at)
            VALUES (@ApplicationId, @ApplicantName, @Amount, @TermMonths, @Status, @Version, @RecordedAt, @RecordedAt)
            """,
            new
            {
                started.ApplicationId,
                ApplicantName = started.Applicant is { } applicant
                    ? $"{applicant.FirstName} {applicant.LastName}".Trim()
                    : null,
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
        string table,
        ApplicationStatus? status,
        NpgsqlTransaction transaction,
        CancellationToken ct,
        int? creditScore = null,
        decimal? approvedAmount = null) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            $"""
            UPDATE read.{table}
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

    private static Task EraseNameAsync(
        StoredEvent @event, string table, NpgsqlTransaction transaction, CancellationToken ct) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            $"""
            UPDATE read.{table}
            SET applicant_name = NULL,
                version = @Version,
                updated_at = @RecordedAt
            WHERE application_id = @StreamId
            """,
            new { @event.Version, @event.RecordedAt, @event.StreamId },
            transaction,
            cancellationToken: ct));
}
