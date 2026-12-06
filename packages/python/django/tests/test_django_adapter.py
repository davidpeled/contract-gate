from typing import Optional

from django.urls import path
from ninja import NinjaAPI, Schema
from ninja import Field as NinjaField
from rest_framework import serializers
from rest_framework.decorators import api_view
from drf_spectacular.utils import extend_schema

from contract_gate import CheckApiCompatibility
from contract_gate_django import DrfSpectacularContractSource, NinjaContractSource, export_openapi


# Django Ninja -----------------------------------------------------------------------------------

class Order(Schema):
    id: str
    total: float
    note: Optional[str] = None


def ninja_api(version: str, max_len: int = 64, with_delete: bool = True) -> NinjaAPI:
    api = NinjaAPI(title="Orders", version=version, urls_namespace=f"orders-{version}-{max_len}-{with_delete}")

    class CreateOrder(Schema):
        customer_id: str = NinjaField(max_length=max_len)

    @api.get("/orders/{order_id}", response=Order)
    def get_order(request, order_id: str):  # pragma: no cover
        ...

    @api.post("/orders", response=Order)
    def create(request, body: CreateOrder):  # pragma: no cover
        ...

    if with_delete:
        @api.delete("/orders/{order_id}")
        def delete(request, order_id: str):  # pragma: no cover
            ...

    return api


def test_ninja_contract_and_gate(tmp_path):
    source = NinjaContractSource(ninja_api("1.0.0"), path_prefix="")
    contract = source.load()
    assert sorted(contract.operations) == ["DELETE /orders/{order_id}", "GET /orders/{order_id}", "POST /orders"]
    export_openapi(source, tmp_path / "openapi.json")
    assert (tmp_path / "openapi.json").exists()

    report = CheckApiCompatibility().execute(
        base=source, head=NinjaContractSource(ninja_api("1.1.0", max_len=32, with_delete=False), path_prefix="")
    )
    assert sorted(c.rule_id for c in report.changes if c.severity == "breaking") == ["API001", "API015"]
    assert report.decision.outcome == "fail"


# Django REST framework + drf-spectacular --------------------------------------------------------

class OrderSerializer(serializers.Serializer):
    id = serializers.CharField()
    total = serializers.FloatField()


def drf_urls(strict: bool):
    class CreateSerializer(serializers.Serializer):
        customer_id = serializers.CharField(max_length=64)
        channel = serializers.CharField(required=strict)

    @extend_schema(request=CreateSerializer, responses=OrderSerializer, operation_id=f"create_{strict}")
    @api_view(["POST"])
    def create(request):  # pragma: no cover
        ...

    @extend_schema(responses=OrderSerializer)
    @api_view(["GET"])
    def get_order(request, order_id: str):  # pragma: no cover
        ...

    return type("Urls", (), {"urlpatterns": [path("orders/", create), path("orders/<str:order_id>/", get_order)]})


def test_drf_spectacular_contract_and_gate():
    base = DrfSpectacularContractSource(urlconf=drf_urls(strict=False))
    contract = base.load()
    assert sorted(contract.operations) == ["GET /orders/{order_id}/", "POST /orders/"]
    report = CheckApiCompatibility().execute(base=base, head=DrfSpectacularContractSource(urlconf=drf_urls(strict=True)))
    breaking = [c for c in report.changes if c.severity == "breaking"]
    # DRF's default parsers accept JSON, form and multipart bodies, so the new required field is reported per media type.
    assert {c.rule_id for c in breaking} == {"API012"}
    assert any("application/json" in c.location for c in breaking)
