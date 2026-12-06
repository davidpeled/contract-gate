"""Event registry and consumer manifest adapters, plus code-first consumer declarations."""

from __future__ import annotations

import hashlib
import inspect
import json
import re
from collections import defaultdict
from pathlib import Path
from typing import Any, Callable, Iterator, Optional

from ..domain import ConsumerManifest, EventDefinition, EventRegistry, EventVersion, canonical_json
from .asyncapi import AsyncApiEventRegistrySource, asyncapi_consumer_manifest, is_asyncapi_file
from .files import FileTree, parse_structured, resolve_location

SCHEMA_FILE = re.compile(r"^v(\d+)\.(schema\.(json|ya?ml)|avsc)$")


class FileEventRegistrySource:
    """<dir>/<EventName>/v<N>.schema.json (JSON Schema, JSON or YAML) or v<N>.avsc (Avro), plus optional event.json."""

    def __init__(self, tree: FileTree, directory: str) -> None:
        self.tree, self.directory = tree, directory
        self.description = f"{directory} ({tree.label})"

    @classmethod
    def from_location(cls, location: str) -> "FileEventRegistrySource":
        tree, directory = resolve_location(location)
        return cls(tree, directory)

    def load(self) -> EventRegistry:
        prefix = self.directory.replace("\\", "/").removeprefix("./").rstrip("/")
        if prefix == ".":
            prefix = ""
        join = lambda *parts: "/".join(p for p in parts if p)  # noqa: E731
        by_event: dict[str, list[str]] = defaultdict(list)
        for f in self.tree.list(self.directory):
            rel = f[len(prefix) + 1 :] if prefix else f
            parts = rel.split("/")
            if len(parts) == 2:
                by_event[parts[0]].append(parts[1])
        events: dict[str, EventDefinition] = {}
        for folder, names in by_event.items():
            meta: dict = {}
            if "event.json" in names:
                meta = json.loads(self.tree.read(join(prefix, folder, "event.json")) or "{}")
            name = meta.get("name", folder)
            versions: dict[int, EventVersion] = {
                int(v): EventVersion(int(v), (info or {}).get("status", "active")) for v, info in (meta.get("versions") or {}).items()
            }
            for file in names:
                m = SCHEMA_FILE.match(file)
                if not m:
                    continue
                version = int(m.group(1))
                schema = parse_structured(self.tree.read(join(prefix, folder, file)) or "null")
                entry = versions.setdefault(version, EventVersion(version))
                entry.schema = schema
                entry.schema_hash = hashlib.sha256(canonical_json(schema).encode("utf-8")).hexdigest()
            events[name] = EventDefinition(name, sorted(versions.values(), key=lambda v: v.version))
        return EventRegistry(events)


def registry_examples(registry: EventRegistry) -> Iterator[tuple[str, int, str, Any]]:
    """Yields (event, version, status, payload) for every example in the registry, for contract tests."""
    for d in registry.events.values():
        for v in d.versions:
            for payload in (v.schema or {}).get("examples", []) if isinstance(v.schema, dict) else []:
                yield d.name, v.version, v.status, payload


def validate_manifest(raw: Any, origin: str = "manifest") -> ConsumerManifest:
    if not isinstance(raw, dict) or not isinstance(raw.get("service"), str) or not isinstance(raw.get("consumes"), dict):
        raise ValueError(f'{origin}: a consumer manifest needs "service" and "consumes".')
    for event, versions in raw["consumes"].items():
        if not isinstance(versions, list) or not all(isinstance(v, int) and not isinstance(v, bool) for v in versions):
            raise ValueError(f"{origin}: consumes.{event} must be an array of integers.")
    return ConsumerManifest(raw["service"], {k: list(v) for k, v in raw["consumes"].items()})


class FileConsumerManifestSource:
    """*.consumer.json files or AsyncAPI documents of consumers; directories are scanned for both."""

    def __init__(self, locations: list[str]) -> None:
        self.locations = locations

    def load(self) -> list[ConsumerManifest]:
        out: list[ConsumerManifest] = []
        for loc in self.locations:
            p = Path(loc)
            if not p.exists():
                raise FileNotFoundError(f"Consumer manifest not found: {loc}")
            files = sorted(f for f in p.iterdir() if f.name.endswith(".consumer.json") or re.search(r"\.asyncapi\.(ya?ml|json)$", f.name)) if p.is_dir() else [p]
            for f in files:
                text = f.read_text(encoding="utf-8")
                out.append(asyncapi_consumer_manifest(text, str(f)) if is_asyncapi_file(str(f)) else validate_manifest(json.loads(text), str(f)))
        return out


# ---- code-first declarations ------------------------------------------------------------------

_ATTR = "__contract_gate_consumes__"


def consumes(event: str, *versions: int) -> Callable:
    """Decorator for handler functions or classes:

    @consumes("OrderPlaced", 1, 2)
    def on_order_placed(evt): ...
    """

    def mark(target):
        existing = list(getattr(target, _ATTR, []))
        setattr(target, _ATTR, existing + [(event, v) for v in versions])
        return target

    return mark


def build_consumer_manifest(service: str, handlers: list[Any]) -> ConsumerManifest:
    """Collects @consumes marks from functions, classes, class methods, modules or {event: {version: fn}} maps."""
    found: dict[str, set[int]] = defaultdict(set)

    def collect(obj: Any) -> None:
        for event, version in getattr(obj, _ATTR, []):
            found[event].add(version)

    for h in handlers:
        if isinstance(h, dict):
            for event, versions in h.items():
                found[event].update(int(v) for v in versions)
            continue
        collect(h)
        if inspect.isclass(h) or inspect.ismodule(h):
            for member in list(vars(h).values()):
                collect(getattr(member, "__func__", member))
    return ConsumerManifest(service, {e: sorted(v) for e, v in sorted(found.items())})


def write_consumer_manifest(manifest: ConsumerManifest, path: str = "contract-gate.consumer.json") -> None:
    Path(path).write_text(json.dumps({"service": manifest.service, "consumes": manifest.consumes}, indent=2) + "\n", encoding="utf-8")


def load_policy_file(path: str = "contract-gate.json") -> Optional[dict]:
    p = Path(path)
    return json.loads(p.read_text(encoding="utf-8")) if p.is_file() else None


def registry_source_for(tree: FileTree, path: str):
    """A schema directory (JSON Schema or Avro) or an AsyncAPI document."""
    return AsyncApiEventRegistrySource(tree, path) if is_asyncapi_file(path) else FileEventRegistrySource(tree, path)


def registry_source_from_location(location: str):
    """Directory, AsyncAPI document, git:REF:<either>, or confluent:https://<schema registry>."""
    if location.startswith("confluent:"):
        from .confluent import ConfluentSchemaRegistrySource

        return ConfluentSchemaRegistrySource.from_location(location)
    tree, path = resolve_location(location)
    return registry_source_for(tree, path)
