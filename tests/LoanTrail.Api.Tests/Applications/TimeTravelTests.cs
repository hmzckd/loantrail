using System.Globalization;
using System.Net;
using System.Text.Json;
using LoanTrail.Api.Tests.Infrastructure;

namespace LoanTrail.Api.Tests.Applications;

public sealed class TimeTravelTests(LoanTrailApp app) : IClassFixture<LoanTrailApp>
{
    private readonly HttpClient client = app.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_application_can_be_read_as_it_was_at_any_earlier_time()
    {
        var (id, startedAt) = await ApplicationWithAHistoryAsync();

        var beforeSubmit = await GetAsync($"/api/applications/{id}?asOf={Format(startedAt.AddMinutes(15))}");
        var afterDecision = await GetAsync($"/api/applications/{id}?asOf={Format(startedAt.AddMinutes(20))}");

        Assert.Equal(HttpStatusCode.OK, beforeSubmit.StatusCode);
        var then = await beforeSubmit.ReadAsync<ApplicationBody>();
        Assert.Equal(("Draft", 3, 2), (then.Status, then.Version, then.Documents.Count));
        Assert.Null(then.CreditScore);
        Assert.Equal("\"3\"", beforeSubmit.Headers.ETag?.Tag);
        Assert.Equal("Approved", (await afterDecision.ReadAsync<ApplicationBody>()).Status);
    }

    [Fact]
    public async Task As_of_uses_the_offset_so_istanbul_time_and_utc_give_the_same_answer()
    {
        var (id, startedAt) = await ApplicationWithAHistoryAsync();
        var inIstanbul = startedAt.AddMinutes(15).ToOffset(TimeSpan.FromHours(3));

        var utc = await (await GetAsync($"/api/applications/{id}?asOf={Format(startedAt.AddMinutes(15))}")).ReadAsync<ApplicationBody>();
        var local = await (await GetAsync($"/api/applications/{id}?asOf={Format(inIstanbul)}")).ReadAsync<ApplicationBody>();

        Assert.Equal(("Draft", 3), (local.Status, local.Version));
        Assert.Equal((utc.Status, utc.Version), (local.Status, local.Version));
    }

    [Fact]
    public async Task Before_it_was_started_the_application_did_not_exist()
    {
        var (id, startedAt) = await ApplicationWithAHistoryAsync();

        var response = await GetAsync($"/api/applications/{id}?asOf={Format(startedAt.AddSeconds(-1))}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("NOT_FOUND", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task An_application_can_be_read_at_any_version()
    {
        var (id, _) = await ApplicationWithAHistoryAsync();

        var response = await GetAsync($"/api/applications/{id}?atVersion=4");

        var application = await response.ReadAsync<ApplicationBody>();
        Assert.Equal(("Submitted", 4), (application.Status, application.Version));
        Assert.Equal("\"4\"", response.Headers.ETag?.Tag);
    }

    [Theory]
    [InlineData("atVersion=7", HttpStatusCode.NotFound, "VERSION_NOT_FOUND")]
    [InlineData("atVersion=0", HttpStatusCode.BadRequest, "INVALID_VERSION")]
    [InlineData("asOf=2026-12-01T10:00:00", HttpStatusCode.BadRequest, "INVALID_AS_OF")]
    [InlineData("asOf=yesterday", HttpStatusCode.BadRequest, "INVALID_AS_OF")]
    [InlineData("atVersion=2&asOf=2026-12-01T10:00:00Z", HttpStatusCode.BadRequest, "ONE_POINT_IN_TIME")]
    public async Task Unclear_points_in_time_are_refused(string query, HttpStatusCode status, string code)
    {
        var (id, _) = await ApplicationWithAHistoryAsync();

        var response = await GetAsync($"/api/applications/{id}?{query}");

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task The_history_lists_every_event_with_who_did_it_and_why()
    {
        var (id, startedAt) = await ApplicationWithAHistoryAsync();

        var history = await (await GetAsync($"/api/applications/{id}/history")).ReadAsync<List<HistoryBody>>();

        Assert.Equal(
            ["ApplicationStarted", "DocumentAttached", "DocumentAttached", "ApplicationSubmitted", "CreditScoreRecorded", "ApplicationApproved"],
            history.Select(e => e.Type));
        Assert.Equal([1, 2, 3, 4, 5, 6], history.Select(e => e.Version));
        Assert.Equal(
            ["applicant", "applicant", "applicant", "applicant", "system:credit-check", "system:credit-check"],
            history.Select(e => e.Actor));
        Assert.Equal(startedAt, history[0].RecordedAt);
        Assert.Equal(history[3].EventId, history[4].CausationId);
        Assert.Equal("Identity", history[1].Data.GetProperty("type").GetString());
    }

    [Fact]
    public async Task The_history_of_an_unknown_application_is_not_found()
    {
        var response = await GetAsync($"/api/applications/{Guid.CreateVersion7()}/history");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private async Task<(Guid Id, DateTimeOffset StartedAt)> ApplicationWithAHistoryAsync()
    {
        var startedAt = app.Time.GetUtcNow();
        var id = await client.StartAsync();
        app.Time.Advance(TimeSpan.FromMinutes(10));
        await client.PostJsonAsync($"/api/applications/{id}/documents", new { type = "Identity", fileName = "kimlik.pdf" });
        await client.PostJsonAsync($"/api/applications/{id}/documents", new { type = "IncomeProof", fileName = "maas.pdf" });
        app.Time.Advance(TimeSpan.FromMinutes(10));
        await client.PostJsonAsync($"/api/applications/{id}/submit");
        await client.WaitForStatusAsync(id, "Approved");
        app.Time.Advance(TimeSpan.FromMinutes(10));
        return (id, startedAt);
    }

    private Task<HttpResponseMessage> GetAsync(string url) => client.GetAsync(url, Ct);

    private static string Format(DateTimeOffset time) =>
        Uri.EscapeDataString(time.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture));

    private sealed record HistoryBody(
        int Version,
        string Type,
        DateTimeOffset RecordedAt,
        string Actor,
        string CorrelationId,
        Guid? CausationId,
        Guid EventId,
        JsonElement Data);
}
