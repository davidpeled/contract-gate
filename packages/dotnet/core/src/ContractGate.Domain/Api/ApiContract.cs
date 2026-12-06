namespace ContractGate.Domain.Api;

/// <summary>The normalized, source-independent shape of a value. Every adapter produces this model.</summary>
public sealed record SchemaNode
{
    /// <summary>object, array, string, integer, number, boolean. Null means any / not compared.</summary>
    public string? Type { get; init; }
    public bool Nullable { get; init; }
    public IReadOnlyList<string>? Enum { get; init; }
    public IReadOnlyDictionary<string, SchemaNode>? Properties { get; init; }
    public IReadOnlyList<string>? Required { get; init; }
    public SchemaNode? Items { get; init; }
    public IReadOnlyDictionary<string, object> Constraints { get; init; } = new Dictionary<string, object>();
    public string? Ref { get; init; }
    public int? FieldNumber { get; init; }

    public static readonly string[] UpperBounds = ["maxLength", "maximum", "maxItems"];
    public static readonly string[] LowerBounds = ["minLength", "minimum", "minItems"];
}

public sealed record Parameter(string Name, string In, bool Required, SchemaNode? Schema);

public sealed record RequestBody(bool Required, IReadOnlyDictionary<string, SchemaNode?> Content);

public sealed record Operation(
    string Id,
    IReadOnlyList<Parameter> Parameters,
    RequestBody? RequestBody,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, SchemaNode?>> Responses);

/// <summary>Aggregate root of the API side: the normalized contract of one service.</summary>
public sealed record ApiContract(string Format, string Title, string Version, IReadOnlyDictionary<string, Operation> Operations);
