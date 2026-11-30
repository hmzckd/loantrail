using LoanTrail.Domain;

namespace LoanTrail.Domain.Tests;

public sealed class LoanApplicationTests
{
    private static readonly Guid ApplicationId = Guid.Parse("0193a000-0000-7000-8000-000000000001");
    private static readonly Applicant Ayse = new("Ayşe", "Yılmaz", "10000000146", "ayse@example.com", 60_000m);

    private static readonly ApplicationStarted Started = new(ApplicationId, Ayse, 200_000m, 24);
    private static readonly DocumentAttached IdentityAttached = new(DocumentType.Identity, "kimlik.pdf");
    private static readonly DocumentAttached IncomeProofAttached = new(DocumentType.IncomeProof, "maas.pdf");

    private static IReadOnlyList<LoanEvent> Decide(LoanCommand command, params LoanEvent[] given) =>
        LoanApplication.Decide(command, LoanApplication.Fold(given));

    [Fact]
    public void Starting_a_new_application_records_who_applies_for_how_much()
    {
        var events = Decide(new StartApplication(ApplicationId, Ayse, 200_000m, 24));

        Assert.Equal([Started], events);
    }

    [Fact]
    public void An_application_cannot_be_started_twice()
    {
        var error = Assert.Throws<RuleViolationException>(() =>
            Decide(new StartApplication(ApplicationId, Ayse, 200_000m, 24), Started));

        Assert.Equal("ALREADY_STARTED", error.Code);
    }

    [Theory]
    [InlineData(9_999.99, 24, "AMOUNT_OUT_OF_RANGE")]
    [InlineData(2_000_000.01, 24, "AMOUNT_OUT_OF_RANGE")]
    [InlineData(50_000.005, 24, "AMOUNT_OUT_OF_RANGE")]
    [InlineData(50_000, 2, "TERM_OUT_OF_RANGE")]
    [InlineData(50_000, 37, "TERM_OUT_OF_RANGE")]
    public void Amounts_and_terms_outside_the_limits_are_invalid(decimal amount, int termMonths, string code)
    {
        var error = Assert.Throws<InvalidInputException>(() =>
            Decide(new StartApplication(ApplicationId, Ayse, amount, termMonths)));

        Assert.Equal(code, error.Code);
    }

    [Theory]
    [InlineData(10_000, 3)]
    [InlineData(2_000_000, 36)]
    public void The_limits_themselves_are_allowed(decimal amount, int termMonths)
    {
        var events = Decide(new StartApplication(ApplicationId, Ayse, amount, termMonths));

        Assert.Single(events);
    }

    [Fact]
    public void An_invalid_national_id_is_refused()
    {
        var error = Assert.Throws<InvalidInputException>(() =>
            Decide(new StartApplication(ApplicationId, Ayse with { NationalId = "10000000145" }, 200_000m, 24)));

        Assert.Equal("INVALID_NATIONAL_ID", error.Code);
    }

    [Theory]
    [InlineData("", "Yılmaz", "ayse@example.com", 60_000, "INVALID_NAME")]
    [InlineData("Ayşe", " ", "ayse@example.com", 60_000, "INVALID_NAME")]
    [InlineData("Ayşe", "Yılmaz", "ayse.example.com", 60_000, "INVALID_EMAIL")]
    [InlineData("Ayşe", "Yılmaz", "ayse@example.com", 0, "INVALID_INCOME")]
    public void Missing_or_wrong_applicant_details_are_refused(
        string firstName, string lastName, string email, decimal income, string code)
    {
        var applicant = Ayse with { FirstName = firstName, LastName = lastName, Email = email, MonthlyIncome = income };

        var error = Assert.Throws<InvalidInputException>(() =>
            Decide(new StartApplication(ApplicationId, applicant, 200_000m, 24)));

        Assert.Equal(code, error.Code);
    }

    [Fact]
    public void A_document_can_be_attached_to_a_draft()
    {
        var events = Decide(new AttachDocument(DocumentType.Identity, "kimlik.pdf"), Started);

        Assert.Equal([IdentityAttached], events);
    }

    [Fact]
    public void A_document_can_still_be_attached_after_submitting()
    {
        var events = Decide(
            new AttachDocument(DocumentType.IncomeProof, "maas-guncel.pdf"),
            Started, IdentityAttached, IncomeProofAttached, new ApplicationSubmitted());

        Assert.Equal([new DocumentAttached(DocumentType.IncomeProof, "maas-guncel.pdf")], events);
    }

    [Fact]
    public void Attaching_a_document_to_an_application_that_was_never_started_is_refused()
    {
        var error = Assert.Throws<RuleViolationException>(() =>
            Decide(new AttachDocument(DocumentType.Identity, "kimlik.pdf")));

        Assert.Equal("INVALID_STATE", error.Code);
    }

    [Fact]
    public void Submitting_with_both_documents_submits_the_application()
    {
        var events = Decide(new SubmitApplication(), Started, IdentityAttached, IncomeProofAttached);

        Assert.Equal([new ApplicationSubmitted()], events);
    }

    [Fact]
    public void Submitting_without_the_income_proof_is_refused_and_names_the_missing_document()
    {
        var error = Assert.Throws<RuleViolationException>(() =>
            Decide(new SubmitApplication(), Started, IdentityAttached));

        Assert.Equal("MISSING_DOCUMENTS", error.Code);
        Assert.Contains("IncomeProof", error.Message);
    }

    [Fact]
    public void Submitting_twice_is_refused()
    {
        var error = Assert.Throws<RuleViolationException>(() =>
            Decide(new SubmitApplication(), Started, IdentityAttached, IncomeProofAttached, new ApplicationSubmitted()));

        Assert.Equal("INVALID_STATE", error.Code);
    }

    [Fact]
    public void An_open_application_can_be_withdrawn()
    {
        var events = Decide(new WithdrawApplication("Başka bankadan aldım"), Started, IdentityAttached);

        Assert.Equal([new ApplicationWithdrawn("Başka bankadan aldım")], events);
    }

    [Fact]
    public void A_withdrawn_application_cannot_be_withdrawn_again_or_changed()
    {
        LoanEvent[] history = [Started, new ApplicationWithdrawn(null)];

        Assert.Equal("INVALID_STATE", Assert.Throws<RuleViolationException>(() =>
            Decide(new WithdrawApplication(null), history)).Code);
        Assert.Equal("INVALID_STATE", Assert.Throws<RuleViolationException>(() =>
            Decide(new AttachDocument(DocumentType.Identity, "kimlik.pdf"), history)).Code);
    }

    [Fact]
    public void Recording_a_high_score_approves_automatically_in_the_same_decision()
    {
        var events = Decide(new RecordCreditScore(1600), Started, IdentityAttached, IncomeProofAttached, new ApplicationSubmitted());

        Assert.Equal(
            [new CreditScoreRecorded(1600), new ApplicationApproved(200_000m, 0.0349m, 12_441.49m, "system")],
            events);
    }

    [Fact]
    public void Recording_a_medium_score_refers_the_application_to_an_underwriter()
    {
        var events = Decide(new RecordCreditScore(1300), Started, IdentityAttached, IncomeProofAttached, new ApplicationSubmitted());

        Assert.Equal([new CreditScoreRecorded(1300), new ApplicationReferred("MEDIUM_CREDIT_SCORE")], events);
    }

    [Fact]
    public void A_score_can_only_be_recorded_for_a_submitted_application()
    {
        var error = Assert.Throws<RuleViolationException>(() => Decide(new RecordCreditScore(1600), Started));

        Assert.Equal("INVALID_STATE", error.Code);
    }

    [Fact]
    public void A_second_score_is_refused_because_the_application_is_no_longer_submitted()
    {
        var error = Assert.Throws<RuleViolationException>(() => Decide(
            new RecordCreditScore(1600),
            Started, IdentityAttached, IncomeProofAttached, new ApplicationSubmitted(),
            new CreditScoreRecorded(1300), new ApplicationReferred("MEDIUM_CREDIT_SCORE")));

        Assert.Equal("INVALID_STATE", error.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1901)]
    public void A_score_outside_1_to_1900_is_invalid(int score)
    {
        var error = Assert.Throws<InvalidInputException>(() =>
            Decide(new RecordCreditScore(score), Started, IdentityAttached, IncomeProofAttached, new ApplicationSubmitted()));

        Assert.Equal("INVALID_SCORE", error.Code);
    }

    [Fact]
    public void An_application_in_review_can_still_get_documents_and_be_withdrawn()
    {
        LoanEvent[] history =
        [
            Started, IdentityAttached, IncomeProofAttached, new ApplicationSubmitted(),
            new CreditScoreRecorded(1300), new ApplicationReferred("MEDIUM_CREDIT_SCORE"),
        ];

        Assert.Single(Decide(new AttachDocument(DocumentType.IncomeProof, "maas-2.pdf"), history));
        Assert.Equal([new ApplicationWithdrawn(null)], Decide(new WithdrawApplication(null), history));
    }

    [Fact]
    public void A_decided_application_cannot_be_withdrawn()
    {
        var error = Assert.Throws<RuleViolationException>(() => Decide(
            new WithdrawApplication(null),
            Started, IdentityAttached, IncomeProofAttached, new ApplicationSubmitted(),
            new CreditScoreRecorded(1600), new ApplicationApproved(200_000m, 0.0349m, 12_441.49m, "system")));

        Assert.Equal("INVALID_STATE", error.Code);
    }

    [Fact]
    public void Folding_a_decided_history_keeps_the_score_and_the_decision()
    {
        var state = LoanApplication.Fold(
        [
            Started, IdentityAttached, IncomeProofAttached, new ApplicationSubmitted(),
            new CreditScoreRecorded(1200), new ApplicationRejected("LOW_CREDIT_SCORE", "system"),
        ]);

        Assert.Equal(ApplicationStatus.Rejected, state.Status);
        Assert.Equal(1200, state.CreditScore);
        Assert.Equal(new LoanDecision("system", null, null, null, "LOW_CREDIT_SCORE"), state.Decision);
    }

    [Fact]
    public void Folding_the_history_gives_the_current_state()
    {
        var state = LoanApplication.Fold([Started, IdentityAttached, IncomeProofAttached, new ApplicationSubmitted()]);

        Assert.Equal(ApplicationStatus.Submitted, state.Status);
        Assert.Equal(ApplicationId, state.Id);
        Assert.Equal(200_000m, state.Amount);
        Assert.Equal("maas.pdf", state.Documents[DocumentType.IncomeProof]);
    }

    [Fact]
    public void A_later_document_of_the_same_type_replaces_the_earlier_one_in_the_state()
    {
        var state = LoanApplication.Fold([Started, IncomeProofAttached, new DocumentAttached(DocumentType.IncomeProof, "maas-2.pdf")]);

        Assert.Equal("maas-2.pdf", state.Documents[DocumentType.IncomeProof]);
        Assert.Single(state.Documents);
    }
}
