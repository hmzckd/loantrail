using System.Net;
using LoanTrail.Api.Tests.Infrastructure;

namespace LoanTrail.Api.Tests.ReadModels;

public sealed class ApplicationListTests(LoanTrailApp app) : IClassFixture<LoanTrailApp>
{
    private readonly HttpClient client = app.CreateClient();

    [Fact]
    public async Task A_started_application_shows_up_in_the_list_shortly_after()
    {
        var id = await client.StartAsync();

        var list = await Eventually.GetAsync(ListAsync, items => items.Any(i => i.Id == id));

        var item = Assert.Single(list, i => i.Id == id);
        Assert.Equal("Draft", item.Status);
        Assert.Equal("Ayşe Yılmaz", item.ApplicantName);
        Assert.Equal(200_000m, item.Amount);
        Assert.Equal(1, item.Version);
    }

    [Fact]
    public async Task The_list_follows_the_events_to_the_latest_status_and_version()
    {
        var id = await client.StartAsync();
        await client.PostJsonAsync($"/api/applications/{id}/documents", new { type = "Identity", fileName = "kimlik.pdf" });
        await client.PostJsonAsync($"/api/applications/{id}/withdraw");

        var list = await Eventually.GetAsync(ListAsync, items => items.Any(i => i.Id == id && i.Version == 3));

        var item = Assert.Single(list, i => i.Id == id);
        Assert.Equal("Withdrawn", item.Status);
        Assert.Equal(3, item.Version);
    }

    [Fact]
    public async Task The_list_can_be_filtered_by_status()
    {
        var withdrawn = await client.StartAsync();
        await client.PostJsonAsync($"/api/applications/{withdrawn}/withdraw");
        var draft = await client.StartAsync();

        var list = await Eventually.GetAsync(
            () => ListAsync("?status=Withdrawn"), items => items.Any(i => i.Id == withdrawn));

        Assert.Contains(list, i => i.Id == withdrawn);
        Assert.DoesNotContain(list, i => i.Id == draft);
        Assert.All(list, i => Assert.Equal("Withdrawn", i.Status));
    }

    [Theory]
    [InlineData("?limit=0")]
    [InlineData("?limit=201")]
    [InlineData("?status=Nonsense")]
    public async Task Bad_query_values_are_a_400(string query)
    {
        var response = await client.GetAsync($"/api/applications{query}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<List<SummaryBody>> ListAsync() => await ListAsync("");

    private async Task<List<SummaryBody>> ListAsync(string query)
    {
        var response = await client.GetAsync($"/api/applications{query}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadAsync<List<SummaryBody>>();
    }

    private sealed record SummaryBody(Guid Id, string? ApplicantName, decimal Amount, string Status, int Version);
}
