using LoanTrail.Api.Subscriptions;

namespace LoanTrail.Api.Admin;

public sealed record RebuildStarted(string Projection, int Generation, string Status);

public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup("/api/admin/projections").WithTags("Admin");

        admin.MapGet("/", ListAsync);
        admin.MapPost("/{name}/rebuild", RebuildAsync);
    }

    private static async Task<IResult> ListAsync(SubscriptionMonitor monitor, CancellationToken ct) =>
        Results.Ok(await monitor.ListAsync(ct));

    private static async Task<IResult> RebuildAsync(
        string name,
        IEnumerable<GenerationalProjection> projections,
        IEnumerable<ISubscription> reactors,
        ProjectionGenerations generations,
        CancellationToken ct)
    {
        var projection = projections.SingleOrDefault(p => p.Name == name);
        if (projection is null)
        {
            throw reactors.Any(r => r.Name == name)
                ? new NotRebuildableException(name)
                : new UnknownSubscriptionException(name);
        }

        var generation = await generations.StartRebuildAsync(projection, ct);
        return Results.Accepted(
            "/api/admin/projections", new RebuildStarted(projection.Name, generation.Number, generation.Status));
    }
}
