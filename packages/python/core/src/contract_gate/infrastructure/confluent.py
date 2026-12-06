"""Confluent Schema Registry adapter (also works with API-compatible registries such as Redpanda
or Apicurio's ccompat API). Each subject is an event; each subject version is an event version."""

from __future__ import annotations

import base64
import hashlib
import json
import os
import urllib.error
import urllib.parse
import urllib.request
from typing import Any, Callable, Mapping, Optional

from ..domain import EventDefinition, EventRegistry, EventVersion, canonical_json

# (url, headers) -> (status, parsed JSON body)
Fetch = Callable[[str, dict], tuple[int, Any]]


def default_subject_to_event(subject: str) -> Optional[str]:
    """TopicNameStrategy: "orders.OrderPlaced-value" -> "orders.OrderPlaced"; "-key" subjects are skipped."""
    if subject.endswith("-key"):
        return None
    return subject[: -len("-value")] if subject.endswith("-value") else subject


def _urllib_fetch(url: str, headers: dict) -> tuple[int, Any]:
    req = urllib.request.Request(url, headers=headers)
    try:
        with urllib.request.urlopen(req, timeout=30) as res:  # noqa: S310 - URL is configured by the user
            return res.status, json.loads(res.read().decode("utf-8"))
    except urllib.error.HTTPError as e:
        return e.code, None


def parse_registered_schema(schema: str, schema_type: Optional[str]) -> Any:
    """AVRO (the default) and JSON schemas are JSON; PROTOBUF schemas are kept as text."""
    return schema if schema_type == "PROTOBUF" else json.loads(schema)


class ConfluentSchemaRegistrySource:
    def __init__(
        self,
        url: str,
        username: Optional[str] = None,
        password: Optional[str] = None,
        subject_to_event: Callable[[str], Optional[str]] = default_subject_to_event,
        status_property: str = "contract-gate.status",
        fetch: Optional[Fetch] = None,
    ) -> None:
        self.base_url = url.rstrip("/")
        self.username, self.password = username, password
        self.subject_to_event, self.status_property = subject_to_event, status_property
        self.fetch = fetch or _urllib_fetch
        self.description = f"{self.base_url} (Confluent Schema Registry)"

    @classmethod
    def from_location(cls, location: str, env: Optional[Mapping[str, str]] = None) -> "ConfluentSchemaRegistrySource":
        """confluent:https://host, with SCHEMA_REGISTRY_USERNAME / SCHEMA_REGISTRY_PASSWORD from the environment."""
        env = os.environ if env is None else env
        return cls(location.removeprefix("confluent:"), env.get("SCHEMA_REGISTRY_USERNAME"), env.get("SCHEMA_REGISTRY_PASSWORD"))

    def _get(self, path: str) -> Any:
        headers = {"Accept": "application/vnd.schemaregistry.v1+json, application/json"}
        if self.username:
            token = base64.b64encode(f"{self.username}:{self.password or ''}".encode()).decode()
            headers["Authorization"] = f"Basic {token}"
        status, body = self.fetch(f"{self.base_url}{path}", headers)
        if status >= 400 or body is None:
            raise RuntimeError(f"Schema registry GET {path} failed with HTTP {status}")
        return body

    def load(self) -> EventRegistry:
        events: dict[str, EventDefinition] = {}
        for subject in sorted(self._get("/subjects")):
            name = self.subject_to_event(subject)
            if not name:
                continue
            d = events.setdefault(name, EventDefinition(name))
            quoted = urllib.parse.quote(subject, safe="")
            for version in self._get(f"/subjects/{quoted}/versions"):
                entry = self._get(f"/subjects/{quoted}/versions/{version}")
                schema = parse_registered_schema(entry["schema"], entry.get("schemaType"))
                status = ((entry.get("metadata") or {}).get("properties") or {}).get(self.status_property, "active")
                text = schema if isinstance(schema, str) else canonical_json(schema)
                d.versions.append(EventVersion(int(version), status, hashlib.sha256(text.encode("utf-8")).hexdigest(), schema))
            d.versions.sort(key=lambda v: v.version)
        return EventRegistry(events)
