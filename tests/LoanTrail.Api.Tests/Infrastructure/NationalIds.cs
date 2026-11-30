namespace LoanTrail.Api.Tests.Infrastructure;

public static class NationalIds
{
    private static int next = Random.Shared.Next(100_000_000, 800_000_000);

    public static string Unique()
    {
        var firstNine = Interlocked.Increment(ref next).ToString();
        var d = firstNine.Select(c => c - '0').ToArray();
        var tenth = (((d[0] + d[2] + d[4] + d[6] + d[8]) * 7 - (d[1] + d[3] + d[5] + d[7])) % 10 + 10) % 10;
        var eleventh = (d.Sum() + tenth) % 10;
        return $"{firstNine}{tenth}{eleventh}";
    }
}
