using System.Net;
using Dapper;
using LoanTrail.Api.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LoanTrail.Api.Tests.Privacy;

public sealed class LoanTrailAppWithPlainTextApplicants(PostgresFixture postgres) : LoanTrailApp(postgres)
{
    public static readonly (Guid Id, string NationalId) Draft = (Guid.CreateVersion7(), NationalIds.Unique());

    public static readonly (Guid Id, string NationalId) Withdrawn = (Guid.CreateVersion7(), NationalIds.Unique());

    protected override async Task SeedAsync(string databaseConnectionString)
    {
        await using var connection = new NpgsqlConnection(databaseConnectionString);
        await StartedInPlainTextAsync(connection, Draft.Id, Draft.NationalId);
        await StartedInPlainTextAsync(connection, Withdrawn.Id, Withdrawn.NationalId);
        await connection.ExecuteAsync(
            """
            INSERT INTO events.events (stream_id, version, event_id, event_type, schema_version, data, metadata, recorded_at)
            VALUES (@Id, 2, gen_random_uuid(), 'ApplicationWithdrawn', 1, '{"reason": null}',
                    '{"actor": "applicant", "correlationId": "plain-text", "causationId": null}', now())
            """,
            new { Withdrawn.Id });
    }

    private static Task StartedInPlainTextAsync(NpgsqlConnection connection, Guid id, string nationalId) =>
        connection.ExecuteAsync(
            """
            INSERT INTO events.events (stream_id, version, event_id, event_type, schema_version, data, metadata, recorded_at)
            VALUES (@Id, 1, gen_random_uuid(), 'ApplicationStarted', 1,
                    jsonb_build_object(
                        'applicationId', @Id,
                        'applicant', jsonb_build_object(
                            'fullName', 'Zeynep Nur Demir', 'nationalId', @NationalId,
                            'email', 'zeynep@example.com', 'monthlyIncome', 60000),
                        'amount', 200000,
                        'termMonths', 24),
                    '{"actor": "applicant", "correlationId": "plain-text", "causationId": null}',
                    now())
            """,
            new { Id = id, NationalId = nationalId });
}

public sealed class LegacyPersonalDataTests(LoanTrailAppWithPlainTextApplicants app)
    : IClassFixture<LoanTrailAppWithPlainTextApplicants>
{
    private readonly HttpClient client = app.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Plain_text_written_before_encryption_is_encrypted_when_the_app_starts()
    {
        var (id, nationalId) = LoanTrailAppWithPlainTextApplicants.Draft;

        var stored = await ScalarAsync<string>(
            "SELECT data::text FROM events.events WHERE stream_id = @id AND version = 1", new { id });
        var indexed = await ScalarAsync<int>(
            "SELECT count(*)::int FROM privacy.applicant_index WHERE stream_id = @id", new { id });

        Assert.Contains("\"protected\"", stored);
        Assert.DoesNotContain(nationalId, stored);
        Assert.DoesNotContain("Demir", stored);
        Assert.Equal(1, indexed);
        var applicant = (await client.GetApplicationAsync(id)).Applicant;
        Assert.Equal(("Zeynep Nur", "Demir", nationalId), (applicant?.FirstName, applicant?.LastName, applicant?.NationalId));
    }

    [Fact]
    public async Task Applications_started_before_encryption_can_be_erased_too()
    {
        var (id, nationalId) = LoanTrailAppWithPlainTextApplicants.Withdrawn;

        var response = await client.PostJsonAsync("/api/privacy/erasure-requests", new { nationalId });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var application = await client.GetApplicationAsync(id);
        Assert.Null(application.Applicant);
        Assert.Equal(("Withdrawn", 3), (application.Status, application.Version));
    }

    private async Task<T> ScalarAsync<T>(string sql, object parameters)
    {
        await using var connection = await app.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync(Ct);
        return (await connection.ExecuteScalarAsync<T>(new CommandDefinition(sql, parameters, cancellationToken: Ct)))!;
    }
}
