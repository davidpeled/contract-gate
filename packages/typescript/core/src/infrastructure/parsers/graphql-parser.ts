import {
  buildSchema,
  getNamedType,
  GraphQLEnumType,
  GraphQLField,
  GraphQLInputObjectType,
  GraphQLInputType,
  GraphQLInterfaceType,
  GraphQLList,
  GraphQLNonNull,
  GraphQLObjectType,
  GraphQLOutputType,
  GraphQLScalarType,
  GraphQLSchema,
  GraphQLType,
  GraphQLUnionType,
} from 'graphql';
import { ContractParser } from '../../application/ports';
import { ApiContract, Operation, SchemaNode } from '../../domain/api';

const SCALARS: Record<string, string> = { Int: 'integer', Float: 'number', String: 'string', ID: 'string', Boolean: 'boolean' };

/**
 * Adapter: GraphQL SDL to the normalized contract.
 * Each root field becomes an operation ("query order"); arguments become parameters; the return
 * type becomes the "graphql" response. Non-null maps to required / non-nullable.
 */
export class GraphQlParser implements ContractParser {
  readonly format = 'graphql';

  canParse(fileName: string, text: string): boolean {
    return /\.(graphql|gql|graphqls)$/i.test(fileName) || /^\s*(type|schema|extend)\s+\w*\s*\{/m.test(text.slice(0, 2000)) && !/openapi/.test(text.slice(0, 200));
  }

  parse(text: string): ApiContract {
    return this.fromSchema(buildSchema(text, { assumeValidSDL: false }));
  }

  fromSchema(schema: GraphQLSchema): ApiContract {
    const operations: Record<string, Operation> = {};
    const roots: [string, GraphQLObjectType | null | undefined][] = [
      ['query', schema.getQueryType()],
      ['mutation', schema.getMutationType()],
      ['subscription', schema.getSubscriptionType()],
    ];
    for (const [kind, root] of roots) {
      if (!root) continue;
      for (const field of Object.values(root.getFields())) {
        const id = `${kind} ${field.name}`;
        operations[id] = this.operation(id, field);
      }
    }
    const version = schema.description?.match(/version[:\s]+(\S+)/i)?.[1] ?? '';
    return { format: 'graphql', title: '', version, operations };
  }

  private operation(id: string, field: GraphQLField<unknown, unknown>): Operation {
    return {
      id,
      parameters: field.args.map((a) => ({
        name: a.name,
        in: 'argument',
        required: a.type instanceof GraphQLNonNull && a.defaultValue === undefined,
        schema: this.node(a.type, []),
      })),
      responses: { data: { content: { graphql: this.node(field.type, []) } } },
    };
  }

  private node(type: GraphQLType, stack: string[]): SchemaNode {
    let nullable = true;
    let t: GraphQLType = type;
    if (t instanceof GraphQLNonNull) {
      nullable = false;
      t = t.ofType;
    }
    const base = (n: SchemaNode): SchemaNode => (nullable ? { ...n, nullable: true } : n);
    if (t instanceof GraphQLList) return base({ type: 'array', items: this.node(t.ofType, stack) });
    if (t instanceof GraphQLScalarType) return base({ type: SCALARS[t.name] ?? 'string', ref: SCALARS[t.name] ? undefined : t.name });
    if (t instanceof GraphQLEnumType) return base({ type: 'string', enum: t.getValues().map((v) => v.name), ref: t.name });
    if (t instanceof GraphQLUnionType) return base({ ref: t.name });
    const named = getNamedType(t as GraphQLInputType | GraphQLOutputType);
    if (stack.includes(named.name)) return base({ type: 'object', ref: named.name });
    if (t instanceof GraphQLObjectType || t instanceof GraphQLInterfaceType || t instanceof GraphQLInputObjectType) {
      const properties: Record<string, SchemaNode> = {};
      const required: string[] = [];
      for (const f of Object.values(t.getFields())) {
        properties[f.name] = this.node(f.type as GraphQLType, [...stack, named.name]);
        if (f.type instanceof GraphQLNonNull) required.push(f.name);
      }
      return base({ type: 'object', properties, required, ref: named.name });
    }
    return base({});
  }
}
