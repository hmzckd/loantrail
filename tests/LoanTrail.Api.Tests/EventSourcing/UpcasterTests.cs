using System.Text.Json.Nodes;
using LoanTrail.Api.Applications;
using LoanTrail.Api.EventSourcing;

namespace LoanTrail.Api.Tests.EventSourcing;

public sealed class UpcasterTests
{
    [Theory]
    [InlineData("Ayşe Nur Yılmaz", "Ayşe Nur", "Yılmaz")]
    [InlineData("Mehmet Kaya", "Mehmet", "Kaya")]
    [InlineData("  Ali   Veli  ", "Ali", "Veli")]
    [InlineData("Cher", "Cher", "")]
    public void A_full_name_is_split_at_its_last_space(string fullName, string firstName, string lastName)
    {
        Assert.Equal((firstName, lastName), LoanEventUpcasters.SplitAtLastSpace(fullName));
    }

    [Fact]
    public void Version_1_of_application_started_becomes_version_2()
    {
        var registry = LoanEventTypes.Register(new EventTypeRegistry());
        var version1 = JsonNode.Parse(
            """{"applicationId":"0193a000-0000-7000-8000-000000000001","applicant":{"fullName":"Ayşe Nur Yılmaz","nationalId":"10000000146","email":"a@example.com","monthlyIncome":60000},"amount":200000,"termMonths":24}""")!
            .AsObject();

        var version2 = registry.UpcastToCurrent("ApplicationStarted", 1, version1);

        var applicant = version2["applicant"]!.AsObject();
        Assert.Equal("Ayşe Nur", applicant["firstName"]!.GetValue<string>());
        Assert.Equal("Yılmaz", applicant["lastName"]!.GetValue<string>());
        Assert.False(applicant.ContainsKey("fullName"));
        Assert.Equal("10000000146", applicant["nationalId"]!.GetValue<string>());
    }

    [Fact]
    public void An_old_event_whose_applicant_was_erased_stays_without_an_applicant()
    {
        var registry = LoanEventTypes.Register(new EventTypeRegistry());
        var erased = JsonNode.Parse(
            """{"applicationId":"0193a000-0000-7000-8000-000000000001","applicant":null,"amount":200000,"termMonths":24}""")!
            .AsObject();

        var version2 = registry.UpcastToCurrent("ApplicationStarted", 1, erased);

        Assert.Null(version2["applicant"]);
    }

    [Fact]
    public void An_event_from_a_newer_version_of_the_application_is_refused_instead_of_misread()
    {
        var registry = LoanEventTypes.Register(new EventTypeRegistry());

        var error = Assert.Throws<InvalidOperationException>(() =>
            registry.UpcastToCurrent("ApplicationStarted", 3, new JsonObject()));

        Assert.Contains("newer version", error.Message);
    }

    [Fact]
    public void A_missing_upcaster_is_an_error_not_a_silent_null()
    {
        var registry = new EventTypeRegistry().Register<object>("SomethingHappened", schemaVersion: 2);

        Assert.Throws<InvalidOperationException>(() => registry.UpcastToCurrent("SomethingHappened", 1, new JsonObject()));
    }
}
