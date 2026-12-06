"""Normalized, source-independent API contract model."""

from __future__ import annotations

from dataclasses import dataclass, field
from typing import Literal, Optional, Union

EnumValue = Union[str, int, float, bool, None]
Severity = Literal["info", "warning", "breaking"]
SEVERITY_RANK = {"info": 0, "warning": 1, "breaking": 2}
UPPER_BOUNDS = ("maxLength", "maximum", "maxItems")
LOWER_BOUNDS = ("minLength", "minimum", "minItems")


@dataclass
class SchemaNode:
    """The shape of a value. Every adapter (OpenAPI, GraphQL, protobuf, frameworks) produces this."""

    type: Optional[str] = None
    nullable: bool = False
    enum: Optional[list[EnumValue]] = None
    properties: Optional[dict[str, "SchemaNode"]] = None
    required: Optional[list[str]] = None
    items: Optional["SchemaNode"] = None
    constraints: dict[str, object] = field(default_factory=dict)
    ref: Optional[str] = None
    field_number: Optional[int] = None


@dataclass
class Parameter:
    name: str
    location: str  # path | query | header | cookie | argument
    required: bool
    schema: Optional[SchemaNode] = None


@dataclass
class RequestBody:
    required: bool
    content: dict[str, Optional[SchemaNode]]


@dataclass
class Operation:
    id: str
    parameters: list[Parameter] = field(default_factory=list)
    request_body: Optional[RequestBody] = None
    responses: dict[str, dict[str, Optional[SchemaNode]]] = field(default_factory=dict)


@dataclass
class ApiContract:
    """Aggregate root of the API side."""

    format: str
    title: str
    version: str
    operations: dict[str, Operation]


@dataclass(frozen=True)
class Change:
    rule_id: str
    severity: Severity
    location: str
    message: str


API_RULES = {
    "API001": "operation-removed",
    "API002": "response-status-removed",
    "API003": "response-status-added",
    "API004": "required-parameter-added",
    "API005": "parameter-became-required",
    "API006": "parameter-removed",
    "API007": "request-body-became-required",
    "API008": "optional-parameter-added",
    "API010": "property-removed",
    "API011": "type-changed",
    "API012": "property-requiredness-changed",
    "API013": "required-request-property-added",
    "API014": "enum-changed",
    "API015": "constraint-changed",
    "API016": "nullability-changed",
    "API017": "property-added",
    "API020": "operation-added",
    "API021": "media-type-removed",
    "API030": "field-number-changed",
}
