using System.Text.Json.Serialization;
using LoanTrail.Api.Admin;
using LoanTrail.Api.Applications;
using LoanTrail.Api.CreditChecks;
using LoanTrail.Api.Database;
using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Http;
using LoanTrail.Api.Notifications;
using LoanTrail.Api.Privacy;
using LoanTrail.Api.ReadModels;
using LoanTrail.Api.Reports;
using LoanTrail.Api.Subscriptions;
using Npgsql;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("LoanTrail")
    ?? throw new InvalidOperationException("Connection string 'LoanTrail' is missing.");

builder.Services.AddSingleton(NpgsqlDataSource.Create(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(LoanEventTypes.Register(new EventTypeRegistry()));
builder.Services.AddSingleton<EventSerializer>();
builder.Services.AddSingleton(NationalIdIndex.FromConfiguration(builder.Configuration));
builder.Services.AddSingleton<IEventDataProtector, ApplicantDataProtector>();
builder.Services.AddSingleton<EventStore>();
builder.Services.AddSingleton<LegacyPersonalDataEncryption>();
builder.Services.AddSingleton<PersonalDataEraser>();
builder.Services.AddSingleton<LoanApplicationHandler>();

builder.Services.AddSingleton<SubscriptionRunner>();
builder.Services.AddSingleton<ProjectionGenerations>();
builder.Services.AddSingleton<SubscriptionMonitor>();
builder.Services.AddSingleton<GenerationalProjection, ApplicationSummaryProjection>();
builder.Services.AddSingleton<DecisionStatsProjection>();
builder.Services.AddSingleton<GenerationalProjection>(services => services.GetRequiredService<DecisionStatsProjection>());
builder.Services.AddSingleton<ISubscription, CreditCheckReactor>();
builder.Services.AddSingleton<ISubscription, NotificationReactor>();
builder.Services.AddSingleton<ICreditBureau, HttpCreditBureau>();
builder.Services.AddHttpClient(HttpCreditBureau.ClientName, client =>
{
    client.BaseAddress = new Uri(builder.Configuration["CreditBureau:BaseUrl"]
        ?? throw new InvalidOperationException("CreditBureau:BaseUrl is missing."));
    client.Timeout = TimeSpan.FromSeconds(3);
});
if (builder.Configuration.GetValue("Subscriptions:Enabled", defaultValue: true))
{
    builder.Services.AddHostedService<SubscriptionHost>();
}

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.AddOpenApi();

var app = builder.Build();

DatabaseMigrator.Migrate(connectionString);
await app.Services.GetRequiredService<LegacyPersonalDataEncryption>().RunAsync(CancellationToken.None);

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapGet("/health", async (NpgsqlDataSource database, CancellationToken ct) =>
{
    try
    {
        await using var command = database.CreateCommand("SELECT 1");
        await command.ExecuteScalarAsync(ct);
        return Results.Ok(new { status = "ok" });
    }
    catch (NpgsqlException)
    {
        return Results.Json(new { status = "database unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapApplicationEndpoints();
app.MapApplicationListEndpoints();
app.MapDecisionReportEndpoints();
app.MapAdminEndpoints();
app.MapPrivacyEndpoints();

app.Run();
