import json
import sys
import types
from typing import Literal, Optional

from fastapi import FastAPI
from pydantic import BaseModel, Field

from contract_gate import CheckApiCompatibility
from contract_gate.infrastructure import InMemoryContractSource
from contract_gate_fastapi import FastApiContractSource, export_openapi
from contract_gate_fastapi.export import main


class Order(BaseModel):
    id: str
    total: float
    note: Optional[str] = None


class CreateOrder(BaseModel):
    customer_id: str = Field(max_length=64)
    channel: Literal["web", "store"] = "web"


def build_app(version: str = "1.0.0", with_delete: bool = True, max_len: int = 64) -> FastAPI:
    app = FastAPI(title="Orders", version=version)

    class Create(CreateOrder):
        customer_id: str = Field(max_length=max_len)

    @app.get("/orders/{order_id}", response_model=Order)
    def get_order(order_id: str):  # pragma: no cover
        ...

    @app.post("/orders", response_model=Order)
    def create(body: Create):  # pragma: no cover
        ...

    if with_delete:

        @app.delete("/orders/{order_id}", status_code=204)
        def delete(order_id: str):  # pragma: no cover
            ...

    return app


def test_normalizes_fastapi_app():
    c = FastApiContractSource(build_app()).load()
    assert c.version == "1.0.0"
    assert {"GET /orders/{order_id}", "POST /orders", "DELETE /orders/{order_id}"} <= set(c.operations)
    note = c.operations["GET /orders/{order_id}"].responses["200"]["application/json"].properties["note"]
    assert note.nullable  # Optional[str] -> anyOf [string, null]


def test_gate_between_two_app_versions():
    base = FastApiContractSource(build_app()).load()
    report = CheckApiCompatibility().execute(InMemoryContractSource(base, "main"), FastApiContractSource(build_app(with_delete=False, max_len=32)))
    assert sorted(c.rule_id for c in report.changes if c.severity == "breaking") == ["API001", "API015"]
    assert report.outcome == "fail"

    bumped = CheckApiCompatibility().execute(InMemoryContractSource(base, "main"), FastApiContractSource(build_app("2.0.0", with_delete=False)))
    assert bumped.outcome == "pass" and bumped.decision.waived


def test_export(tmp_path, monkeypatch):
    out = tmp_path / "openapi.json"
    export_openapi(build_app(), out)
    assert json.loads(out.read_text())["info"]["version"] == "1.0.0"

    mod = types.ModuleType("fake_service")
    mod.create_app = build_app
    monkeypatch.setitem(sys.modules, "fake_service", mod)
    assert main(["fake_service:create_app", "--output", str(tmp_path / "x.json")]) == 0
    assert (tmp_path / "x.json").exists()
