namespace LoanTrail.Domain;

public static class Underwriter
{
    public const int MaxIdLength = 50;

    public static string Name(string underwriterId) => $"underwriter:{underwriterId}";

    public static void Validate(string underwriterId)
    {
        if (string.IsNullOrWhiteSpace(underwriterId))
        {
            throw new InvalidInputException("UNDERWRITER_REQUIRED", "Only an underwriter can decide. Send the X-Underwriter-Id header.");
        }

        if (underwriterId.Length > MaxIdLength || !underwriterId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            throw new InvalidInputException(
                "INVALID_UNDERWRITER", $"An underwriter id is at most {MaxIdLength} letters, digits, '-' or '_'.");
        }
    }
}
