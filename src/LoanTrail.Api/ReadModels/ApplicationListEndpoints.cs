using Dapper;
using LoanTrail.Domain;
using Npgsql;

namespace LoanTrail.Api.ReadModels;

public sealed record ApplicationSummary(
    Guid Id,
    string? ApplicantName,
    decimal Amount,
    int TermMonths,
    string Status,
    int? CreditScore,
    decimal? ApprovedAmount,
    int Version,
    DateTimeOffset StartedAt,
    DateTimeOffset UpdatedAt);

public static class ApplicationListEndpoints
{
    public static void MapApplicationListEndpoints(this WebApplication app) =>
        app.MapGet("/api/applications", ListAsync).WithTags("Applications");

    private static async Task<IResult> ListAsync(
        NpgsqlDataSource database, ApplicationStatus? status, int? limit, CancellationToken ct)
    {
        var take = limit ?? 50;
        if (take is < 1 or > 200)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "INVALID_LIMIT",
                detail: "The limit must be between 1 and 200.",
                extensions: new Dictionary<string, object?> { ["code"] = "INVALID_LIMIT" });
        }

        await using var connection = await database.OpenConnectionAsync(ct);
        var rows = await connection.QueryAsync<SummaryRow>(new CommandDefinition(
            """
            SELECT application_id AS Id, applicant_name AS ApplicantName, amount AS Amount, term_months AS TermMonths,
                   status AS Status, credit_score AS CreditScore, approved_amount AS ApprovedAmount,
                   version AS Version, started_at AS StartedAt, updated_at AS UpdatedAt
            FROM read.application_summaries
            WHERE @Status::text IS NULL OR status = @Status
            ORDER BY updated_at DESC, application_id
            LIMIT @Take
            """,
            new { Status = status?.ToString(), Take = take },
            cancellationToken: ct));
        return Results.Ok(rows.Select(row => row.ToSummary()));
    }

    private sealed record SummaryRow(
        Guid Id,
        string? ApplicantName,
        decimal Amount,
        int TermMonths,
        string Status,
        int? CreditScore,
        decimal? ApprovedAmount,
        int Version,
        DateTime StartedAt,
        DateTime UpdatedAt)
    {
        public ApplicationSummary ToSummary() => new(
            Id, ApplicantName, Amount, TermMonths, Status, CreditScore, ApprovedAmount, Version,
            new DateTimeOffset(StartedAt, TimeSpan.Zero), new DateTimeOffset(UpdatedAt, TimeSpan.Zero));
    }
}
