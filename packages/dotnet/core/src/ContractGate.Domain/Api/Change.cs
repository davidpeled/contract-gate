namespace ContractGate.Domain.Api;

public enum Severity { Info = 0, Warning = 1, Breaking = 2 }

/// <summary>A single classified difference between two contracts.</summary>
public sealed record Change(string RuleId, Severity Severity, string Location, string Message);

/// <summary>Rule catalog shared by every language implementation. See conformance/RULES.md.</summary>
public static class ApiRules
{
    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
    {
        ["API001"] = "operation-removed",
        ["API002"] = "response-status-removed",
        ["API003"] = "response-status-added",
        ["API004"] = "required-parameter-added",
        ["API005"] = "parameter-became-required",
        ["API006"] = "parameter-removed",
        ["API007"] = "request-body-became-required",
        ["API008"] = "optional-parameter-added",
        ["API010"] = "property-removed",
        ["API011"] = "type-changed",
        ["API012"] = "property-requiredness-changed",
        ["API013"] = "required-request-property-added",
        ["API014"] = "enum-changed",
        ["API015"] = "constraint-changed",
        ["API016"] = "nullability-changed",
        ["API017"] = "property-added",
        ["API020"] = "operation-added",
        ["API021"] = "media-type-removed",
        ["API030"] = "field-number-changed",
    };
}
