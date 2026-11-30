using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Http;
using LoanTrail.Domain;
using Microsoft.AspNetCore.Mvc;

namespace LoanTrail.Api.Applications;

public static class ApplicationEndpoints
{
    private const string ApplicantActor = "applicant";
    private const string UnderwriterHeader = "X-Underwriter-Id";
    private const string IfMatchHeader = "If-Match";

    public static void MapApplicationEndpoints(this WebApplication app)
    {
        var applications = app.MapGroup("/api/applications").WithTags("Applications");

        applications.MapPost("/", StartAsync);
        applications.MapPost("/{id:guid}/documents", AttachDocumentAsync);
        applications.MapPost("/{id:guid}/submit", SubmitAsync);
        applications.MapPost("/{id:guid}/withdraw", WithdrawAsync);
        applications.MapPost("/{id:guid}/approve", ApproveAsync);
        applications.MapPost("/{id:guid}/reject", RejectAsync);
        applications.MapGet("/{id:guid}", GetAsync);
        applications.MapGet("/{id:guid}/history", GetHistoryAsync);
    }

    private static async Task<IResult> StartAsync(
        StartApplicationRequest request, LoanApplicationHandler handler, HttpContext context, CancellationToken ct)
    {
        var applicationId = Guid.CreateVersion7();
        var applicant = new Applicant(
            request.FirstName ?? "", request.LastName ?? "", request.NationalId ?? "", request.Email ?? "", request.MonthlyIncome);
        var command = new StartApplication(applicationId, applicant, request.Amount, request.TermMonths);

        var snapshot = await handler.HandleAsync(applicationId, command, RequestMetadata.For(context, ApplicantActor), ct);

        SetETag(context, snapshot);
        return Results.Created($"/api/applications/{applicationId}", ApplicationResponse.From(snapshot));
    }

    private static Task<IResult> AttachDocumentAsync(
        Guid id, AttachDocumentRequest request, LoanApplicationHandler handler, HttpContext context, CancellationToken ct) =>
        HandleAsync(id, new AttachDocument(request.Type, request.FileName ?? ""), handler, context, ct);

    private static Task<IResult> SubmitAsync(
        Guid id, LoanApplicationHandler handler, HttpContext context, CancellationToken ct) =>
        HandleAsync(id, new SubmitApplication(), handler, context, ct);

    private static Task<IResult> WithdrawAsync(
        Guid id, WithdrawApplicationRequest? request, LoanApplicationHandler handler, HttpContext context, CancellationToken ct) =>
        HandleAsync(id, new WithdrawApplication(request?.Reason), handler, context, ct);

    private static Task<IResult> ApproveAsync(
        Guid id,
        ApproveApplicationRequest? request,
        [FromHeader(Name = IfMatchHeader)] string? ifMatch,
        [FromHeader(Name = UnderwriterHeader)] string? underwriterId,
        LoanApplicationHandler handler,
        HttpContext context,
        CancellationToken ct) =>
        DecideAsync(
            id, ifMatch, underwriterId ?? "", new ApproveApplication(underwriterId ?? "", request?.ApprovedAmount),
            handler, context, ct);

    private static Task<IResult> RejectAsync(
        Guid id,
        RejectApplicationRequest? request,
        [FromHeader(Name = IfMatchHeader)] string? ifMatch,
        [FromHeader(Name = UnderwriterHeader)] string? underwriterId,
        LoanApplicationHandler handler,
        HttpContext context,
        CancellationToken ct) =>
        DecideAsync(
            id, ifMatch, underwriterId ?? "", new RejectApplication(underwriterId ?? "", request?.Reason ?? ""),
            handler, context, ct);

    private static async Task<IResult> GetAsync(
        Guid id, int? atVersion, string? asOf, LoanApplicationHandler handler, HttpContext context, CancellationToken ct)
    {
        var snapshot = (atVersion, asOf) switch
        {
            (null, null) => await handler.LoadAsync(id, ct),
            ({ } version, null) => await handler.LoadAtVersionAsync(id, version, ct),
            (null, { } time) => await handler.LoadAsOfAsync(id, AsOf.Parse(time), ct),
            _ => throw new InvalidInputException("ONE_POINT_IN_TIME", "Use either asOf or atVersion, not both."),
        };
        SetETag(context, snapshot);
        return Results.Ok(ApplicationResponse.From(snapshot));
    }

    private static async Task<IResult> GetHistoryAsync(Guid id, EventStore store, CancellationToken ct)
    {
        var history = await store.ReadStreamAsync(id, ct);
        if (history.Count == 0)
        {
            throw new ApplicationNotFoundException(id);
        }

        return Results.Ok(history.Select(HistoryEntry.From).ToList());
    }

    private static async Task<IResult> HandleAsync(
        Guid id, LoanCommand command, LoanApplicationHandler handler, HttpContext context, CancellationToken ct)
    {
        var snapshot = await handler.HandleAsync(id, command, RequestMetadata.For(context, ApplicantActor), ct);
        SetETag(context, snapshot);
        return Results.Ok(ApplicationResponse.From(snapshot));
    }

    private static async Task<IResult> DecideAsync(
        Guid id,
        string? ifMatch,
        string underwriterId,
        LoanCommand command,
        LoanApplicationHandler handler,
        HttpContext context,
        CancellationToken ct)
    {
        var seenVersion = IfMatch.RequiredVersion(ifMatch);
        var metadata = RequestMetadata.For(context, Underwriter.Name(underwriterId));
        var snapshot = await handler.HandleAsync(id, command, metadata, seenVersion, ct);
        SetETag(context, snapshot);
        return Results.Ok(ApplicationResponse.From(snapshot));
    }

    private static void SetETag(HttpContext context, ApplicationSnapshot snapshot) =>
        context.Response.Headers.ETag = $"\"{snapshot.Version}\"";
}
