using System.Text.Json.Nodes;

namespace LoanTrail.Api.EventSourcing;

public sealed class EventTypeRegistry
{
    private readonly Dictionary<string, Type> typesByName = [];
    private readonly Dictionary<Type, string> namesByType = [];
    private readonly Dictionary<string, int> schemaVersionsByName = [];
    private readonly Dictionary<(string Name, int FromVersion), Func<JsonObject, JsonObject>> upcasters = [];

    public EventTypeRegistry Register<TEvent>(string name, int schemaVersion = 1)
    {
        typesByName.Add(name, typeof(TEvent));
        namesByType.Add(typeof(TEvent), name);
        schemaVersionsByName.Add(name, schemaVersion);
        return this;
    }

    public EventTypeRegistry Upcast(string name, int fromVersion, Func<JsonObject, JsonObject> upcaster)
    {
        upcasters.Add((name, fromVersion), upcaster);
        return this;
    }

    public int SchemaVersionOf(string name) =>
        schemaVersionsByName.TryGetValue(name, out var version)
            ? version
            : throw new InvalidOperationException($"Event name {name} is not registered.");

    public JsonObject UpcastToCurrent(string name, int schemaVersion, JsonObject data)
    {
        var current = SchemaVersionOf(name);
        if (schemaVersion > current)
        {
            throw new InvalidOperationException(
                $"{name} schema version {schemaVersion} was written by a newer version of this application.");
        }

        for (var version = schemaVersion; version < current; version++)
        {
            data = upcasters.TryGetValue((name, version), out var upcaster)
                ? upcaster(data)
                : throw new InvalidOperationException($"There is no upcaster for {name} from schema version {version}.");
        }

        return data;
    }

    public string NameOf(Type eventType) =>
        namesByType.TryGetValue(eventType, out var name)
            ? name
            : throw new InvalidOperationException($"Event type {eventType.Name} is not registered.");

    public Type TypeOf(string name) =>
        typesByName.TryGetValue(name, out var type)
            ? type
            : throw new InvalidOperationException($"Event name {name} is not registered.");
}
