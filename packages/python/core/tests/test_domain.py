import pytest

from contract_gate.domain import (
    ApiContract,
    ApiGatePolicy,
    Change,
    ContractDiffer,
    ContractVersion,
    GatePolicy,
    Operation,
    RequestBody,
    SchemaNode,
    decide_api_gate,
)


def contract(version, *ops):
    return ApiContract("openapi", "t", version, {o.id: o for o in ops})


def op(op_id, response=None, request=None):
    return Operation(
        op_id,
        [],
        RequestBody(True, {"application/json": request}) if request else None,
        {"200": {"application/json": response or SchemaNode()}},
    )


@pytest.mark.parametrize("raw,major", [("1.4.0", 1), ("v2", 2), ("orders.v3", 3), ("", None)])
def test_version_parse(raw, major):
    assert ContractVersion.parse(raw).major == major


def test_major_bump():
    assert ContractVersion.parse("2.0.0").is_major_bump_from(ContractVersion.parse("1.9.9"))
    assert not ContractVersion.parse("1.10.0").is_major_bump_from(ContractVersion.parse("1.9.0"))


def test_pattern_and_min_length_narrowed():
    base = contract("1", op("POST /x", request=SchemaNode(type="object", properties={"a": SchemaNode(type="string")}, required=[])))
    head = contract(
        "1",
        op("POST /x", request=SchemaNode(type="object", properties={"a": SchemaNode(type="string", constraints={"pattern": "^a$", "minLength": 2})}, required=[])),
    )
    assert sorted(c.rule_id for c in ContractDiffer().diff(base, head)) == ["API015", "API015"]


def test_field_number_change():
    base = contract("v1", op("rpc S/M", SchemaNode(type="object", properties={"id": SchemaNode(type="string", field_number=1)})))
    head = contract("v1", op("rpc S/M", SchemaNode(type="object", properties={"id": SchemaNode(type="string", field_number=2)})))
    assert [c.rule_id for c in ContractDiffer().diff(base, head)] == ["API030"]


BREAKING = [Change("API001", "breaking", "GET /x", "")]


def test_policy_fails_without_approval():
    assert decide_api_gate(BREAKING, "1.0.0", "1.1.0", []).outcome == "fail"


def test_policy_ignore_rules():
    d = decide_api_gate(BREAKING, "1", "1", [], ApiGatePolicy(ignore_rules=["API001"]))
    assert (d.outcome, d.waived) == ("pass", False)


def test_policy_from_shared_json_shape():
    p = GatePolicy.from_dict({"api": {"failOn": "warning", "allowBreakingLabels": ["major"], "allowOnMajorVersionBump": False}})
    assert p.api.fail_on == "warning" and p.api.allow_breaking_labels == ["major"] and not p.api.allow_on_major_version_bump
    assert decide_api_gate(BREAKING, "1.0.0", "2.0.0", [], p.api).outcome == "fail"
    assert decide_api_gate(BREAKING, "1.0.0", "1.0.0", ["major"], p.api).outcome == "pass"
