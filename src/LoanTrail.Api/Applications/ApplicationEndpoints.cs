using LoanTrail.Api.Http;
using LoanTrail.Domain;

namespace LoanTrail.Api.Applications;

public static class ApplicationEndpoints
{
    private const string ApplicantActor = "applicant";

    public static void MapApplicationEndpoints(this WebApplication app)
    {
        var applications = app.MapGroup("/api/applications").WithTags("Applications");

        applications.MapPost("/", StartAsync);
        applications.MapPost("/{id:guid}/documents", AttachDocumentAsync);
        applications.MapPost("/{id:guid}/submit", SubmitAsync);
        applications.MapPost("/{id:guid}/withdraw", WithdrawAsync);
        applications.MapGet("/{id:guid}", GetAsync);
    }

    private static async Task<IResult> StartAsync(
        StartApplicationRequest request, LoanApplicationHandler handler, HttpContext context, CancellationToken ct)
    {
        var applicationId = Guid.CreateVersion7();
        var applicant = new Applicant(
            request.FullName ?? "", request.NationalId ?? "", request.Email ?? "", request.MonthlyIncome);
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

    private static async Task<IResult> GetAsync(
        Guid id, LoanApplicationHandler handler, HttpContext context, CancellationToken ct)
    {
        var snapshot = await handler.LoadAsync(id, ct);
        SetETag(context, snapshot);
        return Results.Ok(ApplicationResponse.From(snapshot));
    }

    private static async Task<IResult> HandleAsync(
        Guid id, LoanCommand command, LoanApplicationHandler handler, HttpContext context, CancellationToken ct)
    {
        var snapshot = await handler.HandleAsync(id, command, RequestMetadata.For(context, ApplicantActor), ct);
        SetETag(context, snapshot);
        return Results.Ok(ApplicationResponse.From(snapshot));
    }

    private static void SetETag(HttpContext context, ApplicationSnapshot snapshot) =>
        context.Response.Headers.ETag = $"\"{snapshot.Version}\"";
}
