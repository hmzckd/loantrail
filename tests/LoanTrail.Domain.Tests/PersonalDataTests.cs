using LoanTrail.Domain;

namespace LoanTrail.Domain.Tests;

public sealed class PersonalDataTests
{
    private static readonly Guid ApplicationId = Guid.Parse("0193a000-0000-7000-8000-000000000003");
    private static readonly Applicant Ayse = new("Ayşe", "Yılmaz", "10000000146", "ayse@example.com", 60_000m);

    private static readonly LoanEvent[] Approved =
    [
        new ApplicationStarted(ApplicationId, Ayse, 200_000m, 24),
        new DocumentAttached(DocumentType.Identity, "kimlik.pdf"),
        new DocumentAttached(DocumentType.IncomeProof, "maas.pdf"),
        new ApplicationSubmitted(),
        new CreditScoreRecorded(1774),
        new ApplicationApproved(200_000m, 0.0349m, 12_441.49m, "system"),
    ];

    private static IReadOnlyList<LoanEvent> Decide(LoanCommand command, params LoanEvent[] given) =>
        LoanApplication.Decide(command, LoanApplication.Fold(given));

    [Fact]
    public void The_personal_data_of_a_decided_application_can_be_erased()
    {
        Assert.Equal([new PersonalDataErased()], Decide(new ErasePersonalData(), Approved));
    }

    [Fact]
    public void An_open_application_keeps_its_personal_data_until_it_is_finished()
    {
        var error = Assert.Throws<RuleViolationException>(() => Decide(new ErasePersonalData(), [.. Approved[..4]]));

        Assert.Equal("APPLICATION_OPEN", error.Code);
    }

    [Fact]
    public void Erasing_twice_records_nothing_the_second_time()
    {
        Assert.Empty(Decide(new ErasePersonalData(), [.. Approved, new PersonalDataErased()]));
    }

    [Fact]
    public void After_erasure_the_application_has_no_applicant_but_keeps_its_decision()
    {
        var state = LoanApplication.Fold([.. Approved, new PersonalDataErased()]);

        Assert.Null(state.Applicant);
        Assert.Equal(ApplicationStatus.Approved, state.Status);
        Assert.Equal(200_000m, state.Decision?.ApprovedAmount);
    }
}
