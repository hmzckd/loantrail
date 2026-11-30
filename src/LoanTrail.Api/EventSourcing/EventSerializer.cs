using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace LoanTrail.Api.EventSourcing;

public sealed class EventSerializer(EventTypeRegistry registry)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public string EventTypeOf(object @event) => registry.NameOf(@event.GetType());

    public int SchemaVersionOf(object @event) => registry.SchemaVersionOf(EventTypeOf(@event));

    public string SerializeData(object @event) => JsonSerializer.Serialize(@event, @event.GetType(), Options);

    public object DeserializeData(string eventType, int schemaVersion, string json)
    {
        var stored = JsonNode.Parse(json)?.AsObject()
            ?? throw new InvalidOperationException($"Event {eventType} has empty data.");
        var current = registry.UpcastToCurrent(eventType, schemaVersion, stored);
        return current.Deserialize(registry.TypeOf(eventType), Options)
            ?? throw new InvalidOperationException($"Event {eventType} has empty data.");
    }

    public string SerializeMetadata(EventMetadata metadata) => JsonSerializer.Serialize(metadata, Options);

    public EventMetadata DeserializeMetadata(string json) =>
        JsonSerializer.Deserialize<EventMetadata>(json, Options)
        ?? throw new InvalidOperationException("Event has empty metadata.");
}
