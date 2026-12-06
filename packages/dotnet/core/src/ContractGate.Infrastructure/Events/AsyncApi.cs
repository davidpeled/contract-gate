using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ContractGate.Application;
using ContractGate.Domain.Events;
using ContractGate.Infrastructure.Files;
using ContractGate.Infrastructure.Parsers;

namespace ContractGate.Infrastructure.Events;

/// <summary>
/// AsyncAPI 2.x / 3.x support for the event gate. Message identity: x-event-name / x-event-version,
/// otherwise the message key (OrderPlacedV2, OrderPlaced.v2 -> OrderPlaced v2; no suffix -> v1).
/// Status: x-status, otherwise deprecated: true -> deprecated.
/// </summary>
public sealed partial class AsyncApiDocument
{
    private readonly JsonObject _doc;

    public AsyncApiDocument(JsonNode? doc)
    {
        if (doc is not JsonObject o || OpenApiParser.Str(o["asyncapi"]) is null)
            throw new FormatException("Not an AsyncAPI document: the \"asyncapi\" field is missing.");
        _doc = o;
    }

    public static AsyncApiDocument Parse(string text) => new(StructuredText.Parse(text));

    public JsonObject Root => _doc;
    public int MajorVersion => int.Parse(OpenApiParser.Str(_doc["asyncapi"])!.Split('.')[0]);

    public JsonNode Pointer(string reference)
    {
        if (!reference.StartsWith("#/", StringComparison.Ordinal)) throw new NotSupportedException($"Only local references are supported: {reference}");
        JsonNode? cur = _doc;
        foreach (var raw in reference[2..].Split('/'))
            cur = (cur as JsonObject)?[raw.Replace("~1", "/").Replace("~0", "~")] ?? throw new FormatException($"Unresolvable reference {reference}");
        return cur;
    }

    /// <summary>Follows a $ref chain; the name is the last segment of the last reference followed.</summary>
    public (JsonObject Node, string Name) Follow(JsonNode? node, string fallback)
    {
        var name = fallback;
        var seen = new HashSet<string>();
        while (node is JsonObject o && OpenApiParser.Str(o["$ref"]) is { } reference)
        {
            if (!seen.Add(reference)) throw new FormatException($"Circular reference {reference}");
            name = reference.Split('/')[^1];
            node = Pointer(reference);
        }
        return (node as JsonObject ?? [], name);
    }

    /// <summary>Inlines local $refs (recursion stays a $ref) so a payload hashes the same wherever it lives.</summary>
    public JsonNode? Inline(JsonNode? node, IReadOnlyList<string>? stack = null)
    {
        stack ??= [];
        switch (node)
        {
            case JsonArray a:
                return new JsonArray(a.Select(x => Inline(x, stack)).ToArray());
            case JsonObject o when OpenApiParser.Str(o["$ref"]) is { } reference:
                return stack.Contains(reference) ? new JsonObject { ["$ref"] = reference } : Inline(Pointer(reference), [.. stack, reference]);
            case JsonObject o:
                return new JsonObject(o.Select(kv => KeyValuePair.Create(kv.Key, Inline(kv.Value, stack))));
            default:
                return node?.DeepClone();
        }
    }

    public static (string Event, int Version, VersionStatus Status) Identity(JsonObject message, string name)
    {
        var m = Suffix().Match(name);
        var evt = OpenApiParser.Str(message["x-event-name"]) ?? (m.Success ? m.Groups[1].Value : name);
        var version = OpenApiParser.Str(message["x-event-version"]) is { } v ? int.Parse(v) : m.Success ? int.Parse(m.Groups[2].Value) : 1;
        var status = OpenApiParser.Str(message["x-status"]) switch
        {
            "deprecated" => VersionStatus.Deprecated,
            "sunset" => VersionStatus.Sunset,
            "active" => VersionStatus.Active,
            null => message["deprecated"] is JsonValue d && d.TryGetValue<bool>(out var b) && b ? VersionStatus.Deprecated : VersionStatus.Active,
            var other => throw new FormatException($"Unknown x-status \"{other}\"."),
        };
        return (evt, version, status);
    }

    public IReadOnlyList<(string Name, JsonObject Message)> Messages()
    {
        var output = new List<(string, JsonObject)>();
        foreach (var (key, msg) in Obj(Obj(_doc["components"])["messages"])) output.Add(Named(msg, key));
        foreach (var (channelKey, channel) in Obj(_doc["channels"]))
        {
            if (MajorVersion >= 3)
                foreach (var (key, msg) in Obj(Obj(channel)["messages"])) output.Add(Named(msg, key));
            else
                foreach (var op in new[] { "publish", "subscribe" }) output.AddRange(V2Messages(Obj(Obj(channel)[op])["message"], channelKey));
        }
        return output;
    }

    /// <summary>v3: operations with action "receive". v2: "publish" operations (the application receives).</summary>
    public IReadOnlyList<(string Name, JsonObject Message)> ReceivedMessages()
    {
        var output = new List<(string, JsonObject)>();
        if (MajorVersion >= 3)
        {
            foreach (var (_, opNode) in Obj(_doc["operations"]))
            {
                var op = Obj(opNode);
                if (OpenApiParser.Str(op["action"]) != "receive") continue;
                if (op["messages"] is JsonArray refs && refs.Count > 0)
                    output.AddRange(refs.Select(r => Named(r, "message")));
                else
                    foreach (var (key, msg) in Obj(Follow(op["channel"], "channel").Node["messages"])) output.Add(Named(msg, key));
            }
        }
        else
        {
            foreach (var (channelKey, channel) in Obj(_doc["channels"]))
                output.AddRange(V2Messages(Obj(Obj(channel)["publish"])["message"], channelKey));
        }
        return output;
    }

    private (string, JsonObject) Named(JsonNode? node, string key)
    {
        var (message, name) = Follow(node, key);
        return (name, message);
    }

    private List<(string, JsonObject)> V2Messages(JsonNode? message, string channelKey)
    {
        var output = new List<(string, JsonObject)>();
        if (message is not JsonObject m) return output;
        var list = m["oneOf"] is JsonArray oneOf ? oneOf.ToList() : [m];
        foreach (var item in list)
        {
            var (node, name) = Follow(item, channelKey);
            if (item is JsonObject io && io["$ref"] is null) name = OpenApiParser.Str(node["name"]) ?? OpenApiParser.Str(node["messageId"]) ?? channelKey;
            output.Add((name, node));
        }
        return output;
    }

    private static JsonObject Obj(JsonNode? n) => n as JsonObject ?? [];

    [GeneratedRegex(@"^(.*?)[._-]?[vV](\d+)$")]
    private static partial Regex Suffix();

    public static bool IsAsyncApiFile(string path)
    {
        var p = path.Replace('\\', '/').ToLowerInvariant();
        return (p.EndsWith(".yaml", StringComparison.Ordinal) || p.EndsWith(".yml", StringComparison.Ordinal) || p.EndsWith(".json", StringComparison.Ordinal))
            && !p.EndsWith(".consumer.json", StringComparison.Ordinal) && !p.EndsWith("/event.json", StringComparison.Ordinal) && p != "event.json";
    }

    /// <summary>Derives a consumer manifest from the messages an AsyncAPI document receives.</summary>
    public static ConsumerManifest ToConsumerManifest(string text, string origin = "AsyncAPI document")
    {
        var doc = Parse(text);
        var info = Obj(doc._doc["info"]);
        var service = OpenApiParser.Str(info["x-service"]) ?? OpenApiParser.Str(info["title"])
            ?? throw new FormatException($"{origin}: info.title or info.x-service is required to name the consumer.");
        var found = new SortedDictionary<string, SortedSet<int>>(StringComparer.Ordinal);
        foreach (var (name, message) in doc.ReceivedMessages())
        {
            var (evt, version, _) = Identity(message, name);
            if (!found.TryGetValue(evt, out var set)) found[evt] = set = [];
            set.Add(version);
        }
        return new ConsumerManifest(service, found.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<int>)kv.Value.ToList()));
    }
}

/// <summary>Uses an AsyncAPI document (for example the producer's spec) as the event registry.</summary>
public sealed class AsyncApiEventRegistrySource(IFileTree tree, string path) : IEventRegistrySource
{
    public string Description => $"{path} ({tree.Label}, AsyncAPI)";

    public async Task<EventRegistry> LoadAsync(CancellationToken cancellationToken = default)
    {
        var text = await tree.ReadAsync(path, cancellationToken).ConfigureAwait(false) ?? throw new FileNotFoundException($"AsyncAPI document not found: {Description}");
        var doc = AsyncApiDocument.Parse(text);
        var events = new Dictionary<string, List<EventVersion>>();
        foreach (var (name, message) in doc.Messages())
        {
            var (evt, version, status) = AsyncApiDocument.Identity(message, name);
            if (!events.TryGetValue(evt, out var versions)) events[evt] = versions = [];
            if (versions.Any(v => v.Version == version)) continue;
            var schema = message.ContainsKey("payload") ? doc.Inline(message["payload"]) : null;
            var hash = schema is null ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalJson.Serialize(schema)))).ToLowerInvariant();
            versions.Add(new EventVersion(version, status, hash, schema));
        }
        return new EventRegistry(events.ToDictionary(kv => kv.Key, kv => new EventDefinition(kv.Key, kv.Value.OrderBy(v => v.Version).ToList())));
    }
}

public static class EventRegistryLocations
{
    /// <summary>A schema directory (JSON Schema or Avro) or an AsyncAPI document.</summary>
    public static IEventRegistrySource For(IFileTree tree, string path) =>
        AsyncApiDocument.IsAsyncApiFile(path) ? new AsyncApiEventRegistrySource(tree, path) : new FileEventRegistrySource(tree, path);

    /// <summary>Directory, AsyncAPI document, git:REF:&lt;either&gt;, or confluent:https://&lt;schema registry&gt;.</summary>
    public static IEventRegistrySource FromLocation(string location)
    {
        if (location.StartsWith("confluent:", StringComparison.Ordinal)) return ConfluentSchemaRegistrySource.FromLocation(location);
        var (tree, path) = Locations.Resolve(location);
        return For(tree, path);
    }
}
