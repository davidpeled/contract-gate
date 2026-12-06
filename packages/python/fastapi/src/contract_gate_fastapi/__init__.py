"""FastAPI adapter: the upper (infrastructure) layer only. Diff, policy and reports come from contract-gate."""

from __future__ import annotations

import json
from pathlib import Path
from typing import Any

from contract_gate.domain import ApiContract
from contract_gate.infrastructure import OpenApiParser

__all__ = ["FastApiContractSource", "export_openapi"]


class FastApiContractSource:
    """Implements the ApiContractSource port for a FastAPI (or Starlette + FastAPI router) application."""

    def __init__(self, app: Any, description: str = "FastAPI application") -> None:
        self.app = app
        self.description = description

    def document(self) -> dict:
        # FastAPI caches the schema on the instance; reset so code changes in tests are picked up.
        self.app.openapi_schema = None
        return self.app.openapi()

    def load(self) -> ApiContract:
        return OpenApiParser().from_document(self.document())


def export_openapi(app: Any, path: str | Path = "openapi.json") -> dict:
    doc = FastApiContractSource(app).document()
    Path(path).write_text(json.dumps(doc, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    return doc
