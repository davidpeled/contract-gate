using System.Reflection;
using ContractGate.Domain.Events;

namespace ContractGate.Infrastructure.Events;

/// <summary>
/// Marks a handler class or method as consuming versions of an event:
/// <c>[ConsumesEvent("OrderPlaced", 1, 2)]</c>. Build the manifest from code with
/// <see cref="ConsumerManifestBuilder"/> so it can never drift from the real handlers.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class ConsumesEventAttribute(string eventName, params int[] versions) : Attribute
{
    public string EventName { get; } = eventName;
    public IReadOnlyList<int> Versions { get; } = versions;
}

/// <summary>
/// Marks a message type as a version of a registry event: <c>[EventContract("OrderPlaced", 2)]</c>.
/// Handler classes that implement a generic interface over such a type (for example
/// IConsumer&lt;OrderPlacedV2&gt; or INotificationHandler&lt;OrderPlacedV2&gt;) are detected automatically.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false)]
public sealed class EventContractAttribute(string eventName, int version) : Attribute
{
    public string EventName { get; } = eventName;
    public int Version { get; } = version;
}

public static class ConsumerManifestBuilder
{
    public static ConsumerManifest FromAssemblies(string service, params Assembly[] assemblies) =>
        FromTypes(service, assemblies.SelectMany(SafeTypes));

    public static ConsumerManifest FromTypes(string service, IEnumerable<Type> types)
    {
        var found = new SortedDictionary<string, SortedSet<int>>(StringComparer.Ordinal);
        void Add(string e, int v)
        {
            if (!found.TryGetValue(e, out var set)) found[e] = set = [];
            set.Add(v);
        }

        foreach (var type in types)
        {
            foreach (var a in type.GetCustomAttributes<ConsumesEventAttribute>()) foreach (var v in a.Versions) Add(a.EventName, v);
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                foreach (var a in m.GetCustomAttributes<ConsumesEventAttribute>()) foreach (var v in a.Versions) Add(a.EventName, v);
            if (type.IsAbstract || type.IsInterface) continue;
            foreach (var arg in type.GetInterfaces().Where(i => i.IsGenericType).SelectMany(i => i.GetGenericArguments()))
                if (arg.GetCustomAttribute<EventContractAttribute>() is { } c) Add(c.EventName, c.Version);
        }
        return new ConsumerManifest(service, found.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<int>)kv.Value.ToList()));
    }

    public static void Write(ConsumerManifest manifest, string path = "contract-gate.consumer.json") =>
        File.WriteAllText(path, ConsumerManifests.ToJson(manifest) + Environment.NewLine);

    private static IEnumerable<Type> SafeTypes(Assembly a)
    {
        try { return a.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types.OfType<Type>(); }
    }
}
