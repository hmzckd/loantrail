using Dapper;
using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Subscriptions;
using LoanTrail.Api.Tests.Infrastructure;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace LoanTrail.Api.Tests.Subscriptions;

public sealed class SubscriptionRunnerTests(DedicatedPostgres postgres) : IClassFixture<DedicatedPostgres>, IAsyncLifetime
{
    private static readonly EventMetadata Metadata = new("test", "correlation-1");

    private readonly FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
    private NpgsqlDataSource dataSource = null!;
    private EventStore store = null!;
    private SubscriptionRunner runner = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        dataSource = NpgsqlDataSource.Create(await postgres.CreateMigratedDatabaseAsync());
        store = new EventStore(
            dataSource, new EventSerializer(new EventTypeRegistry().Register<Noted>("Noted")), time, NoDataProtection.Instance);
        runner = new SubscriptionRunner(dataSource, store, time);
        await using var command = dataSource.CreateCommand(
            "CREATE TABLE seen (event_id uuid PRIMARY KEY, position bigint NOT NULL, text text NOT NULL)");
        await command.ExecuteNonQueryAsync(Ct);
    }

    public async ValueTask DisposeAsync() => await dataSource.DisposeAsync();

    [Fact]
    public async Task Every_event_is_handled_once_in_position_order_and_the_checkpoint_moves_to_the_last_one()
    {
        await AppendAsync("a", "b", "c");
        var subscription = new RecordingSubscription();

        var first = await runner.ProcessNextBatchAsync(subscription, Ct);
        var second = await runner.ProcessNextBatchAsync(subscription, Ct);

        Assert.Equal(3, first);
        Assert.Equal(0, second);
        Assert.Equal(["a", "b", "c"], await SeenTextsAsync());
        Assert.Equal(3, (await runner.ReadCheckpointAsync(subscription.Name, Ct)).Position);
    }

    [Fact]
    public async Task Events_are_handled_in_batches_of_one_hundred()
    {
        await AppendAsync(Enumerable.Range(1, 150).Select(i => $"n{i}").ToArray());
        var subscription = new RecordingSubscription();

        Assert.Equal(100, await runner.ProcessNextBatchAsync(subscription, Ct));
        Assert.Equal(50, await runner.ProcessNextBatchAsync(subscription, Ct));
        Assert.Equal(150, (await SeenTextsAsync()).Count);
    }

    [Fact]
    public async Task A_failing_handler_rolls_back_the_whole_batch_and_the_checkpoint_stays()
    {
        await AppendAsync("a", "boom", "c");
        var subscription = new RecordingSubscription { FailOn = "boom" };

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.ProcessNextBatchAsync(subscription, Ct));

        Assert.Empty(await SeenTextsAsync());
        Assert.Equal(Checkpoint.Start, await runner.ReadCheckpointAsync(subscription.Name, Ct));
    }

    [Fact]
    public async Task When_another_runner_moves_the_checkpoint_first_this_batch_is_rolled_back()
    {
        await AppendAsync("a", "b");
        var subscription = new RecordingSubscription
        {
            OnHandled = async () =>
            {
                await using var other = dataSource.CreateCommand(
                    "INSERT INTO read.checkpoints VALUES ('recording', 2, now()) ON CONFLICT DO NOTHING");
                await other.ExecuteNonQueryAsync(Ct);
            },
        };

        await Assert.ThrowsAsync<CheckpointMovedException>(() => runner.ProcessNextBatchAsync(subscription, Ct));

        Assert.Empty(await SeenTextsAsync());
        Assert.Equal(2, (await runner.ReadCheckpointAsync(subscription.Name, Ct)).Position);
    }

    [Fact]
    public async Task An_event_that_commits_after_a_later_position_is_still_handled()
    {
        var subscription = new RecordingSubscription();
        await using var slowConnection = await dataSource.OpenConnectionAsync(Ct);
        await using var slowTransaction = await slowConnection.BeginTransactionAsync(Ct);
        await store.AppendAsync(slowTransaction, Guid.CreateVersion7(), 0, [new Noted("slow")], Metadata, Ct);
        await AppendAsync("fast");

        await runner.ProcessNextBatchAsync(subscription, Ct);
        await slowTransaction.CommitAsync(Ct);
        await runner.ProcessNextBatchAsync(subscription, Ct);

        Assert.Equal(["slow", "fast"], await SeenTextsAsync());
    }

    [Fact]
    public async Task An_open_transaction_holds_the_subscription_back_until_it_ends()
    {
        var subscription = new RecordingSubscription();
        await using var openConnection = await dataSource.OpenConnectionAsync(Ct);
        await using var openTransaction = await openConnection.BeginTransactionAsync(Ct);
        await openConnection.ExecuteAsync("CREATE TEMP TABLE anything (id int)", transaction: openTransaction);
        await openConnection.ExecuteAsync("INSERT INTO anything VALUES (1)", transaction: openTransaction);
        await AppendAsync("waiting");

        var whileOpen = await runner.ProcessNextBatchAsync(subscription, Ct);
        await openTransaction.RollbackAsync(Ct);
        var afterwards = await runner.ProcessNextBatchAsync(subscription, Ct);

        Assert.Equal(0, whileOpen);
        Assert.Equal(1, afterwards);
    }

    private async Task AppendAsync(params string[] texts)
    {
        foreach (var text in texts)
        {
            await store.AppendAsync(Guid.CreateVersion7(), 0, [new Noted(text)], Metadata, Ct);
        }
    }

    private async Task<List<string>> SeenTextsAsync()
    {
        await using var connection = await dataSource.OpenConnectionAsync(Ct);
        return (await connection.QueryAsync<string>("SELECT text FROM seen ORDER BY position")).ToList();
    }

    private sealed record Noted(string Text);

    private sealed class RecordingSubscription : ISubscription
    {
        public string Name => "recording";

        public string? FailOn { get; init; }

        public Func<Task>? OnHandled { get; init; }

        public async Task HandleAsync(StoredEvent @event, NpgsqlTransaction transaction, CancellationToken ct)
        {
            var text = ((Noted)@event.Data).Text;
            if (text == FailOn)
            {
                throw new InvalidOperationException($"Cannot handle {text}.");
            }

            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "INSERT INTO seen (event_id, position, text) VALUES (@EventId, @Position, @Text)",
                new { @event.EventId, @event.Position, Text = text },
                transaction,
                cancellationToken: ct));
            if (OnHandled is not null)
            {
                await OnHandled();
            }
        }
    }
}
