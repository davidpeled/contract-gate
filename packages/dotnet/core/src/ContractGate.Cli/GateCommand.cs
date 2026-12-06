using ContractGate.Application;
using ContractGate.Domain.Policy;
using ContractGate.Infrastructure.Configuration;
using ContractGate.Infrastructure.Events;
using ContractGate.Infrastructure.Reporting;
using ContractGate.Infrastructure.Sources;

namespace ContractGate.Cli;

/// <summary>Same command surface as the TypeScript and Python CLIs.</summary>
public static class GateCommand
{
    public const string Usage = """
        contract-gate <command> [options]

        Commands
          api      --base <path|git:REF:path> --head <path|git:REF:path> [--format auto|openapi|graphql|proto] [--label <name>]... [--labels a,b]
          events   --head <registry> [--base <registry>] [--manifest <file|dir>]...
                   registry: schema dir (JSON Schema or Avro .avsc), AsyncAPI file, git:REF:<either>,
                             or confluent:https://<host> (SCHEMA_REGISTRY_USERNAME / SCHEMA_REGISTRY_PASSWORD)
                   manifest: *.consumer.json or a consumer's AsyncAPI document, or a directory of them

        Common options
          --policy <file>    Policy file (default contract-gate.json)
          --report <format>  text | markdown | json (default text)
          --output <file>    Also write the report to a file
        Exit codes: 0 pass, 1 gate failed, 2 usage or input error.
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            stdout.WriteLine(Usage);
            return args.Length == 0 ? 2 : 0;
        }
        try
        {
            var opts = Parse(args[1..]);
            string One(string key, string? fallback = null) =>
                opts.TryGetValue(key, out var v) ? v[^1] : fallback ?? throw new ArgumentException($"{args[0]} needs --{key}");
            List<string> Many(string key) => opts.TryGetValue(key, out var v) ? v : [];

            var policy = PolicyFile.Load(One("policy", "contract-gate.json"));
            var report = One("report", "text");
            string text;
            Outcome outcome;
            switch (args[0])
            {
                case "api":
                    var labels = Many("label").Concat(Many("labels").SelectMany(l => l.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))).ToList();
                    var format = One("format", "auto");
                    var api = await new CheckApiCompatibility().ExecuteAsync(
                        FileContractSource.FromLocation(One("base"), format), FileContractSource.FromLocation(One("head"), format), labels, policy.Api);
                    (text, outcome) = (ReportRenderer.Render(api, report), api.Outcome);
                    break;
                case "events":
                    var manifests = Many("manifest");
                    var ev = await new CheckEvents().ExecuteAsync(
                        EventRegistryLocations.FromLocation(One("head")),
                        opts.ContainsKey("base") ? EventRegistryLocations.FromLocation(One("base")) : null,
                        manifests.Count > 0 ? new FileConsumerManifestSource(manifests) : null,
                        policy.Events);
                    (text, outcome) = (ReportRenderer.Render(ev, report), ev.Outcome);
                    break;
                default:
                    throw new ArgumentException($"unknown command \"{args[0]}\"");
            }
            stdout.WriteLine(text);
            if (opts.ContainsKey("output")) await File.WriteAllTextAsync(One("output"), text + Environment.NewLine);
            return outcome == Outcome.Pass ? 0 : 1;
        }
        catch (Exception e)
        {
            stderr.WriteLine($"contract-gate: {e.Message}");
            if (e is ArgumentException) stderr.WriteLine(Usage);
            return 2;
        }
    }

    private static Dictionary<string, List<string>> Parse(string[] args)
    {
        var result = new Dictionary<string, List<string>>();
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length)
                throw new ArgumentException($"unexpected argument \"{args[i]}\"");
            var key = args[i][2..];
            if (!result.TryGetValue(key, out var list)) result[key] = list = [];
            list.Add(args[++i]);
        }
        return result;
    }
}
