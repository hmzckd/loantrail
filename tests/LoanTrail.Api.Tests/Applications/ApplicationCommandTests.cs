using System.Net;
using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Tests.Infrastructure;
using LoanTrail.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace LoanTrail.Api.Tests.Applications;

public sealed class ApplicationCommandTests(LoanTrailApp app) : IClassFixture<LoanTrailApp>
{
    private readonly HttpClient client = app.CreateClient();

    [Fact]
    public async Task Starting_an_application_returns_201_with_location_etag_and_a_draft()
    {
        var response = await client.PostJsonAsync("/api/applications", ApiClient.Ayse);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.ReadAsync<ApplicationBody>();
        Assert.Equal($"/api/applications/{body.Id}", response.Headers.Location?.ToString());
        Assert.Equal("\"1\"", response.Headers.ETag?.Tag);
        Assert.Equal("Draft", body.Status);
        Assert.Equal(200_000m, body.Amount);
        Assert.Equal(("Ayşe", "Yılmaz"), (body.Applicant?.FirstName, body.Applicant?.LastName));
        Assert.Equal(1, body.Version);
    }

    [Fact]
    public async Task Attaching_both_documents_and_submitting_moves_the_application_to_submitted()
    {
        var id = await client.StartAsync();

        await client.PostJsonAsync($"/api/applications/{id}/documents", new { type = "Identity", fileName = "kimlik.pdf" });
        await client.PostJsonAsync($"/api/applications/{id}/documents", new { type = "IncomeProof", fileName = "maas.pdf" });
        var submitted = await client.PostJsonAsync($"/api/applications/{id}/submit");

        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        Assert.Equal("\"4\"", submitted.Headers.ETag?.Tag);
        var body = await submitted.ReadAsync<ApplicationBody>();
        Assert.Equal("Submitted", body.Status);
        Assert.Equal(["Identity", "IncomeProof"], body.Documents.Select(d => d.Type));
    }

    [Fact]
    public async Task Get_computes_the_application_from_its_events()
    {
        var id = await client.StartAsync();
        await client.PostJsonAsync($"/api/applications/{id}/documents", new { type = "Identity", fileName = "kimlik.pdf" });
        await client.PostJsonAsync($"/api/applications/{id}/documents", new { type = "IncomeProof", fileName = "maas.pdf" });

        var response = await client.GetAsync($"/api/applications/{id}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("\"3\"", response.Headers.ETag?.Tag);
        var body = await response.ReadAsync<ApplicationBody>();
        Assert.Equal("Draft", body.Status);
        Assert.Equal(["Identity", "IncomeProof"], body.Documents.Select(d => d.Type));
        Assert.Equal(3, body.Version);
    }

    [Fact]
    public async Task Submitting_without_documents_is_a_409_that_names_the_rule()
    {
        var id = await client.StartAsync();

        var response = await client.PostJsonAsync($"/api/applications/{id}/submit");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("MISSING_DOCUMENTS", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Withdrawing_twice_is_a_409_invalid_state()
    {
        var id = await client.StartAsync();
        var first = await client.PostJsonAsync($"/api/applications/{id}/withdraw", new { reason = "Vazgeçtim" });

        var second = await client.PostJsonAsync($"/api/applications/{id}/withdraw");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("Withdrawn", (await first.ReadAsync<ApplicationBody>()).Status);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("INVALID_STATE", await second.ProblemCodeAsync());
    }

    [Fact]
    public async Task An_invalid_national_id_is_a_400()
    {
        var response = await client.PostJsonAsync("/api/applications", new
        {
            firstName = "Ayşe",
            lastName = "Yılmaz",
            nationalId = "12345678901",
            email = "ayse@example.com",
            monthlyIncome = 60_000m,
            amount = 200_000m,
            termMonths = 24,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INVALID_NATIONAL_ID", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task A_missing_body_field_is_a_400_not_a_500()
    {
        var response = await client.PostJsonAsync("/api/applications", new { amount = 200_000m, termMonths = 24 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INVALID_NAME", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task An_unknown_document_type_is_a_400()
    {
        var id = await client.StartAsync();

        var response = await client.PostJsonAsync($"/api/applications/{id}/documents", new { type = "Passport", fileName = "p.pdf" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_application_is_a_404_for_reads_and_commands()
    {
        var unknown = Guid.CreateVersion7();

        var get = await client.GetAsync($"/api/applications/{unknown}", TestContext.Current.CancellationToken);
        var submit = await client.PostJsonAsync($"/api/applications/{unknown}/submit");

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, submit.StatusCode);
        Assert.Equal("NOT_FOUND", await submit.ProblemCodeAsync());
    }

    [Fact]
    public async Task Events_remember_the_actor_and_the_correlation_id_of_the_request()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/applications")
        {
            Content = System.Net.Http.Json.JsonContent.Create(ApiClient.Ayse),
        };
        request.Headers.Add("X-Correlation-Id", "req-42");

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var id = (await response.ReadAsync<ApplicationBody>()).Id;

        Assert.Equal("req-42", response.Headers.GetValues("X-Correlation-Id").Single());
        var store = app.Services.GetRequiredService<EventStore>();
        var stored = Assert.Single(await store.ReadStreamAsync(id, TestContext.Current.CancellationToken));
        Assert.Equal(new EventMetadata("applicant", "req-42"), stored.Metadata);
        Assert.IsType<ApplicationStarted>(stored.Data);
        Assert.Equal(app.Time.GetUtcNow(), stored.RecordedAt);
    }
}
