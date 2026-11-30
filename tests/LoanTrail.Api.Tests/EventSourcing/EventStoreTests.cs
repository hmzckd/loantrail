using LoanTrail.Api.EventSourcing;
using LoanTrail.Api.Tests.Infrastructure;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace LoanTrail.Api.Tests.EventSourcing;

public sealed class EventStoreTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly EventMetadata Metadata = new("test", "correlation-1");

    private readonly FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
    private NpgsqlDataSource dataSource = null!;
    private EventStore store = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        dataSource = NpgsqlDataSource.Create(await postgres.CreateMigratedDatabaseAsync());
        var registry = new EventTypeRegistry()
            .Register<SomethingHappened>("SomethingHappened")
            .Register<SomethingElseHappened>("SomethingElseHappened");
        store = new EventStore(dataSource, new EventSerializer(registry), time, NoDataProtection.Instance);
    }

    public async ValueTask DisposeAsync() => await dataSource.DisposeAsync();

    [Fact]
    public async Task A_stream_that_was_never_written_is_empty()
    {
        var events = await store.ReadStreamAsync(Guid.CreateVersion7(), Ct);

        Assert.Empty(events);
    }

    [Fact]
    public async Task Appended_events_come_back_in_order_with_versions_and_metadata()
    {
        var streamId = Guid.CreateVersion7();

        var version = await store.AppendAsync(
            streamId, 0, [new SomethingHappened("first"), new SomethingElseHappened(2)], Metadata, Ct);

        Assert.Equal(2, version);
        var events = await store.ReadStreamAsync(streamId, Ct);
        Assert.Equal([1, 2], events.Select(e => e.Version));
        Assert.Equal(new SomethingHappened("first"), events[0].Data);
        Assert.Equal(new SomethingElseHappened(2), events[1].Data);
        Assert.Equal(["SomethingHappened", "SomethingElseHappened"], events.Select(e => e.EventType));
        Assert.All(events, e => Assert.Equal(Metadata, e.Metadata));
        Assert.All(events, e => Assert.Equal(time.GetUtcNow(), e.RecordedAt));
    }

    [Fact]
    public async Task Appending_continues_from_the_expected_version()
    {
        var streamId = Guid.CreateVersion7();
        await store.AppendAsync(streamId, 0, [new SomethingHappened("first")], Metadata, Ct);

        var version = await store.AppendAsync(streamId, 1, [new SomethingHappened("second")], Metadata, Ct);

        Assert.Equal(2, version);
        var events = await store.ReadStreamAsync(streamId, Ct);
        Assert.Equal(["first", "second"], events.Select(e => ((SomethingHappened)e.Data).Value));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(5)]
    public async Task Appending_with_a_wrong_expected_version_is_refused_and_writes_nothing(int wrongVersion)
    {
        var streamId = Guid.CreateVersion7();
        await store.AppendAsync(streamId, 0, [new SomethingHappened("first")], Metadata, Ct);

        await Assert.ThrowsAsync<ConcurrencyException>(() =>
            store.AppendAsync(streamId, wrongVersion, [new SomethingHappened("late")], Metadata, Ct));

        Assert.Single(await store.ReadStreamAsync(streamId, Ct));
    }

    [Fact]
    public async Task A_writer_that_read_the_version_while_another_writer_was_still_committing_is_refused()
    {
        var streamId = Guid.CreateVersion7();
        await store.AppendAsync(streamId, 0, [new SomethingHappened("first")], Metadata, Ct);

        await using var firstConnection = await dataSource.OpenConnectionAsync(Ct);
        await using var firstTransaction = await firstConnection.BeginTransactionAsync(Ct);
        await store.AppendAsync(firstTransaction, streamId, 1, [new SomethingHappened("first writer")], Metadata, Ct);

        var secondWriter = Task.Run(() => TryAppendAsync(streamId, expectedVersion: 1, "second writer"), Ct);
        await Task.WhenAny(secondWriter, Task.Delay(TimeSpan.FromSeconds(1), Ct));
        await firstTransaction.CommitAsync(Ct);

        Assert.False(await secondWriter);
        var events = await store.ReadStreamAsync(streamId, Ct);
        Assert.Equal([1, 2], events.Select(e => e.Version));
        Assert.Equal("first writer", ((SomethingHappened)events[1].Data).Value);
    }

    [Fact]
    public async Task Only_one_of_ten_parallel_writers_with_the_same_expected_version_succeeds()
    {
        var streamId = Guid.CreateVersion7();
        await store.AppendAsync(streamId, 0, [new SomethingHappened("first")], Metadata, Ct);

        var writers = Enumerable.Range(1, 10)
            .Select(i => Task.Run(() => TryAppendAsync(streamId, expectedVersion: 1, $"writer {i}"), Ct));
        var results = await Task.WhenAll(writers);

        Assert.Equal(1, results.Count(succeeded => succeeded));
        var events = await store.ReadStreamAsync(streamId, Ct);
        Assert.Equal([1, 2], events.Select(e => e.Version));
    }

    private async Task<bool> TryAppendAsync(Guid streamId, int expectedVersion, string value)
    {
        try
        {
            await store.AppendAsync(streamId, expectedVersion, [new SomethingHappened(value)], Metadata, Ct);
            return true;
        }
        catch (ConcurrencyException)
        {
            return false;
        }
    }

    private sealed record SomethingHappened(string Value);

    private sealed record SomethingElseHappened(int Count);
}
