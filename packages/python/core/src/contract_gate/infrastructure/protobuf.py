"""Adapter: protobuf (.proto, proto2 and proto3) to the normalized contract.

A small dependency-free parser for the schema subset that matters for compatibility: packages,
messages (nested), enums, fields (repeated, map, oneof) and services. Options, imports, reserved
ranges and extensions are skipped. Normalization matches the TypeScript and .NET adapters:
each rpc is an operation "rpc <package>.<Service>/<Method>", messages are objects whose
properties carry field numbers.
"""

from __future__ import annotations

import re
from dataclasses import dataclass, field
from typing import Optional

from ..domain import ApiContract, Operation, RequestBody, SchemaNode

SCALARS = {
    "double": "number", "float": "number",
    "int32": "integer", "int64": "integer", "uint32": "integer", "uint64": "integer",
    "sint32": "integer", "sint64": "integer", "fixed32": "integer", "fixed64": "integer",
    "sfixed32": "integer", "sfixed64": "integer",
    "bool": "boolean", "string": "string", "bytes": "string",
}  # fmt: skip

_TOKEN = re.compile(r'\s+|//[^\n]*|/\*.*?\*/|"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])*\'|[A-Za-z_.][A-Za-z0-9_.]*|-?\d[\w.+-]*|.', re.S)


@dataclass
class _Field:
    name: str
    type: str
    number: int
    repeated: bool = False
    is_map: bool = False


@dataclass
class _Message:
    full_name: str
    fields: list[_Field] = field(default_factory=list)


@dataclass
class _Rpc:
    name: str
    request: str
    response: str


@dataclass
class _Service:
    full_name: str
    rpcs: list[_Rpc] = field(default_factory=list)


class _Parser:
    def __init__(self, text: str) -> None:
        self.tokens = [t for t in _TOKEN.findall(text) if t.strip() and not t.startswith("//") and not t.startswith("/*")]
        self.i = 0
        self.package = ""
        self.messages: dict[str, _Message] = {}
        self.enums: dict[str, list[str]] = {}
        self.services: list[_Service] = []
        self.scopes: dict[str, str] = {}  # message full name -> scope used to resolve its field types

    def peek(self, offset: int = 0) -> Optional[str]:
        j = self.i + offset
        return self.tokens[j] if j < len(self.tokens) else None

    def next(self) -> str:
        if self.i >= len(self.tokens):
            raise ValueError("Unexpected end of .proto file")
        t = self.tokens[self.i]
        self.i += 1
        return t

    def expect(self, value: str) -> None:
        t = self.next()
        if t != value:
            raise ValueError(f'Expected "{value}" but found "{t}" in .proto file')

    def skip_statement(self) -> None:
        depth = 0
        while True:
            t = self.next()
            if t == "{":
                depth += 1
            elif t == "}":
                depth -= 1
                if depth == 0:
                    return
            elif t == ";" and depth == 0:
                return

    def skip_options(self) -> None:
        if self.peek() == "[":
            while self.next() != "]":
                pass

    def qualify(self, scope: str, name: str) -> str:
        return f"{scope}.{name}" if scope else name

    def parse(self) -> "_Parser":
        while self.peek() is not None:
            t = self.peek()
            if t == "package":
                self.next()
                self.package = self.next()
                self.expect(";")
            elif t == "message":
                self.next()
                self.message(self.package)
            elif t == "enum":
                self.next()
                self.enum(self.package)
            elif t == "service":
                self.next()
                self.service()
            elif t == ";":
                self.next()
            else:  # syntax, edition, import, option, extend
                self.skip_statement()
        return self

    def message(self, scope: str) -> None:
        full = self.qualify(scope, self.next())
        msg = _Message(full)
        self.messages[full] = msg
        self.scopes[full] = full
        self.expect("{")
        while (t := self.peek()) != "}":
            if t == "message":
                self.next()
                self.message(full)
            elif t == "enum":
                self.next()
                self.enum(full)
            elif t == "oneof":
                self.next()
                self.next()
                self.expect("{")
                while self.peek() != "}":
                    if self.peek() == "option":
                        self.skip_statement()
                    else:
                        msg.fields.append(self.field())
                self.expect("}")
            elif t in ("option", "reserved", "extensions", "extend"):
                self.skip_statement()
            elif t == ";":
                self.next()
            else:
                msg.fields.append(self.field())
        self.expect("}")

    def field(self) -> _Field:
        repeated = False
        if self.peek() in ("repeated", "optional", "required"):
            repeated = self.next() == "repeated"
        if self.peek() == "map":
            self.next()
            self.expect("<")
            self.next()
            self.expect(",")
            self.next()
            self.expect(">")
            name = self.next()
            self.expect("=")
            number = int(self.next())
            self.skip_options()
            self.expect(";")
            return _Field(name, "map", number, is_map=True)
        type_name = self.next()
        name = self.next()
        self.expect("=")
        number = int(self.next())
        self.skip_options()
        self.expect(";")
        return _Field(name, type_name, number, repeated)

    def enum(self, scope: str) -> None:
        full = self.qualify(scope, self.next())
        values: list[str] = []
        self.expect("{")
        while (t := self.peek()) != "}":
            if t in ("option", "reserved"):
                self.skip_statement()
            elif t == ";":
                self.next()
            else:
                values.append(self.next())
                self.expect("=")
                self.next()
                self.skip_options()
                self.expect(";")
        self.expect("}")
        self.enums[full] = values

    def service(self) -> None:
        svc = _Service(self.qualify(self.package, self.next()))
        self.expect("{")
        while (t := self.peek()) != "}":
            if t == "rpc":
                self.next()
                name = self.next()
                request = self.rpc_type()
                self.expect("returns")
                response = self.rpc_type()
                if self.peek() == "{":
                    self.skip_statement()
                else:
                    self.expect(";")
                svc.rpcs.append(_Rpc(name, request, response))
            elif t == ";":
                self.next()
            else:
                self.skip_statement()
        self.expect("}")
        self.services.append(svc)

    def rpc_type(self) -> str:
        self.expect("(")
        if self.peek() == "stream":
            self.next()
        t = self.next()
        self.expect(")")
        return t

    def resolve(self, name: str, scope: str) -> Optional[str]:
        """Protobuf scoping: search from the innermost scope outwards."""
        if name.startswith("."):
            name = name[1:]
            return name if name in self.messages or name in self.enums else None
        parts = scope.split(".") if scope else []
        for i in range(len(parts), -1, -1):
            candidate = ".".join(parts[:i] + [name])
            if candidate in self.messages or candidate in self.enums:
                return candidate
        return None


class ProtoParser:
    format = "proto"

    def can_parse(self, file_name: str, text: str) -> bool:
        return file_name.lower().endswith(".proto") or re.search(r'^\s*syntax\s*=\s*"proto[23]"', text, re.M) is not None

    def parse(self, text: str, file_name: str = "") -> ApiContract:
        p = _Parser(text).parse()
        operations: dict[str, Operation] = {}
        for svc in p.services:
            for rpc in svc.rpcs:
                op_id = f"rpc {svc.full_name}/{rpc.name}"
                req = p.resolve(rpc.request, p.package)
                res = p.resolve(rpc.response, p.package)
                if req not in p.messages or res not in p.messages:
                    raise ValueError(f"Cannot resolve the messages of {op_id}")
                operations[op_id] = Operation(
                    op_id,
                    [],
                    RequestBody(True, {"protobuf": self._message(p, req, ())}),
                    {"ok": {"protobuf": self._message(p, res, ())}},
                )
        return ApiContract("proto", p.package, p.package, operations)

    def _message(self, p: _Parser, full: str, stack: tuple) -> SchemaNode:
        if full in stack:
            return SchemaNode(type="object", ref=full)
        props: dict[str, SchemaNode] = {}
        for f in p.messages[full].fields:
            if f.is_map:
                props[f.name] = SchemaNode(type="object", field_number=f.number)
                continue
            target = None if f.type in SCALARS else p.resolve(f.type, full)
            if target in p.messages:
                node = self._message(p, target, stack + (full,))
            elif target in p.enums:
                node = SchemaNode(type="string", enum=list(p.enums[target]), ref=target)
            else:
                node = SchemaNode(type=SCALARS.get(f.type, "string"))
            if f.repeated:
                node = SchemaNode(type="array", items=node, field_number=f.number)
            else:
                node.field_number = f.number
            props[f.name] = node
        return SchemaNode(type="object", properties=props, required=[], ref=full)
