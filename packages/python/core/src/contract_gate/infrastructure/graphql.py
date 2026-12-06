"""Adapter: GraphQL SDL to the normalized contract. Needs graphql-core (pip install contract-gate[graphql])."""

from __future__ import annotations

import re

from ..domain import ApiContract, Operation, Parameter, SchemaNode

SCALARS = {"Int": "integer", "Float": "number", "String": "string", "ID": "string", "Boolean": "boolean"}


class GraphQlParser:
    format = "graphql"

    def can_parse(self, file_name: str, text: str) -> bool:
        return re.search(r"\.(graphql|gql|graphqls)$", file_name, re.I) is not None

    def parse(self, text: str, file_name: str = "") -> ApiContract:
        from graphql import build_schema

        return self.from_schema(build_schema(text))

    def from_schema(self, schema) -> ApiContract:
        operations: dict[str, Operation] = {}
        for kind, root in (("query", schema.query_type), ("mutation", schema.mutation_type), ("subscription", schema.subscription_type)):
            if root is None:
                continue
            for name, field in root.fields.items():
                op_id = f"{kind} {name}"
                params = [
                    Parameter(arg_name, "argument", _is_non_null(arg.type) and arg.default_value is _undefined(), self._node(arg.type, ()))
                    for arg_name, arg in field.args.items()
                ]
                operations[op_id] = Operation(op_id, params, None, {"data": {"graphql": self._node(field.type, ())}})
        m = re.search(r"version[:\s]+(\S+)", schema.description or "", re.I)
        return ApiContract("graphql", "", m.group(1) if m else "", operations)

    def _node(self, t, stack: tuple) -> SchemaNode:
        from graphql import (
            GraphQLEnumType,
            GraphQLInputObjectType,
            GraphQLInterfaceType,
            GraphQLList,
            GraphQLNonNull,
            GraphQLObjectType,
            GraphQLScalarType,
            GraphQLUnionType,
        )

        nullable = True
        if isinstance(t, GraphQLNonNull):
            nullable, t = False, t.of_type
        if isinstance(t, GraphQLList):
            return SchemaNode(type="array", items=self._node(t.of_type, stack), nullable=nullable)
        if isinstance(t, GraphQLScalarType):
            return SchemaNode(type=SCALARS.get(t.name, "string"), ref=None if t.name in SCALARS else t.name, nullable=nullable)
        if isinstance(t, GraphQLEnumType):
            return SchemaNode(type="string", enum=list(t.values.keys()), ref=t.name, nullable=nullable)
        if isinstance(t, GraphQLUnionType):
            return SchemaNode(ref=t.name, nullable=nullable)
        if t.name in stack:
            return SchemaNode(type="object", ref=t.name, nullable=nullable)
        if isinstance(t, (GraphQLObjectType, GraphQLInterfaceType, GraphQLInputObjectType)):
            props = {n: self._node(f.type, stack + (t.name,)) for n, f in t.fields.items()}
            required = [n for n, f in t.fields.items() if isinstance(f.type, GraphQLNonNull)]
            return SchemaNode(type="object", properties=props, required=required, ref=t.name, nullable=nullable)
        return SchemaNode(nullable=nullable)


def _is_non_null(t) -> bool:
    from graphql import GraphQLNonNull

    return isinstance(t, GraphQLNonNull)


def _undefined():
    from graphql.pyutils import Undefined

    return Undefined
