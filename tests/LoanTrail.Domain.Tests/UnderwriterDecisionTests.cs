using LoanTrail.Domain;

namespace LoanTrail.Domain.Tests;

public sealed class UnderwriterDecisionTests
{
    private static readonly Guid ApplicationId = Guid.Parse("0193a000-0000-7000-8000-000000000002");
    private static readonly Applicant Ayse = new("Ayşe", "Yılmaz", "10000000146", "ayse@example.com", 60_000m);

    private static readonly LoanEvent[] InReview =
    [
        new ApplicationStarted(ApplicationId, Ayse, 200_000m, 24),
        new DocumentAttached(DocumentType.Identity, "kimlik.pdf"),
        new DocumentAttached(DocumentType.IncomeProof, "maas.pdf"),
        new ApplicationSubmitted(),
        new CreditScoreRecorded(1300),
        new ApplicationReferred("MEDIUM_CREDIT_SCORE"),
    ];

    private static IReadOnlyList<LoanEvent> Decide(LoanCommand command, params LoanEvent[] given) =>
        LoanApplication.Decide(command, LoanApplication.Fold(given));

    [Fact]
    public void Approving_without_an_amount_approves_the_amount_asked_for()
    {
        var events = Decide(new ApproveApplication("u-17", null), InReview);

        Assert.Equal([new ApplicationApproved(200_000m, 0.0349m, 12_441.49m, "underwriter:u-17")], events);
    }

    [Fact]
    public void An_underwriter_may_lower_the_amount_and_the_installment_follows()
    {
        var events = Decide(new ApproveApplication("u-17", 150_000m), InReview);

        Assert.Equal([new ApplicationApproved(150_000m, 0.0349m, 9_331.12m, "underwriter:u-17")], events);
    }

    [Fact]
    public void An_underwriter_cannot_approve_more_than_was_asked_for()
    {
        var error = Assert.Throws<RuleViolationException>(() =>
            Decide(new ApproveApplication("u-17", 200_000.01m), InReview));

        Assert.Equal("AMOUNT_ABOVE_REQUEST", error.Code);
    }

    [Theory]
    [InlineData(9_999.99)]
    [InlineData(50_000.005)]
    public void An_approved_amount_below_the_minimum_or_with_fractions_of_kurus_is_invalid(decimal amount)
    {
        var error = Assert.Throws<InvalidInputException>(() =>
            Decide(new ApproveApplication("u-17", amount), InReview));

        Assert.Equal("AMOUNT_OUT_OF_RANGE", error.Code);
    }

    [Fact]
    public void An_installment_above_half_of_the_income_is_refused_even_for_an_old_referral()
    {
        var lowIncome = Ayse with { MonthlyIncome = 20_000m };
        LoanEvent[] referredUnderOlderRules = [new ApplicationStarted(ApplicationId, lowIncome, 200_000m, 24), .. InReview[1..]];

        var error = Assert.Throws<RuleViolationException>(() =>
            Decide(new ApproveApplication("u-17", null), referredUnderOlderRules));
        var lowered = Decide(new ApproveApplication("u-17", 100_000m), referredUnderOlderRules);

        Assert.Equal("INSTALLMENT_TOO_HIGH", error.Code);
        Assert.Equal([new ApplicationApproved(100_000m, 0.0349m, 6_220.74m, "underwriter:u-17")], lowered);
    }

    [Fact]
    public void An_underwriter_rejects_with_a_reason()
    {
        var events = Decide(new RejectApplication("u-17", "Gelir belgesi tutarsız"), InReview);

        Assert.Equal([new ApplicationRejected("Gelir belgesi tutarsız", "underwriter:u-17")], events);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_rejection_without_a_reason_is_invalid(string reason)
    {
        var error = Assert.Throws<InvalidInputException>(() => Decide(new RejectApplication("u-17", reason), InReview));

        Assert.Equal("INVALID_REASON", error.Code);
    }

    [Theory]
    [InlineData("", "UNDERWRITER_REQUIRED")]
    [InlineData("u 17", "INVALID_UNDERWRITER")]
    [InlineData("u-17;drop", "INVALID_UNDERWRITER")]
    public void Only_a_well_formed_underwriter_id_can_decide(string underwriterId, string code)
    {
        var error = Assert.Throws<InvalidInputException>(() =>
            Decide(new ApproveApplication(underwriterId, null), InReview));

        Assert.Equal(code, error.Code);
    }

    [Fact]
    public void Only_applications_in_review_can_be_decided_by_an_underwriter()
    {
        LoanEvent[] submitted = [.. InReview[..4]];
        LoanEvent[] alreadyApproved = [.. InReview, new ApplicationApproved(200_000m, 0.0349m, 12_441.49m, "underwriter:u-17")];

        Assert.Equal("INVALID_STATE", Assert.Throws<RuleViolationException>(() =>
            Decide(new ApproveApplication("u-17", null), submitted)).Code);
        Assert.Equal("INVALID_STATE", Assert.Throws<RuleViolationException>(() =>
            Decide(new RejectApplication("u-17", "Geç kaldı"), alreadyApproved)).Code);
    }

    [Fact]
    public void Folding_an_underwriter_approval_records_who_decided()
    {
        var state = LoanApplication.Fold(
            [.. InReview, new ApplicationApproved(150_000m, 0.0349m, 9_331.12m, "underwriter:u-17")]);

        Assert.Equal(ApplicationStatus.Approved, state.Status);
        Assert.Equal(new LoanDecision("underwriter:u-17", 150_000m, 0.0349m, 9_331.12m, null), state.Decision);
    }
}
