using System.Text.Json.Nodes;
using ContractGate.Application;
using ContractGate.Infrastructure.Events;
using ContractGate.Infrastructure.Files;
using ContractGate.Infrastructure.Sources;

namespace ContractGate.Infrastructure.Tests;

/// <summary>Runs the shared fixtures in /conformance; every language runs the same cases.</summary>
public class ConformanceTests
{
    public static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "conformance"))) dir = dir.Parent;
            return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("conformance folder not found"), "conformance");
        }
    }

    public static TheoryData<string> ApiCases() => Cases("api");
    public static TheoryData<string> EventCases() => Cases("events");

    private static TheoryData<string> Cases(string kind)
    {
        var data = new TheoryData<string>();
        foreach (var d in Directory.GetDirectories(Path.Combine(Root, kind)).Order(StringComparer.Ordinal)) data.Add(Path.GetFileName(d));
        return data;
    }

    private static List<string> Tally(IEnumerable<(string Rule, string Severity)> items) =>
        items.Select(i => $"{i.Rule}/{i.Severity}").Order(StringComparer.Ordinal).ToList();

    private static List<string> Expected(JsonObject spec, string key) =>
        Tally(((JsonArray)spec["expect"]![key]!).Select(c => (c!["rule"]!.GetValue<string>(), c["severity"]!.GetValue<string>())));

    [Theory]
    [MemberData(nameof(ApiCases))]
    public async Task Api(string name)
    {
        var dir = Path.Combine(Root, "api", name);
        var spec = (JsonObject)JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(dir, "case.json")))!;
        var tree = new LocalFileTree(dir);
        var labels = ((JsonArray)spec["labels"]!).Select(l => l!.GetValue<string>()).ToList();
        var report = await new CheckApiCompatibility().ExecuteAsync(
            new FileContractSource(tree, spec["base"]!.GetValue<string>()), new FileContractSource(tree, spec["head"]!.GetValue<string>()), labels);

        Assert.Equal(Expected(spec, "changes"), Tally(report.Changes.Select(c => (c.RuleId, c.Severity.ToString().ToLowerInvariant()))));
        Assert.Equal(spec["expect"]!["outcome"]!.GetValue<string>(), report.Outcome.ToString().ToLowerInvariant());
    }

    [Theory]
    [MemberData(nameof(EventCases))]
    public async Task Events(string name)
    {
        var dir = Path.Combine(Root, "events", name);
        var spec = (JsonObject)JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(dir, "case.json")))!;
        var tree = new LocalFileTree(dir);
        var basePath = spec["base"]?.GetValue<string>() ?? (Directory.Exists(Path.Combine(dir, "base")) ? "base" : null);
        var manifests = (spec["manifests"] as JsonArray)?.Select(m => m!.GetValue<string>()).ToList()
            ?? (Directory.Exists(Path.Combine(dir, "manifests")) ? ["manifests"] : null);
        var report = await new CheckEvents().ExecuteAsync(
            EventRegistryLocations.For(tree, spec["head"]?.GetValue<string>() ?? "head"),
            basePath is null ? null : EventRegistryLocations.For(tree, basePath),
            manifests is null ? null : new FileConsumerManifestSource(manifests.Select(m => Path.Combine(dir, m))));

        Assert.Equal(Expected(spec, "violations"), Tally(report.Violations.Select(v => (v.RuleId, v.Severity.ToString().ToLowerInvariant()))));
        Assert.Equal(spec["expect"]!["outcome"]!.GetValue<string>(), report.Outcome.ToString().ToLowerInvariant());
    }
}
