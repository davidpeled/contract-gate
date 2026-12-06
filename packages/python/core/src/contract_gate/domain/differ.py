"""Domain service: classifies differences between two normalized contracts (see conformance/RULES.md)."""

from __future__ import annotations

from typing import Optional

from .model import LOWER_BOUNDS, UPPER_BOUNDS, ApiContract, Change, Operation, SchemaNode


class ContractDiffer:
    def diff(self, base: ApiContract, head: ApiContract) -> list[Change]:
        out: list[Change] = []
        add = lambda rule, sev, loc, msg: out.append(Change(rule, sev, loc, msg))  # noqa: E731
        for op_id in base.operations:
            if op_id not in head.operations:
                add("API001", "breaking", op_id, f"Operation {op_id} was removed.")
        for op_id in head.operations:
            if op_id not in base.operations:
                add("API020", "info", op_id, f"Operation {op_id} was added.")
        for op_id, b in base.operations.items():
            h = head.operations.get(op_id)
            if h is not None:
                self._operation(b, h, add)
        return out

    def _operation(self, b: Operation, h: Operation, add) -> None:
        key = lambda p: f"{p.location}:{p.name}"  # noqa: E731
        bp = {key(p): p for p in b.parameters}
        hp = {key(p): p for p in h.parameters}
        for k, p in bp.items():
            if k not in hp:
                add("API006", "warning", f"{b.id} parameter {k}", f"Parameter {p.name} was removed.")
        for k, p in hp.items():
            if k in bp:
                continue
            if p.required:
                add("API004", "breaking", f"{b.id} parameter {k}", f"Required parameter {p.name} was added.")
            else:
                add("API008", "info", f"{b.id} parameter {k}", f"Optional parameter {p.name} was added.")
        for k, bparam in bp.items():
            hparam = hp.get(k)
            if hparam is None:
                continue
            loc = f"{b.id} parameter {k}"
            if not bparam.required and hparam.required:
                add("API005", "breaking", loc, f"Parameter {bparam.name} became required.")
            self._schema(bparam.schema, hparam.schema, loc, "request", add)

        b_req = b.request_body is not None and b.request_body.required
        if h.request_body is not None and h.request_body.required and not b_req:
            add("API007", "breaking", f"{b.id} request body", "The request body became required.")
        if b.request_body is not None and h.request_body is not None:
            self._content(b.request_body.content, h.request_body.content, f"{b.id} request body", "request", add)

        for status in b.responses:
            if status not in h.responses:
                add("API002", "breaking", f"{b.id} response {status}", f"Response status {status} was removed.")
        for status in h.responses:
            if status not in b.responses:
                add("API003", "warning", f"{b.id} response {status}", f"Response status {status} was added.")
        for status, content in b.responses.items():
            if status in h.responses:
                self._content(content, h.responses[status], f"{b.id} response {status}", "response", add)

    def _content(self, b: dict, h: dict, loc: str, direction: str, add) -> None:
        for media in b:
            if media not in h:
                add("API021", "breaking", f"{loc} {media}", f"Media type {media} was removed.")
        for media in b:
            if media in h:
                self._schema(b[media], h[media], f"{loc} {media}", direction, add)

    def _schema(self, b: Optional[SchemaNode], h: Optional[SchemaNode], loc: str, direction: str, add) -> None:
        if b is None or h is None:
            return
        if b.type is not None and h.type is not None and b.type != h.type:
            widening = b.type == "integer" and h.type == "number"
            narrowing = b.type == "number" and h.type == "integer"
            safe = (direction == "request" and widening) or (direction == "response" and narrowing)
            add("API011", "info" if safe else "breaking", loc, f"Type changed from {b.type} to {h.type} in the {direction}.")
            return
        if b.field_number is not None and h.field_number is not None and b.field_number != h.field_number:
            add("API030", "breaking", loc, f"Field number changed from {b.field_number} to {h.field_number}.")
        if direction == "request" and b.nullable and not h.nullable:
            add("API016", "breaking", loc, "The request no longer accepts null.")
        if direction == "response" and not b.nullable and h.nullable:
            add("API016", "breaking", loc, "The response can now return null.")
        self._enum(b, h, loc, direction, add)
        self._constraints(b, h, loc, direction, add)
        self._properties(b, h, loc, direction, add)
        if b.items is not None and h.items is not None:
            self._schema(b.items, h.items, f"{loc}[]", direction, add)

    @staticmethod
    def _enum(b: SchemaNode, h: SchemaNode, loc: str, direction: str, add) -> None:
        if b.enum is not None and h.enum is not None:
            hs = {str(v) for v in h.enum}
            bs = {str(v) for v in b.enum}
            removed = [v for v in b.enum if str(v) not in hs]
            added = [v for v in h.enum if str(v) not in bs]
            if direction == "request" and removed:
                add("API014", "breaking", loc, f"Accepted enum values removed: {', '.join(map(str, removed))}.")
            if direction == "response" and added:
                add("API014", "warning", loc, f"New enum values may be returned: {', '.join(map(str, added))}.")
        elif b.enum is None and h.enum is not None and direction == "request":
            add("API014", "breaking", loc, "The request value is now restricted to an enum.")
        elif b.enum is not None and h.enum is None and direction == "response":
            add("API014", "warning", loc, "The response value is no longer restricted to an enum.")

    @staticmethod
    def _constraints(b: SchemaNode, h: SchemaNode, loc: str, direction: str, add) -> None:
        bc, hc = b.constraints, h.constraints
        for k in UPPER_BOUNDS:
            bv, hv = bc.get(k), hc.get(k)
            if direction == "request" and hv is not None and (bv is None or hv < bv):
                add("API015", "breaking", loc, f"{k} narrowed from {bv} to {hv}.")
            if direction == "response" and bv is not None and (hv is None or hv > bv):
                add("API015", "warning", loc, f"{k} widened from {bv} to {hv}.")
        for k in LOWER_BOUNDS:
            bv, hv = bc.get(k), hc.get(k)
            if direction == "request" and hv is not None and (bv is None or hv > bv):
                add("API015", "breaking", loc, f"{k} narrowed from {bv} to {hv}.")
            if direction == "response" and bv is not None and (hv is None or hv < bv):
                add("API015", "warning", loc, f"{k} widened from {bv} to {hv}.")
        if direction == "request" and hc.get("pattern") is not None and hc.get("pattern") != bc.get("pattern"):
            add("API015", "breaking", loc, f"pattern changed to {hc.get('pattern')}.")

    def _properties(self, b: SchemaNode, h: SchemaNode, loc: str, direction: str, add) -> None:
        bp, hp = b.properties or {}, h.properties or {}
        breq, hreq = set(b.required or []), set(h.required or [])
        for name in bp:
            if name not in hp:
                sev = "breaking" if direction == "response" else "warning"
                add("API010", sev, f"{loc}.{name}", f"Property {name} was removed from the {direction}.")
        for name in hp:
            if name in bp:
                continue
            if direction == "request" and name in hreq:
                add("API013", "breaking", f"{loc}.{name}", f"Required request property {name} was added.")
            else:
                add("API017", "info", f"{loc}.{name}", f"Property {name} was added to the {direction}.")
        for name in bp:
            if name not in hp:
                continue
            ploc = f"{loc}.{name}"
            if direction == "request" and name not in breq and name in hreq:
                add("API012", "breaking", ploc, f"Request property {name} became required.")
            if direction == "response" and name in breq and name not in hreq:
                add("API012", "breaking", ploc, f"Response property {name} is no longer guaranteed.")
            self._schema(bp[name], hp[name], ploc, direction, add)
