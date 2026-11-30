using Dapper;
using Npgsql;

namespace LoanTrail.Api.EventSourcing;

public sealed class EventStore(
    NpgsqlDataSource dataSource, EventSerializer serializer, TimeProvider time, IEventDataProtector protector)
{
    private const string StreamVersionUnique = "events_stream_version_unique";

    public async Task<IReadOnlyList<StoredEvent>> ReadStreamAsync(Guid streamId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await ReadStreamAsync(connection, transaction: null, streamId, ct);
    }

    public Task<IReadOnlyList<StoredEvent>> ReadStreamAsync(
        NpgsqlTransaction transaction, Guid streamId, CancellationToken ct) =>
        ReadStreamAsync(transaction.Connection!, transaction, streamId, ct);

    private async Task<IReadOnlyList<StoredEvent>> ReadStreamAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid streamId, CancellationToken ct)
    {
        var rows = await connection.QueryAsync<EventRow>(new CommandDefinition(
            """
            SELECT transaction_id::text::bigint AS TransactionId, position AS Position,
                   stream_id AS StreamId, version AS Version, event_id AS EventId,
                   event_type AS EventType, schema_version AS SchemaVersion, data::text AS Data, metadata::text AS Metadata, recorded_at AS RecordedAt
            FROM events.events
            WHERE stream_id = @streamId
            ORDER BY version
            """,
            new { streamId },
            transaction,
            cancellationToken: ct));
        return await ToStoredEventsAsync(connection, transaction, rows.ToList(), ct);
    }

    public async Task<IReadOnlyList<StoredEvent>> ReadAllAsync(
        NpgsqlTransaction transaction, Checkpoint after, int limit, CancellationToken ct)
    {
        var rows = await transaction.Connection!.QueryAsync<EventRow>(new CommandDefinition(
            """
            SELECT transaction_id::text::bigint AS TransactionId, position AS Position,
                   stream_id AS StreamId, version AS Version, event_id AS EventId,
                   event_type AS EventType, schema_version AS SchemaVersion, data::text AS Data, metadata::text AS Metadata, recorded_at AS RecordedAt
            FROM events.events
            WHERE (transaction_id, position) > (@TransactionId::text::xid8, @Position)
              AND transaction_id < pg_snapshot_xmin(pg_current_snapshot())
            ORDER BY transaction_id, position
            LIMIT @limit
            """,
            new { after.TransactionId, after.Position, limit },
            transaction,
            cancellationToken: ct));
        return await ToStoredEventsAsync(transaction.Connection!, transaction, rows.ToList(), ct);
    }

    public async Task<int> AppendAsync(
        Guid streamId, int expectedVersion, IReadOnlyList<object> events, EventMetadata metadata, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var newVersion = await AppendAsync(transaction, streamId, expectedVersion, events, metadata, ct);
        await transaction.CommitAsync(ct);
        return newVersion;
    }

    public async Task<int> AppendAsync(
        NpgsqlTransaction transaction,
        Guid streamId,
        int expectedVersion,
        IReadOnlyList<object> events,
        EventMetadata metadata,
        CancellationToken ct)
    {
        var connection = transaction.Connection!;
        var currentVersion = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT coalesce(max(version), 0) FROM events.events WHERE stream_id = @streamId",
            new { streamId },
            transaction,
            cancellationToken: ct));
        if (currentVersion != expectedVersion)
        {
            throw new ConcurrencyException(streamId, expectedVersion);
        }

        var recordedAt = time.GetUtcNow();
        var metadataJson = serializer.SerializeMetadata(metadata);
        var version = expectedVersion;
        foreach (var @event in events)
        {
            version++;
            var eventType = serializer.EventTypeOf(@event);
            var data = await protector.ProtectAsync(transaction, streamId, eventType, serializer.SerializeData(@event), ct);
            try
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO events.events
                        (stream_id, version, event_id, event_type, schema_version, data, metadata, recorded_at)
                    VALUES
                        (@StreamId, @Version, @EventId, @EventType, @SchemaVersion, @Data::jsonb, @Metadata::jsonb, @RecordedAt)
                    """,
                    new
                    {
                        StreamId = streamId,
                        Version = version,
                        EventId = Guid.CreateVersion7(recordedAt),
                        EventType = eventType,
                        SchemaVersion = serializer.SchemaVersionOf(@event),
                        Data = data,
                        Metadata = metadataJson,
                        RecordedAt = recordedAt,
                    },
                    transaction,
                    cancellationToken: ct));
            }
            catch (PostgresException e) when (e is { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: StreamVersionUnique })
            {
                throw new ConcurrencyException(streamId, expectedVersion);
            }
        }

        return version;
    }

    private async Task<IReadOnlyList<StoredEvent>> ToStoredEventsAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, IReadOnlyList<EventRow> rows, CancellationToken ct)
    {
        var data = await protector.UnprotectAsync(
            connection, transaction, rows.Select(r => new EventPayload(r.StreamId, r.EventType, r.Data)).ToList(), ct);
        return rows.Select((row, i) => new StoredEvent(
                row.TransactionId,
                row.Position,
                row.StreamId,
                row.Version,
                row.EventId,
                row.EventType,
                serializer.DeserializeData(row.EventType, row.SchemaVersion, data[i]),
                serializer.DeserializeMetadata(row.Metadata),
                new DateTimeOffset(row.RecordedAt, TimeSpan.Zero)))
            .ToList();
    }

    private sealed record EventRow(
        long TransactionId,
        long Position,
        Guid StreamId,
        int Version,
        Guid EventId,
        string EventType,
        int SchemaVersion,
        string Data,
        string Metadata,
        DateTime RecordedAt);
}
