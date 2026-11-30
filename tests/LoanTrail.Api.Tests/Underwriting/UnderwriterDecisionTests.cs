using System.Net;
using System.Net.Http.Json;
using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Tests.Infrastructure;
using LoanTrail.Domain;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LoanTrail.Api.Tests.Underwriting;

public sealed class UnderwriterDecisionTests(LoanTrailApp app) : IClassFixture<LoanTrailApp>
{
    private const string ReferredNationalId = "10000000696";

    private readonly HttpClient client = app.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_underwriter_cannot_decide_on_a_version_they_have_not_seen()
    {
        var id = await ReferredApplicationAsync();
        var seen = await ETagOfAsync(id);

        await client.PostJsonAsync($"/api/applications/{id}/documents", new { type = "IncomeProof", fileName = "yeni-bordro.pdf" });
        var response = await DecideAsync(id, "approve", new { }, ifMatch: seen);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal("STALE_VERSION", await response.ProblemCodeAsync());
        Assert.Equal("InReview", (await client.GetApplicationAsync(id)).Status);
    }

    [Fact]
    public async Task An_underwriter_approves_a_lower_amount_on_the_version_they_saw()
    {
        var id = await ReferredApplicationAsync();
        var seen = await ETagOfAsync(id);

        var response = await DecideAsync(id, "approve", new { approvedAmount = 150_000m }, ifMatch: seen);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("\"6\"", seen);
        Assert.Equal("\"7\"", response.Headers.ETag?.Tag);
        var application = await response.ReadAsync<ApplicationBody>();
        Assert.Equal("Approved", application.Status);
        Assert.Equal(new DecisionBody("underwriter:u-17", 150_000m, 0.0349m, 9_331.12m, null), application.Decision);

        var events = await app.Services.GetRequiredService<EventStore>().ReadStreamAsync(id, Ct);
        Assert.Equal("underwriter:u-17", events[^1].Metadata.Actor);
    }

    [Fact]
    public async Task An_underwriter_rejects_with_a_reason_and_the_list_follows()
    {
        var id = await ReferredApplicationAsync();

        var response = await DecideAsync(id, "reject", new { reason = "Gelir belgesi tutarsız" }, ifMatch: await ETagOfAsync(id));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var application = await response.ReadAsync<ApplicationBody>();
        Assert.Equal(new DecisionBody("underwriter:u-17", null, null, null, "Gelir belgesi tutarsız"), application.Decision);
        var rejected = await Eventually.GetAsync(
            () => client.GetFromJsonAsync<List<SummaryRow>>("/api/applications?status=Rejected&limit=200", ApiClient.Json, Ct),
            rows => rows!.Any(row => row.Id == id));
        Assert.Contains(rejected!, row => row.Id == id);
    }

    [Fact]
    public async Task A_decision_without_if_match_is_refused_with_428()
    {
        var id = await ReferredApplicationAsync();

        var response = await DecideAsync(id, "approve", new { }, ifMatch: null);

        Assert.Equal((HttpStatusCode)428, response.StatusCode);
        Assert.Equal("IF_MATCH_REQUIRED", await response.ProblemCodeAsync());
    }

    [Theory]
    [InlineData("*")]
    [InlineData("W/\"6\"")]
    [InlineData("6")]
    [InlineData("\"6\", \"7\"")]
    public async Task If_match_must_be_exactly_one_version_from_an_etag(string ifMatch)
    {
        var id = await ReferredApplicationAsync();

        var response = await DecideAsync(id, "approve", new { }, ifMatch);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INVALID_IF_MATCH", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task A_decision_needs_an_underwriter_id()
    {
        var id = await ReferredApplicationAsync();

        var response = await DecideAsync(id, "approve", new { }, ifMatch: await ETagOfAsync(id), underwriterId: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("UNDERWRITER_REQUIRED", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Of_two_underwriters_who_saw_the_same_version_only_the_first_decides()
    {
        var id = await ReferredApplicationAsync();
        var seen = await ETagOfAsync(id);

        var first = await DecideAsync(id, "approve", new { }, ifMatch: seen, underwriterId: "u-17");
        var second = await DecideAsync(id, "reject", new { reason = "Riskli" }, ifMatch: seen, underwriterId: "u-42");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, second.StatusCode);
        Assert.Equal("underwriter:u-17", (await client.GetApplicationAsync(id)).Decision?.DecidedBy);
    }

    [Fact]
    public async Task A_change_committed_while_the_decision_is_being_written_also_gives_412()
    {
        var id = await ReferredApplicationAsync();
        var seen = await ETagOfAsync(id);
        var store = app.Services.GetRequiredService<EventStore>();

        await using var connection = await app.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync(Ct);
        await using var applicantTransaction = await connection.BeginTransactionAsync(Ct);
        await store.AppendAsync(
            applicantTransaction, id, 6, [new DocumentAttached(DocumentType.IncomeProof, "yeni-bordro.pdf")],
            new EventMetadata("applicant", "race"), Ct);

        var decision = Task.Run(() => DecideAsync(id, "approve", new { }, ifMatch: seen), Ct);
        await Task.WhenAny(decision, Task.Delay(TimeSpan.FromSeconds(1), Ct));
        await applicantTransaction.CommitAsync(Ct);

        var response = await decision;
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal("STALE_VERSION", await response.ProblemCodeAsync());
        Assert.Equal("InReview", (await client.GetApplicationAsync(id)).Status);
    }

    private async Task<Guid> ReferredApplicationAsync()
    {
        app.Bureau.SetScore(ReferredNationalId, 1300);
        var id = await client.StartAndSubmitAsync(ApiClient.Applicant(ReferredNationalId));
        await client.WaitForStatusAsync(id, "InReview");
        return id;
    }

    private async Task<string> ETagOfAsync(Guid id)
    {
        var response = await client.GetAsync($"/api/applications/{id}", Ct);
        return response.Headers.ETag?.Tag ?? throw new InvalidOperationException("No ETag.");
    }

    private Task<HttpResponseMessage> DecideAsync(
        Guid id, string action, object body, string? ifMatch, string? underwriterId = "u-17")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/applications/{id}/{action}")
        {
            Content = JsonContent.Create(body, options: ApiClient.Json),
        };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (underwriterId is not null)
        {
            request.Headers.Add("X-Underwriter-Id", underwriterId);
        }

        return client.SendAsync(request, Ct);
    }

    private sealed record SummaryRow(Guid Id, string Status);
}
