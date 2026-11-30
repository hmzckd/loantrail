using Dapper;
using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Subscriptions;
using LoanTrail.Domain;
using Npgsql;

namespace LoanTrail.Api.Reports;

public sealed class DecisionStatsProjection : GenerationalProjection
{
    public const string ReportTimeZone = "Europe/Istanbul";

    public override string Name => "decision-stats";

    public override string View => "decision_stats";

    public override string CreateTableSql(string table) =>
        $"""
        CREATE TABLE read.{table} (
            day             date           NOT NULL,
            decided_by      text           NOT NULL,
            outcome         text           NOT NULL,
            applications    int            NOT NULL,
            approved_amount numeric(16, 2) NOT NULL,
            PRIMARY KEY (day, decided_by, outcome)
        );
        """;

    public override Task HandleAsync(
        StoredEvent @event, string table, NpgsqlTransaction transaction, CancellationToken ct) => @event.Data switch
    {
        ApplicationApproved approved => CountAsync(@event, table, approved.DecidedBy, "Approved", approved.ApprovedAmount, transaction, ct),
        ApplicationRejected rejected => CountAsync(@event, table, rejected.DecidedBy, "Rejected", 0m, transaction, ct),
        ApplicationReferred => CountAsync(@event, table, CreditPolicy.System, "Referred", 0m, transaction, ct),
        _ => Task.CompletedTask,
    };

    private static Task CountAsync(
        StoredEvent @event,
        string table,
        string decidedBy,
        string outcome,
        decimal approvedAmount,
        NpgsqlTransaction transaction,
        CancellationToken ct) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            $"""
            INSERT INTO read.{table} AS stats (day, decided_by, outcome, applications, approved_amount)
            VALUES ((@RecordedAt AT TIME ZONE '{ReportTimeZone}')::date, @DecidedBy, @Outcome, 1, @ApprovedAmount)
            ON CONFLICT (day, decided_by, outcome) DO UPDATE
                SET applications = stats.applications + 1,
                    approved_amount = stats.approved_amount + excluded.approved_amount
            """,
            new
            {
                RecordedAt = @event.RecordedAt.UtcDateTime,
                DecidedBy = decidedBy == CreditPolicy.System ? "system" : "underwriter",
                Outcome = outcome,
                ApprovedAmount = approvedAmount,
            },
            transaction,
            cancellationToken: ct));
}
