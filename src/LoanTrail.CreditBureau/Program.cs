namespace LoanTrail.CreditBureau;

public sealed class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        var app = builder.Build();

        app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

        app.MapGet("/scores/{nationalId}", (string nationalId) =>
            nationalId.Length == 11 && nationalId.All(char.IsAsciiDigit)
                ? Results.Ok(new CreditReport(nationalId, Scores.For(nationalId)))
                : Results.NotFound());

        app.Run();
    }
}

public sealed record CreditReport(string NationalId, int Score);
