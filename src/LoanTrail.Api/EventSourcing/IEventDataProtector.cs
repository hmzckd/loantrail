using Npgsql;

namespace LoanTrail.Api.EventSourcing;

public sealed record EventPayload(Guid StreamId, string EventType, string Data);

public interface IEventDataProtector
{
    Task<string> ProtectAsync(
        NpgsqlTransaction transaction, Guid streamId, string eventType, string data, CancellationToken ct);

    Task<IReadOnlyList<string>> UnprotectAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, IReadOnlyList<EventPayload> events, CancellationToken ct);
}

public sealed class NoDataProtection : IEventDataProtector
{
    public static readonly NoDataProtection Instance = new();

    public Task<string> ProtectAsync(
        NpgsqlTransaction transaction, Guid streamId, string eventType, string data, CancellationToken ct) =>
        Task.FromResult(data);

    public Task<IReadOnlyList<string>> UnprotectAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, IReadOnlyList<EventPayload> events, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<string>>(events.Select(e => e.Data).ToList());
}
