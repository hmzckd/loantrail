namespace LoanTrail.Domain;

public static class CreditPolicy
{
    public const string System = "system";
    public const decimal MonthlyRate = 0.0349m;
    public const int MinScore = 1;
    public const int MaxScore = 1900;
    public const int RejectBelowScore = 1100;
    public const int ApproveFromScore = 1500;
    public const decimal ApproveUpToIncomeShare = 0.35m;
    public const decimal MaxIncomeShare = 0.50m;

    public static decimal MonthlyInstallment(decimal principal, int termMonths)
    {
        var growth = 1m;
        for (var month = 0; month < termMonths; month++)
        {
            growth *= 1 + MonthlyRate;
        }

        return decimal.Round(principal * MonthlyRate * growth / (growth - 1), 2, MidpointRounding.AwayFromZero);
    }

    public static decimal IncomeShare(decimal principal, int termMonths, decimal monthlyIncome) =>
        MonthlyInstallment(principal, termMonths) / monthlyIncome;

    public static LoanEvent Evaluate(int score, decimal amount, int termMonths, decimal monthlyIncome)
    {
        var installment = MonthlyInstallment(amount, termMonths);
        var incomeShare = installment / monthlyIncome;

        if (score < RejectBelowScore)
        {
            return new ApplicationRejected("LOW_CREDIT_SCORE", System);
        }

        if (incomeShare > MaxIncomeShare)
        {
            return new ApplicationRejected("INSTALLMENT_TOO_HIGH", System);
        }

        if (score < ApproveFromScore)
        {
            return new ApplicationReferred("MEDIUM_CREDIT_SCORE");
        }

        if (incomeShare > ApproveUpToIncomeShare)
        {
            return new ApplicationReferred("HIGH_INSTALLMENT_SHARE");
        }

        return new ApplicationApproved(amount, MonthlyRate, installment, System);
    }
}
