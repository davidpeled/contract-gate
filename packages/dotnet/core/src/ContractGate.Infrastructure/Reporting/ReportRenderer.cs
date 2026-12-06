using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ContractGate.Application;
using ContractGate.Domain.Policy;

namespace ContractGate.Infrastructure.Reporting;

public static class ReportRenderer
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static string Icon(string s) => s switch { "breaking" or "error" => "🔴", "warning" => "🟡", _ => "🔵" };
    private static string Lower(Enum e) => e.ToString().ToLowerInvariant();

    public static string Render(ApiGateReport r, string format)
    {
        if (format == "json") return JsonSerializer.Serialize(new { kind = "api", r.BaseSource, r.BaseVersion, r.HeadSource, r.HeadVersion, r.Changes, r.Decision }, Json);
        var d = r.Decision;
        var head = $"API contract gate: {Lower(d.Outcome).ToUpperInvariant()}{(d.Waived ? " (waived)" : "")}";
        var sb = new StringBuilder();
        if (format == "text")
        {
            sb.AppendLine(head).AppendLine(d.Reason).AppendLine($"base {r.BaseSource} @ {r.BaseVersion}").Append($"head {r.HeadSource} @ {r.HeadVersion}");
            foreach (var c in r.Changes) sb.AppendLine().Append($"  [{Lower(c.Severity)}] {c.RuleId} {c.Location}: {c.Message}");
            return sb.ToString();
        }
        sb.AppendLine($"### {(d.Outcome == Outcome.Pass ? "✅" : "❌")} {head}").AppendLine().AppendLine(d.Reason).AppendLine()
          .AppendLine($"Base `{r.BaseVersion}` → head `{r.HeadVersion}`").AppendLine();
        if (r.Changes.Count == 0) return sb.Append("No contract changes.").ToString();
        sb.AppendLine("| Severity | Rule | Location | Change |").Append("| --- | --- | --- | --- |");
        foreach (var c in r.Changes) sb.AppendLine().Append($"| {Icon(Lower(c.Severity))} {Lower(c.Severity)} | {c.RuleId} | `{c.Location}` | {c.Message} |");
        return sb.ToString();
    }

    public static string Render(EventGateReport r, string format)
    {
        if (format == "json") return JsonSerializer.Serialize(new { kind = "events", r.Violations, r.Outcome, r.Reason }, Json);
        var head = $"Event schema gate: {Lower(r.Outcome).ToUpperInvariant()}";
        var sb = new StringBuilder();
        if (format == "text")
        {
            sb.AppendLine(head).Append(r.Reason);
            foreach (var v in r.Violations) sb.AppendLine().Append($"  [{Lower(v.Severity)}] {v.RuleId} {v.Subject}: {v.Message}");
            return sb.ToString();
        }
        sb.AppendLine($"### {(r.Outcome == Outcome.Pass ? "✅" : "❌")} {head}").AppendLine().AppendLine(r.Reason).AppendLine();
        if (r.Violations.Count == 0) return sb.Append("No findings.").ToString();
        sb.AppendLine("| Severity | Rule | Subject | Finding |").Append("| --- | --- | --- | --- |");
        foreach (var v in r.Violations) sb.AppendLine().Append($"| {Icon(Lower(v.Severity))} {Lower(v.Severity)} | {v.RuleId} | `{v.Subject}` | {v.Message} |");
        return sb.ToString();
    }
}
