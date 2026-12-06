import { z } from 'zod';
import { ApiContract, ApiContractSource, jsonSchemaToNode, Operation, SchemaNode } from '@contract-gate/core';

export interface TrpcContractOptions {
  title?: string;
  /** Contract version; a major bump approves breaking changes. */
  version: string;
  description?: string;
  /** Converts a validator to JSON Schema. Default: zod v4 z.toJSONSchema. Override for valibot, arktype, ... */
  toJsonSchema?: (validator: unknown, io: 'input' | 'output') => Record<string, unknown> | undefined;
}

/** The media type key used for tRPC payloads in the normalized model. */
export const TRPC_MEDIA_TYPE = 'trpc';

/**
 * Infrastructure adapter (schema source) for tRPC routers. Each procedure becomes one operation,
 * "query orders.get" / "mutation orders.create" / "subscription orders.changed", with the input
 * as the request body and the output (when the procedure declares .output()) as the 200 response.
 */
export class TrpcContractSource implements ApiContractSource {
  readonly description: string;

  constructor(private readonly router: { _def: { procedures: Record<string, unknown> } }, private readonly options: TrpcContractOptions) {
    this.description = options.description ?? 'tRPC router';
  }

  async load(): Promise<ApiContract> {
    const toJson = this.options.toJsonSchema ?? zodToJsonSchema;
    const operations: Record<string, Operation> = {};
    for (const [path, procedure] of Object.entries(this.router._def.procedures).sort(([a], [b]) => a.localeCompare(b))) {
      const def = (procedure as { _def: ProcedureDef })._def;
      const input = mergeInputs((def.inputs ?? []).map((v) => toJson(v, 'input')).filter(isDefined));
      const output = def.output ? toJson(def.output, 'output') : undefined;
      const id = `${def.type} ${path}`;
      operations[id] = {
        id,
        parameters: [],
        requestBody: input ? { required: !acceptsUndefined(input), content: { [TRPC_MEDIA_TYPE]: input } } : undefined,
        responses: { '200': { content: output ? { [TRPC_MEDIA_TYPE]: jsonSchemaToNode(output) } : {} } },
      };
    }
    return { format: 'trpc', title: this.options.title ?? 'tRPC router', version: this.options.version, operations };
  }
}

interface ProcedureDef {
  type: 'query' | 'mutation' | 'subscription';
  inputs?: unknown[];
  output?: unknown;
}

function zodToJsonSchema(validator: unknown, io: 'input' | 'output'): Record<string, unknown> | undefined {
  if (!validator || typeof validator !== 'object' || !('_zod' in validator)) return undefined;
  return z.toJSONSchema(validator as z.ZodType, { io, unrepresentable: 'any' }) as Record<string, unknown>;
}

/** Chained .input() calls merge object inputs; tRPC does the same at runtime. */
function mergeInputs(schemas: Record<string, unknown>[]): SchemaNode | undefined {
  if (schemas.length === 0) return undefined;
  const nodes = schemas.map((s) => jsonSchemaToNode(s));
  if (nodes.length === 1) return nodes[0];
  return nodes.reduce((acc, n) => ({
    ...acc,
    type: 'object',
    properties: { ...(acc.properties ?? {}), ...(n.properties ?? {}) },
    required: [...new Set([...(acc.required ?? []), ...(n.required ?? [])])],
  }));
}

function acceptsUndefined(node: SchemaNode): boolean {
  return node.nullable === true && node.type === undefined;
}

function isDefined<T>(v: T | undefined): v is T {
  return v !== undefined;
}
