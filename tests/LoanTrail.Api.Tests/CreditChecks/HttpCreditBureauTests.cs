using LoanTrail.Api.CreditChecks;
using Microsoft.AspNetCore.Mvc.Testing;

namespace LoanTrail.Api.Tests.CreditChecks;

public sealed class HttpCreditBureauTests(WebApplicationFactory<CreditBureau.Program> bureau)
    : IClassFixture<WebApplicationFactory<CreditBureau.Program>>
{
    [Fact]
    public async Task The_fake_bureau_gives_the_same_score_for_the_same_national_id()
    {
        var client = new HttpCreditBureau(new OneClient(bureau.CreateClient()));

        var first = await client.GetScoreAsync("12345678950", TestContext.Current.CancellationToken);
        var second = await client.GetScoreAsync("12345678950", TestContext.Current.CancellationToken);

        Assert.Equal(1774, first);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task An_unknown_format_is_an_error_not_a_score()
    {
        var client = new HttpCreditBureau(new OneClient(bureau.CreateClient()));

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.GetScoreAsync("abc", TestContext.Current.CancellationToken));
    }

    private sealed class OneClient(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
}
