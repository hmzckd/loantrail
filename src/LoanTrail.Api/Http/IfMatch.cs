using System.Globalization;
using LoanTrail.Domain;
using Microsoft.Net.Http.Headers;

namespace LoanTrail.Api.Http;

public sealed class IfMatchRequiredException()
    : Exception("Send the ETag you read in an If-Match header so the decision is made on the version you saw.");

public static class IfMatch
{
    public static int RequiredVersion(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            throw new IfMatchRequiredException();
        }

        if (EntityTagHeaderValue.TryParse(header, out var tag)
            && !tag.IsWeak
            && int.TryParse(tag.Tag.AsSpan().Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            && version > 0)
        {
            return version;
        }

        throw new InvalidInputException(
            "INVALID_IF_MATCH", "If-Match must be exactly one ETag from this API, for example \"6\".");
    }
}
