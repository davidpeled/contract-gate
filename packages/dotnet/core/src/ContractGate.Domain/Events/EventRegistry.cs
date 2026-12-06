using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContractGate.Domain.Events;

public enum VersionStatus { Active = 0, Deprecated = 1, Sunset = 2 }

public enum ViolationSeverity { Info = 0, Warning = 1, Error = 2 }

public sealed record EventVersion(int Version, VersionStatus Status, string? SchemaHash = null, JsonNode? Schema = null);

public sealed record EventDefinition(string Name, IReadOnlyList<EventVersion> Versions);

/// <summary>Aggregate root of the event side.</summary>
public sealed record EventRegistry(IReadOnlyDictionary<string, EventDefinition> Events);

/// <summary>What one consuming service declares it handles.</summary>
public sealed record ConsumerManifest(string Service, IReadOnlyDictionary<string, IReadOnlyList<int>> Consumes);

public sealed record Violation(string RuleId, ViolationSeverity Severity, string Subject, string Message);

public static class CanonicalJson
{
    /// <summary>Deterministic JSON with sorted keys, used to hash schemas independently of formatting.</summary>
    public static string Serialize(JsonNode? node) => node switch
    {
        null => "null",
        JsonObject o => "{" + string.Join(",", o.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => JsonSerializer.Serialize(p.Key) + ":" + Serialize(p.Value))) + "}",
        JsonArray a => "[" + string.Join(",", a.Select(Serialize)) + "]",
        _ => node.ToJsonString(),
    };
}

/// <summary>Published versions are immutable; versions are contiguous; statuses only move forward.</summary>
public sealed class RegistryEvolutionChecker
{
    public IReadOnlyList<Violation> CheckIntegrity(EventRegistry registry)
    {
        var output = new List<Violation>();
        foreach (var def in registry.Events.Values)
        {
            var versions = def.Versions.OrderBy(v => v.Version).ToList();
            foreach (var v in versions.Where(v => v.SchemaHash is null))
                output.Add(new("EVT005", ViolationSeverity.Error, $"{def.Name}/v{v.Version}", $"{def.Name} v{v.Version} is listed but has no schema file."));
            for (var i = 1; i < versions.Count; i++)
                if (versions[i].Version != versions[i - 1].Version + 1)
                    output.Add(new("EVT003", ViolationSeverity.Error, $"{def.Name}/v{versions[i].Version}",
                        $"{def.Name} jumps from v{versions[i - 1].Version} to v{versions[i].Version}; versions must be contiguous."));
        }
        return output;
    }

    public IReadOnlyList<Violation> CheckEvolution(EventRegistry @base, EventRegistry head)
    {
        var output = new List<Violation>();
        foreach (var (name, bDef) in @base.Events)
        {
            if (!head.Events.TryGetValue(name, out var hDef))
            {
                if (bDef.Versions.Any(v => v.Status != VersionStatus.Sunset))
                    output.Add(new("EVT007", ViolationSeverity.Error, name, $"Event {name} was removed while some versions are not sunset."));
                continue;
            }
            var hv = hDef.Versions.ToDictionary(v => v.Version);
            foreach (var bv in bDef.Versions)
            {
                var subject = $"{name}/v{bv.Version}";
                if (!hv.TryGetValue(bv.Version, out var h))
                {
                    output.Add(bv.Status == VersionStatus.Sunset
                        ? new("EVT002", ViolationSeverity.Info, subject, $"Sunset version {subject} was removed.")
                        : new("EVT002", ViolationSeverity.Error, subject, $"Published version {subject} was removed before being sunset."));
                    continue;
                }
                if (bv.SchemaHash is not null && h.SchemaHash is not null && bv.SchemaHash != h.SchemaHash)
                    output.Add(new("EVT001", ViolationSeverity.Error, subject, $"Published schema {subject} was modified. Add v{hDef.Versions.Max(v => v.Version) + 1} instead."));
                if (h.Status < bv.Status)
                    output.Add(new("EVT004", ViolationSeverity.Error, subject, $"{subject} status moved back from {bv.Status} to {h.Status}."));
            }
        }
        foreach (var (name, hDef) in head.Events)
        {
            var known = @base.Events.TryGetValue(name, out var b) ? b.Versions.Select(v => v.Version).ToHashSet() : [];
            foreach (var v in hDef.Versions.Where(v => !known.Contains(v.Version)))
                output.Add(new("EVT010", ViolationSeverity.Info, $"{name}/v{v.Version}", $"{name} v{v.Version} was added."));
        }
        return output;
    }
}

/// <summary>Each consumer must handle every live version of the events it consumes.</summary>
public sealed class ConsumerCoverageChecker
{
    public IReadOnlyList<Violation> Check(EventRegistry registry, IEnumerable<ConsumerManifest> manifests)
    {
        var output = new List<Violation>();
        foreach (var m in manifests)
        {
            foreach (var (evt, handled) in m.Consumes)
            {
                var subject = $"{m.Service} -> {evt}";
                if (!registry.Events.TryGetValue(evt, out var def))
                {
                    output.Add(new("CON003", ViolationSeverity.Error, subject, $"{m.Service} consumes {evt}, which is not in the registry."));
                    continue;
                }
                var known = def.Versions.ToDictionary(v => v.Version);
                foreach (var version in handled)
                {
                    if (!known.TryGetValue(version, out var v))
                        output.Add(new("CON004", ViolationSeverity.Error, $"{subject}/v{version}", $"{m.Service} handles {evt} v{version}, which is not in the registry."));
                    else if (v.Status == VersionStatus.Sunset)
                        output.Add(new("CON005", ViolationSeverity.Info, $"{subject}/v{version}", $"{m.Service} still handles sunset {evt} v{version}; the handler can be removed."));
                }
                foreach (var v in def.Versions.Where(v => !handled.Contains(v.Version)))
                {
                    if (v.Status == VersionStatus.Active)
                        output.Add(new("CON001", ViolationSeverity.Error, $"{subject}/v{v.Version}", $"{m.Service} does not handle active {evt} v{v.Version}."));
                    else if (v.Status == VersionStatus.Deprecated)
                        output.Add(new("CON002", ViolationSeverity.Warning, $"{subject}/v{v.Version}", $"{m.Service} does not handle deprecated {evt} v{v.Version}."));
                }
            }
        }
        return output;
    }
}
