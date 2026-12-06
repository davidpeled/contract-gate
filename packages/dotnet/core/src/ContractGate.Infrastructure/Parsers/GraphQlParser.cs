using System.Text.RegularExpressions;
using ContractGate.Application;
using ContractGate.Domain.Api;
using HotChocolate.Language;

namespace ContractGate.Infrastructure.Parsers;

/// <summary>
/// Adapter: GraphQL SDL to the normalized contract (same normalization as the TypeScript and Python
/// adapters). Each root field is an operation ("query order"), arguments are parameters and the
/// return type is the "graphql" response. Non-null maps to required / non-nullable.
/// </summary>
public sealed partial class GraphQlParser : IContractParser
{
    private static readonly Dictionary<string, string> Scalars = new()
    {
        ["Int"] = "integer", ["Float"] = "number", ["String"] = "string", ["ID"] = "string", ["Boolean"] = "boolean",
    };

    public string Format => "graphql";

    public bool CanParse(string fileName, string text) => GraphQlExtension().IsMatch(fileName);

    public ApiContract Parse(string text, string fileName = "")
    {
        var model = SchemaModel.Build(Utf8GraphQLParser.Parse(text));
        var operations = new Dictionary<string, Operation>();
        foreach (var (kind, rootName) in new[] { ("query", model.Query), ("mutation", model.Mutation), ("subscription", model.Subscription) })
        {
            if (rootName is null || !model.Fields.TryGetValue(rootName, out var fields)) continue;
            foreach (var f in fields)
            {
                var id = $"{kind} {f.Name}";
                var parameters = f.Arguments.Select(a => new Parameter(
                    a.Name, "argument", a.Type is NonNullTypeNode && !a.HasDefault, Node(model, a.Type, []))).ToList();
                operations[id] = new Operation(id, parameters, null, new Dictionary<string, IReadOnlyDictionary<string, SchemaNode?>>
                {
                    ["data"] = new Dictionary<string, SchemaNode?> { ["graphql"] = Node(model, f.Type, []) },
                });
            }
        }
        var version = model.Description is { } d && VersionText().Match(d) is { Success: true } m ? m.Groups[1].Value : string.Empty;
        return new ApiContract("graphql", string.Empty, version, operations);
    }

    private static SchemaNode Node(SchemaModel model, ITypeNode type, IReadOnlyList<string> stack)
    {
        var nullable = true;
        if (type is NonNullTypeNode nn)
        {
            nullable = false;
            type = nn.Type;
        }
        SchemaNode Base(SchemaNode n) => nullable ? n with { Nullable = true } : n;

        if (type is ListTypeNode list) return Base(new SchemaNode { Type = "array", Items = Node(model, list.Type, stack) });
        var name = ((NamedTypeNode)type).Name.Value;
        if (Scalars.TryGetValue(name, out var scalar)) return Base(new SchemaNode { Type = scalar });
        if (model.Enums.TryGetValue(name, out var values)) return Base(new SchemaNode { Type = "string", Enum = values, Ref = name });
        if (model.Unions.Contains(name)) return Base(new SchemaNode { Ref = name });
        if (!model.Fields.TryGetValue(name, out var fields)) return Base(new SchemaNode { Type = "string", Ref = name }); // custom scalar
        if (stack.Contains(name)) return Base(new SchemaNode { Type = "object", Ref = name });

        var inner = new List<string>(stack) { name };
        var properties = new Dictionary<string, SchemaNode>();
        var required = new List<string>();
        foreach (var f in fields)
        {
            properties[f.Name] = Node(model, f.Type, inner);
            if (f.Type is NonNullTypeNode) required.Add(f.Name);
        }
        return Base(new SchemaNode { Type = "object", Properties = properties, Required = required, Ref = name });
    }

    private sealed record Arg(string Name, ITypeNode Type, bool HasDefault);
    private sealed record Field(string Name, ITypeNode Type, IReadOnlyList<Arg> Arguments);

    /// <summary>The type system described by an SDL document, with extensions merged.</summary>
    private sealed class SchemaModel
    {
        public Dictionary<string, List<Field>> Fields { get; } = new();
        public Dictionary<string, IReadOnlyList<string>> Enums { get; } = new();
        public HashSet<string> Unions { get; } = [];
        public string? Query { get; private set; }
        public string? Mutation { get; private set; }
        public string? Subscription { get; private set; }
        public string? Description { get; private set; }

        public static SchemaModel Build(DocumentNode doc)
        {
            var m = new SchemaModel();
            var hasSchemaDefinition = false;
            foreach (var def in doc.Definitions)
            {
                switch (def)
                {
                    case SchemaDefinitionNode schema:
                        hasSchemaDefinition = true;
                        m.Description = schema.Description?.Value;
                        m.ApplyRoots(schema.OperationTypes);
                        break;
                    case SchemaExtensionNode ext:
                        m.ApplyRoots(ext.OperationTypes);
                        break;
                    case ObjectTypeDefinitionNode o:
                        m.AddFields(o.Name.Value, o.Fields.Select(Output));
                        break;
                    case InterfaceTypeDefinitionNode i:
                        m.AddFields(i.Name.Value, i.Fields.Select(Output));
                        break;
                    case InputObjectTypeDefinitionNode input:
                        m.AddFields(input.Name.Value, input.Fields.Select(Input));
                        break;
                    case EnumTypeDefinitionNode e:
                        m.Enums[e.Name.Value] = m.Enums.GetValueOrDefault(e.Name.Value, []).Concat(e.Values.Select(v => v.Name.Value)).ToList();
                        break;
                    case UnionTypeDefinitionNode u:
                        m.Unions.Add(u.Name.Value);
                        break;
                    case ObjectTypeExtensionNode o:
                        m.AddFields(o.Name.Value, o.Fields.Select(Output));
                        break;
                    case InterfaceTypeExtensionNode i:
                        m.AddFields(i.Name.Value, i.Fields.Select(Output));
                        break;
                    case InputObjectTypeExtensionNode input:
                        m.AddFields(input.Name.Value, input.Fields.Select(Input));
                        break;
                    case EnumTypeExtensionNode e:
                        m.Enums[e.Name.Value] = m.Enums.GetValueOrDefault(e.Name.Value, []).Concat(e.Values.Select(v => v.Name.Value)).ToList();
                        break;
                }
            }
            if (!hasSchemaDefinition)
            {
                m.Query ??= m.Fields.ContainsKey("Query") ? "Query" : null;
                m.Mutation ??= m.Fields.ContainsKey("Mutation") ? "Mutation" : null;
                m.Subscription ??= m.Fields.ContainsKey("Subscription") ? "Subscription" : null;
            }
            return m;
        }

        private static Field Output(FieldDefinitionNode f) =>
            new(f.Name.Value, f.Type, f.Arguments.Select(a => new Arg(a.Name.Value, a.Type, a.DefaultValue is not null)).ToList());

        private static Field Input(InputValueDefinitionNode f) => new(f.Name.Value, f.Type, []);

        private void AddFields(string type, IEnumerable<Field> fields)
        {
            if (!Fields.TryGetValue(type, out var list)) Fields[type] = list = [];
            list.AddRange(fields);
        }

        private void ApplyRoots(IEnumerable<OperationTypeDefinitionNode> roots)
        {
            foreach (var r in roots)
            {
                switch (r.Operation)
                {
                    case OperationType.Query: Query = r.Type.Name.Value; break;
                    case OperationType.Mutation: Mutation = r.Type.Name.Value; break;
                    case OperationType.Subscription: Subscription = r.Type.Name.Value; break;
                }
            }
        }
    }

    [GeneratedRegex(@"\.(graphql|gql|graphqls)$", RegexOptions.IgnoreCase)]
    private static partial Regex GraphQlExtension();

    [GeneratedRegex(@"version[:\s]+(\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex VersionText();
}
