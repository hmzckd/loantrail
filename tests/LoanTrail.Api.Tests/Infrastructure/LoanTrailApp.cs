using LoanTrail.Api.CreditChecks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace LoanTrail.Api.Tests.Infrastructure;

public class LoanTrailApp(PostgresFixture postgres) : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string IndexKey = "vIqeT6BTUourgE9Vu/tkFtDaID4eW6QO8KUUTI2mrCI=";

    private string connectionString = "";

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

    public FakeCreditBureau Bureau { get; } = new();

    protected virtual bool RunSubscriptions => true;

    public async ValueTask InitializeAsync()
    {
        connectionString = await postgres.CreateMigratedDatabaseAsync();
        await SeedAsync(connectionString);
    }

    protected virtual Task SeedAsync(string databaseConnectionString) => Task.CompletedTask;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:LoanTrail", connectionString);
        builder.UseSetting("Subscriptions:Enabled", RunSubscriptions ? "true" : "false");
        builder.UseSetting("Privacy:IndexKey", IndexKey);
        builder.ConfigureServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Time));
            services.Replace(ServiceDescriptor.Singleton<ICreditBureau>(Bureau));
        });
    }
}

public sealed class LoanTrailAppWithoutSubscriptions(PostgresFixture postgres) : LoanTrailApp(postgres)
{
    protected override bool RunSubscriptions => false;
}
