using Dapper;
using LoanTrail.Api.Subscriptions;
using LoanTrail.Domain;
using Npgsql;

namespace LoanTrail.Api.Reports;

public sealed record DecisionDay(
    DateOnly Day,
    int AutomaticallyApproved,
    int AutomaticallyRejected,
    int Referred,
    int ApprovedByUnderwriter,
    int RejectedByUnderwriter,
    decimal ApprovedAmount);

public sealed record DecisionReport(DateOnly From, DateOnly To, string TimeZone, IReadOnlyList<DecisionDay> Days);

public static class DecisionReportEndpoints
{
    private const int MaxDays = 366;

    public static void MapDecisionReportEndpoints(this WebApplication app) =>
        app.MapGet("/api/reports/decisions", GetAsync).WithTags("Reports");

    private static async Task<IResult> GetAsync(
        DateOnly? from,
        DateOnly? to,
        NpgsqlDataSource database,
        ProjectionGenerations generations,
        DecisionStatsProjection projection,
        TimeProvider time,
        HttpContext context,
        CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(DecisionStatsProjection.ReportTimeZone)).DateTime);
        var last = to ?? today;
        var first = from ?? last.AddDays(-6);
        if (first > last || last.DayNumber - first.DayNumber + 1 > MaxDays)
        {
            throw new InvalidInputException(
                "INVALID_RANGE", $"from must not be after to, and the range is at most {MaxDays} days.");
        }

        var live = await generations.LiveAsync(projection.Name, ct);
        if (!live.Any(g => g.Status == Generation.Active))
        {
            context.Response.Headers.RetryAfter = "1";
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "REPORT_NOT_READY",
                detail: "The decision report is still being built from past events. Try again in a moment.",
                extensions: new Dictionary<string, object?> { ["code"] = "REPORT_NOT_READY" });
        }

        await using var connection = await database.OpenConnectionAsync(ct);
        var days = await connection.QueryAsync<DecisionDay>(new CommandDefinition(
            """
            SELECT calendar.day::date AS Day,
                   coalesce(sum(s.applications) FILTER (WHERE s.decided_by = 'system' AND s.outcome = 'Approved'), 0)::int AS AutomaticallyApproved,
                   coalesce(sum(s.applications) FILTER (WHERE s.decided_by = 'system' AND s.outcome = 'Rejected'), 0)::int AS AutomaticallyRejected,
                   coalesce(sum(s.applications) FILTER (WHERE s.outcome = 'Referred'), 0)::int AS Referred,
                   coalesce(sum(s.applications) FILTER (WHERE s.decided_by = 'underwriter' AND s.outcome = 'Approved'), 0)::int AS ApprovedByUnderwriter,
                   coalesce(sum(s.applications) FILTER (WHERE s.decided_by = 'underwriter' AND s.outcome = 'Rejected'), 0)::int AS RejectedByUnderwriter,
                   coalesce(sum(s.approved_amount), 0) AS ApprovedAmount
            FROM generate_series(@First::date, @Last::date, interval '1 day') AS calendar(day)
            LEFT JOIN read.decision_stats s ON s.day = calendar.day::date
            GROUP BY calendar.day
            ORDER BY calendar.day
            """,
            new { First = first.ToDateTime(TimeOnly.MinValue), Last = last.ToDateTime(TimeOnly.MinValue) },
            cancellationToken: ct));

        return Results.Ok(new DecisionReport(first, last, DecisionStatsProjection.ReportTimeZone, days.ToList()));
    }
}
