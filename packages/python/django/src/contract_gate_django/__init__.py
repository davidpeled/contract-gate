"""Django adapter: the upper (infrastructure) layer only. Diff, policy and reports come from contract-gate.

Two sources, one per way of documenting a Django API:

* ``NinjaContractSource(api)`` for Django Ninja (``NinjaAPI.get_openapi_schema()``).
* ``DrfSpectacularContractSource(urlconf=None)`` for Django REST framework through drf-spectacular.

Both need configured Django settings (``DJANGO_SETTINGS_MODULE`` or ``settings.configure``), as in the
app's own tests. ``python manage.py spectacular`` also writes a file you can gate with the CLI.
"""

from __future__ import annotations

import json
from pathlib import Path
from typing import Any, Optional

from contract_gate.domain import ApiContract
from contract_gate.infrastructure import OpenApiParser

__all__ = ["NinjaContractSource", "DrfSpectacularContractSource", "export_openapi"]


def _plain(doc: Any) -> dict:
    return json.loads(json.dumps(doc, default=str))


class NinjaContractSource:
    """Implements the ApiContractSource port for a Django Ninja ``NinjaAPI``."""

    def __init__(self, api: Any, path_prefix: Optional[str] = None, description: str = "Django Ninja API") -> None:
        self.api = api
        self.path_prefix = path_prefix
        self.description = description

    def document(self) -> dict:
        if self.path_prefix is None:
            return _plain(self.api.get_openapi_schema())
        return _plain(self.api.get_openapi_schema(path_prefix=self.path_prefix))

    def load(self) -> ApiContract:
        return OpenApiParser().from_document(self.document())


class DrfSpectacularContractSource:
    """Implements the ApiContractSource port for Django REST framework views, through drf-spectacular."""

    def __init__(self, urlconf: Any = None, api_version: Optional[str] = None, description: str = "Django REST framework API") -> None:
        self.urlconf = urlconf
        self.api_version = api_version
        self.description = description

    def document(self) -> dict:
        from drf_spectacular.generators import SchemaGenerator

        generator = SchemaGenerator(urlconf=self.urlconf, api_version=self.api_version)
        return _plain(generator.get_schema(request=None, public=True))

    def load(self) -> ApiContract:
        return OpenApiParser().from_document(self.document())


def export_openapi(source: Any, path: str | Path = "openapi.json") -> dict:
    doc = source.document()
    Path(path).write_text(json.dumps(doc, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    return doc
