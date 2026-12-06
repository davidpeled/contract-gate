"""Adapter: OpenAPI 3.0 / 3.1 (JSON or YAML) to the normalized contract."""

from __future__ import annotations

import re
from typing import Any, Optional

from ..domain import ApiContract, Operation, Parameter, RequestBody, SchemaNode
from .files import parse_structured

METHODS = ("get", "put", "post", "delete", "options", "head", "patch", "trace")
CONSTRAINT_KEYS = ("minLength", "maxLength", "minimum", "maximum", "minItems", "maxItems", "pattern")


class OpenApiParser:
    format = "openapi"

    def can_parse(self, file_name: str, text: str) -> bool:
        if re.search(r"\.(graphql|gql|proto)$", file_name, re.I):
            return False
        return re.search(r"[\"']?(openapi|swagger)[\"']?\s*:", text[:4000]) is not None

    def parse(self, text: str, file_name: str = "") -> ApiContract:
        return self.from_document(parse_structured(text))

    def from_document(self, doc: dict) -> ApiContract:
        if "swagger" in doc:
            raise ValueError("Swagger 2.0 documents are not supported; generate OpenAPI 3.x instead.")
        if "openapi" not in doc:
            raise ValueError('Not an OpenAPI document: the "openapi" field is missing.')
        r = _Resolver(doc)
        operations: dict[str, Operation] = {}
        for path, raw_item in (doc.get("paths") or {}).items():
            item = r.deref(raw_item)
            shared = [r.deref(p) for p in item.get("parameters", [])]
            for method in METHODS:
                op = item.get(method)
                if op is None:
                    continue
                op_id = f"{method.upper()} {path}"
                operations[op_id] = self._operation(op_id, op, shared, r)
        info = doc.get("info") or {}
        return ApiContract("openapi", info.get("title", ""), str(info.get("version", "")), operations)

    def _operation(self, op_id: str, op: dict, shared: list[dict], r: "_Resolver") -> Operation:
        params: dict[str, dict] = {}
        for p in shared + [r.deref(x) for x in op.get("parameters", [])]:
            params[f"{p['in']}:{p['name']}"] = p
        parameters = [
            Parameter(p["name"], p["in"], p.get("required") is True or p["in"] == "path", r.schema(p["schema"]) if "schema" in p else None)
            for p in params.values()
        ]
        body = r.deref(op["requestBody"]) if "requestBody" in op else None
        responses = {str(status): self._content(r.deref(resp).get("content"), r) for status, resp in (op.get("responses") or {}).items()}
        request_body = RequestBody(body.get("required") is True, self._content(body.get("content"), r)) if body else None
        return Operation(op_id, parameters, request_body, responses)

    @staticmethod
    def _content(content: Optional[dict], r: "_Resolver") -> dict[str, Optional[SchemaNode]]:
        return {media: (r.schema(m["schema"]) if m and "schema" in m else None) for media, m in (content or {}).items()}


class _Resolver:
    def __init__(self, doc: dict) -> None:
        self.doc = doc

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

    def deref(self, node: Any, seen: Optional[set] = None) -> Any:
        seen = seen or set()
        if isinstance(node, dict) and isinstance(node.get("$ref"), str):
            ref = node["$ref"]
            if ref in seen:
                raise ValueError(f"Circular reference {ref}")
            seen.add(ref)
            return self.deref(self.pointer(ref), seen)
        return node

    def schema(self, raw: Any, stack: tuple = ()) -> SchemaNode:
        if isinstance(raw, dict) and isinstance(raw.get("$ref"), str):
            ref = raw["$ref"]
            name = ref.split("/")[-1]
            if ref in stack:
                return SchemaNode(type="object", ref=name)
            node = self.schema(self.pointer(ref), stack + (ref,))
            if node.ref is None:
                node.ref = name
            return node
        if not isinstance(raw, dict):
            return SchemaNode()

        if isinstance(raw.get("allOf"), list):
            merged = SchemaNode()
            props: dict[str, SchemaNode] = {}
            required: list[str] = []
            for part in raw["allOf"]:
                s = self.schema(part, stack)
                merged.type = merged.type or s.type
                props.update(s.properties or {})
                required += [x for x in (s.required or []) if x not in required]
                merged.nullable = merged.nullable or s.nullable
            own = self.schema({k: v for k, v in raw.items() if k != "allOf"}, stack)
            props.update(own.properties or {})
            required += [x for x in (own.required or []) if x not in required]
            own.type = own.type or merged.type or ("object" if props else None)
            own.properties = props
            own.required = required
            own.nullable = own.nullable or merged.nullable
            return own

        node = SchemaNode()
        t = raw.get("type")
        nullable = raw.get("nullable") is True
        if isinstance(t, list):
            nullable = nullable or "null" in t
            rest = [x for x in t if x != "null"]
            t = rest[0] if len(rest) == 1 else None
        variants = raw.get("oneOf") or raw.get("anyOf")
        if isinstance(variants, list):
            non_null = [v for v in variants if not (isinstance(v, dict) and v.get("type") == "null")]
            if len(non_null) < len(variants):
                nullable = True
            if len(non_null) == 1:
                inner = self.schema(non_null[0], stack)
                inner.nullable = nullable or inner.nullable
                return inner
        if t is None and "properties" in raw:
            t = "object"
        node.type = t
        node.nullable = nullable
        if isinstance(raw.get("enum"), list):
            if None in raw["enum"]:
                node.nullable = True
            node.enum = [v for v in raw["enum"] if v is not None]
        if isinstance(raw.get("properties"), dict):
            node.properties = {k: self.schema(v, stack) for k, v in raw["properties"].items()}
            node.required = list(raw.get("required") or [])
        if "items" in raw:
            node.items = self.schema(raw["items"], stack)
        node.constraints = {k: raw[k] for k in CONSTRAINT_KEYS if k in raw}
        return node
