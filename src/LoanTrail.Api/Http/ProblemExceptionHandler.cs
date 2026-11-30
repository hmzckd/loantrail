using LoanTrail.Api.Applications;
using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Subscriptions;
using LoanTrail.Domain;
using Microsoft.AspNetCore.Diagnostics;

namespace LoanTrail.Api.Http;

public sealed class ProblemExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, code) = exception switch
        {
            InvalidInputException e => (StatusCodes.Status400BadRequest, e.Code),
            BadHttpRequestException => (StatusCodes.Status400BadRequest, "INVALID_REQUEST"),
            ApplicationNotFoundException => (StatusCodes.Status404NotFound, "NOT_FOUND"),
            VersionNotFoundException => (StatusCodes.Status404NotFound, "VERSION_NOT_FOUND"),
            StaleVersionException => (StatusCodes.Status412PreconditionFailed, "STALE_VERSION"),
            IfMatchRequiredException => (StatusCodes.Status428PreconditionRequired, "IF_MATCH_REQUIRED"),
            RuleViolationException e => (StatusCodes.Status409Conflict, e.Code),
            ConcurrencyException => (StatusCodes.Status409Conflict, "CONCURRENCY_CONFLICT"),
            UnknownSubscriptionException => (StatusCodes.Status404NotFound, "NOT_FOUND"),
            NotRebuildableException => (StatusCodes.Status409Conflict, "NOT_REBUILDABLE"),
            RebuildInProgressException => (StatusCodes.Status409Conflict, "REBUILD_IN_PROGRESS"),
            _ => (0, ""),
        };
        if (status == 0)
        {
            return false;
        }

        context.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails =
            {
                Status = status,
                Title = code,
                Detail = exception.Message,
                Extensions = { ["code"] = code },
            },
        });
    }
}
