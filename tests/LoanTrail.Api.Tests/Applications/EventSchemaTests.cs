using System.Net.Http.Json;
using Dapper;
using LoanTrail.Api.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LoanTrail.Api.Tests.Applications;

public sealed class EventSchemaTests(LoanTrailApp app) : IClassFixture<LoanTrailApp>
{
    private readonly HttpClient client = app.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_application_started_before_the_name_was_split_is_read_with_first_and_last_name()
    {
        var id = await StartedByTheOldVersionAsync("Ayşe Nur Yılmaz");

        var application = await client.GetApplicationAsync(id);

        Assert.Equal(("Ayşe Nur", "Yılmaz"), (application.Applicant?.FirstName, application.Applicant?.LastName));
        var stored = await StoredAsync(id);
        Assert.Equal((1, "Ayşe Nur Yılmaz", null), (stored.SchemaVersion, stored.FullName, stored.FirstName));
    }

    [Fact]
    public async Task New_applications_are_stored_with_first_and_last_name_as_schema_version_2()
    {
        var id = await client.StartAsync();

        var stored = await StoredAsync(id);

        Assert.Equal((2, null, "Ayşe", "Yılmaz"), (stored.SchemaVersion, stored.FullName, stored.FirstName, stored.LastName));
    }

    [Fact]
    public async Task The_list_shows_old_and_new_applications_the_same_way()
    {
        var old = await StartedByTheOldVersionAsync("Mehmet Ali Kaya");
        var current = await client.StartAsync();

        var list = await Eventually.GetAsync(
            async () => await client.GetFromJsonAsync<List<Row>>("/api/applications?limit=200", ApiClient.Json, Ct) ?? [],
            rows => rows.Any(r => r.Id == old) && rows.Any(r => r.Id == current));

        Assert.Equal("Mehmet Ali Kaya", list.Single(r => r.Id == old).ApplicantName);
        Assert.Equal("Ayşe Yılmaz", list.Single(r => r.Id == current).ApplicantName);
    }

    private async Task<Guid> StartedByTheOldVersionAsync(string fullName)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await DataSource.OpenConnectionAsync(Ct);
        await connection.ExecuteAsync(
            """
            INSERT INTO events.events (stream_id, version, event_id, event_type, schema_version, data, metadata, recorded_at)
            VALUES (@Id, 1, @EventId, 'ApplicationStarted', 1,
                    jsonb_build_object(
                        'applicationId', @Id,
                        'applicant', jsonb_build_object(
                            'fullName', @FullName, 'nationalId', '10000000146',
                            'email', 'eski@example.com', 'monthlyIncome', 60000),
                        'amount', 200000,
                        'termMonths', 24),
                    '{"actor": "applicant", "correlationId": "old-version", "causationId": null}',
                    now())
            """,
            new { Id = id, EventId = Guid.CreateVersion7(), FullName = fullName });
        return id;
    }

    private async Task<StoredRow> StoredAsync(Guid id)
    {
        await using var connection = await DataSource.OpenConnectionAsync(Ct);
        return await connection.QuerySingleAsync<StoredRow>(
            """
            SELECT schema_version AS SchemaVersion,
                   data->'applicant'->>'fullName' AS FullName,
                   data->'applicant'->>'firstName' AS FirstName,
                   data->'applicant'->>'lastName' AS LastName
            FROM events.events
            WHERE stream_id = @id AND version = 1
            """,
            new { id });
    }

    private NpgsqlDataSource DataSource => app.Services.GetRequiredService<NpgsqlDataSource>();

    private sealed record StoredRow(int SchemaVersion, string? FullName, string? FirstName, string? LastName);

    private sealed record Row(Guid Id, string? ApplicantName);
}
