using Dapper;
using LoanTrail.Api.EventSourcing;
using LoanTrail.Domain;
using Npgsql;

namespace LoanTrail.Api.Privacy;

public sealed class PersonalDataEraser(
    NpgsqlDataSource dataSource, EventStore store, NationalIdIndex index, ILogger<PersonalDataEraser> logger)
{
    public const string Actor = "system:privacy";

    public async Task<IReadOnlyList<Guid>> EraseAsync(string? nationalId, EventMetadata metadata, CancellationToken ct)
    {
        if (!NationalId.IsValid(nationalId))
        {
            throw new InvalidInputException("INVALID_NATIONAL_ID", "The national identity number is not valid.");
        }

        var hash = index.Hash(nationalId!);
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var applicationIds = (await connection.QueryAsync<Guid>(new CommandDefinition(
            """
            SELECT stream_id
            FROM privacy.applicant_index
            WHERE national_id_hash = @hash
            ORDER BY stream_id
            FOR UPDATE
            """,
            new { hash },
            transaction,
            cancellationToken: ct))).ToList();

        foreach (var applicationId in applicationIds)
        {
            var history = await store.ReadStreamAsync(transaction, applicationId, ct);
            var state = LoanApplication.Fold(history.Select(e => (LoanEvent)e.Data));
            var erased = LoanApplication.Decide(new ErasePersonalData(), state);
            await store.AppendAsync(transaction, applicationId, history[^1].Version, erased, metadata, ct);
        }

        await connection.ExecuteAsync(new CommandDefinition(
            """
            DELETE FROM privacy.data_keys WHERE stream_id = ANY(@ApplicationIds);
            DELETE FROM privacy.applicant_index WHERE national_id_hash = @Hash;
            """,
            new { ApplicationIds = applicationIds.ToArray(), Hash = hash },
            transaction,
            cancellationToken: ct));

        await transaction.CommitAsync(ct);
        logger.LogInformation("Erased the personal data of {Count} applications", applicationIds.Count);
        return applicationIds;
    }
}
