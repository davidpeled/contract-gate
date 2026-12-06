export type VersionStatus = 'active' | 'deprecated' | 'sunset';

export const STATUS_RANK: Record<VersionStatus, number> = { active: 0, deprecated: 1, sunset: 2 };

export interface EventVersion {
  version: number;
  status: VersionStatus;
  /** Hash of the canonical JSON of the schema. Undefined when the schema file is missing. */
  schemaHash?: string;
  schema?: unknown;
}

export interface EventDefinition {
  name: string;
  versions: EventVersion[];
}

/** Aggregate root of the event side: every event and its versions. */
export interface EventRegistry {
  events: Record<string, EventDefinition>;
}

/** What one consuming service declares it handles. */
export interface ConsumerManifest {
  service: string;
  consumes: Record<string, number[]>;
}

export type ViolationSeverity = 'info' | 'warning' | 'error';

export interface Violation {
  ruleId: string;
  severity: ViolationSeverity;
  subject: string;
  message: string;
}

export const EVENT_RULES = {
  EVT001: 'published-version-modified',
  EVT002: 'published-version-removed',
  EVT003: 'version-gap',
  EVT004: 'status-regressed',
  EVT005: 'schema-missing',
  EVT007: 'event-removed',
  EVT010: 'version-added',
  CON001: 'consumer-missing-active-version',
  CON002: 'consumer-missing-deprecated-version',
  CON003: 'consumer-unknown-event',
  CON004: 'consumer-unknown-version',
  CON005: 'consumer-handles-sunset-version',
} as const;

/** Deterministic JSON with sorted keys, used to hash schemas independently of formatting. */
export function canonicalJson(value: unknown): string {
  if (Array.isArray(value)) return `[${value.map(canonicalJson).join(',')}]`;
  if (value !== null && typeof value === 'object') {
    const entries = Object.keys(value as Record<string, unknown>)
      .sort()
      .map((k) => `${JSON.stringify(k)}:${canonicalJson((value as Record<string, unknown>)[k])}`);
    return `{${entries.join(',')}}`;
  }
  return JSON.stringify(value);
}
