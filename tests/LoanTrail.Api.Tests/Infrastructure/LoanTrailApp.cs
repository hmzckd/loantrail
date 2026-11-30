using LoanTrail.Api.CreditChecks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace LoanTrail.Api.Tests.Infrastructure;

public sealed class LoanTrailApp(PostgresFixture postgres) : WebApplicationFactory<Program>, IAsyncLifetime
{
    private string connectionString = "";

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

    public FakeCreditBureau Bureau { get; } = new();

    public async ValueTask InitializeAsync() => connectionString = await postgres.CreateMigratedDatabaseAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:LoanTrail", connectionString);
        builder.ConfigureServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Time));
            services.Replace(ServiceDescriptor.Singleton<ICreditBureau>(Bureau));
        });
    }
}
