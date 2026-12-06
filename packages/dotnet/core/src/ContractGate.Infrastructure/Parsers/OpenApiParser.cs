using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ContractGate.Application;
using ContractGate.Domain.Api;

namespace ContractGate.Infrastructure.Parsers;

/// <summary>Adapter: OpenAPI 3.0 / 3.1 (JSON or YAML) to the normalized contract.</summary>
public sealed partial class OpenApiParser : IContractParser
{
    private static readonly string[] Methods = ["get", "put", "post", "delete", "options", "head", "patch", "trace"];
    private static readonly string[] ConstraintKeys = ["minLength", "maxLength", "minimum", "maximum", "minItems", "maxItems", "pattern"];

    public string Format => "openapi";

    public bool CanParse(string fileName, string text) =>
        !OtherExtensions().IsMatch(fileName) && OpenApiKey().IsMatch(text.Length > 4000 ? text[..4000] : text);

    public ApiContract Parse(string text, string fileName = "") =>
        FromDocument(StructuredText.Parse(text) as JsonObject ?? throw new FormatException("The OpenAPI document must be an object."));

    /// <summary>Normalizes an already parsed document, for example one generated in-process by Swashbuckle.</summary>
    public ApiContract FromDocument(JsonObject doc)
    {
        if (doc.ContainsKey("swagger")) throw new NotSupportedException("Swagger 2.0 documents are not supported; generate OpenAPI 3.x instead.");
        if (!doc.ContainsKey("openapi")) throw new FormatException("Not an OpenAPI document: the \"openapi\" field is missing.");
        var r = new RefResolver(doc);
        var operations = new Dictionary<string, Operation>();
        foreach (var (path, rawItem) in doc["paths"] as JsonObject ?? [])
        {
            var item = r.Deref(rawItem) as JsonObject ?? [];
            var shared = (item["parameters"] as JsonArray ?? []).Select(p => r.Deref(p) as JsonObject).OfType<JsonObject>().ToList();
            foreach (var method in Methods)
            {
                if (item[method] is not JsonObject op) continue;
                var id = $"{method.ToUpperInvariant()} {path}";
                operations[id] = BuildOperation(id, op, shared, r);
            }
        }
        var info = doc["info"] as JsonObject;
        return new ApiContract("openapi", Str(info?["title"]) ?? string.Empty, Str(info?["version"]) ?? string.Empty, operations);
    }

    private static Operation BuildOperation(string id, JsonObject op, List<JsonObject> shared, RefResolver r)
    {
        var parameters = new Dictionary<string, JsonObject>();
        foreach (var p in shared.Concat((op["parameters"] as JsonArray ?? []).Select(x => r.Deref(x) as JsonObject).OfType<JsonObject>()))
            parameters[$"{Str(p["in"])}:{Str(p["name"])}"] = p;
        var ps = parameters.Values.Select(p => new Parameter(
            Str(p["name"]) ?? string.Empty,
            Str(p["in"]) ?? string.Empty,
            p["required"]?.GetValue<bool>() == true || Str(p["in"]) == "path",
            p["schema"] is { } s ? r.Schema(s, []) : null)).ToList();

        RequestBody? body = null;
        if (op["requestBody"] is { } rb && r.Deref(rb) is JsonObject b)
            body = new RequestBody(b["required"]?.GetValue<bool>() == true, Content(b["content"] as JsonObject, r));

        var responses = new Dictionary<string, IReadOnlyDictionary<string, SchemaNode?>>();
        foreach (var (status, resp) in op["responses"] as JsonObject ?? [])
            responses[status] = Content((r.Deref(resp) as JsonObject)?["content"] as JsonObject, r);
        return new Operation(id, ps, body, responses);
    }

    private static IReadOnlyDictionary<string, SchemaNode?> Content(JsonObject? content, RefResolver r)
    {
        var map = new Dictionary<string, SchemaNode?>();
        foreach (var (media, m) in content ?? [])
            map[media] = (m as JsonObject)?["schema"] is { } s ? r.Schema(s, []) : null;
        return map;
    }

    internal static string? Str(JsonNode? n) => n switch
    {
        null => null,
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonValue v => v.ToJsonString(),
        _ => n.ToJsonString(),
    };

    [GeneratedRegex(@"\.(graphql|gql|proto)$", RegexOptions.IgnoreCase)]
    private static partial Regex OtherExtensions();

    [GeneratedRegex("[\"']?(openapi|swagger)[\"']?\\s*:")]
    private static partial Regex OpenApiKey();

    private sealed class RefResolver(JsonObject doc)
    {
        public JsonNode Pointer(string reference)
        {
            if (!reference.StartsWith("#/", StringComparison.Ordinal)) throw new NotSupportedException($"Only local references are supported: {reference}");
            JsonNode? cur = doc;
            foreach (var raw in reference[2..].Split('/'))
            {
                var part = raw.Replace("~1", "/").Replace("~0", "~");
                cur = (cur as JsonObject)?[part] ?? throw new FormatException($"Unresolvable reference {reference}");
            }
            return cur;
        }

        public JsonNode? Deref(JsonNode? node, HashSet<string>? seen = null)
        {
            if (node is JsonObject o && Str(o["$ref"]) is { } reference)
            {
                seen ??= [];
                if (!seen.Add(reference)) throw new FormatException($"Circular reference {reference}");
                return Deref(Pointer(reference), seen);
            }
            return node;
        }

        public SchemaNode Schema(JsonNode raw, IReadOnlyList<string> stack)
        {
            if (raw is not JsonObject o) return new SchemaNode();
            if (Str(o["$ref"]) is { } reference)
            {
                var name = reference.Split('/')[^1];
                if (stack.Contains(reference)) return new SchemaNode { Type = "object", Ref = name };
                var node = Schema(Pointer(reference), [.. stack, reference]);
                return node.Ref is null ? node with { Ref = name } : node;
            }

            if (o["allOf"] is JsonArray allOf)
            {
                string? type = null;
                var nullable = false;
                var props = new Dictionary<string, SchemaNode>();
                var required = new List<string>();
                foreach (var part in allOf)
                {
                    if (part is null) continue;
                    var s = Schema(part, stack);
                    type ??= s.Type;
                    foreach (var (k, v) in s.Properties ?? new Dictionary<string, SchemaNode>()) props[k] = v;
                    required.AddRange((s.Required ?? []).Where(x => !required.Contains(x)));
                    nullable |= s.Nullable;
                }
                var ownRaw = new JsonObject(o.Where(kv => kv.Key != "allOf").Select(kv => KeyValuePair.Create(kv.Key, kv.Value?.DeepClone())));
                var own = Schema(ownRaw, stack);
                foreach (var (k, v) in own.Properties ?? new Dictionary<string, SchemaNode>()) props[k] = v;
                required.AddRange((own.Required ?? []).Where(x => !required.Contains(x)));
                return own with
                {
                    Type = own.Type ?? type ?? (props.Count > 0 ? "object" : null),
                    Properties = props,
                    Required = required,
                    Nullable = own.Nullable || nullable,
                };
            }

            string? t = null;
            var isNullable = o["nullable"] is JsonValue nv && nv.TryGetValue<bool>(out var nb) && nb;
            switch (o["type"])
            {
                case JsonArray types:
                    var names = types.Select(Str).ToList();
                    isNullable |= names.Contains("null");
                    var rest = names.Where(n => n != "null").ToList();
                    t = rest.Count == 1 ? rest[0] : null;
                    break;
                case JsonNode single:
                    t = Str(single);
                    break;
            }
            if ((o["oneOf"] ?? o["anyOf"]) is JsonArray variants)
            {
                var nonNull = variants.Where(v => Str((v as JsonObject)?["type"]) != "null").ToList();
                if (nonNull.Count < variants.Count) isNullable = true;
                if (nonNull.Count == 1 && nonNull[0] is { } only)
                {
                    var inner = Schema(only, stack);
                    return inner with { Nullable = isNullable || inner.Nullable };
                }
            }
            if (t is null && o["properties"] is JsonObject) t = "object";

            IReadOnlyList<string>? enumValues = null;
            if (o["enum"] is JsonArray e)
            {
                if (e.Any(v => v is null)) isNullable = true;
                enumValues = e.Where(v => v is not null).Select(v => Str(v)!).ToList();
            }
            Dictionary<string, SchemaNode>? properties = null;
            List<string>? req = null;
            if (o["properties"] is JsonObject propsObj)
            {
                properties = propsObj.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => Schema(kv.Value!, stack));
                req = (o["required"] as JsonArray ?? []).Select(x => Str(x)!).ToList();
            }
            var constraints = new Dictionary<string, object>();
            foreach (var k in ConstraintKeys)
            {
                if (o[k] is not JsonValue cv) continue;
                constraints[k] = k == "pattern" ? Str(cv)! : double.Parse(cv.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);
            }
            return new SchemaNode
            {
                Type = t,
                Nullable = isNullable,
                Enum = enumValues,
                Properties = properties,
                Required = req,
                Items = o["items"] is { } items ? Schema(items, stack) : null,
                Constraints = constraints,
            };
        }
    }
}
