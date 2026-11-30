namespace LoanTrail.Api.EventSourcing;

public sealed class EventTypeRegistry
{
    private readonly Dictionary<string, Type> typesByName = [];
    private readonly Dictionary<Type, string> namesByType = [];

    public EventTypeRegistry Register<TEvent>(string name)
    {
        typesByName.Add(name, typeof(TEvent));
        namesByType.Add(typeof(TEvent), name);
        return this;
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
