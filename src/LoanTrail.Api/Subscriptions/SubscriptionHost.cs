namespace LoanTrail.Api.Subscriptions;

public sealed class SubscriptionHost(
    IEnumerable<ISubscription> subscriptions, SubscriptionRunner runner, ILogger<SubscriptionHost> logger)
    : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(subscriptions.Select(subscription => RunAsync(subscription, stoppingToken)));

    private async Task RunAsync(ISubscription subscription, CancellationToken ct)
    {
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var processed = await runner.ProcessNextBatchAsync(subscription, ct);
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
                    subscription.Name, failures, delay);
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
