using LoanTrail.Api.Http;

namespace LoanTrail.Api.Privacy;

public sealed record ErasureRequest(string? NationalId);

public sealed record ErasureResponse(IReadOnlyList<Guid> ErasedApplications);

public static class PrivacyEndpoints
{
    public static void MapPrivacyEndpoints(this WebApplication app) =>
        app.MapPost("/api/privacy/erasure-requests", EraseAsync).WithTags("Privacy");

    private static async Task<IResult> EraseAsync(
        ErasureRequest request, PersonalDataEraser eraser, HttpContext context, CancellationToken ct)
    {
        var erased = await eraser.EraseAsync(
            request.NationalId, RequestMetadata.For(context, PersonalDataEraser.Actor), ct);
        return Results.Ok(new ErasureResponse(erased));
    }
}
