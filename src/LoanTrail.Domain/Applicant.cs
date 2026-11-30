namespace LoanTrail.Domain;

public sealed record Applicant(string FirstName, string LastName, string NationalId, string Email, decimal MonthlyIncome);
