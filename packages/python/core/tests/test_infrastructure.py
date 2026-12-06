import json
import shutil
import subprocess

import pytest

from contract_gate.cli import main
from contract_gate.domain import ContractDiffer
from contract_gate.infrastructure import (
    FileEventRegistrySource,
    GraphQlParser,
    LocalFileTree,
    OpenApiParser,
    ParserRegistry,
    build_consumer_manifest,
    consumes,
    registry_examples,
    validate_manifest,
)

GQL = '''
"""version: 1.0.0"""
schema { query: Query mutation: Mutation }
type Query { order(id: ID!): Order  orders(first: Int): [Order!]! }
type Mutation { placeOrder(input: PlaceOrder!): Order! }
type Order { id: ID! total: Float! status: Status! parent: Order note: String }
enum Status { PLACED PAID }
input PlaceOrder { customerId: String! coupon: String }
'''


def test_graphql_parse_and_diff():
    pytest.importorskip("graphql")
    p = GraphQlParser()
    c = p.parse(GQL)
    assert sorted(c.operations) == ["mutation placeOrder", "query order", "query orders"]
    assert c.version == "1.0.0"
    head = (
        GQL.replace("note: String", "")
        .replace("total: Float!", "total: Float")
        .replace("orders(first: Int)", "orders(first: Int!)")
        .replace("coupon: String", "coupon: String channel: String!")
    )
    ids = sorted(f"{x.rule_id}/{x.severity}" for x in ContractDiffer().diff(c, p.parse(head)))
    expected = ["API005/breaking", "API013/breaking"] + ["API010/breaking"] * 3 + ["API012/breaking"] * 3 + ["API016/breaking"] * 4
    assert ids == sorted(expected)


def test_parser_registry_sniffs():
    r = ParserRegistry()
    assert r.parse('{"openapi":"3.0.0","info":{"title":"x","version":"1"},"paths":{}}', "a.json").format == "openapi"
    with pytest.raises(ValueError, match="Swagger 2.0"):
        OpenApiParser().parse('{"swagger":"2.0"}')


@consumes("OrderShipped", 1)
class ShippedHandler:
    pass


class OrderHandlers:
    @consumes("OrderPlaced", 2)
    def on_v2(self, e): ...

    @consumes("OrderPlaced", 1)
    def on_v1(self, e): ...


@consumes("OrderCancelled", 1)
def on_cancelled(e): ...


def test_build_manifest_from_code():
    m = build_consumer_manifest("billing", [OrderHandlers, ShippedHandler, on_cancelled, {"Refunded": {1: None}}])
    assert m.consumes == {"OrderCancelled": [1], "OrderPlaced": [1, 2], "OrderShipped": [1], "Refunded": [1]}


def test_manifest_validation():
    with pytest.raises(ValueError, match="integers"):
        validate_manifest({"service": "x", "consumes": {"A": ["1"]}})


def test_registry_examples(conformance):
    reg = FileEventRegistrySource(LocalFileTree(conformance / "events" / "valid-new-version"), "head").load()
    assert [(e, v) for e, v, _, _ in registry_examples(reg)] == [("OrderPlaced", 1), ("OrderPlaced", 2)]


def test_cli_with_git_base(tmp_path, monkeypatch, conformance, capsys):
    git = lambda *a: subprocess.run(["git", *a], cwd=tmp_path, check=True, capture_output=True)  # noqa: E731
    git("init", "-q", "-b", "main")
    git("config", "user.email", "ci@example.com")
    git("config", "user.name", "ci")
    shutil.copy(conformance / "api" / "operation-removed" / "base.json", tmp_path / "openapi.json")
    shutil.copytree(conformance / "events" / "published-version-modified" / "base", tmp_path / "events")
    git("add", ".")
    git("commit", "-q", "-m", "base")
    shutil.copy(conformance / "api" / "operation-removed" / "head.json", tmp_path / "openapi.json")
    shutil.copytree(conformance / "events" / "published-version-modified" / "head", tmp_path / "events", dirs_exist_ok=True)
    monkeypatch.chdir(tmp_path)

    assert main(["api", "--base", "git:main:openapi.json", "--head", "openapi.json"]) == 1
    assert main(["api", "--base", "git:main:openapi.json", "--head", "openapi.json", "--labels", "x, semver:major"]) == 0
    (tmp_path / "contract-gate.json").write_text(json.dumps({"api": {"ignoreRules": ["API001"]}}))
    assert main(["api", "--base", "git:main:openapi.json", "--head", "openapi.json", "--report", "json"]) == 0
    assert main(["events", "--base", "git:main:events", "--head", "events", "--report", "markdown"]) == 1
    assert "EVT001" in capsys.readouterr().out
    assert main(["events", "--base", "git:main:events", "--head", "git:main:events"]) == 0
    assert main(["api", "--base", "missing.json", "--head", "openapi.json"]) == 2


PROTO = """syntax = "proto3";
package orders.v1;
import "google/protobuf/timestamp.proto";
option csharp_namespace = "Orders.V1";
service OrderService { rpc GetOrder (GetOrderRequest) returns (Order) { option deprecated = true; } }
message GetOrderRequest { string id = 1 [json_name = "orderId"]; }
/* block comment */
message Order { string id = 1; double total = 2; repeated Line lines = 3; Status status = 4; reserved 9; }
message Line { string sku = 1; int32 qty = 2; }   // trailing comment
enum Status { PLACED = 0; PAID = 1; }
"""


def test_proto_parse_and_diff():
    from contract_gate.infrastructure import ProtoParser

    p = ProtoParser()
    c = p.parse(PROTO)
    assert c.version == "orders.v1"
    total = c.operations["rpc orders.v1.OrderService/GetOrder"].responses["ok"]["protobuf"].properties["total"]
    assert (total.type, total.field_number) == ("number", 2)
    head = PROTO.replace("double total = 2;", "double total = 5;").replace("int32 qty = 2;", "string qty = 2;").replace(" Status status = 4;", "")
    assert sorted(f"{x.rule_id}/{x.severity}" for x in ContractDiffer().diff(c, p.parse(head))) == ["API010/breaking", "API011/breaking", "API030/breaking"]
    assert ParserRegistry().parse(PROTO, "orders.proto").format == "proto"
