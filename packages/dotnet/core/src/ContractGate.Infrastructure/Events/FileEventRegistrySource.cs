using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ContractGate.Application;
using ContractGate.Domain.Events;
using ContractGate.Infrastructure.Files;
using ContractGate.Infrastructure.Parsers;

namespace ContractGate.Infrastructure.Events;

/// <summary>Loads &lt;dir&gt;/&lt;EventName&gt;/v&lt;N&gt;.schema.json (JSON Schema, JSON or YAML) or v&lt;N&gt;.avsc (Avro), plus an optional event.json with statuses.</summary>
public sealed partial class FileEventRegistrySource(IFileTree tree, string directory) : IEventRegistrySource
{
    public static FileEventRegistrySource FromLocation(string location)
    {
        var (tree, dir) = Locations.Resolve(location);
        return new FileEventRegistrySource(tree, dir);
    }

    public string Description => $"{directory} ({tree.Label})";

    public async Task<EventRegistry> LoadAsync(CancellationToken cancellationToken = default)
    {
        var prefix = directory.Replace('\\', '/');
        if (prefix.StartsWith("./", StringComparison.Ordinal)) prefix = prefix[2..];
        prefix = prefix.TrimEnd('/');
        if (prefix == ".") prefix = string.Empty;
        var byEvent = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var f in await tree.ListAsync(directory, cancellationToken).ConfigureAwait(false))
        {
            var rel = prefix.Length == 0 ? f : f[(prefix.Length + 1)..];
            var parts = rel.Split('/');
            if (parts.Length != 2) continue;
            if (!byEvent.TryGetValue(parts[0], out var list)) byEvent[parts[0]] = list = [];
            list.Add(parts[1]);
        }

        var events = new Dictionary<string, EventDefinition>();
        foreach (var (folder, names) in byEvent)
        {
            JsonObject? meta = null;
            if (names.Contains("event.json"))
                meta = JsonNode.Parse(await tree.ReadAsync(Join(prefix, folder, "event.json"), cancellationToken).ConfigureAwait(false) ?? "{}") as JsonObject;
            var name = OpenApiParser.Str(meta?["name"]) ?? folder;
            var versions = new Dictionary<int, EventVersion>();
            foreach (var (v, info) in meta?["versions"] as JsonObject ?? [])
            {
                var version = int.Parse(v);
                versions[version] = new EventVersion(version, ParseStatus(OpenApiParser.Str((info as JsonObject)?["status"])));
            }
            foreach (var file in names)
            {
                var m = SchemaFile().Match(file);
                if (!m.Success) continue;
                var version = int.Parse(m.Groups[1].Value);
                var schema = StructuredText.Parse(await tree.ReadAsync(Join(prefix, folder, file), cancellationToken).ConfigureAwait(false) ?? "null");
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalJson.Serialize(schema)))).ToLowerInvariant();
                var status = versions.TryGetValue(version, out var existing) ? existing.Status : VersionStatus.Active;
                versions[version] = new EventVersion(version, status, hash, schema);
            }
            events[name] = new EventDefinition(name, versions.Values.OrderBy(v => v.Version).ToList());
        }
        return new EventRegistry(events);
    }

    private static string Join(string prefix, string folder, string file) => prefix.Length == 0 ? $"{folder}/{file}" : $"{prefix}/{folder}/{file}";

    private static VersionStatus ParseStatus(string? s) => s switch
    {
        null or "active" => VersionStatus.Active,
        "deprecated" => VersionStatus.Deprecated,
        "sunset" => VersionStatus.Sunset,
        _ => throw new FormatException($"Unknown version status \"{s}\"."),
    };

    [GeneratedRegex(@"^v(\d+)\.(schema\.(json|ya?ml)|avsc)$")]
    private static partial Regex SchemaFile();

    /// <summary>Every (event, version, status, example payload) in the registry, for consumer contract tests.</summary>
    public static IEnumerable<(string Event, int Version, VersionStatus Status, JsonNode? Payload)> Examples(EventRegistry registry) =>
        from def in registry.Events.Values
        from v in def.Versions
        from example in (v.Schema as JsonObject)?["examples"] as JsonArray ?? []
        select (def.Name, v.Version, v.Status, example);
}

/// <summary>*.consumer.json files or AsyncAPI documents of consumers; directories are scanned for both.</summary>
public sealed class FileConsumerManifestSource(IEnumerable<string> locations) : IConsumerManifestSource
{
    public async Task<IReadOnlyList<ConsumerManifest>> LoadAsync(CancellationToken cancellationToken = default)
    {
        var output = new List<ConsumerManifest>();
        foreach (var loc in locations)
        {
            string[] files = Directory.Exists(loc)
                ? Directory.GetFiles(loc).Where(f => f.EndsWith(".consumer.json", StringComparison.Ordinal) || System.Text.RegularExpressions.Regex.IsMatch(f, @"\.asyncapi\.(ya?ml|json)$"))
                    .OrderBy(f => f, StringComparer.Ordinal).ToArray()
                : File.Exists(loc) ? [loc] : throw new FileNotFoundException($"Consumer manifest not found: {loc}");
            foreach (var f in files)
            {
                var text = await File.ReadAllTextAsync(f, cancellationToken).ConfigureAwait(false);
                output.Add(AsyncApiDocument.IsAsyncApiFile(f) ? AsyncApiDocument.ToConsumerManifest(text, f) : ConsumerManifests.Parse(text, f));
            }
        }
        return output;
    }
}

public static class ConsumerManifests
{
    public static ConsumerManifest Parse(string json, string origin = "manifest")
    {
        if (JsonNode.Parse(json) is not JsonObject o || OpenApiParser.Str(o["service"]) is not { } service || o["consumes"] is not JsonObject consumes)
            throw new FormatException($"{origin}: a consumer manifest needs \"service\" and \"consumes\".");
        var map = new Dictionary<string, IReadOnlyList<int>>();
        foreach (var (evt, versions) in consumes)
        {
            if (versions is not JsonArray arr || arr.Any(v => v is not JsonValue jv || !jv.TryGetValue<int>(out _)))
                throw new FormatException($"{origin}: consumes.{evt} must be an array of integers.");
            map[evt] = arr.Select(v => v!.GetValue<int>()).ToList();
        }
        return new ConsumerManifest(service, map);
    }

    public static string ToJson(ConsumerManifest manifest)
    {
        var consumes = new JsonObject(manifest.Consumes.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)new JsonArray(kv.Value.Order().Select(v => (JsonNode?)JsonValue.Create(v)).ToArray()))));
        return new JsonObject { ["service"] = manifest.Service, ["consumes"] = consumes }.ToJsonString(new() { WriteIndented = true });
    }
}
