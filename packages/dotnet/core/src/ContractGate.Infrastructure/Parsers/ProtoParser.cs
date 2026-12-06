using System.Text.RegularExpressions;
using ContractGate.Application;
using ContractGate.Domain.Api;

namespace ContractGate.Infrastructure.Parsers;

/// <summary>
/// Adapter: protobuf (.proto, proto2 and proto3) to the normalized contract. A small
/// dependency-free parser for what matters to compatibility: package, messages (nested), enums,
/// fields (repeated, map, oneof) and services. Options, imports, reserved ranges and extensions are
/// skipped. Normalization matches the TypeScript and Python adapters.
/// </summary>
public sealed partial class ProtoParser : IContractParser
{
    private static readonly Dictionary<string, string> Scalars = new()
    {
        ["double"] = "number", ["float"] = "number",
        ["int32"] = "integer", ["int64"] = "integer", ["uint32"] = "integer", ["uint64"] = "integer",
        ["sint32"] = "integer", ["sint64"] = "integer", ["fixed32"] = "integer", ["fixed64"] = "integer",
        ["sfixed32"] = "integer", ["sfixed64"] = "integer",
        ["bool"] = "boolean", ["string"] = "string", ["bytes"] = "string",
    };

    public string Format => "proto";

    public bool CanParse(string fileName, string text) =>
        fileName.EndsWith(".proto", StringComparison.OrdinalIgnoreCase) || SyntaxLine().IsMatch(text);

    public ApiContract Parse(string text, string fileName = "")
    {
        var p = new ProtoReader(text);
        p.Parse();
        var operations = new Dictionary<string, Operation>();
        foreach (var svc in p.Services)
        {
            foreach (var rpc in svc.Rpcs)
            {
                var id = $"rpc {svc.FullName}/{rpc.Name}";
                var req = p.Resolve(rpc.Request, p.Package);
                var res = p.Resolve(rpc.Response, p.Package);
                if (req is null || res is null || !p.Messages.ContainsKey(req) || !p.Messages.ContainsKey(res))
                    throw new FormatException($"Cannot resolve the messages of {id}");
                operations[id] = new Operation(id, [],
                    new RequestBody(true, new Dictionary<string, SchemaNode?> { ["protobuf"] = Message(p, req, []) }),
                    new Dictionary<string, IReadOnlyDictionary<string, SchemaNode?>>
                    {
                        ["ok"] = new Dictionary<string, SchemaNode?> { ["protobuf"] = Message(p, res, []) },
                    });
            }
        }
        return new ApiContract("proto", p.Package, p.Package, operations);
    }

    private static SchemaNode Message(ProtoReader p, string fullName, IReadOnlyList<string> stack)
    {
        if (stack.Contains(fullName)) return new SchemaNode { Type = "object", Ref = fullName };
        var inner = new List<string>(stack) { fullName };
        var properties = new Dictionary<string, SchemaNode>();
        foreach (var f in p.Messages[fullName])
        {
            if (f.IsMap)
            {
                properties[f.Name] = new SchemaNode { Type = "object", FieldNumber = f.Number };
                continue;
            }
            var target = Scalars.ContainsKey(f.Type) ? null : p.Resolve(f.Type, fullName);
            SchemaNode node;
            if (target is not null && p.Messages.ContainsKey(target)) node = Message(p, target, inner);
            else if (target is not null && p.Enums.TryGetValue(target, out var values)) node = new SchemaNode { Type = "string", Enum = values, Ref = target };
            else node = new SchemaNode { Type = Scalars.GetValueOrDefault(f.Type, "string") };
            properties[f.Name] = f.Repeated
                ? new SchemaNode { Type = "array", Items = node, FieldNumber = f.Number }
                : node with { FieldNumber = f.Number };
        }
        return new SchemaNode { Type = "object", Properties = properties, Required = [], Ref = fullName };
    }

    [GeneratedRegex("^\\s*syntax\\s*=\\s*\"proto[23]\"", RegexOptions.Multiline)]
    private static partial Regex SyntaxLine();

    private sealed record ProtoField(string Name, string Type, int Number, bool Repeated, bool IsMap);
    private sealed record Rpc(string Name, string Request, string Response);
    private sealed record Service(string FullName, List<Rpc> Rpcs);

    private sealed partial class ProtoReader(string text)
    {
        private readonly List<string> _tokens = Tokenize(text);
        private int _i;

        public string Package { get; private set; } = string.Empty;
        public Dictionary<string, List<ProtoField>> Messages { get; } = new();
        public Dictionary<string, IReadOnlyList<string>> Enums { get; } = new();
        public List<Service> Services { get; } = [];

        private static List<string> Tokenize(string text) =>
            Token().Matches(text).Select(m => m.Value)
                .Where(t => !string.IsNullOrWhiteSpace(t) && !t.StartsWith("//", StringComparison.Ordinal) && !t.StartsWith("/*", StringComparison.Ordinal))
                .ToList();

        private string? Peek() => _i < _tokens.Count ? _tokens[_i] : null;
        private string Next() => _i < _tokens.Count ? _tokens[_i++] : throw new FormatException("Unexpected end of .proto file");

        private void Expect(string value)
        {
            var t = Next();
            if (t != value) throw new FormatException($"Expected \"{value}\" but found \"{t}\" in .proto file");
        }

        private void SkipStatement()
        {
            var depth = 0;
            while (true)
            {
                var t = Next();
                if (t == "{") depth++;
                else if (t == "}" && --depth == 0) return;
                else if (t == ";" && depth == 0) return;
            }
        }

        private void SkipOptions()
        {
            if (Peek() != "[") return;
            while (Next() != "]") { }
        }

        private static string Qualify(string scope, string name) => scope.Length == 0 ? name : $"{scope}.{name}";

        public void Parse()
        {
            while (Peek() is { } t)
            {
                switch (t)
                {
                    case "package": Next(); Package = Next(); Expect(";"); break;
                    case "message": Next(); Message(Package); break;
                    case "enum": Next(); Enum(Package); break;
                    case "service": Next(); ServiceBlock(); break;
                    case ";": Next(); break;
                    default: SkipStatement(); break; // syntax, edition, import, option, extend
                }
            }
        }

        private void Message(string scope)
        {
            var full = Qualify(scope, Next());
            var fields = new List<ProtoField>();
            Messages[full] = fields;
            Expect("{");
            while (Peek() is { } t && t != "}")
            {
                switch (t)
                {
                    case "message": Next(); Message(full); break;
                    case "enum": Next(); Enum(full); break;
                    case "oneof":
                        Next(); Next(); Expect("{");
                        while (Peek() != "}")
                        {
                            if (Peek() == "option") SkipStatement();
                            else fields.Add(Field());
                        }
                        Expect("}");
                        break;
                    case "option" or "reserved" or "extensions" or "extend": SkipStatement(); break;
                    case ";": Next(); break;
                    default: fields.Add(Field()); break;
                }
            }
            Expect("}");
        }

        private ProtoField Field()
        {
            var repeated = false;
            if (Peek() is "repeated" or "optional" or "required") repeated = Next() == "repeated";
            if (Peek() == "map")
            {
                Next(); Expect("<"); Next(); Expect(","); Next(); Expect(">");
                var mapName = Next();
                Expect("=");
                var mapNumber = int.Parse(Next());
                SkipOptions();
                Expect(";");
                return new ProtoField(mapName, "map", mapNumber, false, true);
            }
            var type = Next();
            var name = Next();
            Expect("=");
            var number = int.Parse(Next());
            SkipOptions();
            Expect(";");
            return new ProtoField(name, type, number, repeated, false);
        }

        private void Enum(string scope)
        {
            var full = Qualify(scope, Next());
            var values = new List<string>();
            Expect("{");
            while (Peek() is { } t && t != "}")
            {
                if (t is "option" or "reserved") SkipStatement();
                else if (t == ";") Next();
                else
                {
                    values.Add(Next());
                    Expect("=");
                    Next();
                    SkipOptions();
                    Expect(";");
                }
            }
            Expect("}");
            Enums[full] = values;
        }

        private void ServiceBlock()
        {
            var svc = new Service(Qualify(Package, Next()), []);
            Expect("{");
            while (Peek() is { } t && t != "}")
            {
                if (t == "rpc")
                {
                    Next();
                    var name = Next();
                    var request = RpcType();
                    Expect("returns");
                    var response = RpcType();
                    if (Peek() == "{") SkipStatement();
                    else Expect(";");
                    svc.Rpcs.Add(new Rpc(name, request, response));
                }
                else if (t == ";") Next();
                else SkipStatement();
            }
            Expect("}");
            Services.Add(svc);
        }

        private string RpcType()
        {
            Expect("(");
            if (Peek() == "stream") Next();
            var t = Next();
            Expect(")");
            return t;
        }

        /// <summary>Protobuf scoping: search from the innermost scope outwards.</summary>
        public string? Resolve(string name, string scope)
        {
            bool Known(string n) => Messages.ContainsKey(n) || Enums.ContainsKey(n);
            if (name.StartsWith('.')) return Known(name[1..]) ? name[1..] : null;
            var parts = scope.Length == 0 ? [] : scope.Split('.');
            for (var i = parts.Length; i >= 0; i--)
            {
                var candidate = string.Join('.', parts.Take(i).Append(name));
                if (Known(candidate)) return candidate;
            }
            return null;
        }

        [GeneratedRegex("""\s+|//[^\n]*|/\*.*?\*/|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|[A-Za-z_.][A-Za-z0-9_.]*|-?\d[\w.+-]*|.""", RegexOptions.Singleline)]
        private static partial Regex Token();
    }
}
