using System.Text.Json.Nodes;

namespace LoanTrail.Api.Applications;

public static class LoanEventUpcasters
{
    public static JsonObject SplitFullName(JsonObject applicationStarted)
    {
        var applicant = applicationStarted["applicant"]?.AsObject()
            ?? throw new InvalidOperationException("ApplicationStarted version 1 has no applicant.");
        var (firstName, lastName) = SplitAtLastSpace(applicant["fullName"]?.GetValue<string>() ?? "");

        applicant.Remove("fullName");
        applicant["firstName"] = firstName;
        applicant["lastName"] = lastName;
        return applicationStarted;
    }

    public static (string FirstName, string LastName) SplitAtLastSpace(string fullName)
    {
        var words = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length switch
        {
            0 => ("", ""),
            1 => (words[0], ""),
            _ => (string.Join(' ', words[..^1]), words[^1]),
        };
    }
}
