using System.Net;
using System.Net.Http.Json;
using Dapper;
using LoanTrail.Api.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LoanTrail.Api.Tests.Admin;

public sealed class ProjectionRebuildTests(LoanTrailApp app) : IClassFixture<LoanTrailApp>
{
    private readonly HttpClient client = app.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_rebuild_replays_every_event_into_a_new_generation_and_switches_the_list_to_it()
    {
        var draft = await client.StartAsync();
        var approved = await client.StartAndSubmitAsync();
        await client.WaitForStatusAsync(approved, "Approved");
        await Eventually.GetAsync(ListAsync, rows => rows.Any(r => r.Id == approved && r.Status == "Approved"));
        var before = ActiveGeneration(await StatusesAsync());

        await ExecuteAsync("UPDATE read.application_summaries SET amount = 1, status = 'Draft'");
        Assert.Contains(await ListAsync(), r => r.Id == approved && r.Amount == 1 && r.Status == "Draft");

        var response = await client.PostAsync("/api/admin/projections/application-summaries/rebuild", null, Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(
            new RebuildBody("application-summaries", before + 1, "building"),
            await response.ReadAsync<RebuildBody>());
        var statuses = await Eventually.GetAsync(StatusesAsync, s => ActiveGeneration(s) == before + 1);
        Assert.DoesNotContain(statuses, s => IsSummaries(s) && s.Generation == before);
        var list = await ListAsync();
        Assert.Contains(list, r => r.Id == approved && r.Amount == 200_000m && r.Status == "Approved");
        Assert.Contains(list, r => r.Id == draft && r.Amount == 200_000m && r.Status == "Draft");
        Assert.Null(await ScalarAsync($"SELECT to_regclass('read.application_summaries_{before}')::text"));
    }

    [Fact]
    public async Task Reactors_cannot_be_rebuilt_because_they_would_act_again()
    {
        var response = await client.PostAsync("/api/admin/projections/credit-check/rebuild", null, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("NOT_REBUILDABLE", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task An_unknown_projection_is_not_found()
    {
        var response = await client.PostAsync("/api/admin/projections/nothing-like-this/rebuild", null, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_admin_view_shows_every_subscription_and_how_far_behind_it_is()
    {
        var approved = await client.StartAndSubmitAsync();
        await client.WaitForStatusAsync(approved, "Approved");

        var statuses = await Eventually.GetAsync(StatusesAsync, s => s.All(x => x.EventsBehind == 0));

        Assert.All(statuses, s => Assert.Equal(0, s.EventsBehind));
        Assert.Equal(
            ["credit-check", "notifications"],
            statuses.Where(s => s.Kind == "reactor").Select(s => s.Subscription).Order());
        Assert.Equal(
            ["application-summaries", "decision-stats"],
            statuses.Where(s => s.Kind == "projection").Select(s => s.Subscription.Split('/')[0]).Order());
        Assert.All(statuses.Where(s => s.Kind == "projection"), s => Assert.Equal("active", s.GenerationStatus));
    }

    private static int ActiveGeneration(IEnumerable<StatusBody> statuses) =>
        statuses.Single(s => IsSummaries(s) && s.GenerationStatus == "active").Generation!.Value;

    private static bool IsSummaries(StatusBody status) => status.Subscription.StartsWith("application-summaries/");

    private async Task<List<StatusBody>> StatusesAsync() =>
        await client.GetFromJsonAsync<List<StatusBody>>("/api/admin/projections", ApiClient.Json, Ct) ?? [];

    private async Task<List<SummaryBody>> ListAsync() =>
        await client.GetFromJsonAsync<List<SummaryBody>>("/api/applications?limit=200", ApiClient.Json, Ct) ?? [];

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await app.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync(Ct);
        await connection.ExecuteAsync(sql);
    }

    private async Task<string?> ScalarAsync(string sql)
    {
        await using var connection = await app.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync(Ct);
        return await connection.ExecuteScalarAsync<string?>(sql);
    }

    private sealed record RebuildBody(string Projection, int Generation, string Status);

    private sealed record SummaryBody(Guid Id, decimal Amount, string Status);
}

public sealed record StatusBody(
    string Subscription,
    string Kind,
    int? Generation,
    string? GenerationStatus,
    long Position,
    long EventsBehind,
    DateTimeOffset? UpdatedAt);
