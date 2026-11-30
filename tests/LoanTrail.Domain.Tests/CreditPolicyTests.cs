using LoanTrail.Domain;

namespace LoanTrail.Domain.Tests;

public sealed class CreditPolicyTests
{
    [Theory]
    [InlineData(200_000, 24, 12_441.49)]
    [InlineData(100_000, 12, 10_342.31)]
    [InlineData(10_000, 3, 3_568.66)]
    [InlineData(2_000_000, 36, 98_426.67)]
    public void The_monthly_installment_follows_the_annuity_formula_rounded_to_kurus(
        decimal principal, int termMonths, decimal expected) =>
        Assert.Equal(expected, CreditPolicy.MonthlyInstallment(principal, termMonths));

    [Theory]
    [InlineData(1099)]
    [InlineData(1)]
    public void A_score_below_1100_is_rejected(int score) =>
        Assert.Equal(new ApplicationRejected("LOW_CREDIT_SCORE", "system"), Evaluate(score, income: 60_000m));

    [Fact]
    public void An_installment_above_half_of_the_income_is_rejected_even_with_a_high_score() =>
        Assert.Equal(new ApplicationRejected("INSTALLMENT_TOO_HIGH", "system"), Evaluate(1800, income: 24_000m));

    [Theory]
    [InlineData(1100)]
    [InlineData(1499)]
    public void A_score_from_1100_to_1499_goes_to_an_underwriter(int score) =>
        Assert.Equal(new ApplicationReferred("MEDIUM_CREDIT_SCORE"), Evaluate(score, income: 60_000m));

    [Fact]
    public void A_high_score_with_an_installment_between_35_and_50_percent_of_income_goes_to_an_underwriter() =>
        Assert.Equal(new ApplicationReferred("HIGH_INSTALLMENT_SHARE"), Evaluate(1700, income: 30_000m));

    [Theory]
    [InlineData(1500)]
    [InlineData(1900)]
    public void A_score_from_1500_with_a_low_installment_share_is_approved_for_the_full_amount(int score) =>
        Assert.Equal(new ApplicationApproved(200_000m, 0.0349m, 12_441.49m, "system"), Evaluate(score, income: 60_000m));

    private static LoanEvent Evaluate(int score, decimal income) => CreditPolicy.Evaluate(score, 200_000m, 24, income);
}
