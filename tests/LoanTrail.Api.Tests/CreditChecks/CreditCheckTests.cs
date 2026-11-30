using Dapper;
using LoanTrail.Api.CreditChecks;
using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Tests.Infrastructure;
using LoanTrail.Domain;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LoanTrail.Api.Tests.CreditChecks;

public sealed class CreditCheckTests(LoanTrailApp app) : IClassFixture<LoanTrailApp>
{
    private readonly HttpClient client = app.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_submitted_application_with_a_high_score_is_approved_automatically()
    {
        app.Bureau.SetScore("12345678950", 1774);

        var id = await client.StartAndSubmitAsync(ApiClient.Applicant("12345678950"));
        var application = await client.WaitForStatusAsync(id, "Approved");

        Assert.Equal("Approved", application.Status);
        Assert.Equal(1774, application.CreditScore);
        Assert.Equal(new DecisionBody("system", 200_000m, 0.0349m, 12_441.49m, null), application.Decision);
        Assert.Equal(6, application.Version);
    }

    [Theory]
    [InlineData("10000000382", 723, "Rejected")]
    [InlineData("10000001068", 1130, "InReview")]
    public async Task Low_scores_are_rejected_and_medium_scores_go_to_an_underwriter(
        string nationalId, int score, string expectedStatus)
    {
        app.Bureau.SetScore(nationalId, score);

        var id = await client.StartAndSubmitAsync(ApiClient.Applicant(nationalId));
        var application = await client.WaitForStatusAsync(id, expectedStatus);

        Assert.Equal(expectedStatus, application.Status);
        Assert.Equal(score, application.CreditScore);
    }

    [Fact]
    public async Task The_reactor_writes_its_events_as_the_system_in_the_same_correlation_caused_by_the_submit()
    {
        var id = await client.StartAndSubmitAsync();
        await client.WaitForStatusAsync(id, "Approved");

        var events = await app.Services.GetRequiredService<EventStore>().ReadStreamAsync(id, Ct);

        var submitted = Assert.Single(events, e => e.Data is ApplicationSubmitted);
        var scored = Assert.Single(events, e => e.Data is CreditScoreRecorded);
        var approved = Assert.Single(events, e => e.Data is ApplicationApproved);
        Assert.Equal(new EventMetadata(CreditCheckReactor.Actor, submitted.Metadata.CorrelationId, submitted.EventId), scored.Metadata);
        Assert.Equal(scored.Metadata, approved.Metadata);
    }

    [Fact]
    public async Task While_the_bureau_is_down_applications_wait_and_are_decided_when_it_comes_back()
    {
        app.Bureau.IsDown = true;
        try
        {
            var id = await client.StartAndSubmitAsync();
            await Task.Delay(TimeSpan.FromSeconds(1), Ct);

            Assert.Equal("Submitted", (await client.GetApplicationAsync(id)).Status);

            app.Bureau.IsDown = false;
            var application = await client.WaitForStatusAsync(id, "Approved");
            Assert.Equal("Approved", application.Status);
        }
        finally
        {
            app.Bureau.IsDown = false;
        }
    }

    [Fact]
    public async Task An_application_withdrawn_before_the_check_is_skipped()
    {
        app.Bureau.IsDown = true;
        Guid id;
        try
        {
            id = await client.StartAndSubmitAsync();
            await client.PostJsonAsync($"/api/applications/{id}/withdraw");
        }
        finally
        {
            app.Bureau.IsDown = false;
        }

        var marker = await client.StartAndSubmitAsync();
        await client.WaitForStatusAsync(marker, "Approved");

        var application = await client.GetApplicationAsync(id);
        Assert.Equal("Withdrawn", application.Status);
        Assert.Null(application.CreditScore);
    }

    [Fact]
    public async Task One_notification_is_recorded_for_each_decision()
    {
        var id = await client.StartAndSubmitAsync();
        await client.WaitForStatusAsync(id, "Approved");

        var kinds = await Eventually.GetAsync(() => NotificationKindsAsync(id), list => list.Count > 0);

        Assert.Equal(["ApplicationApproved"], kinds);
    }

    [Fact]
    public async Task The_list_shows_the_score_and_the_approved_amount()
    {
        var id = await client.StartAndSubmitAsync();
        await client.WaitForStatusAsync(id, "Approved");

        var list = await Eventually.GetAsync(
            async () => await (await client.GetAsync("/api/applications?status=Approved", Ct)).ReadAsync<List<SummaryBody>>(),
            items => items.Any(i => i.Id == id));

        var item = Assert.Single(list, i => i.Id == id);
        Assert.Equal(1700, item.CreditScore);
        Assert.Equal(200_000m, item.ApprovedAmount);
    }

    private async Task<List<string>> NotificationKindsAsync(Guid id)
    {
        await using var connection = await app.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync(Ct);
        return (await connection.QueryAsync<string>(
            "SELECT kind FROM read.notifications WHERE application_id = @id", new { id })).ToList();
    }

    private sealed record SummaryBody(Guid Id, string Status, int? CreditScore, decimal? ApprovedAmount);
}
