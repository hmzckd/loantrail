using System.Text.Json.Nodes;
using Dapper;
using LoanTrail.Api.EventSourcing;
using Npgsql;

namespace LoanTrail.Api.Privacy;

public sealed class ApplicantDataProtector(NationalIdIndex index, TimeProvider time) : IEventDataProtector
{
    public const string ProtectedEventType = "ApplicationStarted";
    private const string ApplicantField = "applicant";
    private const string ProtectedField = "protected";

    public async Task<string> ProtectAsync(
        NpgsqlTransaction transaction, Guid streamId, string eventType, string data, CancellationToken ct)
    {
        if (eventType != ProtectedEventType)
        {
            return data;
        }

        var json = JsonNode.Parse(data)!.AsObject();
        if (json[ApplicantField] is not JsonObject applicant || applicant.ContainsKey(ProtectedField))
        {
            return data;
        }

        var key = await KeyOfAsync(transaction, streamId, ct);
        if (applicant["nationalId"]?.GetValue<string>() is { } nationalId)
        {
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO privacy.applicant_index (national_id_hash, stream_id)
                VALUES (@Hash, @StreamId)
                ON CONFLICT DO NOTHING
                """,
                new { Hash = index.Hash(nationalId), StreamId = streamId },
                transaction,
                cancellationToken: ct));
        }

        json[ApplicantField] = new JsonObject
        {
            [ProtectedField] = PersonalDataCipher.Encrypt(key, streamId, applicant.ToJsonString()),
        };
        return json.ToJsonString();
    }

    public async Task<IReadOnlyList<string>> UnprotectAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, IReadOnlyList<EventPayload> events, CancellationToken ct)
    {
        var result = events.Select(e => e.Data).ToArray();
        var locked = new List<(int Index, Guid StreamId, JsonObject Json, string Ciphertext)>();
        for (var i = 0; i < events.Count; i++)
        {
            if (events[i].EventType != ProtectedEventType)
            {
                continue;
            }

            var json = JsonNode.Parse(events[i].Data)!.AsObject();
            if (json[ApplicantField] is JsonObject applicant && applicant[ProtectedField] is JsonValue ciphertext)
            {
                locked.Add((i, events[i].StreamId, json, ciphertext.GetValue<string>()));
            }
        }

        if (locked.Count == 0)
        {
            return result;
        }

        var keys = (await connection.QueryAsync<(Guid StreamId, byte[] Key)>(new CommandDefinition(
                "SELECT stream_id, key FROM privacy.data_keys WHERE stream_id = ANY(@StreamIds)",
                new { StreamIds = locked.Select(l => l.StreamId).Distinct().ToArray() },
                transaction,
                cancellationToken: ct)))
            .ToDictionary(k => k.StreamId, k => k.Key);

        foreach (var (i, streamId, json, ciphertext) in locked)
        {
            json[ApplicantField] = keys.TryGetValue(streamId, out var key)
                ? JsonNode.Parse(PersonalDataCipher.Decrypt(key, streamId, ciphertext))
                : null;
            result[i] = json.ToJsonString();
        }

        return result;
    }

    private async Task<byte[]> KeyOfAsync(NpgsqlTransaction transaction, Guid streamId, CancellationToken ct)
    {
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO privacy.data_keys (stream_id, key, created_at)
            VALUES (@StreamId, @Key, @Now)
            ON CONFLICT (stream_id) DO NOTHING
            """,
            new { StreamId = streamId, Key = PersonalDataCipher.NewKey(), Now = time.GetUtcNow() },
            transaction,
            cancellationToken: ct));
        return await transaction.Connection!.ExecuteScalarAsync<byte[]>(new CommandDefinition(
            "SELECT key FROM privacy.data_keys WHERE stream_id = @streamId",
            new { streamId },
            transaction,
            cancellationToken: ct)) ?? throw new InvalidOperationException($"No data key for {streamId}.");
    }
}
