import { ApiContract } from '../domain/api';
import { ConsumerManifest, EventRegistry } from '../domain/events';

/**
 * Port: anything that can produce a normalized API contract.
 * Infrastructure adapters implement it per schema source: an OpenAPI file, a git revision,
 * a NestJS application, a GraphQL SDL dump, a protobuf file, an external tool, ...
 */
export interface ApiContractSource {
  readonly description: string;
  load(): Promise<ApiContract>;
}

/** Port: turns raw schema text into a normalized contract. One parser per schema language. */
export interface ContractParser {
  readonly format: string;
  canParse(fileName: string, text: string): boolean;
  parse(text: string, fileName?: string): ApiContract;
}

export interface EventRegistrySource {
  readonly description: string;
  load(): Promise<EventRegistry>;
}

export interface ConsumerManifestSource {
  load(): Promise<ConsumerManifest[]>;
}
