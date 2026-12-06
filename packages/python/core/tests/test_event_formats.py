import base64
import json
from urllib.parse import unquote, urlparse

import pytest

from contract_gate import CheckEvents
from contract_gate.domain import EventDefinition, EventRegistry, EventVersion
from contract_gate.infrastructure import AsyncApiDocument, ConfluentSchemaRegistrySource, asyncapi_consumer_manifest
from contract_gate.domain.events import canonical_json
import hashlib

AVRO_V1 = {"type": "record", "name": "OrderPlaced", "fields": [{"name": "orderId", "type": "string"}]}
AVRO_V2 = {**AVRO_V1, "fields": AVRO_V1["fields"] + [{"name": "currency", "type": "string", "default": "EUR"}]}


def fake_registry(subjects, calls=None):
    """A fake Confluent Schema Registry: subject -> version -> registered entry."""

    def fetch(url, headers):
        if calls is not None:
            calls.append((url, headers.get("Authorization")))
        parts = [unquote(p) for p in urlparse(url).path.strip("/").split("/")]
        if parts == ["subjects"]:
            return 200, list(subjects)
        if len(parts) >= 3 and parts[0] == "subjects" and parts[2] == "versions" and parts[1] in subjects:
            versions = subjects[parts[1]]
            if len(parts) == 3:
                return 200, [int(v) for v in versions]
            return 200, {"subject": parts[1], "version": int(parts[3]), **versions[int(parts[3])]}
        return 404, None

    return fetch


def test_confluent_registry_as_event_registry():
    calls = []
    source = ConfluentSchemaRegistrySource(
        "https://registry.example.com/",
        "key",
        "secret",
        fetch=fake_registry(
            {
                "OrderPlaced-value": {
                    1: {"schema": json.dumps(AVRO_V1), "metadata": {"properties": {"contract-gate.status": "deprecated"}}},
                    2: {"schema": json.dumps(AVRO_V2)},
                },
                "OrderPlaced-key": {1: {"schema": '"string"'}},
                "Shipment-value": {1: {"schema": 'syntax = "proto3"; message Shipment { string id = 1; }', "schemaType": "PROTOBUF"}},
            },
            calls,
        ),
    )
    reg = source.load()
    assert sorted(reg.events) == ["OrderPlaced", "Shipment"]
    assert [(v.version, v.status) for v in reg.events["OrderPlaced"].versions] == [(1, "deprecated"), (2, "active")]
    assert isinstance(reg.events["Shipment"].versions[0].schema, str)
    assert calls[0] == ("https://registry.example.com/subjects", "Basic " + base64.b64encode(b"key:secret").decode())


class _Repo:
    description = "repo"

    def __init__(self, schema):
        self.schema = schema

    def load(self):
        h = hashlib.sha256(canonical_json(self.schema).encode()).hexdigest()
        return EventRegistry({"OrderPlaced": EventDefinition("OrderPlaced", [EventVersion(1, "active", h, self.schema)])})


def test_registry_as_base_detects_changed_registered_schema():
    base = ConfluentSchemaRegistrySource("https://r", fetch=fake_registry({"OrderPlaced-value": {1: {"schema": json.dumps(AVRO_V1)}}}))
    assert CheckEvents().execute(_Repo(AVRO_V1), base).outcome == "pass"
    assert [v.rule_id for v in CheckEvents().execute(_Repo(AVRO_V2), base).violations] == ["EVT001"]


def test_registry_http_errors():
    with pytest.raises(RuntimeError, match="HTTP 401"):
        ConfluentSchemaRegistrySource("https://r", fetch=lambda url, headers: (401, None)).load()


def test_asyncapi_identity_variants():
    doc = AsyncApiDocument(
        {
            "asyncapi": "2.6.0",
            "info": {"title": "svc"},
            "channels": {
                "a": {"publish": {"message": {"name": "OrderPlaced.v3", "payload": {}}}},
                "b": {"publish": {"message": {"x-event-name": "Refunded", "x-event-version": 4, "payload": {}}}},
                "c": {"publish": {"message": {"payload": {}}}},
            },
        }
    )
    assert [doc.identity(m, n) for n, m in doc.received_messages()] == [("OrderPlaced", 3, "active"), ("Refunded", 4, "active"), ("c", 1, "active")]


def test_asyncapi_manifest_needs_service():
    with pytest.raises(ValueError, match="info.title"):
        asyncapi_consumer_manifest('{"asyncapi":"3.0.0","info":{}}')


def test_registry_directory_given_as_dot(tmp_path, monkeypatch):
    from contract_gate.infrastructure import FileEventRegistrySource, LocalFileTree

    (tmp_path / "OrderPlaced").mkdir()
    (tmp_path / "OrderPlaced" / "v1.avsc").write_text(json.dumps(AVRO_V1))
    reg = FileEventRegistrySource(LocalFileTree(tmp_path), ".").load()
    assert list(reg.events) == ["OrderPlaced"] and reg.events["OrderPlaced"].versions[0].schema_hash
