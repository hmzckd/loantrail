using System.Globalization;
using LoanTrail.Domain;

namespace LoanTrail.Api.Http;

public static class AsOf
{
    public static DateTimeOffset Parse(string value)
    {
        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            && parsed.Kind != DateTimeKind.Unspecified
            && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var asOf))
        {
            return asOf;
        }

        throw new InvalidInputException(
            "INVALID_AS_OF", "asOf must be a date and time with its offset, for example 2026-12-01T13:00:00+03:00.");
    }
}
