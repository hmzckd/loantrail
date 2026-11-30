namespace LoanTrail.Domain;

public sealed record Applicant(string FullName, string NationalId, string Email, decimal MonthlyIncome);
