using System.Text.Json.Nodes;
using ContractGate.Domain.Api;
using ContractGate.Domain.Policy;
using ContractGate.Infrastructure.Parsers;

namespace ContractGate.Infrastructure.Configuration;

/// <summary>Reads the shared contract-gate.json policy file (same shape for every language).</summary>
public static class PolicyFile
{
    public static GatePolicy Load(string path = "contract-gate.json") =>
        File.Exists(path) ? Parse(File.ReadAllText(path)) : new GatePolicy();

    public static GatePolicy Parse(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? [];
        var api = root["api"] as JsonObject ?? [];
        var events = root["events"] as JsonObject ?? [];
        var d = new ApiGatePolicy();
        static List<string>? List(JsonNode? n) => (n as JsonArray)?.Select(x => OpenApiParser.Str(x)!).ToList();
        return new GatePolicy
        {
            Api = new ApiGatePolicy
            {
                FailOn = OpenApiParser.Str(api["failOn"]) switch
                {
                    null => d.FailOn,
                    "info" => Severity.Info,
                    "warning" => Severity.Warning,
                    "breaking" => Severity.Breaking,
                    var other => throw new FormatException($"Unknown failOn \"{other}\"."),
                },
                AllowBreakingLabels = List(api["allowBreakingLabels"]) ?? d.AllowBreakingLabels,
                AllowOnMajorVersionBump = api["allowOnMajorVersionBump"]?.GetValue<bool>() ?? d.AllowOnMajorVersionBump,
                IgnoreRules = List(api["ignoreRules"]) ?? [],
            },
            Events = new EventGatePolicy { IgnoreRules = List(events["ignoreRules"]) ?? [] },
        };
    }
}
