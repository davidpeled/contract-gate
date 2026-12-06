import { OpenAPIRegistry, OpenApiGeneratorV3, OpenApiGeneratorV31 } from '@asteasolutions/zod-to-openapi';
import { ApiContract, ApiContractSource, OpenApiParser } from '@contract-gate/core';

export interface ZodContractOptions {
  title?: string;
  /** Contract version; a major bump approves breaking changes. */
  version: string;
  /** OpenAPI version to generate. Default 3.0.0. */
  openapi?: '3.0.0' | '3.1.0';
  description?: string;
}

/** Generates the OpenAPI document from a zod-to-openapi registry. */
export function generateZodOpenApiDocument(registry: OpenAPIRegistry, options: ZodContractOptions): Record<string, unknown> {
  const config = { openapi: options.openapi ?? '3.0.0', info: { title: options.title ?? 'API', version: options.version } };
  const generator = options.openapi === '3.1.0' ? new OpenApiGeneratorV31(registry.definitions) : new OpenApiGeneratorV3(registry.definitions);
  return generator.generateDocument(config as never) as unknown as Record<string, unknown>;
}

/**
 * Infrastructure adapter (schema source) for Express services that describe their routes with zod
 * through @asteasolutions/zod-to-openapi. The zod schemas are the single source of truth for
 * validation and for the contract.
 */
export class ZodRegistryContractSource implements ApiContractSource {
  readonly description: string;

  constructor(private readonly registry: OpenAPIRegistry, private readonly options: ZodContractOptions) {
    this.description = options.description ?? 'zod OpenAPI registry';
  }

  async load(): Promise<ApiContract> {
    return new OpenApiParser().fromDocument(generateZodOpenApiDocument(this.registry, this.options));
  }
}

export interface ExpressRoute {
  method: string;
  path: string;
}

/** Lists the routes of an Express 4 or 5 application, including mounted routers. */
export function listExpressRoutes(app: { router?: any; _router?: any }): ExpressRoute[] {
  const out: ExpressRoute[] = [];
  const walk = (stack: any[], prefix: string) => {
    for (const layer of stack ?? []) {
      if (layer.route) {
        const paths = Array.isArray(layer.route.path) ? layer.route.path : [layer.route.path];
        for (const p of paths) {
          for (const [method, enabled] of Object.entries(layer.route.methods ?? {})) {
            if (enabled && method !== '_all') out.push({ method: method.toUpperCase(), path: prefix + p });
          }
        }
      } else if (layer.handle?.stack) {
        walk(layer.handle.stack, prefix + mountPath(layer));
      }
    }
  };
  const router = app.router ?? app._router;
  walk(router?.stack ?? [], '');
  return out;
}

function mountPath(layer: any): string {
  if (typeof layer.rawPath === 'string') return layer.rawPath === '/' ? '' : layer.rawPath; // Express 5 (router 2)
  const source: string | undefined = layer.regexp?.source; // Express 4: ^\/orders\/?(?=\/|$)
  if (!source || source === '^\\/?(?=\\/|$)') return '';
  return source.replace('^', '').replace('\\/?(?=\\/|$)', '').replace(/\\\//g, '/');
}

/** Express path ("/orders/:id") to OpenAPI path ("/orders/{id}"). */
export function toOpenApiPath(expressPath: string): string {
  return expressPath.replace(/:([A-Za-z0-9_]+)\??/g, '{$1}');
}

/**
 * Routes Express serves that the contract does not describe. Undocumented routes escape the gate,
 * so call this in a test and fail when it is not empty.
 */
export function undocumentedRoutes(app: { router?: any; _router?: any }, contract: ApiContract): ExpressRoute[] {
  return listExpressRoutes(app).filter((r) => !(`${r.method} ${toOpenApiPath(r.path)}` in contract.operations));
}
