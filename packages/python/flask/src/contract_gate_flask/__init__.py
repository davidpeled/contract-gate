"""Flask adapter: the upper (infrastructure) layer only. Diff, policy and reports come from contract-gate.

Flask itself has no schema, so the contract comes from the library that documents the app:
flask-openapi3 (``OpenAPI`` app or its ``api_doc``), flask-smorest (``Api``) or a plain apispec ``APISpec``.
"""

from __future__ import annotations

import json
import re
from pathlib import Path
from typing import Any, Callable

from contract_gate.domain import ApiContract
from contract_gate.infrastructure import OpenApiParser

__all__ = ["FlaskContractSource", "openapi_document", "export_openapi", "list_flask_routes", "undocumented_routes"]

_IGNORED_ENDPOINTS = ("static",)


def openapi_document(obj: Any) -> dict:
    """Returns the OpenAPI document of a flask-openapi3 app, a flask-smorest Api, an apispec APISpec or a callable."""
    if isinstance(obj, dict):
        return obj
    if hasattr(obj, "api_doc"):  # flask_openapi3.OpenAPI
        return _plain(obj.api_doc)
    spec = getattr(obj, "spec", None)  # flask_smorest.Api
    if spec is not None and hasattr(spec, "to_dict"):
        return _plain(spec.to_dict())
    if hasattr(obj, "to_dict"):  # apispec.APISpec
        return _plain(obj.to_dict())
    if callable(obj):
        return _plain(obj())
    raise TypeError(f"Cannot get an OpenAPI document from {type(obj).__name__}")


def _plain(doc: Any) -> dict:
    # Round-trip through JSON so pydantic models, enums and OrderedDicts become plain data.
    return json.loads(json.dumps(doc, default=lambda o: o.model_dump(by_alias=True, exclude_none=True) if hasattr(o, "model_dump") else str(o)))


class FlaskContractSource:
    """Implements the ApiContractSource port for a documented Flask application."""

    def __init__(self, documented: Any, description: str = "Flask application") -> None:
        self.documented = documented
        self.description = description

    def document(self) -> dict:
        return openapi_document(self.documented)

    def load(self) -> ApiContract:
        return OpenApiParser().from_document(self.document())


def export_openapi(documented: Any, path: str | Path = "openapi.json") -> dict:
    doc = openapi_document(documented)
    Path(path).write_text(json.dumps(doc, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    return doc


def list_flask_routes(app: Any, ignore: Callable[[str], bool] | None = None) -> list[tuple[str, str]]:
    """(METHOD, OpenAPI path) for every Flask URL rule, without HEAD/OPTIONS and the static route."""
    out: set[tuple[str, str]] = set()
    for rule in app.url_map.iter_rules():
        if rule.endpoint in _IGNORED_ENDPOINTS or rule.endpoint.endswith(".static"):
            continue
        path = re.sub(r"<(?:[^:<>]+:)?([^<>]+)>", r"{\1}", rule.rule)
        if ignore and ignore(path):
            continue
        for method in rule.methods or ():
            if method not in ("HEAD", "OPTIONS"):
                out.add((method, path))
    return sorted(out, key=lambda r: (r[1], r[0]))


def undocumented_routes(app: Any, contract: ApiContract, ignore: Callable[[str], bool] | None = None) -> list[tuple[str, str]]:
    """Routes the app serves that the contract does not describe. Undocumented routes escape the gate."""
    return [r for r in list_flask_routes(app, ignore) if f"{r[0]} {r[1]}" not in contract.operations]
