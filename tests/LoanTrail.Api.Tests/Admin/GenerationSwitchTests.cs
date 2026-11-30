using System.Net;
using System.Net.Http.Json;
using Dapper;
using LoanTrail.Api.Subscriptions;
using LoanTrail.Api.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LoanTrail.Api.Tests.Admin;

public sealed class GenerationSwitchTests(LoanTrailAppWithoutSubscriptions app)
    : IClassFixture<LoanTrailAppWithoutSubscriptions>
{
    private readonly HttpClient client = app.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private GenerationalProjection Projection =>
        app.Services.GetServices<GenerationalProjection>().Single(p => p.Name == "application-summaries");

    private ProjectionGenerations Generations => app.Services.GetRequiredService<ProjectionGenerations>();

    [Fact]
    public async Task A_new_generation_is_switched_on_only_after_it_has_caught_up_with_the_active_one()
    {
        await client.StartAsync();
        await client.StartAsync();
        await CatchUpAsync(1);

        var rebuild = await client.PostAsync("/api/admin/projections/application-summaries/rebuild", null, Ct);
        var again = await client.PostAsync("/api/admin/projections/application-summaries/rebuild", null, Ct);

        Assert.Equal(HttpStatusCode.Accepted, rebuild.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("REBUILD_IN_PROGRESS", await again.ProblemCodeAsync());
        var statuses = await StatusesAsync();
        Assert.Equal(0, statuses.Single(s => s.Subscription == "application-summaries/1").EventsBehind);
        Assert.Equal(2, statuses.Single(s => s.Subscription == "application-summaries/2").EventsBehind);

        await CatchUpAsync(2);
        await client.StartAsync();
        await CatchUpAsync(1);

        Assert.False(await Generations.TryActivateAsync(Projection, 2, Ct));
        Assert.Equal(1, await ViewSourceGenerationAsync());

        await CatchUpAsync(2);

        Assert.True(await Generations.TryActivateAsync(Projection, 2, Ct));
        Assert.Equal(2, await ViewSourceGenerationAsync());
        Assert.Equal(3, await CountAsync("SELECT count(*) FROM read.application_summaries"));
        Assert.Equal(
            [new Generation(2, Generation.Active)],
            await Generations.LiveAsync(Projection.Name, Ct));
    }

    private async Task CatchUpAsync(int generation)
    {
        var runner = app.Services.GetRequiredService<SubscriptionRunner>();
        var subscription = Projection.ForGeneration(generation);
        var statuses = await Eventually.GetAsync(
            async () =>
            {
                await runner.ProcessNextBatchAsync(subscription, Ct);
                return await StatusesAsync();
            },
            s => s.Single(x => x.Subscription == subscription.Name).EventsBehind == 0);
        Assert.Equal(0, statuses.Single(x => x.Subscription == subscription.Name).EventsBehind);
    }

    private async Task<List<StatusBody>> StatusesAsync() =>
        await client.GetFromJsonAsync<List<StatusBody>>("/api/admin/projections", ApiClient.Json, Ct) ?? [];

    private async Task<int> ViewSourceGenerationAsync()
    {
        var definition = await ScalarAsync<string>("SELECT pg_get_viewdef('read.application_summaries'::regclass)");
        return definition.Contains("application_summaries_2") ? 2 : definition.Contains("application_summaries_1") ? 1 : 0;
    }

    private Task<long> CountAsync(string sql) => ScalarAsync<long>(sql);

    private async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = await app.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync(Ct);
        return await connection.ExecuteScalarAsync<T>(sql) ?? throw new InvalidOperationException("No value.");
    }
}
