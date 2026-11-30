using LoanTrail.Api.EventSourcing;

namespace LoanTrail.Api.Http;

public static class RequestMetadata
{
    public const string CorrelationHeader = "X-Correlation-Id";

    public static EventMetadata For(HttpContext context, string actor)
    {
        var correlationId = context.Request.Headers[CorrelationHeader].FirstOrDefault() is { Length: > 0 and <= 100 } given
            ? given
            : Guid.CreateVersion7().ToString();
        context.Response.Headers[CorrelationHeader] = correlationId;
        return new EventMetadata(actor, correlationId);
    }
}
