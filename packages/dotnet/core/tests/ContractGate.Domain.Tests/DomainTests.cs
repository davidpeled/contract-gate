using ContractGate.Domain.Api;
using ContractGate.Domain.Events;
using ContractGate.Domain.Policy;

namespace ContractGate.Domain.Tests;

public class ContractVersionTests
{
    [Theory]
    [InlineData("1.4.0", 1)]
    [InlineData("v2", 2)]
    [InlineData("orders.v3", 3)]
    [InlineData("", null)]
    public void ParsesMajor(string raw, int? major) => Assert.Equal(major, ContractVersion.Parse(raw).Major);

    [Fact]
    public void DetectsMajorBump()
    {
        Assert.True(ContractVersion.Parse("2.0.0").IsMajorBumpFrom(ContractVersion.Parse("1.9.9")));
        Assert.False(ContractVersion.Parse("1.10.0").IsMajorBumpFrom(ContractVersion.Parse("1.9.0")));
        Assert.False(ContractVersion.Parse("2.0.0").IsMajorBumpFrom(ContractVersion.Parse("dev")));
    }
}

public class ContractDifferTests
{
    private static ApiContract Contract(string version, Operation op) =>
        new("openapi", "t", version, new Dictionary<string, Operation> { [op.Id] = op });

    private static Operation Op(string id, SchemaNode response) =>
        new(id, [], null, new Dictionary<string, IReadOnlyDictionary<string, SchemaNode?>> { ["200"] = new Dictionary<string, SchemaNode?> { ["application/json"] = response } });

    [Fact]
    public void ReportsFieldRenumbering()
    {
        SchemaNode Msg(int n) => new() { Type = "object", Properties = new Dictionary<string, SchemaNode> { ["id"] = new() { Type = "string", FieldNumber = n } } };
        var changes = new ContractDiffer().Diff(Contract("v1", Op("rpc S/M", Msg(1))), Contract("v1", Op("rpc S/M", Msg(2))));
        Assert.Equal("API030", Assert.Single(changes).RuleId);
    }

    [Fact]
    public void DoesNotDescendIntoTypeChange()
    {
        var b = new SchemaNode { Type = "object", Properties = new Dictionary<string, SchemaNode> { ["a"] = new() { Type = "string" } } };
        var h = new SchemaNode { Type = "array", Items = new SchemaNode { Type = "string" } };
        var changes = new ContractDiffer().Diff(Contract("1", Op("GET /x", b)), Contract("1", Op("GET /x", h)));
        Assert.Equal(["API011"], changes.Select(c => c.RuleId));
    }
}

public class ApiGateTests
{
    private static readonly Change[] Breaking = [new("API001", Severity.Breaking, "GET /x", "")];

    [Fact] public void FailsWithoutApproval() => Assert.Equal(Outcome.Fail, ApiGate.Decide(Breaking, "1.0.0", "1.1.0", []).Outcome);

    [Fact]
    public void LabelWaives()
    {
        var d = ApiGate.Decide(Breaking, "1.0.0", "1.1.0", ["semver:major"]);
        Assert.Equal(Outcome.Pass, d.Outcome);
        Assert.True(d.Waived);
    }

    [Fact]
    public void IgnoredRulesNeverBlock() =>
        Assert.Equal(Outcome.Pass, ApiGate.Decide(Breaking, "1", "1", [], new ApiGatePolicy { IgnoreRules = ["API001"] }).Outcome);

    [Fact]
    public void MajorBumpCanBeDisabled() =>
        Assert.Equal(Outcome.Fail, ApiGate.Decide(Breaking, "1.0.0", "2.0.0", [], new ApiGatePolicy { AllowOnMajorVersionBump = false }).Outcome);
}

public class EventRuleTests
{
    private static EventRegistry Registry(params (string Name, int Version, VersionStatus Status, string Hash)[] versions) =>
        new(versions.GroupBy(v => v.Name).ToDictionary(g => g.Key,
            g => new EventDefinition(g.Key, g.Select(v => new EventVersion(v.Version, v.Status, v.Hash)).ToList())));

    [Fact]
    public void ModifiedPublishedVersionIsRejected()
    {
        var v = new RegistryEvolutionChecker().CheckEvolution(Registry(("A", 1, VersionStatus.Active, "x")), Registry(("A", 1, VersionStatus.Active, "y")));
        Assert.Equal("EVT001", Assert.Single(v).RuleId);
    }

    [Fact]
    public void ConsumerMustHandleActiveVersions()
    {
        var reg = Registry(("A", 1, VersionStatus.Deprecated, "x"), ("A", 2, VersionStatus.Active, "y"));
        var manifest = new ConsumerManifest("svc", new Dictionary<string, IReadOnlyList<int>> { ["A"] = [1] });
        Assert.Equal(["CON001"], new ConsumerCoverageChecker().Check(reg, [manifest]).Select(x => x.RuleId));
    }

    [Fact]
    public void CanonicalJsonIgnoresKeyOrder() =>
        Assert.Equal(
            CanonicalJson.Serialize(System.Text.Json.Nodes.JsonNode.Parse("""{"b":1,"a":{"d":[1,2],"c":true}}""")),
            CanonicalJson.Serialize(System.Text.Json.Nodes.JsonNode.Parse("""{ "a": { "c": true, "d": [1, 2] }, "b": 1 }""")));
}
