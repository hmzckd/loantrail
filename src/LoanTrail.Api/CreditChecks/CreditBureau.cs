namespace LoanTrail.Api.CreditChecks;

public interface ICreditBureau
{
    Task<int> GetScoreAsync(string nationalId, CancellationToken ct);
}

public sealed class HttpCreditBureau(IHttpClientFactory httpClients) : ICreditBureau
{
    public const string ClientName = "credit-bureau";

    public async Task<int> GetScoreAsync(string nationalId, CancellationToken ct)
    {
        var http = httpClients.CreateClient(ClientName);
        var report = await http.GetFromJsonAsync<CreditReport>($"scores/{nationalId}", ct);
        return report?.Score ?? throw new InvalidOperationException("The credit bureau sent an empty report.");
    }

    private sealed record CreditReport(string NationalId, int Score);
}
