import { createHash } from 'node:crypto';
import { EventRegistrySource } from '../../application/ports';
import { canonicalJson, EventDefinition, EventRegistry, VersionStatus } from '../../domain/events';

export type FetchLike = (url: string, init?: { headers?: Record<string, string> }) => Promise<{ ok: boolean; status: number; json(): Promise<any> }>;

export interface ConfluentSchemaRegistryOptions {
  /** Base URL, for example https://psrc-xxxx.europe-west3.gcp.confluent.cloud */
  url: string;
  /** Basic auth (Confluent Cloud API key and secret). */
  username?: string;
  password?: string;
  /**
   * Maps a subject to an event name, or undefined to skip it. Default: TopicNameStrategy, where
   * "orders.OrderPlaced-value" becomes "orders.OrderPlaced" and "-key" subjects are skipped.
   */
  subjectToEvent?: (subject: string) => string | undefined;
  /** Schema metadata property holding the lifecycle status. Default "contract-gate.status". */
  statusProperty?: string;
  /** Injected for tests; defaults to the global fetch. */
  fetch?: FetchLike;
}

export function defaultSubjectToEvent(subject: string): string | undefined {
  if (subject.endsWith('-key')) return undefined;
  return subject.endsWith('-value') ? subject.slice(0, -'-value'.length) : subject;
}

/**
 * Infrastructure adapter: reads a Confluent (or API-compatible, such as Redpanda or Apicurio's
 * ccompat API) schema registry as an event registry. Each subject is an event and each subject
 * version is an event version. Typical use: the registry is the published side (base) and the
 * repository's schema files are the head, so the gate proves nobody changed a registered schema.
 */
export class ConfluentSchemaRegistrySource implements EventRegistrySource {
  private readonly fetchFn: FetchLike;
  private readonly baseUrl: string;

  constructor(private readonly options: ConfluentSchemaRegistryOptions) {
    this.fetchFn = options.fetch ?? (globalThis.fetch as unknown as FetchLike);
    this.baseUrl = options.url.replace(/\/+$/, '');
  }

  /** Builds a source from "confluent:https://host", reading credentials from SCHEMA_REGISTRY_USERNAME / SCHEMA_REGISTRY_PASSWORD. */
  static fromLocation(location: string, env: NodeJS.ProcessEnv = process.env): ConfluentSchemaRegistrySource {
    return new ConfluentSchemaRegistrySource({
      url: location.replace(/^confluent:/, ''),
      username: env.SCHEMA_REGISTRY_USERNAME,
      password: env.SCHEMA_REGISTRY_PASSWORD,
    });
  }

  get description(): string {
    return `${this.baseUrl} (Confluent Schema Registry)`;
  }

  private async get(path: string): Promise<any> {
    const headers: Record<string, string> = { Accept: 'application/vnd.schemaregistry.v1+json, application/json' };
    if (this.options.username) {
      headers.Authorization = `Basic ${Buffer.from(`${this.options.username}:${this.options.password ?? ''}`).toString('base64')}`;
    }
    const res = await this.fetchFn(`${this.baseUrl}${path}`, { headers });
    if (!res.ok) throw new Error(`Schema registry GET ${path} failed with HTTP ${res.status}`);
    return res.json();
  }

  async load(): Promise<EventRegistry> {
    const toEvent = this.options.subjectToEvent ?? defaultSubjectToEvent;
    const statusProperty = this.options.statusProperty ?? 'contract-gate.status';
    const events: Record<string, EventDefinition> = {};
    const subjects: string[] = await this.get('/subjects');
    for (const subject of [...subjects].sort()) {
      const name = toEvent(subject);
      if (!name) continue;
      const def = (events[name] ??= { name, versions: [] });
      const versions: number[] = await this.get(`/subjects/${encodeURIComponent(subject)}/versions`);
      for (const version of versions) {
        const entry = await this.get(`/subjects/${encodeURIComponent(subject)}/versions/${version}`);
        const schema = parseRegisteredSchema(entry.schema, entry.schemaType);
        const status = (entry.metadata?.properties?.[statusProperty] ?? 'active') as VersionStatus;
        def.versions.push({
          version,
          status,
          schema,
          schemaHash: createHash('sha256').update(typeof schema === 'string' ? schema : canonicalJson(schema)).digest('hex'),
        });
      }
      def.versions.sort((a, b) => a.version - b.version);
    }
    return { events };
  }
}

/** AVRO (the default type) and JSON schemas are JSON; PROTOBUF schemas are kept as text. */
export function parseRegisteredSchema(schema: string, schemaType?: string): unknown {
  if (schemaType === 'PROTOBUF') return schema;
  return JSON.parse(schema);
}
