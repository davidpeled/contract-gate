import { SchemaNode } from './schema-node';

export type ContractFormat = 'openapi' | 'graphql' | 'proto' | (string & {});
export type ParameterLocation = 'path' | 'query' | 'header' | 'cookie' | 'argument';

export interface Parameter {
  name: string;
  in: ParameterLocation;
  required: boolean;
  schema?: SchemaNode;
}

/** Media type to schema. Protocols without media types use a single key such as "graphql". */
export type ContentMap = Record<string, SchemaNode | undefined>;

export interface RequestBody {
  required: boolean;
  content: ContentMap;
}

export interface Response {
  content: ContentMap;
}

export interface Operation {
  /** Stable identity, for example "GET /orders/{id}", "query order" or "rpc orders.OrderService/Get". */
  id: string;
  parameters: Parameter[];
  requestBody?: RequestBody;
  responses: Record<string, Response>;
}

/** The aggregate root of the API side: a normalized contract of one service. */
export interface ApiContract {
  format: ContractFormat;
  title: string;
  version: string;
  operations: Record<string, Operation>;
}
