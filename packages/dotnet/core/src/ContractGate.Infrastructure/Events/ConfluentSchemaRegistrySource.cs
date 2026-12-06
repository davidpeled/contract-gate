using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ContractGate.Application;
using ContractGate.Domain.Events;
using ContractGate.Infrastructure.Parsers;

namespace ContractGate.Infrastructure.Events;

public sealed record ConfluentSchemaRegistryOptions
{
    public required string Url { get; init; }
    /// <summary>Basic auth, for example a Confluent Cloud API key and secret.</summary>
    public string? Username { get; init; }
    public string? Password { get; init; }
    /// <summary>Maps a subject to an event name, or null to skip it. Default: TopicNameStrategy.</summary>
    public Func<string, string?> SubjectToEvent { get; init; } = ConfluentSchemaRegistrySource.DefaultSubjectToEvent;
    /// <summary>Schema metadata property that holds the lifecycle status.</summary>
    public string StatusProperty { get; init; } = "contract-gate.status";
}

/// <summary>
/// Reads a Confluent (or API-compatible: Redpanda, Apicurio ccompat) schema registry as an event
/// registry. Each subject is an event, each subject version an event version. Typical use: the
/// registry is the published side (base), the repository's schema files are the head.
/// </summary>
public sealed class ConfluentSchemaRegistrySource(ConfluentSchemaRegistryOptions options, HttpClient? http = null) : IEventRegistrySource
{
    private readonly HttpClient _http = http ?? new HttpClient();
    private readonly string _baseUrl = options.Url.TrimEnd('/');

    public string Description => $"{_baseUrl} (Confluent Schema Registry)";

    public static string? DefaultSubjectToEvent(string subject) =>
        subject.EndsWith("-key", StringComparison.Ordinal) ? null
        : subject.EndsWith("-value", StringComparison.Ordinal) ? subject[..^"-value".Length] : subject;

    /// <summary>confluent:https://host, with SCHEMA_REGISTRY_USERNAME / SCHEMA_REGISTRY_PASSWORD from the environment.</summary>
    public static ConfluentSchemaRegistrySource FromLocation(string location, HttpClient? http = null) => new(new ConfluentSchemaRegistryOptions
    {
        Url = location["confluent:".Length..],
        Username = Environment.GetEnvironmentVariable("SCHEMA_REGISTRY_USERNAME"),
        Password = Environment.GetEnvironmentVariable("SCHEMA_REGISTRY_PASSWORD"),
    }, http);

    private async Task<JsonNode> GetAsync(string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _baseUrl + path);
        request.Headers.Accept.ParseAdd("application/vnd.schemaregistry.v1+json");
        request.Headers.Accept.ParseAdd("application/json");
        if (!string.IsNullOrEmpty(options.Username))
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.Username}:{options.Password}")));
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"Schema registry GET {path} failed with HTTP {(int)response.StatusCode}");
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false))!;
    }

    public async Task<EventRegistry> LoadAsync(CancellationToken cancellationToken = default)
    {
        var events = new Dictionary<string, List<EventVersion>>();
        var subjects = (await GetAsync("/subjects", cancellationToken).ConfigureAwait(false)).AsArray().Select(s => s!.GetValue<string>()).Order(StringComparer.Ordinal);
        foreach (var subject in subjects)
        {
            if (options.SubjectToEvent(subject) is not { } name) continue;
            if (!events.TryGetValue(name, out var list)) events[name] = list = [];
            var quoted = Uri.EscapeDataString(subject);
            foreach (var v in (await GetAsync($"/subjects/{quoted}/versions", cancellationToken).ConfigureAwait(false)).AsArray())
            {
                var version = v!.GetValue<int>();
                var entry = await GetAsync($"/subjects/{quoted}/versions/{version}", cancellationToken).ConfigureAwait(false);
                var schemaText = entry["schema"]!.GetValue<string>();
                var isProto = OpenApiParser.Str(entry["schemaType"]) == "PROTOBUF";
                JsonNode? schema = isProto ? JsonValue.Create(schemaText) : JsonNode.Parse(schemaText);
                var hashed = isProto ? schemaText : CanonicalJson.Serialize(schema);
                var status = OpenApiParser.Str(entry["metadata"]?["properties"]?[options.StatusProperty]) switch
                {
                    "deprecated" => VersionStatus.Deprecated,
                    "sunset" => VersionStatus.Sunset,
                    _ => VersionStatus.Active,
                };
                list.Add(new EventVersion(version, status, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashed))).ToLowerInvariant(), schema));
            }
        }
        return new EventRegistry(events.ToDictionary(kv => kv.Key, kv => new EventDefinition(kv.Key, kv.Value.OrderBy(x => x.Version).ToList())));
    }
}
