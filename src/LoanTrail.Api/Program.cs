using LoanTrail.Api.Database;
using LoanTrail.Api.EventStore;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("LoanTrail")
    ?? throw new InvalidOperationException("Connection string 'LoanTrail' is missing.");

builder.Services.AddSingleton(NpgsqlDataSource.Create(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(new EventTypeRegistry());
builder.Services.AddSingleton<EventSerializer>();
builder.Services.AddSingleton<EventStore>();

var app = builder.Build();

DatabaseMigrator.Migrate(connectionString);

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

app.Run();
