from typing import Optional

from flask import Flask
from flask.views import MethodView
from flask_openapi3 import OpenAPI
from flask_smorest import Api, Blueprint
from marshmallow import Schema, fields, validate
from pydantic import BaseModel, Field

from contract_gate import CheckApiCompatibility
from contract_gate.infrastructure import InMemoryContractSource
from contract_gate_flask import FlaskContractSource, list_flask_routes, undocumented_routes


# flask-openapi3 ---------------------------------------------------------------------------------

class Order(BaseModel):
    id: str
    total: float
    note: Optional[str] = None


class OrderPath(BaseModel):
    order_id: str


def openapi3_app(version: str, max_len: int = 64, with_delete: bool = True) -> OpenAPI:
    app = OpenAPI(__name__, info={"title": "Orders", "version": version})

    class CreateOrder(BaseModel):
        customer_id: str = Field(max_length=max_len)

    @app.get("/orders/<order_id>", responses={200: Order})
    def get_order(path: OrderPath):  # pragma: no cover
        ...

    @app.post("/orders", responses={200: Order})
    def create(body: CreateOrder):  # pragma: no cover
        ...

    if with_delete:
        @app.delete("/orders/<order_id>")
        def delete(path: OrderPath):  # pragma: no cover
            ...

    return app


def test_flask_openapi3_contract():
    contract = FlaskContractSource(openapi3_app("1.0.0")).load()
    assert sorted(contract.operations) == ["DELETE /orders/{order_id}", "GET /orders/{order_id}", "POST /orders"]
    body = contract.operations["POST /orders"].request_body.content["application/json"]
    assert body.properties["customer_id"].constraints == {"maxLength": 64}


def test_flask_openapi3_gate():
    base = FlaskContractSource(openapi3_app("1.0.0")).load()
    report = CheckApiCompatibility().execute(
        base=InMemoryContractSource(base), head=FlaskContractSource(openapi3_app("1.1.0", max_len=32, with_delete=False))
    )
    assert sorted(c.rule_id for c in report.changes if c.severity == "breaking") == ["API001", "API015"]
    assert report.decision.outcome == "fail"


# flask-smorest ----------------------------------------------------------------------------------

class OrderSchema(Schema):
    id = fields.String(required=True)
    total = fields.Float(required=True)


def smorest_api(version: str, strict: bool) -> tuple[Flask, Api]:
    app = Flask(__name__)
    app.config.update(API_TITLE="Orders", API_VERSION=version, OPENAPI_VERSION="3.0.3")
    api = Api(app)
    blp = Blueprint("orders", __name__, url_prefix="/orders")

    class CreateSchema(Schema):
        customer_id = fields.String(required=True, validate=validate.Length(max=64))
        channel = fields.String(required=strict)

    @blp.route("/")
    class Orders(MethodView):
        @blp.arguments(CreateSchema)
        @blp.response(200, OrderSchema)
        def post(self, data):  # pragma: no cover
            ...

    api.register_blueprint(blp)

    @app.get("/health")
    def health():  # pragma: no cover
        return "ok"

    return app, api


def test_flask_smorest_gate_and_undocumented_routes():
    app, api = smorest_api("1.0.0", strict=False)
    contract = FlaskContractSource(api).load()
    assert "POST /orders/" in contract.operations
    assert ("GET", "/health") in list_flask_routes(app)
    undocumented = undocumented_routes(app, contract, ignore=lambda p: p.startswith("/openapi") or p.startswith("/doc"))
    assert undocumented == [("GET", "/health")]

    _, head = smorest_api("1.1.0", strict=True)
    report = CheckApiCompatibility().execute(base=FlaskContractSource(api), head=FlaskContractSource(head))
    assert [c.rule_id for c in report.changes if c.severity == "breaking"] == ["API012"]
