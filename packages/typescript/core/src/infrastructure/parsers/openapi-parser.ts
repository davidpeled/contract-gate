import { ContractParser } from '../../application/ports';
import { ApiContract, ContentMap, EnumValue, Operation, Parameter, SchemaConstraints, SchemaNode } from '../../domain/api';
import { parseStructured } from './structured-text';

type Json = Record<string, any>;
const METHODS = ['get', 'put', 'post', 'delete', 'options', 'head', 'patch', 'trace'];
const CONSTRAINT_KEYS: (keyof SchemaConstraints)[] = ['minLength', 'maxLength', 'minimum', 'maximum', 'minItems', 'maxItems', 'pattern'];

/** Adapter: OpenAPI 3.0 / 3.1 (JSON or YAML) to the normalized contract. */
export class OpenApiParser implements ContractParser {
  readonly format = 'openapi';

  canParse(fileName: string, text: string): boolean {
    if (/\.(graphql|gql|proto)$/i.test(fileName)) return false;
    return /["']?openapi["']?\s*:/.test(text.slice(0, 4000)) || /["']?swagger["']?\s*:/.test(text.slice(0, 4000));
  }

  parse(text: string): ApiContract {
    return this.fromDocument(parseStructured(text) as Json);
  }

  /** Normalizes an already parsed document, for example one produced in memory by a framework. */
  fromDocument(doc: Json): ApiContract {
    if (doc.swagger) throw new Error('Swagger 2.0 documents are not supported; generate OpenAPI 3.x instead.');
    if (!doc.openapi) throw new Error('Not an OpenAPI document: the "openapi" field is missing.');
    const r = new RefResolver(doc);
    const operations: Record<string, Operation> = {};
    for (const [p, rawItem] of Object.entries<Json>(doc.paths ?? {})) {
      const item = r.deref(rawItem);
      const shared: Json[] = (item.parameters ?? []).map((x: Json) => r.deref(x));
      for (const method of METHODS) {
        const op = item[method];
        if (!op) continue;
        const id = `${method.toUpperCase()} ${p}`;
        operations[id] = this.operation(id, op, shared, r);
      }
    }
    return { format: 'openapi', title: doc.info?.title ?? '', version: String(doc.info?.version ?? ''), operations };
  }

  private operation(id: string, op: Json, shared: Json[], r: RefResolver): Operation {
    const params = new Map<string, Json>();
    for (const p of [...shared, ...(op.parameters ?? []).map((x: Json) => r.deref(x))]) params.set(`${p.in}:${p.name}`, p);
    const parameters: Parameter[] = [...params.values()].map((p) => ({
      name: p.name,
      in: p.in,
      required: p.required === true || p.in === 'path',
      schema: p.schema ? r.schema(p.schema) : undefined,
    }));
    const body = op.requestBody ? r.deref(op.requestBody) : undefined;
    const responses: Operation['responses'] = {};
    for (const [status, resp] of Object.entries<Json>(op.responses ?? {})) {
      responses[status] = { content: this.content(r.deref(resp).content, r) };
    }
    return {
      id,
      parameters,
      requestBody: body ? { required: body.required === true, content: this.content(body.content, r) } : undefined,
      responses,
    };
  }

  private content(content: Json | undefined, r: RefResolver): ContentMap {
    const out: ContentMap = {};
    for (const [media, m] of Object.entries<Json>(content ?? {})) out[media] = m?.schema ? r.schema(m.schema) : undefined;
    return out;
  }
}

/**
 * Converts a standalone JSON Schema (draft 2020-12 / 7, with local $defs and "#" self references)
 * into the normalized SchemaNode. Used by adapters that get JSON Schema from code (zod, tRPC, ...).
 */
export function jsonSchemaToNode(schema: Json): SchemaNode {
  return new RefResolver(schema).schema(schema, ['#']);
}

class RefResolver {
  constructor(private readonly doc: Json) {}

  deref(node: Json, seen = new Set<string>()): Json {
    if (node && typeof node.$ref === 'string') {
      if (seen.has(node.$ref)) throw new Error(`Circular reference ${node.$ref}`);
      seen.add(node.$ref);
      return this.deref(this.pointer(node.$ref), seen);
    }
    return node;
  }

  pointer(ref: string): Json {
    if (ref === '#') return this.doc;
    if (!ref.startsWith('#/')) throw new Error(`Only local references are supported: ${ref}`);
    let cur: any = this.doc;
    for (const part of ref.slice(2).split('/')) {
      cur = cur?.[part.replace(/~1/g, '/').replace(/~0/g, '~')];
      if (cur === undefined) throw new Error(`Unresolvable reference ${ref}`);
    }
    return cur;
  }

  schema(raw: Json, stack: string[] = []): SchemaNode {
    if (raw && typeof raw.$ref === 'string') {
      const name = raw.$ref === '#' ? (this.doc.title ?? 'root') : raw.$ref.split('/').pop()!;
      if (stack.includes(raw.$ref)) return { type: 'object', ref: name };
      const node = this.schema(this.pointer(raw.$ref), [...stack, raw.$ref]);
      return { ...node, ref: node.ref ?? name };
    }
    if (!raw || typeof raw !== 'object') return {};

    if (Array.isArray(raw.allOf)) {
      const merged: SchemaNode = {};
      for (const part of raw.allOf) {
        const s = this.schema(part, stack);
        merged.type ??= s.type;
        if (s.properties) merged.properties = { ...(merged.properties ?? {}), ...s.properties };
        if (s.required) merged.required = [...new Set([...(merged.required ?? []), ...s.required])];
        if (s.nullable) merged.nullable = true;
      }
      const own = this.schema({ ...raw, allOf: undefined }, stack);
      return {
        ...own,
        ...merged,
        type: own.type ?? merged.type ?? (merged.properties ? 'object' : undefined),
        properties: { ...(merged.properties ?? {}), ...(own.properties ?? {}) },
        required: [...new Set([...(merged.required ?? []), ...(own.required ?? [])])],
      };
    }

    const node: SchemaNode = {};
    let type = raw.type;
    let nullable = raw.nullable === true;
    if (Array.isArray(type)) {
      nullable = nullable || type.includes('null');
      const rest = type.filter((t: string) => t !== 'null');
      type = rest.length === 1 ? rest[0] : undefined;
    }
    const variants = raw.oneOf ?? raw.anyOf;
    if (Array.isArray(variants)) {
      const nonNull = variants.filter((v: Json) => v?.type !== 'null');
      if (nonNull.length < variants.length) nullable = true;
      if (nonNull.length === 1) {
        const inner = this.schema(nonNull[0], stack);
        return { ...inner, nullable: nullable || inner.nullable };
      }
    }
    if (type === undefined && raw.properties) type = 'object';
    if (type !== undefined) node.type = type;
    if (nullable) node.nullable = true;
    if (Array.isArray(raw.enum)) {
      const values = raw.enum.filter((v: unknown) => v !== null) as EnumValue[];
      if (raw.enum.includes(null)) node.nullable = true;
      node.enum = values;
    }
    if (raw.properties) {
      node.properties = {};
      for (const [k, v] of Object.entries<Json>(raw.properties)) node.properties[k] = this.schema(v, stack);
      node.required = Array.isArray(raw.required) ? [...raw.required] : [];
    }
    if (raw.items) node.items = this.schema(raw.items, stack);
    const constraints: SchemaConstraints = {};
    for (const k of CONSTRAINT_KEYS) if (raw[k] !== undefined) (constraints as any)[k] = raw[k];
    if (Object.keys(constraints).length) node.constraints = constraints;
    return node;
  }
}
