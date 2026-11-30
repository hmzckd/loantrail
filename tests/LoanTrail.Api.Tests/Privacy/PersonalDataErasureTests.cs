using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using LoanTrail.Api.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LoanTrail.Api.Tests.Privacy;

public sealed class PersonalDataErasureTests(LoanTrailApp app) : IClassFixture<LoanTrailApp>
{
    private readonly HttpClient client = app.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_applicant_is_stored_encrypted_and_only_a_keyed_hash_of_the_national_id_is_kept()
    {
        var nationalId = NationalIds.Unique();
        var id = await client.StartAsync(ApiClient.Applicant(nationalId));

        var stored = await ScalarAsync<string>(
            "SELECT data::text FROM events.events WHERE stream_id = @id AND version = 1", new { id });
        var hash = await ScalarAsync<byte[]>(
            "SELECT national_id_hash FROM privacy.applicant_index WHERE stream_id = @id", new { id });

        Assert.Contains("\"protected\"", stored);
        Assert.DoesNotContain(nationalId, stored);
        Assert.DoesNotContain("Yılmaz", stored);
        Assert.DoesNotContain("ayse@example.com", stored);
        var nationalIdBytes = Encoding.ASCII.GetBytes(nationalId);
        Assert.Equal(HMACSHA256.HashData(Convert.FromBase64String(LoanTrailApp.IndexKey), nationalIdBytes), hash);
        Assert.NotEqual(SHA256.HashData(nationalIdBytes), hash);
        Assert.Equal(nationalId, (await client.GetApplicationAsync(id)).Applicant?.NationalId);
    }

    [Fact]
    public async Task Erasure_forgets_the_applicant_in_every_version_but_keeps_the_decision()
    {
        var nationalId = NationalIds.Unique();
        var approved = await client.StartAndSubmitAsync(ApiClient.Applicant(nationalId));
        await client.WaitForStatusAsync(approved, "Approved");
        var withdrawn = await WithdrawnApplicationAsync(nationalId);
        await Eventually.GetAsync(ListAsync, rows => rows.Any(r => r.Id == approved && r.ApplicantName == "Ayşe Yılmaz"));

        var response = await EraseAsync(nationalId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            new[] { approved, withdrawn }.Order(),
            (await response.ReadAsync<ErasureBody>()).ErasedApplications.Order());
        var now = await client.GetApplicationAsync(approved);
        Assert.Null(now.Applicant);
        Assert.Equal(("Approved", 200_000m), (now.Status, now.Decision?.ApprovedAmount));
        var atStart = await (await client.GetAsync($"/api/applications/{approved}?atVersion=1", Ct)).ReadAsync<ApplicationBody>();
        Assert.Null(atStart.Applicant);
        var history = await (await client.GetAsync($"/api/applications/{approved}/history", Ct)).ReadAsync<List<HistoryBody>>();
        Assert.Equal(JsonValueKind.Null, history[0].Data.GetProperty("applicant").ValueKind);
        Assert.Equal(("PersonalDataErased", "system:privacy"), (history[^1].Type, history[^1].Actor));
        var rows = await Eventually.GetAsync(
            ListAsync, list => list.Where(r => r.Id == approved || r.Id == withdrawn).All(r => r.ApplicantName is null));
        Assert.All(rows.Where(r => r.Id == approved || r.Id == withdrawn), r => Assert.Null(r.ApplicantName));
        Assert.Equal(0, await ScalarAsync<int>(
            "SELECT count(*)::int FROM privacy.data_keys WHERE stream_id = ANY(@ids)", new { ids = new[] { approved, withdrawn } }));
    }

    [Fact]
    public async Task One_open_application_stops_the_whole_erasure_so_nothing_is_half_erased()
    {
        var nationalId = NationalIds.Unique();
        var withdrawn = await WithdrawnApplicationAsync(nationalId);
        await client.StartAsync(ApiClient.Applicant(nationalId));

        var response = await EraseAsync(nationalId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("APPLICATION_OPEN", await response.ProblemCodeAsync());
        Assert.Equal(nationalId, (await client.GetApplicationAsync(withdrawn)).Applicant?.NationalId);
    }

    [Fact]
    public async Task Asking_twice_is_harmless_because_the_second_request_finds_nothing_left()
    {
        var nationalId = NationalIds.Unique();
        var id = await WithdrawnApplicationAsync(nationalId);

        var first = await EraseAsync(nationalId);
        var second = await EraseAsync(nationalId);

        Assert.Equal([id], (await first.ReadAsync<ErasureBody>()).ErasedApplications);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Empty((await second.ReadAsync<ErasureBody>()).ErasedApplications);
        Assert.Equal(3, (await client.GetApplicationAsync(id)).Version);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("10000000147")]
    public async Task An_invalid_national_id_is_refused(string nationalId)
    {
        var response = await EraseAsync(nationalId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INVALID_NATIONAL_ID", await response.ProblemCodeAsync());
    }

    private async Task<Guid> WithdrawnApplicationAsync(string nationalId)
    {
        var id = await client.StartAsync(ApiClient.Applicant(nationalId));
        var withdrawn = await client.PostJsonAsync($"/api/applications/{id}/withdraw", new { reason = "Vazgeçtim" });
        Assert.Equal(HttpStatusCode.OK, withdrawn.StatusCode);
        return id;
    }

    private Task<HttpResponseMessage> EraseAsync(string nationalId) =>
        client.PostJsonAsync("/api/privacy/erasure-requests", new { nationalId });

    private async Task<List<SummaryBody>> ListAsync() =>
        await client.GetFromJsonAsync<List<SummaryBody>>("/api/applications?limit=200", ApiClient.Json, Ct) ?? [];

    private async Task<T> ScalarAsync<T>(string sql, object parameters)
    {
        await using var connection = await app.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync(Ct);
        return (await connection.ExecuteScalarAsync<T>(new CommandDefinition(sql, parameters, cancellationToken: Ct)))!;
    }

    private sealed record ErasureBody(IReadOnlyList<Guid> ErasedApplications);

    private sealed record SummaryBody(Guid Id, string? ApplicantName, string Status);

    private sealed record HistoryBody(int Version, string Type, string Actor, JsonElement Data);
}
