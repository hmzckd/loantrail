using System.Net;
using System.Net.Http.Json;
using LoanTrail.Api.Tests.Infrastructure;

namespace LoanTrail.Api.Tests;

public sealed class HealthTests(LoanTrailApp app) : IClassFixture<LoanTrailApp>
{
    [Fact]
    public async Task Health_returns_ok_when_the_database_answers()
    {
        using var client = app.CreateClient();

        var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<HealthBody>(TestContext.Current.CancellationToken);
        Assert.Equal("ok", body?.Status);
    }

    private sealed record HealthBody(string Status);
}
