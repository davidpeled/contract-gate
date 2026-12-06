using ContractGate.Domain.Api;
using ContractGate.Domain.Events;
using ContractGate.Domain.Policy;

namespace ContractGate.Application;

public sealed record ApiGateReport(string BaseSource, string BaseVersion, string HeadSource, string HeadVersion, IReadOnlyList<Change> Changes, GateDecision Decision)
{
    public Outcome Outcome => Decision.Outcome;
}

public sealed record EventGateReport(IReadOnlyList<Violation> Violations, Outcome Outcome, string Reason);

/// <summary>Use case: is the proposed contract compatible with the published one?</summary>
public sealed class CheckApiCompatibility(ContractDiffer? differ = null)
{
    private readonly ContractDiffer _differ = differ ?? new ContractDiffer();

    public async Task<ApiGateReport> ExecuteAsync(IApiContractSource @base, IApiContractSource head, IReadOnlyCollection<string>? labels = null, ApiGatePolicy? policy = null, CancellationToken ct = default)
    {
        var b = await @base.LoadAsync(ct).ConfigureAwait(false);
        var h = await head.LoadAsync(ct).ConfigureAwait(false);
        var changes = _differ.Diff(b, h);
        var decision = ApiGate.Decide(changes, b.Version, h.Version, labels ?? [], policy);
        return new ApiGateReport(@base.Description, b.Version, head.Description, h.Version, changes, decision);
    }
}

/// <summary>Use case: registry immutability plus consumer coverage, as one gate.</summary>
public sealed class CheckEvents
{
    private readonly RegistryEvolutionChecker _evolution = new();
    private readonly ConsumerCoverageChecker _coverage = new();

    public async Task<EventGateReport> ExecuteAsync(IEventRegistrySource head, IEventRegistrySource? @base = null, IConsumerManifestSource? manifests = null, EventGatePolicy? policy = null, CancellationToken ct = default)
    {
        policy ??= new EventGatePolicy();
        var h = await head.LoadAsync(ct).ConfigureAwait(false);
        var violations = new List<Violation>(_evolution.CheckIntegrity(h));
        if (@base is not null) violations.AddRange(_evolution.CheckEvolution(await @base.LoadAsync(ct).ConfigureAwait(false), h));
        if (manifests is not null) violations.AddRange(_coverage.Check(h, await manifests.LoadAsync(ct).ConfigureAwait(false)));
        var blocking = violations.Count(v => v.Severity == ViolationSeverity.Error && !policy.IgnoreRules.Contains(v.RuleId));
        return new EventGateReport(violations, blocking > 0 ? Outcome.Fail : Outcome.Pass,
            blocking > 0 ? $"{blocking} blocking violation(s)." : "Registry and consumers are consistent.");
    }
}
