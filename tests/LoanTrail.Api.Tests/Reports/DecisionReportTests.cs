using System.Net;
using System.Net.Http.Json;
using LoanTrail.Api.Applications;
using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Tests.Infrastructure;
using LoanTrail.Domain;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace LoanTrail.Api.Tests.Reports;

public sealed class LoanTrailAppWithPastDecisions(PostgresFixture postgres) : LoanTrailApp(postgres)
{
    protected override async Task SeedAsync(string databaseConnectionString)
    {
        await using var dataSource = NpgsqlDataSource.Create(databaseConnectionString);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero));
        var store = new EventStore(
            dataSource, new EventSerializer(LoanEventTypes.Register(new EventTypeRegistry())), clock, NoDataProtection.Instance);

        await DecidedAsync(store, new CreditScoreRecorded(1774), new ApplicationApproved(200_000m, 0.0349m, 12_441.49m, "system"));
        await DecidedAsync(store, new CreditScoreRecorded(585), new ApplicationRejected("LOW_CREDIT_SCORE", "system"));

        clock.SetUtcNow(new DateTimeOffset(2026, 11, 20, 22, 30, 0, TimeSpan.Zero));
        await DecidedAsync(
            store,
            new CreditScoreRecorded(1491),
            new ApplicationReferred("MEDIUM_CREDIT_SCORE"),
            new ApplicationApproved(150_000m, 0.0349m, 9_331.12m, "underwriter:u-17"));
    }

    private static async Task DecidedAsync(EventStore store, params LoanEvent[] decision)
    {
        var id = Guid.CreateVersion7();
        var applicant = new Applicant("Geçmiş", "Başvuru", "12345678950", "gecmis@example.com", 60_000m);
        LoanEvent[] history =
        [
            new ApplicationStarted(id, applicant, 200_000m, 24),
            new DocumentAttached(DocumentType.Identity, "kimlik.pdf"),
            new DocumentAttached(DocumentType.IncomeProof, "maas.pdf"),
            new ApplicationSubmitted(),
            .. decision,
        ];
        await store.AppendAsync(id, 0, history, new EventMetadata("seed", "seed"), CancellationToken.None);
    }
}

public sealed class DecisionReportTests(LoanTrailAppWithPastDecisions app) : IClassFixture<LoanTrailAppWithPastDecisions>
{
    private readonly HttpClient client = app.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_report_added_after_the_decisions_is_filled_from_past_events()
    {
        var report = await ReportWhenReadyAsync("?from=2026-11-20&to=2026-11-22");

        Assert.Equal(
            [
                new DayBody(new DateOnly(2026, 11, 20), 1, 1, 0, 0, 0, 200_000m),
                new DayBody(new DateOnly(2026, 11, 21), 0, 0, 1, 1, 0, 150_000m),
                new DayBody(new DateOnly(2026, 11, 22), 0, 0, 0, 0, 0, 0m),
            ],
            report.Days);
        Assert.Equal("Europe/Istanbul", report.TimeZone);
    }

    [Fact]
    public async Task A_decision_after_midnight_in_istanbul_counts_for_the_next_day_even_if_it_is_still_the_day_before_in_utc()
    {
        var report = await ReportWhenReadyAsync("?from=2026-11-21&to=2026-11-21");

        Assert.Equal(1, Assert.Single(report.Days).ApprovedByUnderwriter);
    }

    [Fact]
    public async Task New_decisions_are_added_to_the_report_as_they_happen()
    {
        await ReportWhenReadyAsync("");
        var approved = await client.StartAndSubmitAsync();
        await client.WaitForStatusAsync(approved, "Approved");

        var report = await Eventually.GetAsync(
            () => ReportAsync("?from=2026-12-01&to=2026-12-01"),
            r => r.Days.Single().AutomaticallyApproved == 1);

        Assert.Equal(new DayBody(new DateOnly(2026, 12, 1), 1, 0, 0, 0, 0, 200_000m), Assert.Single(report.Days));
    }

    [Fact]
    public async Task Without_dates_the_report_shows_the_last_seven_days_in_istanbul()
    {
        var report = await ReportWhenReadyAsync("");

        Assert.Equal((new DateOnly(2026, 11, 25), new DateOnly(2026, 12, 1)), (report.From, report.To));
        Assert.Equal(7, report.Days.Count);
    }

    [Theory]
    [InlineData("?from=2026-11-22&to=2026-11-20", HttpStatusCode.BadRequest)]
    [InlineData("?from=2025-01-01&to=2026-11-20", HttpStatusCode.BadRequest)]
    [InlineData("?from=yesterday", HttpStatusCode.BadRequest)]
    public async Task Ranges_that_make_no_sense_are_refused(string query, HttpStatusCode status)
    {
        var response = await client.GetAsync($"/api/reports/decisions{query}", Ct);

        Assert.Equal(status, response.StatusCode);
    }

    [Fact]
    public async Task Rebuilding_the_report_counts_every_decision_once_again()
    {
        var before = await ReportWhenReadyAsync("?from=2026-11-20&to=2026-11-21");

        var rebuild = await client.PostAsync("/api/admin/projections/decision-stats/rebuild", null, Ct);
        Assert.Equal(HttpStatusCode.Accepted, rebuild.StatusCode);
        await Eventually.GetAsync(
            StatusesAsync, rows => rows.Any(r => r.Subscription == "decision-stats/2" && r.GenerationStatus == "active"));

        var after = await ReportAsync("?from=2026-11-20&to=2026-11-21");
        Assert.Equal(before.Days, after.Days);
    }

    private async Task<ReportBody> ReportWhenReadyAsync(string query)
    {
        var statuses = await Eventually.GetAsync(StatusesAsync, rows => rows.Any(IsCaughtUp));
        Assert.Contains(statuses, IsCaughtUp);
        return await ReportAsync(query);
    }

    private static bool IsCaughtUp(StatusRow row) =>
        row.Subscription.StartsWith("decision-stats/") && row.GenerationStatus == "active" && row.EventsBehind == 0;

    private async Task<List<StatusRow>> StatusesAsync() =>
        await client.GetFromJsonAsync<List<StatusRow>>("/api/admin/projections", ApiClient.Json, Ct) ?? [];

    private async Task<ReportBody> ReportAsync(string query) =>
        await client.GetFromJsonAsync<ReportBody>($"/api/reports/decisions{query}", ApiClient.Json, Ct)
        ?? throw new InvalidOperationException("Empty report.");

    private sealed record DayBody(
        DateOnly Day,
        int AutomaticallyApproved,
        int AutomaticallyRejected,
        int Referred,
        int ApprovedByUnderwriter,
        int RejectedByUnderwriter,
        decimal ApprovedAmount);

    private sealed record ReportBody(DateOnly From, DateOnly To, string TimeZone, List<DayBody> Days);

    private sealed record StatusRow(string Subscription, string? GenerationStatus, long EventsBehind);
}

public sealed class DecisionReportNotReadyTests(LoanTrailAppWithoutSubscriptions app)
    : IClassFixture<LoanTrailAppWithoutSubscriptions>
{
    [Fact]
    public async Task Until_the_report_has_caught_up_with_past_events_it_answers_503()
    {
        var response = await app.CreateClient().GetAsync("/api/reports/decisions", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("REPORT_NOT_READY", await response.ProblemCodeAsync());
        Assert.Equal("1", response.Headers.GetValues("Retry-After").Single());
    }
}
