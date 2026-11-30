using Dapper;
using LoanTrail.Api.EventSourcing;
using Npgsql;

namespace LoanTrail.Api.Privacy;

public sealed class LegacyPersonalDataEncryption(
    NpgsqlDataSource dataSource, IEventDataProtector protector, ILogger<LegacyPersonalDataEncryption> logger)
{
    private const int BatchSize = 500;

    public async Task<int> RunAsync(CancellationToken ct)
    {
        var total = 0;
        var after = 0L;
        while (true)
        {
            var (count, last) = await EncryptBatchAsync(after, ct);
            if (count == 0)
            {
                break;
            }

            total += count;
            after = last;
        }

        if (total > 0)
        {
            logger.LogInformation("Encrypted the personal data of {Count} events written as plain text", total);
        }

        return total;
    }

    private async Task<(int Count, long Last)> EncryptBatchAsync(long after, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var rows = (await connection.QueryAsync<PlainRow>(new CommandDefinition(
            """
            SELECT position AS Position, stream_id AS StreamId, data::text AS Data
            FROM events.events
            WHERE position > @after
              AND event_type = @EventType
              AND jsonb_typeof(data -> 'applicant') = 'object'
              AND data -> 'applicant' -> 'protected' IS NULL
            ORDER BY position
            LIMIT @BatchSize
            FOR UPDATE SKIP LOCKED
            """,
            new { after, EventType = ApplicantDataProtector.ProtectedEventType, BatchSize },
            transaction,
            cancellationToken: ct))).ToList();

        foreach (var row in rows)
        {
            var data = await protector.ProtectAsync(
                transaction, row.StreamId, ApplicantDataProtector.ProtectedEventType, row.Data, ct);
            await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE events.events SET data = @data::jsonb WHERE position = @Position",
                new { data, row.Position },
                transaction,
                cancellationToken: ct));
        }

        await transaction.CommitAsync(ct);
        return (rows.Count, rows.Count == 0 ? after : rows[^1].Position);
    }

    private sealed record PlainRow(long Position, Guid StreamId, string Data);
}
