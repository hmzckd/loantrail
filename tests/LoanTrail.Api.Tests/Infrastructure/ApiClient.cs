using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace LoanTrail.Api.Tests.Infrastructure;

public static class ApiClient
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static readonly object Ayse = new
    {
        firstName = "Ayşe",
        lastName = "Yılmaz",
        nationalId = "10000000146",
        email = "ayse@example.com",
        monthlyIncome = 60_000m,
        amount = 200_000m,
        termMonths = 24,
    };

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<T>(Json, TestContext.Current.CancellationToken);
        return body ?? throw new InvalidOperationException("Empty response body.");
    }

    public static async Task<string?> ProblemCodeAsync(this HttpResponseMessage response)
    {
        var problem = await response.ReadAsync<ProblemDetails>();
        return problem.Extensions.TryGetValue("code", out var code) ? code?.ToString() : null;
    }

    public static Task<HttpResponseMessage> PostJsonAsync(this HttpClient client, string url, object? body = null) =>
        client.PostAsJsonAsync(url, body ?? new { }, Json, TestContext.Current.CancellationToken);

    public static async Task<Guid> StartAsync(this HttpClient client, object? applicant = null)
    {
        var response = await client.PostJsonAsync("/api/applications", applicant ?? Ayse);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.ReadAsync<ApplicationBody>()).Id;
    }

    public static object Applicant(string nationalId, decimal monthlyIncome = 60_000m) => new
    {
        firstName = "Ayşe",
        lastName = "Yılmaz",
        nationalId,
        email = "ayse@example.com",
        monthlyIncome,
        amount = 200_000m,
        termMonths = 24,
    };

    public static async Task<ApplicationBody> GetApplicationAsync(this HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"/api/applications/{id}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadAsync<ApplicationBody>();
    }

    public static Task<ApplicationBody> WaitForStatusAsync(this HttpClient client, Guid id, string status) =>
        Eventually.GetAsync(() => client.GetApplicationAsync(id), application => application.Status == status);

    public static async Task<Guid> StartAndSubmitAsync(this HttpClient client, object? applicant = null)
    {
        var id = await client.StartAsync(applicant);
        await client.PostJsonAsync($"/api/applications/{id}/documents", new { type = "Identity", fileName = "kimlik.pdf" });
        await client.PostJsonAsync($"/api/applications/{id}/documents", new { type = "IncomeProof", fileName = "maas.pdf" });
        var submitted = await client.PostJsonAsync($"/api/applications/{id}/submit");
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        return id;
    }
}

public sealed record ApplicantBody(
    string FirstName, string LastName, string NationalId, string Email, decimal MonthlyIncome);

public sealed record DocumentBody(string Type, string FileName);

public sealed record DecisionBody(
    string DecidedBy,
    decimal? ApprovedAmount,
    decimal? MonthlyRate,
    decimal? MonthlyInstallment,
    string? RejectionReason);

public sealed record ApplicationBody(
    Guid Id,
    string Status,
    ApplicantBody? Applicant,
    decimal Amount,
    int TermMonths,
    IReadOnlyList<DocumentBody> Documents,
    int? CreditScore,
    string? ReferralReason,
    DecisionBody? Decision,
    int Version);
