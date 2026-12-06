"""AsyncAPI 2.x / 3.x support for the event gate (infrastructure adapter; the domain is untouched).

Message identity: x-event-name / x-event-version on the message, otherwise the message key
(OrderPlacedV2, OrderPlaced.v2, OrderPlaced_v2 -> OrderPlaced v2; no suffix -> v1).
Status: x-status (active, deprecated, sunset), otherwise deprecated: true -> deprecated.
"""

from __future__ import annotations

import hashlib
import re
from typing import Any, Optional

from ..domain import ConsumerManifest, EventDefinition, EventRegistry, EventVersion, canonical_json
from .files import FileTree, parse_structured

_SUFFIX = re.compile(r"^(.*?)[._-]?[vV](\d+)$")


class AsyncApiDocument:
    def __init__(self, doc: Any) -> None:
        if not isinstance(doc, dict) or not isinstance(doc.get("asyncapi"), str):
            raise ValueError('Not an AsyncAPI document: the "asyncapi" field is missing.')
        self.doc = doc

    @classmethod
    def parse(cls, text: str) -> "AsyncApiDocument":
        return cls(parse_structured(text))

    @property
    def major_version(self) -> int:
        return int(self.doc["asyncapi"].split(".")[0])

    def pointer(self, ref: str) -> Any:
        if not ref.startswith("#/"):
            raise ValueError(f"Only local references are supported: {ref}")
        cur: Any = self.doc
        for part in ref[2:].split("/"):
            part = part.replace("~1", "/").replace("~0", "~")
            if not isinstance(cur, dict) or part not in cur:
                raise ValueError(f"Unresolvable reference {ref}")
            cur = cur[part]
        return cur

    def follow(self, node: Any, fallback: str) -> tuple[dict, str]:
        """Follows a $ref chain; the name is the last segment of the last reference followed."""
        name, seen = fallback, set()
        while isinstance(node, dict) and isinstance(node.get("$ref"), str):
            ref = node["$ref"]
            if ref in seen:
                raise ValueError(f"Circular reference {ref}")
            seen.add(ref)
            name = ref.split("/")[-1]
            node = self.pointer(ref)
        return node, name

    def inline(self, node: Any, stack: tuple = ()) -> Any:
        """Inlines local $refs (recursion stays a $ref) so a payload hashes the same wherever it lives."""
        if isinstance(node, list):
            return [self.inline(n, stack) for n in node]
        if isinstance(node, dict):
            ref = node.get("$ref")
            if isinstance(ref, str):
                if ref in stack:
                    return {"$ref": ref}
                return self.inline(self.pointer(ref), stack + (ref,))
            return {k: self.inline(v, stack) for k, v in node.items()}
        return node

    @staticmethod
    def identity(message: dict, name: str) -> tuple[str, int, str]:
        m = _SUFFIX.match(name)
        event = message.get("x-event-name") or (m.group(1) if m else name)
        version = int(message.get("x-event-version") or (m.group(2) if m else 1))
        status = message.get("x-status") or ("deprecated" if message.get("deprecated") is True else "active")
        return event, version, status

    def messages(self) -> list[tuple[str, dict]]:
        out = [self._named(msg, key) for key, msg in ((self.doc.get("components") or {}).get("messages") or {}).items()]
        for channel_key, channel in (self.doc.get("channels") or {}).items():
            if self.major_version >= 3:
                out += [self._named(msg, key) for key, msg in (channel.get("messages") or {}).items()]
            else:
                for op in ("publish", "subscribe"):
                    out += self._v2_messages((channel.get(op) or {}).get("message"), channel_key)
        return out

    def received_messages(self) -> list[tuple[str, dict]]:
        """v3: operations with action "receive". v2: "publish" operations (the application receives)."""
        out: list[tuple[str, dict]] = []
        if self.major_version >= 3:
            for op in (self.doc.get("operations") or {}).values():
                if op.get("action") != "receive":
                    continue
                if op.get("messages"):
                    out += [self._named(ref, "message") for ref in op["messages"]]
                else:
                    channel, _ = self.follow(op.get("channel"), "channel")
                    out += [self._named(msg, key) for key, msg in (channel.get("messages") or {}).items()]
        else:
            for channel_key, channel in (self.doc.get("channels") or {}).items():
                out += self._v2_messages((channel.get("publish") or {}).get("message"), channel_key)
        return out

    def _named(self, node: Any, key: str) -> tuple[str, dict]:
        message, name = self.follow(node, key)
        return name, message

    def _v2_messages(self, message: Any, channel_key: str) -> list[tuple[str, dict]]:
        if not message:
            return []
        out = []
        for m in message["oneOf"] if isinstance(message.get("oneOf"), list) else [message]:
            node, name = self.follow(m, channel_key)
            if "$ref" not in m:
                name = node.get("name") or node.get("messageId") or channel_key
            out.append((name, node))
        return out


class AsyncApiEventRegistrySource:
    """Uses an AsyncAPI document (for example the producer's spec) as the event registry."""

    def __init__(self, tree: FileTree, path: str) -> None:
        self.tree, self.path = tree, path
        self.description = f"{path} ({tree.label}, AsyncAPI)"

    def load(self) -> EventRegistry:
        text = self.tree.read(self.path)
        if text is None:
            raise FileNotFoundError(f"AsyncAPI document not found: {self.description}")
        doc = AsyncApiDocument.parse(text)
        events: dict[str, EventDefinition] = {}
        for name, message in doc.messages():
            event, version, status = doc.identity(message, name)
            d = events.setdefault(event, EventDefinition(event))
            if any(v.version == version for v in d.versions):
                continue
            schema = doc.inline(message["payload"]) if "payload" in message else None
            h = hashlib.sha256(canonical_json(schema).encode("utf-8")).hexdigest() if schema is not None else None
            d.versions.append(EventVersion(version, status, h, schema))
        for d in events.values():
            d.versions.sort(key=lambda v: v.version)
        return EventRegistry(events)


def asyncapi_consumer_manifest(text: str, origin: str = "AsyncAPI document") -> ConsumerManifest:
    doc = AsyncApiDocument.parse(text)
    info = doc.doc.get("info") or {}
    service = info.get("x-service") or info.get("title")
    if not service:
        raise ValueError(f"{origin}: info.title or info.x-service is required to name the consumer.")
    found: dict[str, set[int]] = {}
    for name, message in doc.received_messages():
        event, version, _ = doc.identity(message, name)
        found.setdefault(event, set()).add(version)
    return ConsumerManifest(service, {e: sorted(v) for e, v in sorted(found.items())})


def is_asyncapi_file(path: str) -> bool:
    p = path.replace("\\", "/").lower()
    return re.search(r"\.(ya?ml|json)$", p) is not None and not p.endswith(".consumer.json") and not p.endswith("/event.json") and p != "event.json"
