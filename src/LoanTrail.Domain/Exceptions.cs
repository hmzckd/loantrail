namespace LoanTrail.Domain;

public sealed class InvalidInputException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class RuleViolationException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
