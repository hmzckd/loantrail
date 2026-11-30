namespace LoanTrail.Api.Subscriptions;

public sealed class SubscriptionHost(
    IEnumerable<ISubscription> subscriptions,
    IEnumerable<GenerationalProjection> projections,
    SubscriptionRunner runner,
    ProjectionGenerations generations,
    ILogger<SubscriptionHost> logger)
    : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var reactorLoops = subscriptions.Select(subscription =>
            RunAsync(subscription.Name, ct => runner.ProcessNextBatchAsync(subscription, ct), stoppingToken));
        var projectionLoops = projections.Select(projection =>
            RunAsync(projection.Name, ct => ProcessGenerationsAsync(projection, ct), stoppingToken));
        return Task.WhenAll(reactorLoops.Concat(projectionLoops));
    }

    private async Task<int> ProcessGenerationsAsync(GenerationalProjection projection, CancellationToken ct)
    {
        var live = await generations.LiveAsync(projection.Name, ct);
        if (live.Count == 0)
        {
            live = [await generations.StartRebuildAsync(projection, ct)];
        }

        var processed = 0;
        foreach (var generation in live)
        {
            processed += await runner.ProcessNextBatchAsync(projection.ForGeneration(generation.Number), ct);
            if (generation.IsBuilding)
            {
                await generations.TryActivateAsync(projection, generation.Number, ct);
            }
        }

        return processed;
    }

    private async Task RunAsync(string name, Func<CancellationToken, Task<int>> processNextBatch, CancellationToken ct)
    {
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var processed = await processNextBatch(ct);
                failures = 0;
                if (processed == 0)
                {
                    await Task.Delay(IdleDelay, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                failures++;
                var delay = TimeSpan.FromSeconds(Math.Min(MaxRetryDelay.TotalSeconds, Math.Pow(2, failures - 1)));
                logger.LogWarning(e, "Subscription {Subscription} failed {Failures} time(s), retrying in {Delay}",
                    name, failures, delay);
                try
                {
                    await Task.Delay(delay, ct);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
