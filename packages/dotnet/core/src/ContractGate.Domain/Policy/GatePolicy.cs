using System.Text.RegularExpressions;
using ContractGate.Domain.Api;

namespace ContractGate.Domain.Policy;

/// <summary>Value object for "1.4.0", "v2" or "orders.v3": the major is the first integer.</summary>
public sealed partial record ContractVersion(string Raw, int? Major)
{
    public static ContractVersion Parse(string? raw)
    {
        var text = raw ?? string.Empty;
        var m = FirstNumber().Match(text);
        return new ContractVersion(text, m.Success && int.TryParse(m.Value, out var n) ? n : null);
    }

    public bool IsMajorBumpFrom(ContractVersion other) => Major is not null && other.Major is not null && Major > other.Major;

    [GeneratedRegex(@"\d+")]
    private static partial Regex FirstNumber();
}

public sealed record ApiGatePolicy
{
    public Severity FailOn { get; init; } = Severity.Breaking;
    public IReadOnlyList<string> AllowBreakingLabels { get; init; } = ["semver:major", "breaking-change-approved"];
    public bool AllowOnMajorVersionBump { get; init; } = true;
    public IReadOnlyList<string> IgnoreRules { get; init; } = [];
}

public sealed record EventGatePolicy
{
    public IReadOnlyList<string> IgnoreRules { get; init; } = [];
}

public sealed record GatePolicy
{
    public ApiGatePolicy Api { get; init; } = new();
    public EventGatePolicy Events { get; init; } = new();
}

public enum Outcome { Pass, Fail }

public sealed record GateDecision(Outcome Outcome, bool Waived, string Reason, IReadOnlyList<Change> Blocking);

/// <summary>Applies the API policy to classified changes. Pure domain logic.</summary>
public static class ApiGate
{
    public static GateDecision Decide(IReadOnlyList<Change> changes, string baseVersion, string headVersion, IReadOnlyCollection<string> labels, ApiGatePolicy? policy = null)
    {
        policy ??= new ApiGatePolicy();
        var blocking = changes.Where(c => !policy.IgnoreRules.Contains(c.RuleId) && c.Severity >= policy.FailOn).ToList();
        var failOn = policy.FailOn.ToString().ToLowerInvariant();
        if (blocking.Count == 0) return new GateDecision(Outcome.Pass, false, $"No {failOn} changes.", blocking);

        var label = labels.FirstOrDefault(l => policy.AllowBreakingLabels.Contains(l));
        if (label is not null)
            return new GateDecision(Outcome.Pass, true, $"{blocking.Count} blocking change(s) approved by label \"{label}\".", blocking);

        var b = ContractVersion.Parse(baseVersion);
        var h = ContractVersion.Parse(headVersion);
        if (policy.AllowOnMajorVersionBump && h.IsMajorBumpFrom(b))
            return new GateDecision(Outcome.Pass, true, $"{blocking.Count} blocking change(s) accepted by the major version bump {b.Raw} -> {h.Raw}.", blocking);

        return new GateDecision(Outcome.Fail, false,
            $"{blocking.Count} blocking change(s). Bump the major version or add one of these labels: {string.Join(", ", policy.AllowBreakingLabels)}.", blocking);
    }
}
