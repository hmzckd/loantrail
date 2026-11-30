using System.Collections.Concurrent;
using LoanTrail.Api.CreditChecks;

namespace LoanTrail.Api.Tests.Infrastructure;

public sealed class FakeCreditBureau : ICreditBureau
{
    private readonly ConcurrentDictionary<string, int> scores = new();

    public int DefaultScore { get; set; } = 1700;

    public bool IsDown { get; set; }

    public void SetScore(string nationalId, int score) => scores[nationalId] = score;

    public Task<int> GetScoreAsync(string nationalId, CancellationToken ct) =>
        IsDown
            ? throw new HttpRequestException("The credit bureau is down.")
            : Task.FromResult(scores.GetValueOrDefault(nationalId, DefaultScore));
}
