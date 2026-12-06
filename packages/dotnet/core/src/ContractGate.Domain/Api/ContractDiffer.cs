using System.Globalization;

namespace ContractGate.Domain.Api;

/// <summary>
/// Domain service that classifies every difference between two normalized contracts.
/// It knows nothing about OpenAPI, GraphQL or protobuf: adapters normalize first.
/// </summary>
public sealed class ContractDiffer
{
    private enum Direction { Request, Response }

    public IReadOnlyList<Change> Diff(ApiContract @base, ApiContract head)
    {
        var changes = new List<Change>();
        void Add(string rule, Severity s, string loc, string msg) => changes.Add(new Change(rule, s, loc, msg));

        foreach (var id in @base.Operations.Keys)
            if (!head.Operations.ContainsKey(id)) Add("API001", Severity.Breaking, id, $"Operation {id} was removed.");
        foreach (var id in head.Operations.Keys)
            if (!@base.Operations.ContainsKey(id)) Add("API020", Severity.Info, id, $"Operation {id} was added.");
        foreach (var (id, b) in @base.Operations)
            if (head.Operations.TryGetValue(id, out var h)) DiffOperation(b, h, Add);
        return changes;
    }

    private void DiffOperation(Operation b, Operation h, Action<string, Severity, string, string> add)
    {
        static string Key(Parameter p) => $"{p.In}:{p.Name}";
        var bp = new Dictionary<string, Parameter>();
        foreach (var p in b.Parameters) bp[Key(p)] = p;
        var hp = new Dictionary<string, Parameter>();
        foreach (var p in h.Parameters) hp[Key(p)] = p;

        foreach (var (k, p) in bp)
            if (!hp.ContainsKey(k)) add("API006", Severity.Warning, $"{b.Id} parameter {k}", $"Parameter {p.Name} was removed.");
        foreach (var (k, p) in hp)
        {
            if (bp.ContainsKey(k)) continue;
            if (p.Required) add("API004", Severity.Breaking, $"{b.Id} parameter {k}", $"Required parameter {p.Name} was added.");
            else add("API008", Severity.Info, $"{b.Id} parameter {k}", $"Optional parameter {p.Name} was added.");
        }
        foreach (var (k, bParam) in bp)
        {
            if (!hp.TryGetValue(k, out var hParam)) continue;
            var loc = $"{b.Id} parameter {k}";
            if (!bParam.Required && hParam.Required) add("API005", Severity.Breaking, loc, $"Parameter {bParam.Name} became required.");
            DiffSchema(bParam.Schema, hParam.Schema, loc, Direction.Request, add);
        }

        if (h.RequestBody is { Required: true } && b.RequestBody is not { Required: true })
            add("API007", Severity.Breaking, $"{b.Id} request body", "The request body became required.");
        if (b.RequestBody is not null && h.RequestBody is not null)
            DiffContent(b.RequestBody.Content, h.RequestBody.Content, $"{b.Id} request body", Direction.Request, add);

        foreach (var status in b.Responses.Keys)
            if (!h.Responses.ContainsKey(status)) add("API002", Severity.Breaking, $"{b.Id} response {status}", $"Response status {status} was removed.");
        foreach (var status in h.Responses.Keys)
            if (!b.Responses.ContainsKey(status)) add("API003", Severity.Warning, $"{b.Id} response {status}", $"Response status {status} was added.");
        foreach (var (status, content) in b.Responses)
            if (h.Responses.TryGetValue(status, out var hc)) DiffContent(content, hc, $"{b.Id} response {status}", Direction.Response, add);
    }

    private void DiffContent(IReadOnlyDictionary<string, SchemaNode?> b, IReadOnlyDictionary<string, SchemaNode?> h, string loc, Direction dir, Action<string, Severity, string, string> add)
    {
        foreach (var media in b.Keys)
            if (!h.ContainsKey(media)) add("API021", Severity.Breaking, $"{loc} {media}", $"Media type {media} was removed.");
        foreach (var (media, schema) in b)
            if (h.TryGetValue(media, out var hs)) DiffSchema(schema, hs, $"{loc} {media}", dir, add);
    }

    private void DiffSchema(SchemaNode? b, SchemaNode? h, string loc, Direction dir, Action<string, Severity, string, string> add)
    {
        if (b is null || h is null) return;
        var d = dir == Direction.Request ? "request" : "response";

        if (b.Type is not null && h.Type is not null && b.Type != h.Type)
        {
            var widening = b.Type == "integer" && h.Type == "number";
            var narrowing = b.Type == "number" && h.Type == "integer";
            var safe = (dir == Direction.Request && widening) || (dir == Direction.Response && narrowing);
            add("API011", safe ? Severity.Info : Severity.Breaking, loc, $"Type changed from {b.Type} to {h.Type} in the {d}.");
            return;
        }
        if (b.FieldNumber is not null && h.FieldNumber is not null && b.FieldNumber != h.FieldNumber)
            add("API030", Severity.Breaking, loc, $"Field number changed from {b.FieldNumber} to {h.FieldNumber}.");
        if (dir == Direction.Request && b.Nullable && !h.Nullable) add("API016", Severity.Breaking, loc, "The request no longer accepts null.");
        if (dir == Direction.Response && !b.Nullable && h.Nullable) add("API016", Severity.Breaking, loc, "The response can now return null.");

        DiffEnum(b, h, loc, dir, add);
        DiffConstraints(b, h, loc, dir, add);
        DiffProperties(b, h, loc, dir, d, add);
        if (b.Items is not null && h.Items is not null) DiffSchema(b.Items, h.Items, $"{loc}[]", dir, add);
    }

    private static void DiffEnum(SchemaNode b, SchemaNode h, string loc, Direction dir, Action<string, Severity, string, string> add)
    {
        if (b.Enum is not null && h.Enum is not null)
        {
            var removed = b.Enum.Where(v => !h.Enum.Contains(v)).ToList();
            var added = h.Enum.Where(v => !b.Enum.Contains(v)).ToList();
            if (dir == Direction.Request && removed.Count > 0) add("API014", Severity.Breaking, loc, $"Accepted enum values removed: {string.Join(", ", removed)}.");
            if (dir == Direction.Response && added.Count > 0) add("API014", Severity.Warning, loc, $"New enum values may be returned: {string.Join(", ", added)}.");
        }
        else if (b.Enum is null && h.Enum is not null && dir == Direction.Request)
            add("API014", Severity.Breaking, loc, "The request value is now restricted to an enum.");
        else if (b.Enum is not null && h.Enum is null && dir == Direction.Response)
            add("API014", Severity.Warning, loc, "The response value is no longer restricted to an enum.");
    }

    private static double? Num(IReadOnlyDictionary<string, object> c, string key) =>
        c.TryGetValue(key, out var v) ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : null;

    private static void DiffConstraints(SchemaNode b, SchemaNode h, string loc, Direction dir, Action<string, Severity, string, string> add)
    {
        foreach (var k in SchemaNode.UpperBounds)
        {
            var bv = Num(b.Constraints, k);
            var hv = Num(h.Constraints, k);
            if (dir == Direction.Request && hv is not null && (bv is null || hv < bv)) add("API015", Severity.Breaking, loc, $"{k} narrowed from {bv?.ToString() ?? "none"} to {hv}.");
            if (dir == Direction.Response && bv is not null && (hv is null || hv > bv)) add("API015", Severity.Warning, loc, $"{k} widened from {bv} to {hv?.ToString() ?? "none"}.");
        }
        foreach (var k in SchemaNode.LowerBounds)
        {
            var bv = Num(b.Constraints, k);
            var hv = Num(h.Constraints, k);
            if (dir == Direction.Request && hv is not null && (bv is null || hv > bv)) add("API015", Severity.Breaking, loc, $"{k} narrowed from {bv?.ToString() ?? "none"} to {hv}.");
            if (dir == Direction.Response && bv is not null && (hv is null || hv < bv)) add("API015", Severity.Warning, loc, $"{k} widened from {bv} to {hv?.ToString() ?? "none"}.");
        }
        h.Constraints.TryGetValue("pattern", out var hp);
        b.Constraints.TryGetValue("pattern", out var bp);
        if (dir == Direction.Request && hp is not null && !Equals(hp, bp)) add("API015", Severity.Breaking, loc, $"pattern changed to {hp}.");
    }

    private void DiffProperties(SchemaNode b, SchemaNode h, string loc, Direction dir, string d, Action<string, Severity, string, string> add)
    {
        var bp = b.Properties ?? new Dictionary<string, SchemaNode>();
        var hp = h.Properties ?? new Dictionary<string, SchemaNode>();
        var bReq = new HashSet<string>(b.Required ?? []);
        var hReq = new HashSet<string>(h.Required ?? []);

        foreach (var name in bp.Keys)
            if (!hp.ContainsKey(name))
                add("API010", dir == Direction.Response ? Severity.Breaking : Severity.Warning, $"{loc}.{name}", $"Property {name} was removed from the {d}.");
        foreach (var name in hp.Keys)
        {
            if (bp.ContainsKey(name)) continue;
            if (dir == Direction.Request && hReq.Contains(name)) add("API013", Severity.Breaking, $"{loc}.{name}", $"Required request property {name} was added.");
            else add("API017", Severity.Info, $"{loc}.{name}", $"Property {name} was added to the {d}.");
        }
        foreach (var (name, bs) in bp)
        {
            if (!hp.TryGetValue(name, out var hs)) continue;
            var ploc = $"{loc}.{name}";
            if (dir == Direction.Request && !bReq.Contains(name) && hReq.Contains(name)) add("API012", Severity.Breaking, ploc, $"Request property {name} became required.");
            if (dir == Direction.Response && bReq.Contains(name) && !hReq.Contains(name)) add("API012", Severity.Breaking, ploc, $"Response property {name} is no longer guaranteed.");
            DiffSchema(bs, hs, ploc, dir, add);
        }
    }
}
